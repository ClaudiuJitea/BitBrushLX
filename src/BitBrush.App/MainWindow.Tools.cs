using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BitBrush.Core;
using BitBrush.Tools;

namespace BitBrush.App;

public sealed partial class MainWindow
{
    private ITool CreateTool(string id) => id switch
    {
        "rect-select" => new RectangleSelectTool(),
        "ellipse-select" => new EllipseSelectTool(),
        "lasso-select" => new LassoSelectTool(),
        "magic-wand" => new MagicWandTool(),
        "move-pixels" => new MovePixelsTool(),
        "move-selection" => new MoveSelectionTool(),
        "paintbrush" => new PaintBrushTool(),
        "pencil" => new PencilTool(),
        "eraser" => new EraserTool(),
        "paint-bucket" => new PaintBucketTool(),
        "gradient" => new GradientTool(),
        "color-picker" => new ColorPickerTool(),
        "clone-stamp" => new CloneStampTool(),
        "recolor" => new RecolorTool(),
        "text" => new TextTool(),
        "line-curve" => new LineCurveTool(),
        "shapes" => new ShapesTool(),
        "zoom" => new ZoomTool(),
        "pan" => new PanTool(),
        _ => new PaintBrushTool(),
    };

    private string _previousToolId = "paintbrush";

    private void OnColorPicked(ColorBgra color, bool secondary, bool final)
    {
        if (secondary) SetSecondary(color);
        else SetPrimary(color, addToRecent: final);
        if (final && _options.PickerReturnsToPrevious && _active?.ActiveTool is ColorPickerTool) ActivateTool(_previousToolId);
    }

    /// <summary>Arrow keys move floating pixels, or the selection outline with its own tool, one pixel (ten with Shift) at a time.</summary>
    private bool NudgeActiveTool(Avalonia.Input.Key key, int distance)
    {
        if (_active?.ActiveTool is not { } tool || tool is not (MovePixelsTool or MoveSelectionTool) || !Canvas.IsFocused) return false;
        if (tool is MoveSelectionTool && _active.Document.Selection.IsEmpty) return false;
        int dx = key switch { Avalonia.Input.Key.Left => -distance, Avalonia.Input.Key.Right => distance, _ => 0 };
        int dy = key switch { Avalonia.Input.Key.Up => -distance, Avalonia.Input.Key.Down => distance, _ => 0 };
        if (tool is MovePixelsTool mover) mover.Nudge(_active.Context, dx, dy);
        else ApplySelection(_active.Document.Selection.Translate(dx, dy), tool.Name);
        Canvas.Overlay.Clear();
        tool.DrawOverlay(Canvas.Overlay);
        Canvas.InvalidateVisual();
        UpdateStatus();
        return true;
    }

    private void ActivateTool(string id)
    {
        if (_active is null) return;
        FinishTool(_active);
        if (_active.ActiveTool is { } current && current.Id != id) _previousToolId = current.Id;
        Canvas.Overlay.Clear();
        Canvas.InvalidateVisual();
        if (!_active.Tools.TryGetValue(id, out var tool))
        {
            tool = CreateTool(id);
            _active.Tools[id] = tool;
        }
        _active.ActiveTool = tool;
        Canvas.Tool = tool;
        Canvas.UpdateCursor();
        if (tool is CloneStampTool)
        {
            tool.DrawOverlay(Canvas.Overlay);
            Canvas.InvalidateVisual();
        }
        BuildOptionsBar();
        UpdateToolButtonStyles();
        UpdateBrushHoverOverlay(_lastImageX, _lastImageY);
        StatusMessage.Text = tool.HelpText;
        Canvas.Focus();
    }

    private void StepBrushWidth(bool increase)
    {
        bool pencil = _active?.ActiveTool is PencilTool;
        int max = pencil ? PencilTool.MaxSize : 1000;
        int current = Math.Clamp(pencil ? _options.PencilSize : (int)Math.Round(_options.BrushWidth), 1, max);
        int next = increase
            ? Math.Max(current + 1, (int)Math.Round(current * 1.25))
            : Math.Min(current - 1, (int)Math.Round(current / 1.25));
        next = Math.Clamp(next, 1, max);
        if (pencil) _options.PencilSize = next;
        else _options.BrushWidth = next;
        BuildOptionsBar();
        UpdateBrushHoverOverlay(_lastImageX, _lastImageY);
    }

