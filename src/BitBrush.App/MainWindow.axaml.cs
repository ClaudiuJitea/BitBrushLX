using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using BitBrush.App.Controls;
using BitBrush.App.Dialogs;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Imaging;
using BitBrush.IO;
using BitBrush.Plugins;
using BitBrush.Tools;

namespace BitBrush.App;

public sealed partial class MainWindow : Window
{
    private readonly List<DocumentVm> _documents = new();
    private readonly List<DocumentTabVm> _tabs = new();
    private readonly ToolOptions _options = new();
    private readonly Dictionary<string, Button> _toolButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _thumbnailTimer;
    private readonly DispatcherTimer _autosaveTimer;
    private DocumentVm? _active;
    private PluginLoadResult _plugins = new();
    private bool _updatingZoom;
    private DateTime _lastAutosave = DateTime.UtcNow;
    private bool _autosaveRunning;
    private int _untitledCounter = 1;
    private double _lastImageX;
    private double _lastImageY;
    private bool _editedDuringToolEnd;

    public MainWindow()
    {
        InitializeComponent();
        InitializeActionIcons();
        _thumbnailTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        _thumbnailTimer.Tick += (_, _) => { _thumbnailTimer.Stop(); _active?.RefreshActiveThumbnail(); };
        _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _autosaveTimer.Tick += (_, _) => RunAutosaveIfDue();

        ApplySettingsToUi();
        LoadToolDefaults();
        BuildToolButtons();
        BuildDynamicMenus();
        WireCanvas();
        InitializePalette();
        InitializeInspectorLayout();
        InitializeOptionsOverflow();
        EnableWheelHorizontalScroll(TabStripContent, TabStripScroller);
        EnableEdgeFade(TabStripScroller);
        LoadPlugins();
        RestoreWindowPlacement();

        // The image open at startup follows Settings > New image, like File > New.
        var defaults = App.Settings;
        CreateDocument(Math.Clamp(defaults.NewImageWidth, 1, 100000), Math.Clamp(defaults.NewImageHeight, 1, 100000),
            BackgroundFill(SettingsMapper.BackgroundIndex(defaults.NewImageBackground)), Math.Clamp(defaults.NewImageDpi, 1, 1200),
            SettingsMapper.ParseUnit(defaults.Units), "Untitled 1");
        ActivateTool("paintbrush");
        UpdateStatus();
        Closing += OnClosing;
        Closed += OnWindowClosed;
        KeyDown += OnKeyDown;
        // Ctrl+Tab is consumed by focus navigation before a bubbling handler sees it, so catch it on the way down.
        AddHandler(KeyDownEvent, (s, e) =>
        {
            if (e.Key != Key.Tab || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
            if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) PreviousImage_Click(s, e); else NextImage_Click(s, e);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        KeyUp += OnKeyUp;
        TextInput += OnCanvasTextInput;
        _autosaveTimer.Start();
        Opened += (_, _) =>
        {
            // Tell the desktop shell the launch is complete (busy cursor off, dock icon on) — see StartupNotification.
            if (TryGetPlatformHandle() is { HandleDescriptor: "XID" } handle) StartupNotification.Complete(handle.Handle);
        };
        Opened += async (_, _) => await CheckRecoveryAsync();
        Opened += (_, _) => ScheduleAutomaticUpdateCheck();
        Closed += (_, _) => _updateCts.Cancel();
        SetupDragDrop();
        if (App.SingleInstance is { } singleInstance)
        {
            singleInstance.FilesReceived += files => _ = OpenFilesAsync(files);
        }
        if (App.StartupFiles.Count > 0) _ = OpenStartupFilesAsync();
    }

    private void InitializeActionIcons()
    {
        if (BrandIconService.WindowIcon is { } windowIcon) Icon = windowIcon;
        TopOpenBtn.Content = ToolIcons.CreateActionIcon("open", 14);
        TopSaveBtn.Content = ToolIcons.CreateActionIcon("save", 14);
        NewTabButton.Content = ToolIcons.CreateActionIcon("add", 13);
        ColorsHeaderIcon.Content = ToolIcons.CreateActionIcon("colors", 14);
        LayersHeaderIcon.Content = ToolIcons.CreateActionIcon("layers", 14);
        HistoryHeaderIcon.Content = ToolIcons.CreateActionIcon("history", 14);
        HistoryUndoBtn.Content = ToolIcons.CreateActionIcon("undo", 13);
        TopUndoBtn.Content = ToolIcons.CreateActionIcon("undo", 14);
        TopRedoBtn.Content = ToolIcons.CreateActionIcon("redo", 14);
        ThemeToggleBtn.Content = ToolIcons.CreateActionIcon("theme", 14);
        HistoryRedoBtn.Content = ToolIcons.CreateActionIcon("redo", 13);
        SwapColorsButton.Content = ToolIcons.CreateActionIcon("swap", 13);
        ResetColorsButton.Content = ToolIcons.CreateActionIcon("reset", 13);
        AddLayerBtn.Content = ToolIcons.CreateActionIcon("add", 13);
        DuplicateLayerBtn.Content = ToolIcons.CreateActionIcon("duplicate", 13);
        DeleteLayerBtn.Content = ToolIcons.CreateActionIcon("delete", 13);
        MergeLayerBtn.Content = ToolIcons.CreateActionIcon("merge-down", 13);
        MoveLayerUpBtn.Content = ToolIcons.CreateActionIcon("move-up", 13);
        MoveLayerDownBtn.Content = ToolIcons.CreateActionIcon("move-down", 13);
        LayerPropsBtn.Content = ToolIcons.CreateActionIcon("properties", 13);
        ZoomOutBtn.Content = ToolIcons.CreateActionIcon("zoom-out", 12);
        ZoomInBtn.Content = ToolIcons.CreateActionIcon("zoom-in", 12);
        ZoomFitBtn.Content = ToolIcons.CreateActionIcon("zoom-fit", 12);
    }

    private void ApplySettingsToUi()
    {
        var s = App.Settings;
        Canvas.ShowPixelGrid = s.ShowPixelGrid;
        PixelGridMenu.IsChecked = s.ShowPixelGrid;
        RulersMenu.IsChecked = s.ShowRulers;
        RulerCornerHost.IsVisible = s.ShowRulers;
        HRulerHost.IsVisible = s.ShowRulers;
        VRulerHost.IsVisible = s.ShowRulers;
        Canvas.SetCheckerboard(s.CheckerboardBrightness);
        Canvas.AnchorTopLeft = SettingsMapper.IsTopLeft(s.CanvasPosition);
        _options.Antialiasing = true;
        UpdateRulers();
    }

    private void LoadToolDefaults()
    {
        var d = App.Settings.ToolDefaults;
        if (d.TryGetValue("BrushWidth", out var v) && double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width)) _options.BrushWidth = width;
        if (d.TryGetValue("BrushHardness", out v) && int.TryParse(v, out var hardness)) _options.BrushHardness = Math.Clamp(hardness, 0, 100);
        if (d.TryGetValue("PencilSize", out v) && int.TryParse(v, out var pencilSize)) _options.PencilSize = Math.Clamp(pencilSize, 1, PencilTool.MaxSize);
        if (d.TryGetValue("PencilTip", out v) && Enum.TryParse<PencilTip>(v, out var pencilTip) && Enum.IsDefined(pencilTip)) _options.PencilTip = pencilTip;
        if (d.TryGetValue("PencilPixelPerfect", out v) && bool.TryParse(v, out var pixelPerfect)) _options.PencilPixelPerfect = pixelPerfect;
        if (d.TryGetValue("PencilAutoErase", out v) && bool.TryParse(v, out var autoErase)) _options.PencilAutoErase = autoErase;
        if (d.TryGetValue("Opacity", out v) && byte.TryParse(v, out var opacity)) _options.Opacity = opacity;
        if (d.TryGetValue("Antialiasing", out v) && bool.TryParse(v, out var aa)) _options.Antialiasing = aa;
        if (d.TryGetValue("BlendMode", out v) && Enum.TryParse<LayerBlendMode>(v, out var blend)) _options.BlendMode = blend;
        if (d.TryGetValue("Tolerance", out v) && int.TryParse(v, out var tolerance)) _options.Tolerance = Math.Clamp(tolerance, 0, 100);
        if (d.TryGetValue("FloodMode", out v) && Enum.TryParse<FloodMode>(v, out var flood)) _options.FloodMode = flood;
        if (d.TryGetValue("RecolorSampling", out v) && Enum.TryParse<RecolorToolSamplingMode>(v, out var recolorSampling)) _options.RecolorSampling = recolorSampling;
        if (d.TryGetValue("GradientType", out v) && Enum.TryParse<GradientType>(v, out var gradient)) _options.GradientType = gradient;
        if (d.TryGetValue("GradientRepeat", out v) && Enum.TryParse<GradientRepeatType>(v, out var repeat)) _options.GradientRepeat = repeat;
        if (d.TryGetValue("ShapeKind", out v)) _options.ShapeKind = v;
        if (d.TryGetValue("ShapeDrawType", out v) && Enum.TryParse<ShapeDrawType>(v, out var draw)) _options.ShapeDrawType = draw;
    }

    private void SaveToolDefaults()
    {
        var d = App.Settings.ToolDefaults;
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        d["BrushWidth"] = _options.BrushWidth.ToString(ci);
        d["BrushHardness"] = _options.BrushHardness.ToString(ci);
        d["PencilSize"] = _options.PencilSize.ToString(ci);
        d["PencilTip"] = _options.PencilTip.ToString();
        d["PencilPixelPerfect"] = _options.PencilPixelPerfect.ToString();
        d["PencilAutoErase"] = _options.PencilAutoErase.ToString();
        d["Opacity"] = _options.Opacity.ToString(ci);
        d["Antialiasing"] = _options.Antialiasing.ToString();
        d["BlendMode"] = _options.BlendMode.ToString();
        d["Tolerance"] = _options.Tolerance.ToString(ci);
        d["FloodMode"] = _options.FloodMode.ToString();
        d["RecolorSampling"] = _options.RecolorSampling.ToString();
        d["GradientType"] = _options.GradientType.ToString();
        d["GradientRepeat"] = _options.GradientRepeat.ToString();
        d["ShapeKind"] = _options.ShapeKind;
        d["ShapeDrawType"] = _options.ShapeDrawType.ToString();
    }

    private void RestoreWindowPlacement()
    {
        var p = App.Settings.Window;
        if (p.Width > 200 && p.Height > 200)
        {
            Width = p.Width;
            Height = p.Height;
            if (p.X > -10000 && p.Y > -10000)
            {
                Position = new PixelPoint((int)p.X, (int)p.Y);
            }
            if (p.Maximized) WindowState = WindowState.Maximized;
        }
    }

    private void WireCanvas()
    {
        Canvas.ToolPointerDown += input =>
        {
            if (_active?.ActiveTool is not { } tool) return;
            Canvas.Overlay.Clear();
            tool.Begin(_active.Context, input);
            if (tool is TextTool) Canvas.ResetCaretBlink();
            tool.DrawOverlay(Canvas.Overlay);
            Canvas.InvalidateVisual();
        };
        Canvas.ToolPointerMove += input =>
        {
            if (_active?.ActiveTool is not { IsActive: true } tool) return;
            if (tool.CoalescesMoves)
            {
                // Re-rendering tools only need the newest position: keep one pending sample and process it after
                // the queued input is drained, instead of re-rendering for every event the mouse reports.
                _pendingMove = input;
                if (!_moveFlushQueued)
                {
                    _moveFlushQueued = true;
                    Avalonia.Threading.Dispatcher.UIThread.Post(FlushPendingMove, Avalonia.Threading.DispatcherPriority.Background);
                }
                return;
            }
            ProcessToolMove(tool, input);
        };
        Canvas.ToolPointerUp += input =>
        {
            FlushPendingMove();
            if (_active?.ActiveTool is not { } tool) return;
            _editedDuringToolEnd = false;
            tool.End(_active.Context, input);
            Canvas.Overlay.Clear();
            if (tool.IsActive || tool is CloneStampTool) tool.DrawOverlay(Canvas.Overlay);
            Canvas.InvalidateVisual();
            UpdateBrushHoverOverlay(input.X, input.Y);
            if (!_editedDuringToolEnd && tool is not TextTool && tool is not LineCurveTool && tool is not ShapesTool) OnDocumentEdited(_active);
            UpdateStatus();
        };
        Canvas.ImagePointerMoved += (x, y) =>
        {
            _lastImageX = x; _lastImageY = y;
            StatusPosition.Text = $"({(int)Math.Floor(x)}, {(int)Math.Floor(y)}) px";
            HRuler.CursorPos = x;
            VRuler.CursorPos = y;
            HRuler.InvalidateVisual();
            VRuler.InvalidateVisual();
            UpdateBrushHoverOverlay(x, y);
        };
        Canvas.CanvasResizePreview += (w, h) => StatusMessage.Text = $"Resize canvas: {w} × {h} px (hold Shift on corner for aspect ratio)";
        Canvas.CanvasResizeRequested += (w, h) =>
        {
            if (_active is null) return;
            var doc = _active.Document;
            if (w == doc.Width && h == doc.Height) return;
            if (_active.ActiveTool is { IsActive: true } activeTool)
            {
                if (activeTool is TextTool tt) tt.Commit(_active.Context);
                else if (activeTool is LineCurveTool lc) lc.Commit(_active.Context);
                else if (activeTool is ShapesTool st) st.Commit(_active.Context);
                else if (activeTool is IPendingCommitTool pending) pending.Commit(_active.Context);
                else activeTool.Cancel(_active.Context);
            }
            var before = DocumentState.Capture(doc);
            doc.ResizeCanvas(w, h, 0, 0, _secondary);
            PushDocumentStateChange(HistoryNames.CanvasSize, before, _active);
            StatusMessage.Text = $"Canvas resized to {w} × {h} px.";
        };
        Canvas.ViewChanged += UpdateZoomUi;
        ZoomSlider.ValueChanged += v =>
        {
            if (_updatingZoom) return;
            Canvas.SetZoom(SliderToZoom(v));
        };
        HRuler.Canvas = Canvas;
        VRuler.Canvas = Canvas;
    }

    private PointerInput? _pendingMove;
    private bool _moveFlushQueued;

    private void FlushPendingMove()
    {
        _moveFlushQueued = false;
        if (_pendingMove is not { } input) return;
        _pendingMove = null;
        if (_active?.ActiveTool is not { IsActive: true } tool) return;
        ProcessToolMove(tool, input);
    }

    private void ProcessToolMove(ITool tool, PointerInput input)
    {
        if (_active is null) return;
        tool.Move(_active.Context, input);
        Canvas.Overlay.Clear();
        tool.DrawOverlay(Canvas.Overlay);
        Canvas.InvalidateVisual();
        UpdateStatus();
    }

    private void BuildToolButtons()
    {
        ToolButtons.Children.Clear();
        _toolButtons.Clear();

        var groups = new (string Id, string Tip)[][]
        {
            new[]
            {
                ("rect-select", "Rectangle Select (S)"),
                ("ellipse-select", "Ellipse Select (S)"),
                ("lasso-select", "Lasso Select (S)"),
                ("magic-wand", "Magic Wand (Shift+S)"),
            },
            new[]
            {
                ("move-pixels", "Move Pixels (M)"),
                ("move-selection", "Move Selection (Shift+M)"),
            },
            new[]
            {
                ("paintbrush", "Paintbrush (B)"),
                ("pencil", "Pencil (P)"),
                ("eraser", "Eraser (E)"),
                ("paint-bucket", "Paint Bucket (F)"),
                ("gradient", "Gradient (G)"),
                ("color-picker", "Color Picker (K)"),
                ("clone-stamp", "Clone Stamp (L)"),
                ("recolor", "Recolor (R)"),
            },
            new[]
            {
                ("text", "Text (T)"),
                ("line-curve", "Line / Curve (O)"),
                ("shapes", "Shapes (O)"),
            },
            new[]
            {
                ("zoom", "Zoom (Z)"),
                ("pan", "Pan (H)"),
            },
        };

        for (int g = 0; g < groups.Length; g++)
        {
            if (g > 0) ToolButtons.Children.Add(new Border { Classes = { "divider-h" }, Margin = new Thickness(4, 3) });
            foreach (var (id, tip) in groups[g])
            {
                var button = new Button
                {
                    Classes = { "tool-btn" },
                    Content = ToolIcons.CreateToolIcon(id, 19),
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                };
                ToolTip.SetTip(button, tip);
                Avalonia.Automation.AutomationProperties.SetName(button, tip);
                button.Click += (_, _) => ActivateTool(id);
                _toolButtons[id] = button;
                ToolButtons.Children.Add(button);
            }
        }
    }

    private void BuildDynamicMenus()
    {
        RecentMenu.Items.Clear();
        if (App.Settings.RecentFiles.Count == 0)
        {
            RecentMenu.Items.Add(new MenuItem { Header = "(none)", IsEnabled = false });
        }
        else
        {
            foreach (var file in App.Settings.RecentFiles.ToList())
            {
                var item = new MenuItem { Header = Path.GetFileName(file) };
                ToolTip.SetTip(item, file);
                item.Click += async (_, _) => await OpenPathAsync(file);
                RecentMenu.Items.Add(item);
            }
            RecentMenu.Items.Add(new Separator());
            var clear = new MenuItem { Header = "Clear this list" };
            clear.Click += (_, _) =>
            {
                App.Settings.RecentFiles.Clear();
                App.SettingsService.Save(App.Settings);
                BuildDynamicMenus();
            };
            RecentMenu.Items.Add(clear);
        }

        BuildAdjustmentsMenu();

        EffectsMenu.Items.Clear();
        if (_lastEffect is not null && _lastConfig is not null)
        {
            var repeat = new MenuItem
            {
                Header = $"Repeat {_lastEffect.Name}",
                InputGesture = new KeyGesture(Key.F, KeyModifiers.Control),
            };
            repeat.Click += async (_, _) => await RepeatLastEffectAsync();
            EffectsMenu.Items.Add(repeat);
            EffectsMenu.Items.Add(new Separator());
        }
        var categoryOrder = new[] { "Artistic", "Blurs", "Color", "Distort", "Tools", "Noise", "Object", "Photo", "Render", "Stylize", "Text", "Effects" };
        foreach (var category in categoryOrder)
        {
            var items = EffectRegistry.Effects.Where(e => string.Equals(e.Category, category, StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Name).ToList();
            if (items.Count == 0) continue;
            var submenu = new MenuItem { Header = category };
            foreach (var effect in items) submenu.Items.Add(EffectMenuItem(effect));
            EffectsMenu.Items.Add(submenu);
        }
        foreach (var category in EffectRegistry.Effects.Select(e => e.Category).Distinct().Except(categoryOrder))
        {
            var submenu = new MenuItem { Header = category };
            foreach (var effect in EffectRegistry.Effects.Where(e => e.Category == category).OrderBy(e => e.Name)) submenu.Items.Add(EffectMenuItem(effect));
            EffectsMenu.Items.Add(submenu);
        }

        UnitsMenu.Items.Clear();
        var currentUnit = SettingsMapper.ParseUnit(App.Settings.Units);
        foreach (var (label, unit) in new[] { ("Pixels", MeasurementUnit.Pixel), ("Inches", MeasurementUnit.Inch), ("Centimeters", MeasurementUnit.Centimeter) })
        {
            var item = new MenuItem { Header = label, ToggleType = MenuItemToggleType.Radio, IsChecked = currentUnit == unit };
            item.Click += (_, _) => SetMeasurementUnit(label);
            UnitsMenu.Items.Add(item);
        }
    }

    /// <summary>
    /// Adjustments menu layout: sections divided by separators, in this order. An entry with a submenu
    /// title collects its adjustments under that submenu. Adjustments not listed here (third-party
    /// plugins) go to a final section, by name.
    /// </summary>
    private static readonly (string? Submenu, string[] Names)[][] AdjustmentLayout =
    {
        // Tone
        new (string?, string[])[]
        {
            (null, new[] { "Auto-Level", "Brightness / Contrast", "Exposure", "Levels", "Curves", "Curves+", "Highlights / Shadows", "Combined Adjustments" }),
        },
        // Color
        new (string?, string[])[]
        {
            (null, new[] { "Hue / Saturation", "Hue / Saturation+", "Color Balance", "Color Balance+", "Temperature / Tint", "Color Match", "Color Accent", "Gradient Mapping" }),
        },
        // Black and white, monochrome, duotone
        new (string?, string[])[]
        {
            (null, new[] { "Black and White", "Black and White+", "Sepia" }),
            ("Monochrome", new[] { "Grayscale on Colored Paper", "Monochrome Ink on Paper", "Monochrome Recolor", "Cyanotype" }),
            ("Duotone", new[] { "Duotone Light", "Duotone Ink on Paper", "Duotone Recolor" }),
        },
        // Invert, posterize, transparency, repair
        new (string?, string[])[]
        {
            (null, new[] { "Invert Colors", "Invert Alpha", "Posterize", "Transparency", "Black and Alpha+", "Make Color Transparent", "Red Eye Removal" }),
        },
    };

    private void BuildAdjustmentsMenu()
    {
        AdjustmentsMenu.Items.Clear();
        var byName = new Dictionary<string, BitBrush.Imaging.IEffect>(StringComparer.OrdinalIgnoreCase);
        foreach (var effect in EffectRegistry.Adjustments) byName.TryAdd(effect.Name, effect);
        var placed = new HashSet<BitBrush.Imaging.IEffect>();

        void AddSection(List<Control> items)
        {
            if (items.Count == 0) return;
            if (AdjustmentsMenu.Items.Count > 0) AdjustmentsMenu.Items.Add(new Separator());
            foreach (var item in items) AdjustmentsMenu.Items.Add(item);
        }

        foreach (var section in AdjustmentLayout)
        {
            var items = new List<Control>();
            foreach (var (submenuTitle, names) in section)
            {
                var entries = new List<MenuItem>();
                foreach (var name in names)
                {
                    if (!byName.TryGetValue(name, out var effect)) continue;
                    entries.Add(EffectMenuItem(effect));
                    placed.Add(effect);
                }
                if (entries.Count == 0) continue;
                if (submenuTitle is null) { items.AddRange(entries); continue; }
                var submenu = new MenuItem { Header = submenuTitle };
                foreach (var entry in entries) submenu.Items.Add(entry);
                items.Add(submenu);
            }
            AddSection(items);
        }

        AddSection(EffectRegistry.Adjustments.Where(e => !placed.Contains(e)).OrderBy(e => e.Name)
            .Select(e => (Control)EffectMenuItem(e)).ToList());
    }

    private MenuItem EffectMenuItem(BitBrush.Imaging.IEffect effect)
    {
        var item = new MenuItem { Header = effect.Name + "..." };
        if (!string.IsNullOrWhiteSpace(effect.Description)) ToolTip.SetTip(item, effect.Description);
        item.Click += async (_, _) => await ShowEffectAsync(effect);
        return item;
    }

    private void LoadPlugins()
    {
        var loader = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<PluginLoader>(App.Services);
        _plugins = loader.LoadFromDirectories(new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Effects"),
            Path.Combine(AppContext.BaseDirectory, "FileTypes"),
            App.SettingsService.PluginEffectDirectory,
            App.SettingsService.PluginFileTypeDirectory,
        });
        // Bundled plugins load before per-user ones. An older build of the same plugin left in the
        // per-user folder can carry different ids; skip an effect whose name and kind a plugin already
        // registered, so menus do not list it twice.
        var pluginEffectNames = new HashSet<(string Name, bool IsAdjustment)>();
        foreach (var plugin in _plugins.Plugins)
        {
            if (plugin is IEffectPlugin effectPlugin)
            {
                foreach (var effect in effectPlugin.CreateEffects())
                {
                    if (!pluginEffectNames.Add((effect.Name.ToLowerInvariant(), effect.IsAdjustment))) continue;
                    try { EffectRegistry.Register(effect); } catch (InvalidOperationException) { }
                }
            }
            if (plugin is IFileTypePlugin fileTypePlugin)
            {
                foreach (var fileType in fileTypePlugin.CreateFileTypes()) FileTypeRegistry.Register(fileType);
            }
        }
        if (_plugins.Plugins.Count > 0) BuildDynamicMenus();
        if (_plugins.Errors.Count > 0) StatusMessage.Text = $"{_plugins.Errors.Count} plugin(s) failed to load — see Help > Plugins.";
    }

    private DocumentVm CreateDocument(int width, int height, ColorBgra fill, double dpi, MeasurementUnit unit, string name, string? filePath = null)
    {
        var document = new Document(width, height, name) { Dpi = dpi, Unit = unit, FilePath = filePath };
        document.Layers[0].ReplaceSurface(new Surface(width, height, fill));
        document.Layers[0].Name = "Background";
        document.MarkSaved();
        return AttachDocument(document);
    }

    private DocumentVm AttachDocument(Document document)
    {
        var history = new HistoryStack(256L * 1024 * 1024, Path.Combine(App.SettingsService.CacheDirectory, "history", Guid.NewGuid().ToString("N")));
        var vm = new DocumentVm(document, history, _options)
        {
            ViewZoom = 1,
        };
        vm.Context = new ToolContext
        {
            Document = document,
            Options = _options,
            History = history,
            Invalidate = rect => { if (_active == vm) Canvas.Recompose(rect); },
            Changed = rect => OnDocumentEdited(vm, rect),
            ReportStatus = text => StatusMessage.Text = text,
            RequestZoom = (x, y, direction) =>
            {
                if (_active != vm) return;
                var (sx, sy) = Canvas.ImageToScreen(x, y);
                Canvas.ZoomAt(sx, sy, direction > 0 ? 1.25 : 0.8);
            },
            TextRasterizer = TextRenderer.Render,
            TextMeasurer = TextRenderer.Measure,
        };
        vm.Context.PrimaryColor = _primary;
        vm.Context.SecondaryColor = _secondary;
        document.Changed += rect =>
        {
            if (_active == vm)
            {
                UpdateStatus();
                UpdateTab(vm);
            }
            if (!rect.IsEmpty) ScheduleThumbnails();
        };
        history.Changed += () =>
        {
            if (_active == vm) vm.RefreshHistory();
            UpdateTab(vm);
        };
        vm.RefreshLayers(thumbnails: true);
        vm.RefreshHistory();
        _documents.Add(vm);
        var tab = new DocumentTabVm(vm);
        _tabs.Add(tab);
        AddTabButton(tab);
        SetActiveDocument(vm);
        return vm;
    }

    private void AddTabButton(DocumentTabVm tab)
    {
        var dot = new Avalonia.Controls.Shapes.Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = new SolidColorBrush(Color.Parse("#3B82F6")),
            IsVisible = tab.Document.Document.IsDirty,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        var title = new TextBlock
        {
            Text = tab.Document.Document.Name,
            FontSize = 11.5,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            MaxWidth = 130,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        ToolTip.SetTip(title, tab.Document.Document.Name);
        var closeBtn = new Button
        {
            Classes = { "tab-close" },
            Content = ToolIcons.CreateActionIcon("close", 9),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
        };
        ToolTip.SetTip(closeBtn, "Close document");
        closeBtn.Click += async (_, e) =>
        {
            e.Handled = true;
            await CloseDocumentAsync(tab.Document);
        };

        var row = new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            Spacing = 6,
            Children = { dot, title, closeBtn },
        };
        var button = new Button
        {
            Classes = { "doc-tab" },
            Content = row,
            Tag = tab,
        };
        button.Click += (_, _) => SetActiveDocument(tab.Document);
        var menu = new ContextMenu();
        var close = new MenuItem { Header = "Close" };
        close.Click += async (_, _) => await CloseDocumentAsync(tab.Document);
        menu.Items.Add(close);
        button.ContextMenu = menu;
        TabStrip.Children.Add(button);
    }

    private void UpdateTab(DocumentVm vm)
    {
        var tab = _tabs.FirstOrDefault(t => t.Document == vm);
        if (tab is null) return;
        tab.Refresh();
        foreach (var child in TabStrip.Children)
        {
            if (child is Button b && ReferenceEquals(b.Tag, tab))
            {
                if (b.Content is StackPanel row && row.Children.Count >= 2)
                {
                    if (row.Children[0] is Avalonia.Controls.Shapes.Ellipse dot)
                        dot.IsVisible = vm.Document.IsDirty;
                    if (row.Children[1] is TextBlock title)
                    {
                        title.Text = vm.Document.Name;
                        ToolTip.SetTip(title, vm.Document.Name);
                    }
                }
                SetClass(b, "active", vm == _active);
                // The tabs share the menu row, so in a narrow window the active one can be scrolled out of sight.
                if (vm == _active) Avalonia.Threading.Dispatcher.UIThread.Post(() => b.BringIntoView(), Avalonia.Threading.DispatcherPriority.Loaded);
            }
        }
    }

    private void SetActiveDocument(DocumentVm vm)
    {
        // Tools are kept per document; a document that has none yet (new or just opened) inherits the tool in use.
        string carriedToolId = _active?.ActiveTool?.Id ?? "paintbrush";
        if (_active is not null)
        {
            _active.ViewZoom = Canvas.Zoom;
            _active.ViewOffsetX = Canvas.OffsetX;
            _active.ViewOffsetY = Canvas.OffsetY;
            _active.ViewInitialized = true;
            if (_active.ActiveTool is { IsActive: true } previous)
            {
                if (previous is TextTool textTool) textTool.Commit(_active.Context);
                else if (previous is LineCurveTool lineTool) lineTool.Commit(_active.Context);
                else if (previous is ShapesTool shapesTool) shapesTool.Commit(_active.Context);
                else if (previous is IPendingCommitTool pending) pending.Commit(_active.Context);
                else if (previous is IPendingCommitTool pendingTool) pendingTool.Commit(_active.Context);
            else previous.Cancel(_active.Context);
            }
        }
        _active = vm;
        if (vm.ActiveTool is null)
        {
            if (!vm.Tools.TryGetValue(carriedToolId, out var carried))
            {
                carried = CreateTool(carriedToolId);
                vm.Tools[carriedToolId] = carried;
            }
            vm.ActiveTool = carried;
        }
        Canvas.SetDocument(vm.Document);
        if (!vm.ViewInitialized)
        {
            if (Canvas.Bounds.Width > 0 && Canvas.Bounds.Height > 0)
            {
                Canvas.ZoomToWindow();
                vm.ViewZoom = Canvas.Zoom;
                vm.ViewOffsetX = Canvas.OffsetX;
                vm.ViewOffsetY = Canvas.OffsetY;
                vm.ViewInitialized = true;
            }
        }
        else
        {
            Canvas.RestoreView(vm.ViewZoom, vm.ViewOffsetX, vm.ViewOffsetY);
        }
        vm.Context.ViewZoom = Canvas.Zoom;
        Canvas.Tool = vm.ActiveTool;
        LayerList.ItemsSource = vm.Layers;
        HistoryList.ItemsSource = vm.HistoryItems;
        LayerList.SelectedIndex = Math.Clamp(vm.Document.LayerCount - 1 - vm.Document.ActiveLayerIndex, 0, vm.Layers.Count - 1);
        vm.RefreshHistory();
        UpdateTab(vm);
        UpdateTitle();
        UpdateStatus();
        UpdateRulers();
        RefreshColorButtons();
        BuildOptionsBar();
        UpdateToolButtonStyles();
        foreach (var other in _documents) UpdateTab(other);
    }

    private void SetupDragDrop()
    {
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        });
        AddHandler(DragDrop.DropEvent, async (_, e) =>
        {
            var files = e.DataTransfer.TryGetFiles();
            if (files is null) return;
            bool asLayer = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            foreach (var file in files)
            {
                if (file.Path.LocalPath is not { } path || !File.Exists(path)) continue;
                if (asLayer && _active is not null) await ImportPathAsLayerAsync(path);
                else await OpenPathAsync(path);
            }
        });
    }

    private async Task OpenFilesAsync(IReadOnlyList<string> files)
    {
        foreach (var file in files)
        {
            if (File.Exists(file)) await OpenPathAsync(file);
        }
    }

    private async Task OpenStartupFilesAsync()
    {
        foreach (var file in App.StartupFiles.ToList())
        {
            await OpenPathAsync(file);
        }
        App.StartupFiles.Clear();
    }

    private void UpdateTitle()
    {
        Title = _active is null ? "BitBrushLX" : $"{_active.Document.Name}{(_active.Document.IsDirty ? " •" : "")} — BitBrushLX";
        bool unsaved = _active?.Document.IsDirty == true;
        UnsavedDot.IsVisible = unsaved;
        TopSaveBtn.IsEnabled = _active is not null;
        ToolTip.SetTip(TopSaveBtn, unsaved ? "Save (Ctrl+S): unsaved changes" : "Save (Ctrl+S)");
    }

    private void OnDocumentEdited(DocumentVm vm, RectI? rect = null)
    {
        _editedDuringToolEnd = true;
        if (rect is { IsEmpty: false }) vm.Document.MarkDirty(rect.Value);
        else vm.Document.Touch();
        vm.RefreshLayerDetails();
        vm.RefreshHistory();
        UpdateTab(vm);
        UpdateTitle();
        UpdateStatus();
        ScheduleThumbnails();
    }

    private void ScheduleThumbnails()
    {
        _thumbnailTimer.Stop();
        _thumbnailTimer.Start();
    }

    private void UpdateStatus()
    {
        if (_active is null) return;
        var doc = _active.Document;
        double dpi = Math.Max(1, doc.Dpi);
        StatusSize.Text = doc.Unit switch
        {
            MeasurementUnit.Inch => $"{doc.Width / dpi:0.##} × {doc.Height / dpi:0.##} in ({doc.Width} × {doc.Height} px) · {dpi:0} DPI",
            MeasurementUnit.Centimeter => $"{doc.Width / dpi * 2.54:0.##} × {doc.Height / dpi * 2.54:0.##} cm ({doc.Width} × {doc.Height} px) · {dpi:0} DPI",
            _ => $"{doc.Width} × {doc.Height} px · {dpi:0} DPI",
        };
        var selection = doc.Selection;
        if (selection.IsEmpty) StatusSelection.Text = "No selection";
        else { var b = selection.GetBounds(); StatusSelection.Text = $"Selection {b.Width} × {b.Height}"; }
        StatusZoom.Text = $"{Canvas.Zoom * 100:0.#}%";
        LayerCountBadge.Text = doc.LayerCount.ToString();
        bool canUndo = _active.History.CanUndo || _active.ActiveTool is { IsActive: true };
        TopUndoBtn.IsEnabled = HistoryUndoBtn.IsEnabled = canUndo;
        TopRedoBtn.IsEnabled = HistoryRedoBtn.IsEnabled = _active.History.CanRedo;
        UpdateRulers();
    }

    private void UpdateZoomUi()
    {
        if (_active is null) return;
        _active.ViewZoom = Canvas.Zoom;
        _active.Context.ViewZoom = Canvas.Zoom;
        _active.ViewOffsetX = Canvas.OffsetX;
        _active.ViewOffsetY = Canvas.OffsetY;
        _active.ViewInitialized = true;
        _updatingZoom = true;
        StatusZoom.Text = $"{Canvas.Zoom * 100:0.#}%";
        ZoomSlider.Value = ZoomToSlider(Canvas.Zoom);
        _updatingZoom = false;
        UpdateRulers();
    }

    // The zoom slider is logarithmic over 1 %..3200 %, so every doubling gets the same travel and 100 % sits at
    // a usable position instead of 3 % along a linear track.
    private const double ZoomMinLog = 0;                 // log10(1 %)
    private static readonly double ZoomMaxLog = Math.Log10(3200);

    private static double SliderToZoom(double v)
    {
        double pct = Math.Pow(10, ZoomMinLog + (ZoomMaxLog - ZoomMinLog) * Math.Clamp(v, 0, 1000) / 1000.0);
        // Snap near round values so dragging lands on 100 %, 200 %… rather than 98.7 %.
        foreach (var snap in new[] { 1, 5, 10, 25, 50, 100, 200, 400, 800, 1600, 3200 })
        {
            if (Math.Abs(pct - snap) / snap < 0.04) { pct = snap; break; }
        }
        return pct / 100.0;
    }

    private static double ZoomToSlider(double zoom)
        => Math.Clamp((Math.Log10(Math.Clamp(zoom * 100, 1, 3200)) - ZoomMinLog) / (ZoomMaxLog - ZoomMinLog) * 1000, 0, 1000);

    /// <summary>Switch the measurement units used by the rulers and status bar (all open images, and the saved default).</summary>
    private void SetMeasurementUnit(string label)
    {
        var unit = SettingsMapper.ParseUnit(label);
        App.Settings.Units = SettingsMapper.UnitLabel(unit);
        App.SettingsService.Save(App.Settings);
        foreach (var doc in _documents) doc.Document.Unit = unit;
        UpdateStatus();
        UpdateRulers();
        BuildDynamicMenus();
    }

    private void UpdateRulers()
    {
        var unit = _active?.Document.Unit ?? MeasurementUnit.Pixel;
        HRuler.Dpi = VRuler.Dpi = _active?.Document.Dpi ?? 96;
        HRuler.Unit = VRuler.Unit = unit;
        RulerCornerUnit.Text = unit switch
        {
            MeasurementUnit.Inch => "in",
            MeasurementUnit.Centimeter => "cm",
            _ => "px",
        };
        HRuler.InvalidateVisual();
        VRuler.InvalidateVisual();
    }

    private bool _closeConfirmed;
    private bool _closingPromptOpen;
    private bool _finalized;

    private void FinalizeBeforeClose()
    {
        if (_finalized) return;
        _finalized = true;
        _thumbnailTimer.Stop();
        _autosaveTimer.Stop();
        Canvas.StopTimers();
        App.Settings.Window = new WindowPlacement
        {
            X = Position.X,
            Y = Position.Y,
            Width = Width,
            Height = Height,
            Maximized = WindowState == WindowState.Maximized,
        };
        SaveToolDefaults();
        App.SettingsService.Save(App.Settings);
        foreach (var doc in _documents) doc.Dispose();
        App.SingleInstance?.Dispose();
        App.SingleInstance = null;
        ClearRecovery();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !_documents.Any(d => d.Document.IsDirty))
        {
            _closeConfirmed = true;
            FinalizeBeforeClose();
            return;
        }
        e.Cancel = true;
        if (_closingPromptOpen) return;
        _ = PromptAndCloseAsync();
    }

    private async Task PromptAndCloseAsync()
    {
        _closingPromptOpen = true;
        try
        {
            foreach (var doc in _documents.ToList())
            {
                if (!doc.Document.IsDirty) continue;
                var dlg = new UnsavedChangesDialog(doc.Document.Name);
                await dlg.ShowDialog(this);
                if (dlg.Choice == UnsavedChoice.Cancel) return;
                if (dlg.Choice == UnsavedChoice.Save && !await SaveDocumentAsync(doc, saveAs: false)) return;
            }
            _closeConfirmed = true;
            Dispatcher.UIThread.Post(Close);
        }
        finally
        {
            _closingPromptOpen = false;
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        FinalizeBeforeClose();
        if (Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown(0);
        }
    }

    private void OnCanvasTextInput(object? sender, TextInputEventArgs e)
    {
        if (_active?.ActiveTool is not TextTool { IsActive: true } tt || IsTextInputFocused()) return;
        if (string.IsNullOrEmpty(e.Text)) return;
        tt.InsertText(_active.Context, e.Text);
        RefreshTextOverlay();
        e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        bool typingOnCanvas = _active?.ActiveTool is TextTool { IsActive: true } && !IsTextInputFocused();
        if (e.Key == Key.Space && !IsTextInputFocused() && !typingOnCanvas)
        {
            Canvas.SpacePan = true;
            return;
        }
        if (IsTextInputFocused()) return;
        bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);

        if (typingOnCanvas && _active?.ActiveTool is TextTool activeText)
        {
            if (ctrl && e.Key == Key.Enter) { CommitCurrentTool(); e.Handled = true; return; }
            if (!ctrl)
            {
                switch (e.Key)
                {
                    case Key.Enter: activeText.HandleKey(_active.Context, TextKeyAction.NewLine); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Back: activeText.HandleKey(_active.Context, TextKeyAction.Backspace); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Delete: activeText.HandleKey(_active.Context, TextKeyAction.Delete); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Left: activeText.HandleKey(_active.Context, TextKeyAction.Left); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Right: activeText.HandleKey(_active.Context, TextKeyAction.Right); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Up: activeText.HandleKey(_active.Context, TextKeyAction.Up); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Down: activeText.HandleKey(_active.Context, TextKeyAction.Down); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Home: activeText.HandleKey(_active.Context, TextKeyAction.Home); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.End: activeText.HandleKey(_active.Context, TextKeyAction.End); RefreshTextOverlay(); e.Handled = true; return;
                    case Key.Escape: CancelCurrentTool(); e.Handled = true; return;
                }
                if (e.Key < Key.F1 || e.Key > Key.F12) return;
            }
        }
        if (ctrl)
        {
            switch (e.Key)
            {
                case Key.N when shift: AddLayer_Click(sender, e); e.Handled = true; return;
                case Key.N: New_Click(sender, e); e.Handled = true; return;
                case Key.O: Open_Click(sender, e); e.Handled = true; return;
                case Key.S when shift: SaveAs_Click(sender, e); e.Handled = true; return;
                case Key.S: Save_Click(sender, e); e.Handled = true; return;
                case Key.W: _ = CloseActiveAsync(); e.Handled = true; return;
                case Key.Z when shift: Redo_Click(sender, e); e.Handled = true; return;
                case Key.Z: Undo_Click(sender, e); e.Handled = true; return;
                case Key.Y: Redo_Click(sender, e); e.Handled = true; return;
                case Key.A: SelectAll_Click(sender, e); e.Handled = true; return;
                case Key.D when shift: DuplicateLayer_Click(sender, e); e.Handled = true; return;
                case Key.D: Deselect_Click(sender, e); e.Handled = true; return;
                case Key.I: InvertSelection_Click(sender, e); e.Handled = true; return;
                case Key.C when shift: CopyFlattened_Click(sender, e); e.Handled = true; return;
                case Key.C: Copy_Click(sender, e); e.Handled = true; return;
                case Key.X when shift: CropToSelection_Click(sender, e); e.Handled = true; return;
                case Key.X: Cut_Click(sender, e); e.Handled = true; return;
                case Key.V when e.KeyModifiers.HasFlag(KeyModifiers.Alt): PasteImage_Click(sender, e); e.Handled = true; return;
                case Key.V when shift: PasteLayer_Click(sender, e); e.Handled = true; return;
                case Key.V: Paste_Click(sender, e); e.Handled = true; return;
                case Key.R when shift: CanvasSize_Click(sender, e); e.Handled = true; return;
                case Key.R: Resize_Click(sender, e); e.Handled = true; return;
                case Key.M: MergeLayerDown_Click(sender, e); e.Handled = true; return;
                case Key.B: ZoomWindow_Click(sender, e); e.Handled = true; return;
                case Key.D0: ActualSize_Click(sender, e); e.Handled = true; return;
                case Key.OemPlus: ZoomIn_Click(sender, e); e.Handled = true; return;
                case Key.OemMinus: ZoomOut_Click(sender, e); e.Handled = true; return;
                case Key.F when shift: Flatten_Click(sender, e); e.Handled = true; return;
                case Key.F: _ = RepeatLastEffectAsync(); e.Handled = true; return;
            }
        }
        if (e.Key == Key.F5) { ToggleToolsPanel_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.F6) { ToggleHistoryPanel_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.F7) { ToggleLayersPanel_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.F8) { ToggleColorsPanel_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.F11) { FullScreen_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.F4) { LayerProperties_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.Delete) { EraseSelection_Click(sender, e); e.Handled = true; return; }
        if (e.Key == Key.Back && !ctrl) { FillSelection_Click(sender, e); e.Handled = true; return; }
        switch (e.Key)
        {
            case Key.B: ActivateTool("paintbrush"); e.Handled = true; break;
            case Key.P: ActivateTool("pencil"); e.Handled = true; break;
            case Key.E: ActivateTool("eraser"); e.Handled = true; break;
            case Key.F: ActivateTool("paint-bucket"); e.Handled = true; break;
            case Key.G: ActivateTool("gradient"); e.Handled = true; break;
            case Key.K: ActivateTool("color-picker"); e.Handled = true; break;
            case Key.L: ActivateTool("clone-stamp"); e.Handled = true; break;
            case Key.R: ActivateTool("recolor"); e.Handled = true; break;
            case Key.T: ActivateTool("text"); e.Handled = true; break;
            case Key.O: CycleTool("shapes", "line-curve"); e.Handled = true; break;
            case Key.Z: ActivateTool("zoom"); e.Handled = true; break;
            case Key.H: ActivateTool("pan"); e.Handled = true; break;
            case Key.S when shift: ActivateTool("magic-wand"); e.Handled = true; break;
            case Key.S: CycleTool("rect-select", "lasso-select", "ellipse-select"); e.Handled = true; break;
            case Key.M when shift: ActivateTool("move-selection"); e.Handled = true; break;
            case Key.M: ActivateTool("move-pixels"); e.Handled = true; break;
            case Key.X: SwapColors_Click(sender, e); e.Handled = true; break;
            case Key.D: ResetColors_Click(sender, e); e.Handled = true; break;
            case Key.OemOpenBrackets: StepBrushWidth(increase: false); e.Handled = true; break;
            case Key.OemCloseBrackets: StepBrushWidth(increase: true); e.Handled = true; break;
            case Key.Enter: CommitCurrentTool(); e.Handled = true; break;
            case Key.Escape: CancelCurrentTool(); e.Handled = true; break;
        }
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space)
        {
            Canvas.SpacePan = false;
        }
    }

    /// <summary>Pressing a tool key again moves to the next tool sharing that key.</summary>
    private void CycleTool(params string[] ids)
    {
        int i = Array.IndexOf(ids, _active?.ActiveTool?.Id);
        ActivateTool(ids[(i + 1) % ids.Length]);
    }

    private bool IsTextInputFocused()
    {
        var focused = FocusManager?.GetFocusedElement();
        return focused is TextBox or NumericUpDown or ComboBox;
    }

    private void CommitCurrentTool()
    {
        if (_active?.ActiveTool is not { IsActive: true } tool) return;
        if (tool is TextTool textTool)
        {
            textTool.Commit(_active.Context);
            Canvas.Overlay.Clear();
            Canvas.InvalidateVisual();
            OnDocumentEdited(_active);
            Canvas.Focus();
            return;
        }
        if (tool is LineCurveTool lineTool)
        {
            lineTool.Commit(_active.Context);
            Canvas.Overlay.Clear();
            Canvas.InvalidateVisual();
            OnDocumentEdited(_active);
            Canvas.Focus();
            return;
        }
        if (tool is IPendingCommitTool pending)
        {
            pending.Commit(_active.Context);
            Canvas.Overlay.Clear();
            Canvas.RecomposeAll();
            OnDocumentEdited(_active);
            UpdateStatus();
            Canvas.Focus();
            return;
        }
        if (tool is ShapesTool shapesTool)
        {
            shapesTool.Commit(_active.Context);
            Canvas.Overlay.Clear();
            Canvas.InvalidateVisual();
            OnDocumentEdited(_active);
            Canvas.Focus();
            return;
        }
        tool.End(_active.Context, new PointerInput(_lastImageX, _lastImageY, PointerButton.Left));
        Canvas.Overlay.Clear();
        Canvas.InvalidateVisual();
        OnDocumentEdited(_active);
    }

    /// <summary>
    /// Bring any in-progress tool edit (shape, line, text, move) to a committed history step before a command
    /// touches the document. Without this, a pending tool keeps a pixel snapshot from before the command and its
    /// later commit or cancel would silently roll the command back.
    /// </summary>
    private bool FinalizePendingTool()
    {
        FlushPendingMove();
        if (_active?.ActiveTool is not { IsActive: true }) return false;
        CommitCurrentTool();
        return true;
    }

    private void CancelCurrentTool()
    {
        if (_active?.ActiveTool is { IsActive: true } tool) tool.Cancel(_active.Context);
        Canvas.Overlay.Clear();
        Canvas.RecomposeAll();
        Canvas.Focus();
    }

    private async Task CheckRecoveryAsync()
    {
        try
        {
            var dir = App.SettingsService.RecoveryDirectory;
            if (!Directory.Exists(dir)) return;
            var files = Directory.GetFiles(dir, "*.bblx").OrderByDescending(File.GetLastWriteTimeUtc).Take(8).ToList();
            if (files.Count == 0) return;
            var prompt = new ConfirmDialog("Recover Documents",
                $"BitBrushLX found {files.Count} autosaved document(s) from the last session. Recover them?", "Recover", "Discard");
            await prompt.ShowDialog(this);
            if (!prompt.Result)
            {
                ClearRecovery();
                return;
            }
            foreach (var file in files)
            {
                try
                {
                    var loaded = await Task.Run(() => ImageIO.Load(file));
                    loaded.Document.Name = Path.GetFileNameWithoutExtension(file) + " (recovered)";
                    loaded.Document.FilePath = null;
                    loaded.Document.MarkDirty();
                    AddLoadedDocument(loaded.Document);
                }
                catch (Exception)
                {
                    // Ignore unreadable recovery records.
                }
            }
            StatusMessage.Text = "Recovered autosaved documents from the last session.";
        }
        catch (Exception)
        {
            // Recovery is best-effort.
        }
    }

    private async void RunAutosaveIfDue()
    {
        if (!App.Settings.AutosaveRecovery || _autosaveRunning || _effectPreviewActive) return;
        if ((DateTime.UtcNow - _lastAutosave).TotalSeconds < Math.Max(10, App.Settings.AutosaveSeconds)) return;
        _lastAutosave = DateTime.UtcNow;
        _autosaveRunning = true;
        try
        {
            Directory.CreateDirectory(App.SettingsService.RecoveryDirectory);
            foreach (var vm in _documents.Where(d => d.Document.IsDirty).ToList())
            {
                string path = Path.Combine(App.SettingsService.RecoveryDirectory, $"recovery-{Guid.NewGuid():N}.bblx");
                var document = vm.Document;
                await Task.Run(() =>
                {
                    using var stream = File.Create(path);
                    new BblxFileType().Write(stream, document, new SaveOptions());
                });
                vm.RecoveryPath = path;
            }
        }
        catch (Exception)
        {
            // Autosave failures must never block editing.
        }
        finally
        {
            _autosaveRunning = false;
        }
    }

    private void ClearRecovery()
    {
        try
        {
            var dir = App.SettingsService.RecoveryDirectory;
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (IOException) { }
    }
}
