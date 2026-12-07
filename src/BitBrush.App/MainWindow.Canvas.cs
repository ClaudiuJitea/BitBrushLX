using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Threading;
using BitBrush.App.Controls;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.History;

namespace BitBrush.App;

/// <summary>
/// The Canvas card in the right dock: the open image's size, resolution and units, edited in place instead of
/// through the modal Canvas Size dialog. Size edits wait for a short pause so that stepping or typing a value
/// becomes one Canvas Size history step, not one per click.
/// </summary>
public sealed partial class MainWindow
{
    private static readonly TimeSpan CanvasEditDelay = TimeSpan.FromMilliseconds(450);
    private static readonly string[] AnchorNames = { "Top-left", "Top", "Top-right", "Left", "Center", "Right", "Bottom-left", "Bottom", "Bottom-right" };
    private static readonly string[] AnchorArrows = { "↖", "↑", "↗", "←", "•", "→", "↙", "↓", "↘" };

    private StudioNumberStepper _canvasWidth = null!;
    private StudioNumberStepper _canvasHeight = null!;
    private StudioNumberStepper _canvasDpi = null!;
    private ToggleButton _canvasLinkRatio = null!;
    private ComboBox _canvasUnits = null!;
    private ComboBox _canvasFill = null!;
    private readonly Button[] _canvasAnchorButtons = new Button[9];
    private DispatcherTimer? _canvasEditTimer;
    /// <summary>The image a pending size edit belongs to; switching images drops the edit instead of applying it elsewhere.</summary>
    private DocumentVm? _canvasEditTarget;
    private int _canvasAnchor; // Top-left: the image stays put and the canvas grows or shrinks on the right and bottom.
    private bool _syncingCanvasPanel;