    private void UpdateBrushHoverOverlay(double x, double y)
    {
        if (_active?.ActiveTool is not { IsActive: false } tool) return;
        if (!Canvas.IsPointerOver) return;
        if (tool is PencilTool)
        {
            Canvas.Overlay.Clear();
            PencilTool.AddHoverOutline(Canvas.Overlay, x, y, _options);
            Canvas.InvalidateVisual();
            return;
        }
        if (tool is not (CoverageBrushToolBase or RecolorTool or CloneStampTool)) return;
        Canvas.Overlay.Clear();
        if (tool is CloneStampTool) tool.DrawOverlay(Canvas.Overlay);
        Canvas.Overlay.Circles.Add((x, y, Math.Max(0.5, _options.BrushWidth * 0.5)));
        Canvas.InvalidateVisual();
    }

    private void UpdateToolButtonStyles()
    {
        string? activeId = _active?.ActiveTool?.Id;
        foreach (var (id, button) in _toolButtons)
        {
            SetClass(button, "tool-active", string.Equals(id, activeId, StringComparison.OrdinalIgnoreCase));
        }
    }

    private static void SetClass(Control control, string className, bool active)
    {
        if (active)
        {
            if (!control.Classes.Contains(className)) control.Classes.Add(className);
        }
        else
        {
            control.Classes.Remove(className);
        }
    }


    /// <summary>Options lent to the overflow flyout while it is open, in bar order.</summary>
    private readonly List<Control> _overflowLent = new();
    private bool _overflowOpen;
    private Flyout OptionsOverflowFlyout => (Flyout)OptionsOverflowButton.Flyout!;

    /// <summary>
    /// Options that do not fit on the one-line bar sit behind the » button: opening it lends them to its
    /// flyout, closing it gives them back to the bar.
    /// </summary>
    private void InitializeOptionsOverflow()
    {
        OptionsOverflowButton.Content = Controls.ToolIcons.CreateActionIcon("more-options", 14);
        OptionsBar.OverflowChanged += () => Dispatcher.UIThread.Post(UpdateOptionsOverflowButton);
        OptionsOverflowFlyout.Opening += (_, _) =>
        {
            _overflowOpen = true;
            int first = OptionsBar.FirstHidden;
            var lent = OptionsBar.Children.Skip(first).ToList();
            OptionsBar.Children.RemoveRange(first, lent.Count);
            foreach (var c in lent)
            {
                _overflowLent.Add(c);
                // Dividers separate options on a line; in the column they would be noise.
                if (Controls.OptionsBarPanel.IsDivider(c)) continue;
                c.HorizontalAlignment = HorizontalAlignment.Left;
                OptionsOverflowPanel.Children.Add(c);
            }
        };
        OptionsOverflowFlyout.Closed += (_, _) => ReturnOverflowOptions();
    }

    private void ReturnOverflowOptions()
    {
        OptionsOverflowPanel.Children.Clear();
        OptionsBar.Children.AddRange(_overflowLent);
        _overflowLent.Clear();
        _overflowOpen = false;
        UpdateOptionsOverflowButton();
    }

    private void UpdateOptionsOverflowButton()
    {
        if (_overflowOpen) return;
        OptionsOverflowButton.IsVisible = OptionsBar.FirstHidden < OptionsBar.Children.Count;
    }

