using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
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

    private void InitializePalette()
    {
        RefreshPalette();
        WireColorWells();
        RefreshColorButtons();
        RefreshRecentColors();
        PrimaryEditor.ColorChanged += (_, color) =>
        {
            if (_syncingColors) return;
            SetPrimary(color);
        };
    }

    private void SetPrimary(ColorBgra color, bool addToRecent = true)
    {
        _primary = color;
        if (_active is not null) _active.Context.PrimaryColor = color;
        foreach (var doc in _documents) doc.Context.PrimaryColor = color;
        _syncingColors = true;
        PrimaryEditor.Color = color;
        _syncingColors = false;
        RefreshColorButtons();
        if (addToRecent) RememberColor(color);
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
        UpdatePendingGradient();
    }

    private void RememberColor(ColorBgra color)
    {
        var recent = App.Settings.RecentColors;
        recent.RemoveAll(c => string.Equals(c, color.ToHex(), StringComparison.OrdinalIgnoreCase));
        recent.Insert(0, color.ToHex());
        if (recent.Count > 12) recent.RemoveRange(12, recent.Count - 12);
        RefreshRecentColors();
    }

    /// <summary>A gradient that is still being adjusted follows the palette.</summary>
    private void UpdatePendingGradient()
    {
        if (_active?.ActiveTool is BitBrush.Tools.GradientTool { IsActive: true } gradient) gradient.Update(_active.Context);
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
        UpdatePendingGradient();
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
                RecentColorsPanel.Children.Add(MakeSwatch(color, 17));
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
        UpdatePendingGradient();
    }

    private void ResetColors_Click(object? sender, RoutedEventArgs e)
    {
        SetPrimary(ColorBgra.Black);
        SetSecondary(ColorBgra.White);
    }

    private void LayerList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_active is null) return;
        if (LayerList.SelectedIndex < 0)
        {
            // Ctrl+click has deselected the last row, or the rows are being replaced: in the end something is selected.
            Dispatcher.UIThread.Post(() => { if (LayerList.SelectedIndex < 0) SelectActiveRow(); });
            return;
        }
        if (LayerList.SelectedIndex >= _active.Layers.Count) return;
        // With several rows selected, this is the first one. It is the one that is painted on.
        var item = _active.Layers[LayerList.SelectedIndex].Item;
        if (ReferenceEquals(item, _active.Document.ActiveItem)) return;
        // An open shape, text or move belongs to the layer it was started on.
        FinishTool(_active);
        _active.Document.ActiveItem = item;
        SelectActiveRow();
        SyncLayerControls();
        StatusMessage.Text = item is LayerFolder ? $"Folder: {item.Name}" : $"Active layer: {item.Name}";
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
            _active.RefreshHistory();
            RefreshAfterHistoryStep(_active);
        }
    }

    private void RefreshHistorySelection()
    {
        if (_active is null) return;
        _syncingHistory = true;
        HistoryList.SelectedIndex = _active.History.CurrentIndex;
        _syncingHistory = false;
        // After the layout: the list may have just been filled, and the panel may have changed its height.
        Dispatcher.UIThread.Post(() =>
        {
            if (HistoryList.SelectedIndex >= 0) HistoryList.ScrollIntoView(HistoryList.SelectedIndex);
        }, DispatcherPriority.Background);
    }

    private void PushDocumentStateChange(string name, DocumentState before, DocumentVm vm)
    {
        var after = DocumentState.Capture(vm.Document);
        vm.History.Push(new DelegateHistoryCommand(name,
            () => { before.Restore(vm.Document); RefreshAfterStructuralChange(vm); },
            () => { after.Restore(vm.Document); RefreshAfterStructuralChange(vm); },
            before.BytesNotIn(after) + 64));
        RefreshAfterStructuralChange(vm);
    }

    private void RefreshAfterStructuralChange(DocumentVm vm)
    {
        vm.RefreshLayers(thumbnails: true);
        _active ??= vm;
        if (_active == vm)
        {
            LayerList.ItemsSource = vm.Layers;
            SelectActiveRow();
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

    private void FlipLayerH_Click(object? sender, RoutedEventArgs e) => TransformActiveLayer(HistoryNames.FlipHorizontal, s => ImageOps.FlipHorizontal(s));

    private void FlipLayerV_Click(object? sender, RoutedEventArgs e) => TransformActiveLayer(HistoryNames.FlipVertical, s => ImageOps.FlipVertical(s));

    private void RotateLayer180_Click(object? sender, RoutedEventArgs e) => TransformActiveLayer(HistoryNames.Rotate180, s => ImageOps.Rotate180(s));

    private void TransformActiveLayer(string name, Func<Surface, Surface> transform)
    {
        FinalizePendingTool();
        if (_active is null) return;
        var doc = _active.Document;
        var before = DocumentState.Capture(doc);
        if (doc.ActiveFolder is { } folder) foreach (var layer in doc.LayersOf(folder)) layer.Transform(transform);
        else doc.EditTarget.Transform(transform);
        PushDocumentStateChange(name, before, _active);
    }

    private void ThemeToggle_Click(object? sender, RoutedEventArgs e)
    {
        bool light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        App.ApplyTheme(light ? "Dark" : "Light");
    }

    /// <summary>History height the user chose (default or splitter drag); the live height may be smaller on short windows.</summary>
    private GridLength _historyHeight = new(190);

    // Smallest useful heights for expanded inspector cards: Layers keeps its header, blend and opacity, one row and its footer,
    // History its header and a few steps. Colors gives up height first and scrolls its body.
    private const double LayersMinHeight = 168;
    private const double HistoryMinHeight = 90;
    // Room for two more layers, taken from Colors, whose swatches scroll.
    private const double LayersPreferredHeight = 240;
    private const double ColorsMinHeight = 160;
    private const double ColorsMaxHeight = 590;

    private void InitializeInspectorLayout()
    {
        InspectorGrid.SizeChanged += (_, _) => UpdateInspectorLayout();
        ColorsPanel.SizeChanged += (_, _) => UpdateInspectorLayout();
        InspectorSplitter.DragCompleted += (_, _) =>
        {
            var height = InspectorGrid.RowDefinitions[4].Height;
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
        // A layout queued before the window closed can still run after it, when the styles (and with them the
        // splitter's height) are gone.
        if (!(available > 0) || _finalized) return;

        var rows = InspectorGrid.RowDefinitions;
        bool layersOpen = LayersPanel.IsVisible && LayerList.IsVisible;
        bool historyOpen = HistoryPanel.IsVisible && HistoryList.IsVisible;
        InspectorSplitter.IsVisible = layersOpen && historyOpen;

        double fixedSpace = rows[1].Height.Value + (InspectorSplitter.IsVisible ? InspectorSplitter.Height : 0);
        double layersNeed = !LayersPanel.IsVisible ? 0 : layersOpen ? LayersMinHeight : LayersPanel.DesiredSize.Height;
        double historyNeed = !HistoryPanel.IsVisible ? 0 : historyOpen ? HistoryMinHeight : HistoryPanel.DesiredSize.Height;

        double layersWish = layersOpen ? LayersPreferredHeight : layersNeed;
        double colorsCap = Math.Clamp(available - fixedSpace - layersWish - historyNeed, ColorsMinHeight, ColorsMaxHeight);
        if (ColorsPanel.MaxHeight != colorsCap)
        {
            ColorsPanel.MaxHeight = colorsCap;
            QueueInspectorLayout(); // History's share depends on the Colors height this cap produces.
        }

        rows[2].MinHeight = layersOpen ? LayersMinHeight : 0;

        if (historyOpen && rows[4].Height.IsAbsolute)
        {
            // Desired, not actual, height: the actual one is already squeezed when the cards overflow.
            double colors = ColorsPanel.IsVisible ? Math.Min(colorsCap, ColorsPanel.DesiredSize.Height) : 0;
            double room = available - fixedSpace - colors - layersWish;
            double height = Math.Max(HistoryMinHeight, Math.Min(_historyHeight.Value, room));
            if (rows[4].Height.Value != height) rows[4].Height = new GridLength(height);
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
            case "layers":
                LayerList.IsVisible = LayerControls.IsVisible = LayersFooter.IsVisible = !collapse;
                rows[2].Height = collapse ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
                // With Layers collapsed, History takes the remaining height instead.
                if (!HistoryList.IsVisible) break;
                rows[4].Height = collapse ? new GridLength(1, GridUnitType.Star) : _historyHeight;
                break;
            case "history":
                HistoryList.IsVisible = !collapse;
                rows[4].Height = collapse ? GridLength.Auto : (LayerList.IsVisible ? _historyHeight : new GridLength(1, GridUnitType.Star));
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
        RightPanel.IsVisible = ColorsPanel.IsVisible || LayersPanel.IsVisible || HistoryPanel.IsVisible;
        QueueInspectorLayout();
    }

    private void ToggleLayersPanel_Click(object? sender, RoutedEventArgs e)
    {
        LayersPanel.IsVisible = !LayersPanel.IsVisible;
        RightPanel.IsVisible = ColorsPanel.IsVisible || LayersPanel.IsVisible || HistoryPanel.IsVisible;
        QueueInspectorLayout();
    }

    private void ToggleColorsPanel_Click(object? sender, RoutedEventArgs e)
    {
        ColorsPanel.IsVisible = !ColorsPanel.IsVisible;
        RightPanel.IsVisible = ColorsPanel.IsVisible || LayersPanel.IsVisible || HistoryPanel.IsVisible;
        QueueInspectorLayout();
    }
}
