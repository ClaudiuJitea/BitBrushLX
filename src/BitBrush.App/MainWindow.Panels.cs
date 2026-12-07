using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using BitBrush.App.Dialogs;
using BitBrush.Core;
using BitBrush.History;
using BitBrush.Imaging;

namespace BitBrush.App;

public sealed partial class MainWindow
{
    private ColorBgra _primary = ColorBgra.Black;
    private ColorBgra _secondary = ColorBgra.White;
    private bool _syncingColors;
    private bool _syncingHistory;
    private int _layerDragVisual = -1;
    private Point _layerDragStart;
    private DocumentState? _layerDragBefore;
    private bool _layerDragMoved;

    private void InitializePalette()
    {
        PalettePanel.Children.Clear();
        for (int step = 0; step < 12; step++)
        {
            byte v = (byte)Math.Round(step * 255.0 / 11.0);
            AddPaletteSwatch(new ColorBgra(v, v, v, 255));
        }
        double[] lightnesses = { 0.22, 0.36, 0.50, 0.66, 0.82 };
        foreach (double l in lightnesses)
        {
            for (int hue = 0; hue < 12; hue++)
            {
                double h = hue / 12.0;
                var color = EffectMath.FromHsl(new BitBrush.Imaging.HslColor(h, 0.78, l));
                AddPaletteSwatch(color);
            }
        }
        WireColorWells();
        RefreshColorButtons();
        RefreshRecentColors();
        PrimaryEditor.ColorChanged += (_, color) =>
        {
            if (_syncingColors) return;
            SetPrimary(color);
        };
    }

    private void AddPaletteSwatch(ColorBgra color)
    {
        var button = new Button
        {
            Classes = { "swatch-btn" },
            Height = 14,
            Margin = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
        };
        ToolTip.SetTip(button, $"#{color.ToHex()}");
        button.Click += (_, _) => SetPrimary(color);
        PalettePanel.Children.Add(button);
    }

    private void SetPrimary(ColorBgra color)
    {
        _primary = color;
        if (_active is not null) _active.Context.PrimaryColor = color;
        foreach (var doc in _documents) doc.Context.PrimaryColor = color;
        _syncingColors = true;
        PrimaryEditor.Color = color;
        _syncingColors = false;
        RefreshColorButtons();
        var recent = App.Settings.RecentColors;
        recent.RemoveAll(c => string.Equals(c, color.ToHex(), StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, color.ToHex());
        if (recent.Count > 12) recent.RemoveRange(12, recent.Count - 12);
        RefreshRecentColors();
        if (_active?.ActiveTool is BitBrush.Tools.TextTool { IsActive: true } tt)
        {
            tt.UpdateColor(_active.Context, color);
            RefreshTextOverlay();
        }
        else if (_active?.ActiveTool is BitBrush.Tools.LineCurveTool { IsActive: true } lc)
        {
            lc.UpdateColor(_active.Context, color);
        }
        else if (_active?.ActiveTool is BitBrush.Tools.ShapesTool { IsActive: true } st)
        {
            st.UpdateColors(_active.Context);
        }
    }

    private void SetSecondary(ColorBgra color)
    {
        _secondary = color;
        foreach (var doc in _documents) doc.Context.SecondaryColor = color;
        RefreshColorButtons();
        if (_active?.ActiveTool is BitBrush.Tools.ShapesTool { IsActive: true } st)
        {
            st.UpdateColors(_active.Context);
        }
    }

    private void RefreshColorButtons()
    {
        PrimaryColorButton.Background = new SolidColorBrush(Color.FromArgb(_primary.A, _primary.R, _primary.G, _primary.B));
        SecondaryColorButton.Background = new SolidColorBrush(Color.FromArgb(_secondary.A, _secondary.R, _secondary.G, _secondary.B));
        PrimaryHexText.Text = $"#{_primary.ToHex()}";
        SecondaryHexText.Text = $"#{_secondary.ToHex()}";
        ToolTip.SetTip(PrimaryColorButton, $"Primary: #{_primary.ToHex()} (Click to edit)");
        ToolTip.SetTip(SecondaryColorButton, $"Secondary: #{_secondary.ToHex()} (Click to edit)");
        _primaryRing = WellRing(_primary);
        _secondaryRing = WellRing(_secondary);
        if (!PrimaryColorButton.IsPointerOver) PrimaryColorButton.BorderBrush = _primaryRing;
        if (!SecondaryColorButton.IsPointerOver) SecondaryColorButton.BorderBrush = _secondaryRing;
    }

    private IBrush? _primaryRing;
    private IBrush? _secondaryRing;
    private static readonly IBrush WellHoverRing = new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(59, 130, 246));