    private void BuildOptionsBar()
    {
        if (_overflowOpen)
        {
            OptionsOverflowFlyout.Hide();
            if (_overflowOpen) ReturnOverflowOptions();
        }
        OptionsBar.Children.Clear();
        if (_active?.ActiveTool is not { } tool) return;
        var badge = new Border
        {
            Classes = { "options-badge" },
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children =
                {
                    Controls.ToolIcons.CreateToolIcon(tool.Id, 14),
                    new TextBlock { Text = tool.Name, FontSize = 11.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                },
            },
        };
        OptionsBar.Children.Add(badge);
        OptionsBar.Children.Add(new Border { Classes = { "divider-v" } });
        switch (tool.Id)
        {
            case "paintbrush":
                AddBrushOptions(includeBlend: true, includeHardness: true);
                break;
            case "clone-stamp":
                AddBrushOptions(includeBlend: false, includeHardness: true);
                ToolTip.SetTip(AddCheckOption("Aligned", _options.CloneAligned, v => _options.CloneAligned = v),
                    "Keep the same distance to the source across strokes; off: every stroke starts again at the source point");
                ToolTip.SetTip(AddCheckOption("All layers", _options.CloneSampleAllLayers, v => _options.CloneSampleAllLayers = v),
                    "Copy what is visible instead of only the active layer");
                AddBlendOptions();
                break;
            case "pencil":
            {
                CheckBox? pixelPerfect = null;
                AddNumberOption("Size", _options.PencilSize, 1, PencilTool.MaxSize, v =>
                {
                    _options.PencilSize = (int)Math.Round(v);
                    if (pixelPerfect is not null) pixelPerfect.IsEnabled = _options.PencilSize == 1;
                    UpdateBrushHoverOverlay(_lastImageX, _lastImageY);
                });
                AddComboOption("Tip", new[] { "Square", "Round" }, (int)_options.PencilTip, i => _options.PencilTip = (PencilTip)i);
                pixelPerfect = AddCheckOption("Pixel-perfect", _options.PencilPixelPerfect, v => _options.PencilPixelPerfect = v);
                pixelPerfect.IsEnabled = _options.PencilSize == 1;
                ToolTip.SetTip(pixelPerfect, "Remove the extra corner pixels from freehand lines (1 px only)");
                ToolTip.SetShowOnDisabled(pixelPerfect, true);
                var autoErase = AddCheckOption("Auto-erase", _options.PencilAutoErase, v => _options.PencilAutoErase = v);
                ToolTip.SetTip(autoErase, "Starting on a pixel that already has the drawing color paints with the other color");
                AddSliderOption("Opacity", _options.Opacity, 1, 255, v => _options.Opacity = (byte)Math.Clamp((int)Math.Round(v), 1, 255),
                    v => $"{(int)Math.Round(v * 100 / 255)}%");
                AddBlendOptions();
                AddSymmetryOption();
                break;
            }
            case "recolor":
                AddBrushOptions(includeBlend: false, includeHardness: true);
                AddSliderOption("Tolerance", _options.Tolerance, 0, 100, v => _options.Tolerance = (int)v);
                AddComboOption("Sampling", new[] { "Once", "Secondary color" }, (int)_options.RecolorSampling, i => _options.RecolorSampling = (RecolorToolSamplingMode)i);
                break;
            case "eraser":
                AddBrushOptions(includeBlend: false, includeHardness: true);
                break;
            case "rect-select":
            case "ellipse-select":
                AddSelectionOptions();
                AddSelectionShapeOptions();
                break;
            case "lasso-select":
                AddSelectionOptions();
                break;
            case "magic-wand":
                AddToleranceOptions();
                AddComboOption("Sampling", new[] { "Point", "3×3", "5×5", "11×11", "31×31", "51×51" }, SampleIndex(), i => _options.Sampling = (PixelSampleMode)(new[] { 1, 3, 5, 11, 31, 51 }[i]));
                AddCheckOption("Sample all layers", _options.SampleAllLayers, v => _options.SampleAllLayers = v);
                break;
            case "paint-bucket":
                AddToleranceOptions();
                AddComboOption("Sampling", new[] { "Point", "3×3", "5×5", "11×11", "31×31", "51×51" }, SampleIndex(), i => _options.Sampling = (PixelSampleMode)(new[] { 1, 3, 5, 11, 31, 51 }[i]));
                AddCheckOption("Sample all layers", _options.SampleAllLayers, v => _options.SampleAllLayers = v);
                AddComboOption("Fill", new[] { "Solid", "Hatch" }, (int)_options.BrushFillType, i => _options.BrushFillType = (BrushFillType)i);
                AddBlendOptions();
                break;
            case "gradient":
                void UpdateGradient() => UpdatePendingGradient();
                AddComboOption("Type", new[] { "Linear", "Linear (reflected)", "Diamond", "Radial", "Conical", "Spiral", "Spiral (counter-clockwise)" }, (int)_options.GradientType, i => { _options.GradientType = (GradientType)i; UpdateGradient(); });
                AddComboOption("Repeat", new[] { "None", "Wrapped", "Reflected" }, (int)_options.GradientRepeat, i => { _options.GradientRepeat = (GradientRepeatType)i; UpdateGradient(); });
                AddSliderOption("Opacity", _options.GradientOpacity, 1, 255, v => { _options.GradientOpacity = (byte)Math.Clamp((int)Math.Round(v), 1, 255); UpdateGradient(); },
                    v => $"{(int)Math.Round(v * 100 / 255)}%");
                ToolTip.SetTip(AddCheckOption("Transparency only", _options.GradientAlphaOnly, v => { _options.GradientAlphaOnly = v; UpdateGradient(); }),
                    "Keep the colors of the layer and fade it out along the gradient");
                AddApplyCancel("Finish the gradient (Enter)", "Discard the gradient (Esc)");
                break;
            case "move-pixels":
                AddComboOption("Sampling", new[] { "Nearest", "Nearest + Linear", "Linear", "Multisample", "Anisotropic", "High-quality cubic" }, (int)_options.MoveInterpolation - 10000,
                    i => _options.MoveInterpolation = (MoveToolInterpolationMode)(10000 + i));
                ToolTip.SetTip(AddComboOption("Handles", new[] { "Resize", "Skew", "Distort", "Perspective" }, (int)_options.MoveHandles, i => _options.MoveHandles = (MoveHandleAction)i),
                    "What dragging a handle does. With Ctrl a corner always distorts (Shift: perspective) and an edge always skews");
                AddApplyCancel("Apply the move (Enter)", "Put the pixels back (Esc)");
                break;
            case "move-selection":
                AddSelectionOptions();
                break;
            case "color-picker":
                ToolTip.SetTip(AddCheckOption("Return to last tool", _options.PickerReturnsToPrevious, v => _options.PickerReturnsToPrevious = v), "Go back to the tool used before once a color is picked");
                AddComboOption("Sampling", new[] { "Point", "3×3", "5×5", "11×11", "31×31", "51×51" }, SampleIndex(), i => _options.Sampling = (PixelSampleMode)(new[] { 1, 3, 5, 11, 31, 51 }[i]));
                AddCheckOption("Sample all layers", _options.SampleAllLayers, v => _options.SampleAllLayers = v);
                break;
            case "shapes":
            {
                string[] dashes = { "Solid", "Dash", "Dot", "DashDot", "DashDotDot" };
                int dashIdx = Math.Max(0, Array.IndexOf(dashes, _options.DashStyle));
                void UpdateShape() { if (_active?.ActiveTool is ShapesTool { IsActive: true } st) st.UpdateOptions(_active.Context); }
                AddComboOption("Shape", new[] { "Rectangle", "Rounded Rectangle", "Ellipse", "Triangle", "Diamond", "Pentagon", "Hexagon", "Octagon", "Five-point star", "Six-point star", "Arrow", "Chevron Arrow", "Lightning Bolt", "Heart", "Gear", "Plus" },
                    Math.Max(0, Array.IndexOf(ShapeKinds, _options.ShapeKind)), i => { _options.ShapeKind = ShapeKinds[i]; UpdateShape(); });
                AddComboOption("Draw", new[] { "Outline", "Interior", "Both" }, Math.Max(0, (int)_options.ShapeDrawType - 1), i => { _options.ShapeDrawType = (ShapeDrawType)(i + 1); UpdateShape(); });
                AddNumberOption("Width", _options.PenWidth, 1, 200, v => { _options.PenWidth = v; UpdateShape(); });
                AddComboOption("Dash", dashes, dashIdx, i => { _options.DashStyle = dashes[i]; UpdateShape(); });
                AddNumberOption("Corner", _options.ShapeCornerRadius, 0, 100, v => { _options.ShapeCornerRadius = v; UpdateShape(); });
                double curDeg = _active?.ActiveTool is ShapesTool activeShape ? ((activeShape.AngleDegrees % 360) + 360) % 360 : 0;
                AddOptionDivider();
                var angleStepper = new Controls.StudioNumberStepper(curDeg, -360, 360, 5, "0");
                angleStepper.ValueChanged += v => { if (_active?.ActiveTool is ShapesTool st) st.SetAngleDegrees(_active.Context, v); };
                OptionsBar.Children.Add(OptionGroup(LabelText("Angle"), angleStepper));
                if (_active?.ActiveTool is ShapesTool shTool)
                {
                    shTool.ShapeTransformChanged = () =>
                    {
                        double deg = Math.Round(((shTool.AngleDegrees % 360) + 360) % 360);
                        angleStepper.Value = deg;
                    };
                }
                AddApplyCancel("Commit shape to layer (Enter)", "Discard active shape (Esc)");
                AddShapeBlendOptions(UpdateShape);
                break;
            }
            case "line-curve":
            {
                string[] dashes = { "Solid", "Dash", "Dot", "DashDot", "DashDotDot" };
                int dashIdx = Math.Max(0, Array.IndexOf(dashes, _options.DashStyle));
                void UpdateCurve() { if (_active?.ActiveTool is LineCurveTool { IsActive: true } lc) lc.UpdateOptions(_active.Context); }
                AddNumberOption("Width", _options.PenWidth, 1, 200, v => { _options.PenWidth = v; UpdateCurve(); });
                AddComboOption("Dash", dashes, dashIdx, i => { _options.DashStyle = dashes[i]; UpdateCurve(); });
                var caps = ShapeRenderer.CapStyles;
                AddComboOption("Start cap", caps, Math.Max(0, Array.IndexOf(caps, _options.StartCap)), i => { _options.StartCap = caps[i]; UpdateCurve(); });
                AddComboOption("End cap", caps, Math.Max(0, Array.IndexOf(caps, _options.EndCap)), i => { _options.EndCap = caps[i]; UpdateCurve(); });
                AddNumberOption("Cap size %", _options.CapSize, 25, 400, v => { _options.CapSize = v; UpdateCurve(); }, 10);
                AddOptionDivider();
                double curveDeg = _active?.ActiveTool is LineCurveTool { CanRotate: true } activeCurve ? Math.Round(activeCurve.AngleDegrees) : 0;
                var curveAngle = new Controls.StudioNumberStepper(curveDeg, -360, 360, 5, "0");
                curveAngle.ValueChanged += v => { if (_active?.ActiveTool is LineCurveTool lc) lc.SetAngleDegrees(_active.Context, v); };
                ToolTip.SetTip(curveAngle, "Direction of the line, start to end (drag the round handle to rotate; Shift snaps to 15°)");
                OptionsBar.Children.Add(OptionGroup(LabelText("Angle"), curveAngle));
                if (_active?.ActiveTool is LineCurveTool curveTool)
                {
                    curveTool.CurveTransformChanged = () => curveAngle.Value = curveTool.CanRotate ? Math.Round(curveTool.AngleDegrees) : 0;
                }
                AddApplyCancel("Commit line to layer (Enter)", "Discard active line (Esc)");
                AddShapeBlendOptions(UpdateCurve);
                break;
            }
            case "text":
                AddTextOptions();
                break;
            case "zoom":
                OptionsBar.Children.Add(LabelText("Click zooms in, right-click zooms out, drag a rectangle to zoom to it."));
                break;
            case "pan":
                OptionsBar.Children.Add(LabelText("Drag to pan. Hold Space with any tool to pan temporarily."));
                break;
        }
    }