    private void InitializeCanvasPanel()
    {
        CanvasHeaderIcon.Content = ToolIcons.CreateActionIcon("canvas", 14);

        _canvasWidth = new StudioNumberStepper(800, 1, 100000) { Width = 98 };
        _canvasHeight = new StudioNumberStepper(600, 1, 100000) { Width = 98 };
        _canvasDpi = new StudioNumberStepper(96, 1, 1200) { Width = 98 };
        _canvasLinkRatio = new ToggleButton
        {
            // Same on/off look as a layer's eye: dimmed when the ratio is free, solid when it is locked.
            Classes = { "eye-toggle" },
            Content = ToolIcons.CreateActionIcon("link", 14),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        ToolTip.SetTip(_canvasLinkRatio, "Keep the width-to-height ratio");
        _canvasUnits = new ComboBox
        {
            ItemsSource = new[] { "Pixels", "Inches", "Centimeters" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = 11.5,
        };
        _canvasFill = new ComboBox
        {
            ItemsSource = new[] { "Secondary color", "Transparent", "White" },
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            FontSize = 11.5,
        };
        ToolTip.SetTip(_canvasFill, "Fills only the space added when the canvas grows. It does not change the existing image.");

        var anchorGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            VerticalAlignment = VerticalAlignment.Top,
        };
        for (int i = 0; i < 9; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Classes = { "anchor-cell" },
                Content = new TextBlock { Text = AnchorArrows[i], FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Margin = new Thickness(1),
            };
            ToolTip.SetTip(btn, $"Anchor: {AnchorNames[i]}. The image keeps this edge or corner when the size changes.");
            btn.Click += (_, _) => SelectCanvasAnchor(idx);
            Grid.SetRow(btn, i / 3);
            Grid.SetColumn(btn, i % 3);
            _canvasAnchorButtons[i] = btn;
            anchorGrid.Children.Add(btn);
        }
        SelectCanvasAnchor(0);

        // W [___] (link) H [___]
        var sizeRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,*") };
        AddCell(sizeRow, CanvasLabel("W"), 0);
        AddCell(sizeRow, _canvasWidth, 1);
        AddCell(sizeRow, _canvasLinkRatio, 2);
        AddCell(sizeRow, CanvasLabel("H"), 3);
        AddCell(sizeRow, _canvasHeight, 4);
        _canvasLinkRatio.Margin = new Thickness(2, 0);

        var resolutionRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,10,*") };
        AddCell(resolutionRow, CanvasLabel("DPI"), 0);
        AddCell(resolutionRow, _canvasDpi, 1);
        AddCell(resolutionRow, _canvasUnits, 3);

        var anchorRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,12,*") };
        AddCell(anchorRow, anchorGrid, 0);
        AddCell(anchorRow, new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = "FILL ADDED SPACE", Classes = { "caption" } },
                _canvasFill,
            },
        }, 2);

        CanvasBody.Children.Add(sizeRow);
        CanvasBody.Children.Add(resolutionRow);
        CanvasBody.Children.Add(anchorRow);

        _canvasWidth.ValueChanged += _ => OnCanvasSizeEdited(widthChanged: true);
        _canvasHeight.ValueChanged += _ => OnCanvasSizeEdited(widthChanged: false);
        _canvasDpi.ValueChanged += v =>
        {
            if (_syncingCanvasPanel || _active is null) return;
            _active.Document.Dpi = Math.Clamp(v, 1, 1200);
            OnDocumentEdited(_active);
            UpdateRulers();
        };
        // The fill is easy to mistake for a background setting, so say what it does when it is changed.
        _canvasFill.SelectionChanged += (_, _) =>
        {
            if (_syncingCanvasPanel || _canvasFill.SelectedItem is not string fill) return;
            StatusMessage.Text = $"New space will be {fill.ToLowerInvariant()} when the canvas grows. The current image is unchanged.";
        };
        _canvasUnits.SelectionChanged += (_, _) =>
        {
            if (_syncingCanvasPanel || _canvasUnits.SelectedItem is not string label) return;
            SetMeasurementUnit(label);
        };
        SyncCanvasPanel();
    }

    private static TextBlock CanvasLabel(string text) => new()
    {
        Text = text,
        Classes = { "caption" },
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(0, 0, 6, 0),
    };

    private static void AddCell(Grid grid, Control control, int column)
    {
        Grid.SetColumn(control, column);
        grid.Children.Add(control);
    }

    private void SelectCanvasAnchor(int index)
    {
        _canvasAnchor = index;
        for (int i = 0; i < 9; i++)
        {
            if (i == index)
            {
                if (!_canvasAnchorButtons[i].Classes.Contains("anchor-active")) _canvasAnchorButtons[i].Classes.Add("anchor-active");
            }
            else
            {
                _canvasAnchorButtons[i].Classes.Remove("anchor-active");
            }
        }
    }

    private void OnCanvasSizeEdited(bool widthChanged)
    {
        if (_syncingCanvasPanel || _active is null) return;
        var doc = _active.Document;
        if (_canvasLinkRatio.IsChecked == true && doc.Width > 0 && doc.Height > 0)
        {
            _syncingCanvasPanel = true;
            if (widthChanged) _canvasHeight.Value = Math.Max(1, Math.Round(_canvasWidth.Value * doc.Height / doc.Width));
            else _canvasWidth.Value = Math.Max(1, Math.Round(_canvasHeight.Value * doc.Width / doc.Height));
            _syncingCanvasPanel = false;
        }
        _canvasEditTarget = _active;
        _canvasEditTimer ??= CreateCanvasEditTimer();
        _canvasEditTimer.Stop();
        _canvasEditTimer.Start();
    }

    private DispatcherTimer CreateCanvasEditTimer()
    {
        var timer = new DispatcherTimer { Interval = CanvasEditDelay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            ApplyCanvasPanelSize();
        };
        return timer;
    }

    private void ApplyCanvasPanelSize()
    {
        if (_active is null || _active != _canvasEditTarget) return;
        _canvasEditTarget = null;
        int w = (int)Math.Round(_canvasWidth.Value), h = (int)Math.Round(_canvasHeight.Value);
        ColorBgra fill = _canvasFill.SelectedIndex switch { 1 => ColorBgra.Transparent, 2 => ColorBgra.White, _ => _secondary };
        ResizeCanvasTo(w, h, _canvasAnchor, fill);
        Canvas.ApplyPlacement();
    }

    /// <summary>
    /// Resize the canvas of the active document as one Canvas Size history step, keeping the image at
    /// <paramref name="anchorIndex"/> (0–8, reading order from top-left) and filling new space with <paramref name="fill"/>.
    /// </summary>
    private bool ResizeCanvasTo(int width, int height, int anchorIndex, ColorBgra fill)
    {
        if (_active is null) return false;
        var doc = _active.Document;
        width = Math.Clamp(width, 1, 100000);
        height = Math.Clamp(height, 1, 100000);
        if (width == doc.Width && height == doc.Height) return false;
        FinalizePendingTool();
        int ax = anchorIndex % 3, ay = anchorIndex / 3;
        int offsetX = ax switch { 0 => 0, 1 => (width - doc.Width) / 2, _ => width - doc.Width };
        int offsetY = ay switch { 0 => 0, 1 => (height - doc.Height) / 2, _ => height - doc.Height };
        var before = DocumentState.Capture(doc);
        doc.ResizeCanvas(width, height, offsetX, offsetY, fill);
        PushDocumentStateChange(HistoryNames.CanvasSize, before, _active);
        StatusMessage.Text = $"Canvas resized to {width} × {height} px.";
        return true;
    }

    /// <summary>Show the active document's size, resolution and units, unless the user is mid-edit.</summary>
    private void SyncCanvasPanel()
    {
        // UpdateStatus can run before the panel is built.
        if (_active is null || _canvasWidth is null) return;
        if (_canvasEditTimer?.IsEnabled == true)
        {
            if (_active == _canvasEditTarget) return; // Mid-edit on this image: keep what the user is typing.
            _canvasEditTimer.Stop();
            _canvasEditTarget = null;
        }
        var doc = _active.Document;
        _syncingCanvasPanel = true;
        _canvasWidth.Value = doc.Width;
        _canvasHeight.Value = doc.Height;
        _canvasDpi.Value = Math.Round(Math.Max(1, doc.Dpi));
        _canvasUnits.SelectedItem = SettingsMapper.UnitLabel(doc.Unit);
        _syncingCanvasPanel = false;
    }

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
}