    /// <summary>
    /// Ring for a colour well, chosen against the irradiation illusion: a light fill looks larger and a dark fill
    /// smaller (on a dark panel), so dark colours get a light ring that restores their edge and light colours a
    /// dark ring that tightens theirs. Translucent colours are judged as they appear over the panel.
    /// </summary>
    private IBrush WellRing(ColorBgra c)
    {
        double panel = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light ? 1.0 : 0.11;
        double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        double a = c.A / 255.0;
        double seen = lum * a + panel * (1 - a);
        byte g = (byte)Math.Round(255 * (0.30 + 0.45 * (1 - seen)));
        return new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromRgb(g, (byte)Math.Min(255, g + 4), (byte)Math.Min(255, g + 14)));
    }

    private void WireColorWells()
    {
        foreach (var (button, ring) in new (Button, Func<IBrush?>)[] { (PrimaryColorButton, () => _primaryRing), (SecondaryColorButton, () => _secondaryRing) })
        {
            button.PointerEntered += (_, _) => button.BorderBrush = WellHoverRing;
            button.PointerExited += (_, _) => button.BorderBrush = ring();
        }
        ActualThemeVariantChanged += (_, _) => RefreshColorButtons();
    }

    private void RefreshRecentColors()
    {
        RecentColorsPanel.Children.Clear();
        foreach (var hex in App.Settings.RecentColors.Take(12))
        {
            try
            {
                var color = ColorBgra.FromHex(hex);
                var button = new Button
                {
                    Classes = { "swatch-btn" },
                    Height = 17,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Margin = new Thickness(1),
                    Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                };
                ToolTip.SetTip(button, $"#{hex}");
                button.Click += (_, _) => SetPrimary(color);
                RecentColorsPanel.Children.Add(button);
            }
            catch (FormatException) { }
        }
        RecentSection.IsVisible = RecentColorsPanel.Children.Count > 0;
    }

    private async void RotateZoomLayer_Click(object? sender, RoutedEventArgs e)
    {
        var effect = BitBrush.Imaging.EffectRegistry.Find("rotate-zoom");
        if (effect is not null) await ShowEffectAsync(effect);
    }

    private async void PrimaryColor_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new ColorPickerDialog(_primary);
        if (await dialog.ShowDialog<bool>(this)) SetPrimary(dialog.SelectedColor);
    }

    private async void SecondaryColor_Click(object? sender, RoutedEventArgs e)
    {
        var dialog = new ColorPickerDialog(_secondary);
        if (await dialog.ShowDialog<bool>(this)) SetSecondary(dialog.SelectedColor);
    }

    private void SwapColors_Click(object? sender, RoutedEventArgs e)
    {
        (_primary, _secondary) = (_secondary, _primary);
        foreach (var doc in _documents)
        {
            doc.Context.PrimaryColor = _primary;
            doc.Context.SecondaryColor = _secondary;
        }
        _syncingColors = true;
        PrimaryEditor.Color = _primary;
        _syncingColors = false;
        RefreshColorButtons();
    }

    private void ResetColors_Click(object? sender, RoutedEventArgs e)
    {
        SetPrimary(ColorBgra.Black);
        SetSecondary(ColorBgra.White);
    }

    private void LayerList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_active is null || LayerList.SelectedIndex < 0) return;
        int index = _active.Layers.Count - 1 - LayerList.SelectedIndex;
        if (index >= 0 && index < _active.Document.LayerCount)
        {
            _active.Document.ActiveLayerIndex = index;
            StatusMessage.Text = $"Active layer: {_active.Document.ActiveLayer.Name}";
        }
    }

    private void LayerList_PointerPressed(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        if (_active is null || LayerList.SelectedIndex < 0) return;
        _layerDragVisual = LayerList.SelectedIndex;
        _layerDragStart = e.GetPosition(LayerList);
        _layerDragBefore = null;
        _layerDragMoved = false;
    }

    private void LayerList_PointerMoved(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (_active is null || _layerDragVisual < 0) return;
        var point = e.GetCurrentPoint(LayerList);
        if (!point.Properties.IsLeftButtonPressed)
        {
            _layerDragVisual = -1;
            _layerDragBefore = null;
            return;
        }
        var position = e.GetPosition(LayerList);
        if (_layerDragBefore is null)
        {
            if (Math.Abs(position.X - _layerDragStart.X) + Math.Abs(position.Y - _layerDragStart.Y) < 8) return;
            _layerDragBefore = DocumentState.Capture(_active.Document);
            _layerDragMoved = true;
        }
        int count = _active.Layers.Count;
        int target = Math.Clamp((int)(position.Y / 40), 0, Math.Max(0, count - 1));
        if (target != _layerDragVisual)
        {
            int from = _active.Document.LayerCount - 1 - _layerDragVisual;
            int to = _active.Document.LayerCount - 1 - target;
            _active.Document.MoveLayer(from, to);
            _layerDragVisual = target;
            _active.RefreshLayers(thumbnails: true);
            LayerList.SelectedIndex = target;
        }
    }

    private void LayerList_PointerReleased(object? sender, Avalonia.Input.PointerReleasedEventArgs e)
    {
        if (_active is not null && _layerDragBefore is not null && _layerDragMoved)
        {
            PushDocumentStateChange(HistoryNames.MoveLayerUp, _layerDragBefore, _active);
        }
        _layerDragVisual = -1;
        _layerDragBefore = null;
        _layerDragMoved = false;
    }

    private void HistoryList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_active is null || _syncingHistory || HistoryList.SelectedIndex < 0) return;
        int target = HistoryList.SelectedIndex;
        if (target == _active.History.CurrentIndex) return;
        // A pending shape/text is not in the history yet; committing it now would discard the redo branch the
        // user may be jumping into, so it is discarded instead.
        if (_active.ActiveTool is { IsActive: true }) CancelCurrentTool();
        if (_active.History.JumpTo(target))
        {
            _active.Document.MarkDirty();
            Canvas.RecomposeAll();
            _active.RefreshHistory();
            _active.RefreshLayerDetails();
            _active.RefreshThumbnails();
            UpdateStatus();
        }
    }

    private void RefreshHistorySelection()
    {
        if (_active is null) return;
        _syncingHistory = true;
        HistoryList.SelectedIndex = _active.History.CurrentIndex;
        _syncingHistory = false;
    }

    private void PushDocumentStateChange(string name, DocumentState before, DocumentVm vm)
    {
        var after = DocumentState.Capture(vm.Document);
        vm.History.Push(new DelegateHistoryCommand(name,
            () => { before.Restore(vm.Document); RefreshAfterStructuralChange(vm); },
            () => { after.Restore(vm.Document); RefreshAfterStructuralChange(vm); }));
        RefreshAfterStructuralChange(vm);
    }

    private void RefreshAfterStructuralChange(DocumentVm vm)
    {
        vm.RefreshLayers(thumbnails: true);
        _active ??= vm;
        if (_active == vm)
        {
            LayerList.ItemsSource = vm.Layers;
            LayerList.SelectedIndex = Math.Clamp(vm.Document.LayerCount - 1 - vm.Document.ActiveLayerIndex, 0, vm.Layers.Count - 1);
            Canvas.RecomposeAll();
            UpdateStatus();
        }
        vm.RefreshHistory();
        UpdateTab(vm);
    }

    private async void AddLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        var layer = new Layer(doc.Width, doc.Height, $"Layer {doc.LayerCount + 1}");
        doc.AddLayer(layer, doc.ActiveLayerIndex + 1);
        PushDocumentStateChange(HistoryNames.NewLayer, before, _active);
        await Task.CompletedTask;
    }

    private void DeleteLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        if (doc.LayerCount <= 1) { StatusMessage.Text = "A document must keep at least one layer."; return; }
        var before = DocumentState.Capture(doc);
        doc.RemoveLayer(doc.ActiveLayerIndex);
        PushDocumentStateChange(HistoryNames.DeleteLayer, before, _active);
    }

    private void DuplicateLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        doc.DuplicateActiveLayer();
        PushDocumentStateChange(HistoryNames.DuplicateLayer, before, _active);
    }

    private void MergeLayerDown_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        if (doc.ActiveLayerIndex <= 0) { StatusMessage.Text = "No layer below to merge into."; return; }
        var before = DocumentState.Capture(doc);
        doc.MergeDown();
        PushDocumentStateChange(HistoryNames.MergeLayerDown, before, _active);
    }

    private void MoveLayerUp_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        int index = _active.Document.ActiveLayerIndex;
        if (index >= _active.Document.LayerCount - 1) return;
        var before = DocumentState.Capture(_active.Document);
        _active.Document.MoveLayer(index, index + 1);
        PushDocumentStateChange(HistoryNames.MoveLayerUp, before, _active);
    }

    private void MoveLayerDown_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        int index = _active.Document.ActiveLayerIndex;
        if (index <= 0) return;
        var before = DocumentState.Capture(_active.Document);
        _active.Document.MoveLayer(index, index - 1);
        PushDocumentStateChange(HistoryNames.MoveLayerDown, before, _active);
    }

    private void MoveLayerTop_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        int index = _active.Document.ActiveLayerIndex;
        var before = DocumentState.Capture(_active.Document);
        _active.Document.MoveLayer(index, _active.Document.LayerCount - 1);
        PushDocumentStateChange(HistoryNames.MoveLayerToTop, before, _active);
    }

    private void MoveLayerBottom_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        int index = _active.Document.ActiveLayerIndex;
        var before = DocumentState.Capture(_active.Document);
        _active.Document.MoveLayer(index, 0);
        PushDocumentStateChange(HistoryNames.MoveLayerToBottom, before, _active);
    }

    private void GoToTopLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        _active.Document.ActiveLayerIndex = _active.Document.LayerCount - 1;
        LayerList.SelectedIndex = 0;
        UpdateStatus();
    }

    private void GoToBottomLayer_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        _active.Document.ActiveLayerIndex = 0;
        LayerList.SelectedIndex = _active.Layers.Count - 1;
        UpdateStatus();
    }

    private void GoToLayerAbove_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        _active.Document.ActiveLayerIndex = Math.Min(_active.Document.LayerCount - 1, _active.Document.ActiveLayerIndex + 1);
        LayerList.SelectedIndex = Math.Max(0, _active.Document.LayerCount - 1 - _active.Document.ActiveLayerIndex);
        UpdateStatus();
    }

    private void GoToLayerBelow_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        _active.Document.ActiveLayerIndex = Math.Max(0, _active.Document.ActiveLayerIndex - 1);
        LayerList.SelectedIndex = Math.Max(0, _active.Document.LayerCount - 1 - _active.Document.ActiveLayerIndex);
        UpdateStatus();
    }

    private void ToggleLayerVisibility_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var layer = _active.Document.ActiveLayer;
        layer.Visible = !layer.Visible;
        if (!layer.Visible && _active.Document.LayerCount > 1)
        {
            int nearest = _active.Document.ActiveLayerIndex > 0 ? _active.Document.ActiveLayerIndex - 1 : 0;
            _active.Document.ActiveLayerIndex = nearest;
        }
        _active.Document.MarkDirty();
        _active.RefreshLayerDetails();
        UpdateStatus();
    }

    private async void LayerProperties_Click(object? sender, RoutedEventArgs e)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var vm = _active;
        var layer = vm.Document.ActiveLayer;
        var (origVisible, origOpacity, origBlend) = (layer.Visible, layer.Opacity, layer.BlendMode);
        var dialog = new LayerPropertiesDialog(layer);
        dialog.PreviewChanged += () =>
        {
            // Live preview on the canvas; the history step is still taken once, against the original values.
            layer.Visible = dialog.ResultVisible;
            layer.Opacity = dialog.ResultOpacity;
            if (dialog.BlendMode >= 0) layer.BlendMode = dialog.BlendMode;
            Canvas.RecomposeAll();
        };
        bool ok = await dialog.ShowDialog<bool>(this);
        (layer.Visible, layer.Opacity, layer.BlendMode) = (origVisible, origOpacity, origBlend);
        Canvas.RecomposeAll();
        if (!ok || _active != vm) return;
        var before = DocumentState.Capture(_active.Document);
        layer.Name = dialog.LayerName;
        layer.Visible = dialog.ResultVisible;
        layer.Opacity = dialog.ResultOpacity;
        layer.BlendMode = dialog.BlendMode;
        _active.Document.MarkDirty();
        PushDocumentStateChange(string.Format(HistoryNames.LayerPropertyFormat, "Properties"), before, _active);
    }

    private void FlipLayerH_Click(object? sender, RoutedEventArgs e) => TransformActiveLayer(HistoryNames.FlipHorizontal, s => ImageOps.FlipHorizontal(s));

    private void FlipLayerV_Click(object? sender, RoutedEventArgs e) => TransformActiveLayer(HistoryNames.FlipVertical, s => ImageOps.FlipVertical(s));

    private void RotateLayer180_Click(object? sender, RoutedEventArgs e) => TransformActiveLayer(HistoryNames.Rotate180, s => ImageOps.Rotate180(s));

    private void TransformActiveLayer(string name, Func<Surface, Surface> transform)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        var layer = doc.ActiveLayer;
        layer.ReplaceSurface(transform(layer.Surface));
        layer.IsDirty = true;
        PushDocumentStateChange(name, before, _active);
    }

    private void ThemeToggle_Click(object? sender, RoutedEventArgs e)
    {
        bool light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        App.ApplyTheme(light ? "Dark" : "Light");
    }

    /// <summary>History height the user chose (default or splitter drag); the live height may be smaller on short windows.</summary>
    private GridLength _historyHeight = new(190);

    // Smallest useful heights for expanded inspector cards: Layers keeps its header, one row and its footer,
    // History its header and a few steps. Colors gives up height first and scrolls its body.
    private const double LayersMinHeight = 132;
    private const double HistoryMinHeight = 90;
    private const double ColorsMinHeight = 160;
    private const double ColorsMaxHeight = 590;

    private void InitializeInspectorLayout()
    {
        InspectorGrid.SizeChanged += (_, _) => UpdateInspectorLayout();
        ColorsPanel.SizeChanged += (_, _) => UpdateInspectorLayout();
        CanvasPanel.SizeChanged += (_, _) => UpdateInspectorLayout();
        InspectorSplitter.DragCompleted += (_, _) =>
        {
            var height = InspectorGrid.RowDefinitions[6].Height;
            if (height.IsAbsolute) _historyHeight = height;
            UpdateInspectorLayout();
        };
    }

    private void QueueInspectorLayout()
        => Avalonia.Threading.Dispatcher.UIThread.Post(UpdateInspectorLayout, Avalonia.Threading.DispatcherPriority.Background);

    /// <summary>
    /// Fits the inspector cards into the available height. The Colors card sits in an Auto row and the History card in
    /// a fixed one, so without this a short window gives Colors its full height, squeezes Layers to nothing and pushes
    /// History under the status bar.
    /// </summary>
    private void UpdateInspectorLayout()
    {
        double available = InspectorGrid.Bounds.Height;
        if (available <= 0) return;

        var rows = InspectorGrid.RowDefinitions;
        bool layersOpen = LayersPanel.IsVisible && LayerList.IsVisible;
        bool historyOpen = HistoryPanel.IsVisible && HistoryList.IsVisible;
        InspectorSplitter.IsVisible = layersOpen && historyOpen;

        double canvasNeed = CanvasPanel.IsVisible ? CanvasPanel.DesiredSize.Height : 0;
        double fixedSpace = rows[1].Height.Value + rows[3].Height.Value + canvasNeed + (InspectorSplitter.IsVisible ? InspectorSplitter.Height : 0);
        double layersNeed = !LayersPanel.IsVisible ? 0 : layersOpen ? LayersMinHeight : LayersPanel.DesiredSize.Height;
        double historyNeed = !HistoryPanel.IsVisible ? 0 : historyOpen ? HistoryMinHeight : HistoryPanel.DesiredSize.Height;

        double colorsCap = Math.Clamp(available - fixedSpace - layersNeed - historyNeed, ColorsMinHeight, ColorsMaxHeight);
        if (ColorsPanel.MaxHeight != colorsCap)
        {
            ColorsPanel.MaxHeight = colorsCap;
            QueueInspectorLayout(); // History's share depends on the Colors height this cap produces.
        }

        rows[4].MinHeight = layersOpen ? LayersMinHeight : 0;

        if (historyOpen && rows[6].Height.IsAbsolute)
        {
            // Desired, not actual, height: the actual one is already squeezed when the cards overflow.
            double colors = ColorsPanel.IsVisible ? Math.Min(colorsCap, ColorsPanel.DesiredSize.Height) : 0;
            double room = available - fixedSpace - colors - layersNeed;
            double height = Math.Max(HistoryMinHeight, Math.Min(_historyHeight.Value, room));
            if (rows[6].Height.Value != height) rows[6].Height = new GridLength(height);
        }
    }

    /// <summary>
    /// Lets the plain mouse wheel scroll a horizontal strip (options bar, tab strip) whose scrollbar is hidden.
    /// The handler sits on the strip's content, so controls that use the wheel themselves (sliders) still get it first.
    /// </summary>
    private static void EnableWheelHorizontalScroll(Control content, ScrollViewer viewer)
    {
        content.PointerWheelChanged += (_, e) =>
        {
            if (e.Handled || e.Delta.Y == 0 || viewer.Extent.Width <= viewer.Viewport.Width) return;
            double max = viewer.Extent.Width - viewer.Viewport.Width;
            viewer.Offset = viewer.Offset.WithX(Math.Clamp(viewer.Offset.X - e.Delta.Y * 48, 0, max));
            e.Handled = true;
        };
    }

    /// <summary>
    /// Fade a horizontally scrolled strip out at whichever edge hides more content, so a clipped tab reads as
    /// "there is more this way" instead of a word cut in half.
    /// </summary>
    private static void EnableEdgeFade(ScrollViewer viewer)
    {
        void Update()
        {
            double width = viewer.Bounds.Width;
            double hiddenRight = viewer.Extent.Width - viewer.Viewport.Width - viewer.Offset.X;
            bool left = viewer.Offset.X > 0.5, right = hiddenRight > 0.5;
            if (width <= 0 || (!left && !right)) { viewer.OpacityMask = null; return; }
            double fade = Math.Min(28 / width, 0.25);
            var mask = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            };
            mask.GradientStops.Add(new GradientStop(left ? Colors.Transparent : Colors.Black, 0));
            mask.GradientStops.Add(new GradientStop(Colors.Black, fade));
            mask.GradientStops.Add(new GradientStop(Colors.Black, 1 - fade));
            mask.GradientStops.Add(new GradientStop(right ? Colors.Transparent : Colors.Black, 1));
            viewer.OpacityMask = mask;
        }
        viewer.ScrollChanged += (_, _) => Update();
        viewer.SizeChanged += (_, _) => Update();
    }

    /// <summary>Collapse/expand an inspector card from its header; collapsed cards give their space to the others.</summary>
    private void PanelHeader_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button header) return;
        bool collapse = !header.Classes.Contains("collapsed");
        if (collapse) header.Classes.Add("collapsed"); else header.Classes.Remove("collapsed");
        var rows = InspectorGrid.RowDefinitions;
        switch (header.Tag as string)
        {
            case "colors":
                ColorsBody.IsVisible = !collapse;
                break;
            case "canvas":
                CanvasBody.IsVisible = !collapse;
                break;
            case "layers":
                LayerList.IsVisible = LayersFooter.IsVisible = !collapse;
                rows[4].Height = collapse ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
                // With Layers collapsed, History takes the remaining height instead.
                if (!HistoryList.IsVisible) break;
                rows[6].Height = collapse ? new GridLength(1, GridUnitType.Star) : _historyHeight;
                break;
            case "history":
                HistoryList.IsVisible = !collapse;
                rows[6].Height = collapse ? GridLength.Auto : (LayerList.IsVisible ? _historyHeight : new GridLength(1, GridUnitType.Star));
                break;
        }
        InspectorSplitter.IsVisible = LayerList.IsVisible && HistoryList.IsVisible;
        QueueInspectorLayout();
    }

    private void ToggleToolsPanel_Click(object? sender, RoutedEventArgs e)
        => ToolsPanel.IsVisible = !ToolsPanel.IsVisible;

    private void ToggleHistoryPanel_Click(object? sender, RoutedEventArgs e)
    {
        HistoryPanel.IsVisible = !HistoryPanel.IsVisible;
        RightPanel.IsVisible = ColorsPanel.IsVisible || CanvasPanel.IsVisible || LayersPanel.IsVisible || HistoryPanel.IsVisible;
        QueueInspectorLayout();
    }

    private void ToggleLayersPanel_Click(object? sender, RoutedEventArgs e)
    {
        LayersPanel.IsVisible = !LayersPanel.IsVisible;
        RightPanel.IsVisible = ColorsPanel.IsVisible || CanvasPanel.IsVisible || LayersPanel.IsVisible || HistoryPanel.IsVisible;
        QueueInspectorLayout();
    }

    private void ToggleCanvasPanel_Click(object? sender, RoutedEventArgs e)
    {
        CanvasPanel.IsVisible = !CanvasPanel.IsVisible;
        RightPanel.IsVisible = ColorsPanel.IsVisible || CanvasPanel.IsVisible || LayersPanel.IsVisible || HistoryPanel.IsVisible;
        QueueInspectorLayout();
    }

    private void ToggleColorsPanel_Click(object? sender, RoutedEventArgs e)
    {
        ColorsPanel.IsVisible = !ColorsPanel.IsVisible;
        RightPanel.IsVisible = ColorsPanel.IsVisible || CanvasPanel.IsVisible || LayersPanel.IsVisible || HistoryPanel.IsVisible;
        QueueInspectorLayout();
    }
}