    private static readonly string[] ShapeKinds =
    {
        "Rectangle", "Rounded Rectangle", "Ellipse", "Triangle", "Diamond", "Pentagon", "Hexagon", "Octagon",
        "Five-point star", "Six-point star", "Arrow", "Chevron Arrow", "Lightning Bolt", "Heart", "Gear", "Plus",
    };

    private int SampleIndex() => Array.IndexOf(new[] { 1, 3, 5, 11, 31, 51 }, (int)_options.Sampling) is var i && i >= 0 ? i : 0;

    private void AddBrushOptions(bool includeBlend, bool includeHardness)
    {
        AddNumberOption("Size", _options.BrushWidth, 1, 1000, v =>
        {
            _options.BrushWidth = v;
            UpdateBrushHoverOverlay(_lastImageX, _lastImageY);
        });
        bool tips = _active?.ActiveTool is PaintBrushTool or EraserTool;
        if (tips) AddTipOption();
        if (tips && UsesTip)
        {
            AddNumberOption("Angle", _options.BrushAngle, -360, 360, v => _options.BrushAngle = (int)Math.Round(v), 5);
            ToolTip.SetTip(AddNumberOption("Spacing %", _options.BrushSpacing, 0, 500, v => _options.BrushSpacing = (int)Math.Round(v), 5),
                "Distance between two prints of the tip in percent of its size; 0 uses what suits the tip");
        }
        else if (includeHardness) AddSliderOption("Hardness", _options.BrushHardness, 0, 100, v => _options.BrushHardness = (int)Math.Round(v));
        AddSliderOption("Opacity", _options.Opacity, 1, 255, v => _options.Opacity = (byte)Math.Clamp((int)Math.Round(v), 1, 255),
                    v => $"{(int)Math.Round(v * 100 / 255)}%");
        AddCheckOption("Antialias", _options.Antialiasing, v => _options.Antialiasing = v);
        if (includeBlend) AddBlendOptions();
        if (_active?.ActiveTool is not (PaintBrushTool or EraserTool)) return;
        ToolTip.SetTip(AddSliderOption("Smoothing", _options.BrushSmoothing, 0, 100, v => _options.BrushSmoothing = (int)Math.Round(v)),
            "Steadies freehand strokes: the higher, the smoother, and the further the stroke trails behind the pointer");
        AddSymmetryOption();
    }

    private void AddBlendOptions() => AddBlendOption(_options.BlendMode, m => _options.BlendMode = m);

    private void AddBlendOption(LayerBlendMode current, Action<LayerBlendMode> set)
    {
        var modes = Enum.GetValues<LayerBlendMode>();
        AddComboOption("Blend", modes.Select(m => m.DisplayName()).ToArray(), Array.IndexOf(modes, current), i => set(modes[i]));
    }

    /// <summary>
    /// Opacity and blend mode of the shape and line tools. They come after Apply/Cancel so that a narrow window
    /// moves these behind the » button first, not the buttons.
    /// </summary>
    private void AddShapeBlendOptions(Action update)
    {
        AddSliderOption("Opacity", _options.ShapeOpacity, 1, 255, v => { _options.ShapeOpacity = (byte)Math.Clamp((int)Math.Round(v), 1, 255); update(); },
            v => $"{(int)Math.Round(v * 100 / 255)}%");
        AddBlendOption(_options.ShapeBlendMode, m => { _options.ShapeBlendMode = m; update(); });
    }

    private void AddSelectionOptions()
    {
        AddComboOption("Mode", new[] { "Replace", "Add (union)", "Subtract", "Intersect", "Invert (xor)" }, (int)_options.SelectionMode, i => _options.SelectionMode = (SelectionCombineMode)i);
        AddComboOption("Quality", new[] { "Aliased", "Antialiased" }, _options.SelectionQuality == SelectionRenderingQuality.Aliased ? 0 : 1,
            i => _options.SelectionQuality = i == 0 ? SelectionRenderingQuality.Aliased : SelectionRenderingQuality.HighQualityAntialiased);
    }

    /// <summary>A free, proportional or fixed-size box for the rectangle and ellipse selections.</summary>
    private void AddSelectionShapeOptions()
    {
        AddComboOption("Size", new[] { "Free", "Fixed ratio", "Fixed size" }, (int)_options.SelectionDrawMode, i =>
        {
            _options.SelectionDrawMode = (SelectionDrawMode)i;
            // The numbers change their meaning. Not from within the list's own event, as this replaces the list.
            Avalonia.Threading.Dispatcher.UIThread.Post(BuildOptionsBar);
        });
        if (_options.SelectionDrawMode == SelectionDrawMode.FixedRatio)
        {
            AddNumberOption("Width", _options.SelectionRatioWidth, 0.1, 1000, v => _options.SelectionRatioWidth = v, 0.5);
            AddNumberOption("Height", _options.SelectionRatioHeight, 0.1, 1000, v => _options.SelectionRatioHeight = v, 0.5);
        }
        else if (_options.SelectionDrawMode == SelectionDrawMode.FixedSize)
        {
            AddNumberOption("Width", _options.SelectionFixedWidth, 1, 32768, v => _options.SelectionFixedWidth = (int)Math.Round(v));
            AddNumberOption("Height", _options.SelectionFixedHeight, 1, 32768, v => _options.SelectionFixedHeight = (int)Math.Round(v));
        }
    }

    private void AddToleranceOptions()
    {
        AddSliderOption("Tolerance", _options.Tolerance, 0, 100, v => _options.Tolerance = (int)v);
        AddComboOption("Flood", new[] { "Local", "Global" }, (int)_options.FloodMode, i => _options.FloodMode = (FloodMode)i);
        AddSelectionOptions();
    }

    private void RefreshTextOverlay()
    {
        if (_active?.ActiveTool is TextTool { IsActive: true } tt)
        {
            Canvas.Overlay.Clear();
            tt.DrawOverlay(Canvas.Overlay);
            Canvas.ResetCaretBlink();
            Canvas.InvalidateVisual();
        }
    }

    private void RefreshActiveText()
    {
        if (_active?.ActiveTool is TextTool { IsActive: true } tt)
        {
            tt.UpdateText(_active.Context);
            RefreshTextOverlay();
        }
    }

    private void AddTextOptions()
    {
        var families = Services.TextRenderer.GetFontFamilies().ToArray();
        int fontIdx = Array.FindIndex(families, f => string.Equals(f, _options.FontFamily, StringComparison.OrdinalIgnoreCase));
        if (fontIdx < 0)
        {
            if (_active?.ActiveTool is TextTool { IsActive: true }) StatusMessage.Text = $"The font \"{_options.FontFamily}\" is not installed; the text is shown in another one.";
            _options.FontFamily = Services.TextRenderer.DefaultFontFamily();
            fontIdx = Math.Max(0, Array.FindIndex(families, f => string.Equals(f, _options.FontFamily, StringComparison.OrdinalIgnoreCase)));
        }
        var fontCombo = new ComboBox
        {
            ItemsSource = families,
            SelectedIndex = fontIdx,
            Width = 172,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        fontCombo.SelectionChanged += (_, _) =>
        {
            if (fontCombo.SelectedItem is string family)
            {
                _options.FontFamily = family;
                RefreshActiveText();
            }
        };
        fontCombo.DropDownClosed += (_, _) => Canvas.Focus();
        OptionsBar.Children.Add(OptionGroup(LabelText("Font"), fontCombo));

        AddNumberOption("Size", _options.FontSize, 4, 500, v => { _options.FontSize = v; RefreshActiveText(); });
        AddCheckOption("Bold", _options.FontBold, v => { _options.FontBold = v; RefreshActiveText(); });
        AddCheckOption("Italic", _options.FontItalic, v => { _options.FontItalic = v; RefreshActiveText(); });
        AddCheckOption("Underline", _options.FontUnderline, v => { _options.FontUnderline = v; RefreshActiveText(); });
        int alignIdx = Array.IndexOf(new[] { "Left", "Center", "Right" }, _options.TextAlignment);
        AddComboOption("Align", new[] { "Left", "Center", "Right" }, Math.Max(0, alignIdx), i => { _options.TextAlignment = new[] { "Left", "Center", "Right" }[i]; RefreshActiveText(); });
        AddComboOption("Rendering", new[] { "Smooth", "Sharp", "Classic" }, (int)_options.TextRendering, i => { _options.TextRendering = (BitBrush.Core.TextRenderingMode)i; RefreshActiveText(); });

        AddOptionDivider();
        double textDeg = _active?.ActiveTool is TextTool { CanRotate: true } activeText ? Math.Round(activeText.AngleDegrees) : 0;
        var textAngle = new Controls.StudioNumberStepper(textDeg, -360, 360, 5, "0");
        textAngle.ValueChanged += v =>
        {
            if (_active?.ActiveTool is not TextTool tt) return;
            tt.SetAngleDegrees(_active.Context, v);
            RefreshTextOverlay();
        };
        ToolTip.SetTip(textAngle, "Rotation of the text (drag the round handle above it; Shift snaps to 15°)");
        OptionsBar.Children.Add(OptionGroup(LabelText("Angle"), textAngle));
        if (_active?.ActiveTool is TextTool textTool)
        {
            textTool.StyleLoaded = BuildOptionsBar;
            textTool.TextTransformChanged = () => textAngle.Value = textTool.CanRotate ? Math.Round(textTool.AngleDegrees) : 0;
        }

        AddApplyCancel("Commit text to layer (Ctrl+Enter)", "Discard active text (Esc)");
        ToolTip.SetTip(AddCheckOption("Own layer", _options.TextOwnLayer, v => _options.TextOwnLayer = v),
            "Every text gets a layer of its own and can be edited again later: click it with this tool. Off: the text becomes pixels of the active layer");
    }

    private void AddApplyCancel(string applyTip, string cancelTip)
    {
        AddOptionDivider();
        Button Make(string text, string tip, Action click)
        {
            var button = new Button { Content = text, Height = 26, Padding = new Thickness(10, 0), FontSize = 11.5, VerticalContentAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => { click(); Canvas.Focus(); };
            return button;
        }
        var apply = Make("Apply", applyTip, CommitCurrentTool);
        apply.Classes.Add("accent");
        OptionsBar.Children.Add(OptionGroup(apply, Make("Cancel", cancelTip, CancelCurrentTool)));
    }

    private static TextBlock LabelText(string text) => new()
    {
        Text = text,
        FontSize = 11.5,
        Opacity = 0.72,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static StackPanel OptionGroup(params Control[] controls)
    {
        var group = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var c in controls) group.Children.Add(c);
        return group;
    }

    private void AddOptionDivider()
    {
        if (OptionsBar.Children.Count > 2)
        {
            OptionsBar.Children.Add(new Border { Classes = { "divider-v" } });
        }
    }

    private Control AddNumberOption(string label, double value, double min, double max, Action<double> set, double increment = 1)
    {
        AddOptionDivider();
        var stepper = new Controls.StudioNumberStepper(value, min, max, increment, increment < 1 ? "0.0" : "0");
        stepper.ValueChanged += v => set(v);
        stepper.EnterPressed = () => Canvas.Focus();
        var group = OptionGroup(LabelText(label), stepper);
        OptionsBar.Children.Add(group);
        return group;
    }

    private Control AddSliderOption(string label, double value, double min, double max, Action<double> set, Func<double, string>? format = null)
    {
        AddOptionDivider();
        format ??= v => ((int)Math.Round(v)).ToString();
        var slider = new Controls.StudioTrackSlider(value, min, max);
        var display = new TextBlock
        {
            Text = format(value),
            FontSize = 11.5,
            // Fixed width keeps the bar from shifting as the value changes; left-aligned so it sits beside the slider.
            Width = 34,
            TextAlignment = TextAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.88,
        };
        slider.ValueChanged += v =>
        {
            display.Text = format(v);
            set(v);
        };
        var group = OptionGroup(LabelText(label), slider, display);
        OptionsBar.Children.Add(group);
        return group;
    }

    private Control AddComboOption(string label, string[] items, int index, Action<int> set)
    {
        AddOptionDivider();
        var combo = new ComboBox
        {
            ItemsSource = items,
            SelectedIndex = Math.Clamp(index, 0, items.Length - 1),
            MinWidth = 120,
            MaxWidth = 175,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) set(combo.SelectedIndex); };
        // Hand the keyboard back: otherwise the next tool shortcut would be typed into the list.
        combo.DropDownClosed += (_, _) => Canvas.Focus();
        var group = OptionGroup(LabelText(label), combo);
        OptionsBar.Children.Add(group);
        return group;
    }

    private CheckBox AddCheckOption(string label, bool value, Action<bool> set)
    {
        AddOptionDivider();
        var check = new CheckBox
        {
            Content = label,
            IsChecked = value,
            FontSize = 11.5,
            VerticalAlignment = VerticalAlignment.Center,
        };
        check.IsCheckedChanged += (_, _) => set(check.IsChecked == true);
        OptionsBar.Children.Add(check);
        return check;
    }
}
