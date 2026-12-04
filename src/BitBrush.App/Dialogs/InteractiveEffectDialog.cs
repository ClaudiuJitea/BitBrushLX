using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BitBrush.App.Controls;
using BitBrush.App.Dialogs;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.Imaging;

namespace BitBrush.App.Dialogs;

/// <summary>
/// Shell for an <see cref="IInteractiveEffect"/>: the original tool palette on the left, its compact
/// toolbar on top, and a paintable picture canvas. All the behaviour lives in the effect's session; the
/// dialog only routes pointer events, paints dirty rectangles and keeps brush-mesh undo history.
/// </summary>
public sealed class InteractiveEffectDialog : Window
{
    private readonly ToolEffectLayout _layout;
    private readonly Surface _source;
    private readonly IInteractiveEffectSession _session;
    private readonly EffectConfig _config;
    private readonly Surface _preview;
    private readonly WriteableBitmap _bitmap;
    private readonly ToolEffectCanvas _canvas;
    private readonly TextBox _sizeBox = new();
    private readonly TextBlock _status;
    private readonly Button _undo;
    private readonly Button _redo;
    private readonly Button _zoomLabel;
    private TextBlock? _zoomText;
    private readonly List<(Button Button, string ModeId)> _paletteButtons = new();
    private readonly DispatcherTimer _holdTimer;
    private readonly Dictionary<string, Bitmap> _iconCache = new();
    private Surface? _result;
    private bool _closed;
    private bool _syncingSize;

    public InteractiveEffectDialog(IInteractiveEffect effect, Surface source, SelectionMask? selection)
    {
        _layout = effect.Interaction;
        _source = source;
        _config = EffectRegistry.CreateConfig(effect);
        _session = effect.CreateSession(source);
        _session.Configure(_config);

        Title = string.IsNullOrWhiteSpace(_layout.Title) ? effect.Name : _layout.Title;
        Dlg.InitModal(this, 1040, autoHeight: false);
        Height = 720;
        MinWidth = 760;
        MinHeight = 540;
        CanResize = true;
        if (_layout.WindowIconPng is { } iconPng && TryBitmap(iconPng) is { } windowIcon)
        {
            Icon = new WindowIcon(windowIcon);
        }

        _preview = new Surface(source.Width, source.Height);
        _session.Render(_preview, _preview.Bounds, showFrozenTint: true);
        _bitmap = BitmapHelper.ToWriteableBitmap(_preview);
        _canvas = new ToolEffectCanvas();
        _canvas.SetImage(_bitmap, source.Width, source.Height);
        _canvas.SetSelection(selection);
        _canvas.BrushSize = _layout.Size is { } sizeSetting ? _config.GetInt(sizeSetting.PropertyName) : 0;
        _canvas.AllowRightButton = _layout.UsesRightButton;
        _canvas.ImagePointerDown += OnCanvasDown;
        _canvas.ImagePointerMove += OnCanvasMove;
        _canvas.ImagePointerUp += OnCanvasUp;
        _canvas.ZoomChanged += zoom =>
        {
            if (_zoomText is not null) _zoomText.Text = FormatZoom(zoom);
            if (Math.Abs(_session.ViewScale - zoom) > 1e-9)
            {
                _session.ViewScale = zoom;
                if (_session.RedrawOnConfigure) Refresh(_preview.Bounds);
            }
        };

        _status = new TextBlock
        {
            FontSize = 11,
            Opacity = 0.66,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 12, 0),
        };

        _holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(10, _layout.HoldIntervalMs)) };
        _holdTimer.Tick += (_, _) =>
        {
            if (_closed) return;
            Refresh(_session.PointerHold());
        };

        var toolbar = BuildToolbar(out _undo, out _redo, out _zoomLabel);
        var palette = BuildPalette();
        // Tools with a single brush (Twist, Splatter, Grid Warp) have no palette column at all.
        bool showPalette = _layout.Modes.Count > 1 || _layout.SupportsStateFiles;
        palette.IsVisible = showPalette;
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions(showPalette ? "46,*" : "0,*") };
        Grid.SetColumn(palette, 0);
        Grid.SetColumn(_canvas, 1);
        body.Children.Add(palette);
        body.Children.Add(_canvas);

        var rightButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
                Dlg.MakeButton("OK", Apply, primary: true),
            },
        };
        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        Grid.SetColumn(_status, 0);
        Grid.SetColumn(rightButtons, 1);
        footerGrid.Children.Add(_status);
        footerGrid.Children.Add(rightButtons);
        var footer = new Border { Classes = { "dialog-footer" }, Child = footerGrid };

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(toolbar);
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;

        Opened += (_, _) =>
        {
            _canvas.CenterAtActualSize();
            SelectMode(_layout.Modes.Count > 0 ? _layout.Modes[0].Id : string.Empty, updateClass: true);
            UpdateHistoryButtons();
            Status(IdleHint);
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _holdTimer.Stop();
            _session.Dispose();
            foreach (var bitmap in _iconCache.Values) bitmap.Dispose();
            _iconCache.Clear();
            _bitmap.Dispose();
            _preview.Dispose();
        };
        KeyDown += OnKeyDown;
        KeyUp += OnKeyUp;
    }

    /// <summary>Full-resolution warped picture for the caller, or null when the dialog was cancelled.</summary>
    public Surface? TakeResult()
    {
        var result = _result;
        _result = null;
        return result;
    }

    private void Apply()
    {
        _session.PointerUp();
        _holdTimer.Stop();
        var result = new Surface(_source.Width, _source.Height);
        _session.Render(result, result.Bounds, showFrozenTint: false);
        _result = result;
        Close(true);
    }

    private void OnCanvasDown(int x, int y)
    {
        Refresh(_layout.UsesRightButton ? _session.PointerDown(x, y, _canvas.LastPressWasRight) : _session.PointerDown(x, y));
        _holdTimer.Start();
        UpdateHistoryButtons();
    }

    private void OnCanvasMove(int x, int y)
    {
        Refresh(_session.PointerMove(x, y));
    }

    private void OnCanvasUp()
    {
        _session.PointerUp();
        _holdTimer.Stop();
        UpdateHistoryButtons();
        Status(IdleHint);
    }

    private string IdleHint => !string.IsNullOrWhiteSpace(_layout.Hint)
        ? _layout.Hint
        : "Drag on the picture. Hold the button still to keep the tool working; [ and ] change the brush size.";

    private void Refresh(RectI dirty)
    {
        if (_closed || dirty.IsEmpty) return;
        dirty = dirty.Intersect(_preview.Bounds);
        if (dirty.IsEmpty) return;
        _session.Render(_preview, dirty, showFrozenTint: true);
        BitmapHelper.CopyInto(_bitmap, _preview, dirty);
        _canvas.NotifyImageChanged(dirty);
    }

    private void UpdateHistoryButtons()
    {
        _undo.IsEnabled = _session.CanUndo;
        _redo.IsEnabled = _session.CanRedo;
    }

    private void Status(string text) => _status.Text = text;

    private void Undo()
    {
        if (!_session.CanUndo) return;
        Refresh(_session.Undo());
        UpdateHistoryButtons();
    }

    private void Redo()
    {
        if (!_session.CanRedo) return;
        Refresh(_session.Redo());
        UpdateHistoryButtons();
    }

    private void SelectMode(string modeId, bool updateClass)
    {
        if (string.IsNullOrEmpty(modeId)) return;
        _session.ModeId = modeId;
        if (!updateClass) return;
        foreach (var (button, id) in _paletteButtons)
        {
            SetClass(button, "active", string.Equals(id, modeId, StringComparison.Ordinal));
        }
    }

    private static void SetClass(Control control, string name, bool active)
    {
        if (active)
        {
            if (!control.Classes.Contains(name)) control.Classes.Add(name);
        }
        else
        {
            control.Classes.Remove(name);
        }
    }

    private Control BuildToolbar(out Button undo, out Button redo, out Button zoomLabel)
    {
        var row = new ToolbarRow();

        if (_layout.Size is { } size)
        {
            row.Children.Add(Group(Label(size.Label),
                ToolbarButton("minus", "Decrease brush size", () => AddToSize(-1)),
                BuildSizeField(size),
                ToolbarButton("add", "Increase brush size", () => AddToSize(+1))));
        }

        foreach (var number in _layout.Numbers)
        {
            var box = new TextBox
            {
                Text = _config.GetInt(number.PropertyName).ToString(CultureInfo.InvariantCulture),
                Width = 44,
                MinWidth = 44,
                Height = 26,
                MinHeight = 26,
                FontSize = 12,
                FontFamily = new FontFamily("monospace"),
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(2, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            var setting = number;
            void SetNumber(int value)
            {
                value = Math.Clamp(value, setting.Minimum, setting.Maximum);
                box.Text = value.ToString(CultureInfo.InvariantCulture);
                if (_config.GetInt(setting.PropertyName) == value) return;
                _config[setting.PropertyName] = value;
                ApplyConfig();
            }
            box.LostFocus += (_, _) => SetNumber(int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : _config.GetInt(setting.PropertyName));
            box.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                SetNumber(int.TryParse(box.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : _config.GetInt(setting.PropertyName));
                e.Handled = true;
            };
            DragScrub.Attach(box, () => _config.GetInt(setting.PropertyName), v => SetNumber((int)Math.Round(v)), 1);
            row.Children.Add(Group(row.Children.Count > 0 ? Divider() : null, Label(number.Label),
                ToolbarButton(setting.DecreaseIconId ?? "minus", setting.DecreaseTip, () => SetNumber(_config.GetInt(setting.PropertyName) - 1)),
                box,
                ToolbarButton(setting.IncreaseIconId ?? "add", setting.IncreaseTip, () => SetNumber(_config.GetInt(setting.PropertyName) + 1))));
        }

        foreach (var setting in _layout.Percentages)
        {
            var bar = new PercentBar(_config.GetDouble(setting.PropertyName))
            {
                Minimum = setting.Minimum,
                Width = 120,
                Height = 20,
                VerticalAlignment = VerticalAlignment.Center,
            };
            bar.Value = Math.Clamp(bar.Value, setting.Minimum, 1);
            string property = setting.PropertyName;
            bar.ValueChanged += value =>
            {
                _config[property] = value;
                ApplyConfig();
            };
            row.Children.Add(Group(row.Children.Count > 0 ? Divider() : null, Label(setting.Label), bar));
        }

        foreach (var toggle in _layout.Toggles)
        {
            var check = new CheckBox
            {
                Content = toggle.Label,
                IsChecked = _config.GetBool(toggle.PropertyName),
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
            };
            string property = toggle.PropertyName;
            check.IsCheckedChanged += (_, _) =>
            {
                _config[property] = check.IsChecked == true;
                ApplyConfig();
            };
            row.Children.Add(Group(row.Children.Count > 0 ? Divider() : null, check));
        }

        foreach (var colorSetting in _layout.Colors)
        {
            row.Children.Add(Group(row.Children.Count > 0 ? Divider() : null, Label(colorSetting.Label), ColorSwatchButton(colorSetting)));
        }

        undo = ToolbarButton("undo", "Undo", Undo);
        redo = ToolbarButton("redo", "Redo", Redo);
        undo.IsEnabled = false;
        redo.IsEnabled = false;
        row.Children.Add(Group(Divider(), undo, redo));

        var zoomOut = ToolbarButton("zoom-out", "Zoom out", () => _canvas.ZoomOut());
        var zoomIn = ToolbarButton("zoom-in", "Zoom in", () => _canvas.ZoomIn());
        _zoomText = new TextBlock
        {
            Text = "100%",
            FontSize = 11.5,
            FontFamily = new FontFamily("monospace"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var zoomButton = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    _zoomText,
                    new Avalonia.Controls.Shapes.Path
                    {
                        Data = Geometry.Parse("M0,0 L3,3 L6,0"),
                        Stroke = Res("StudioTextMuted") as IBrush ?? Brushes.Gray,
                        StrokeThickness = 1.3,
                        VerticalAlignment = VerticalAlignment.Center,
                    },
                },
            },
            Height = 26,
            MinHeight = 26,
            MinWidth = 72,
            Padding = new Thickness(8, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
        };
        zoomLabel = zoomButton;
        ToolTip.SetTip(zoomButton, "Zoom");
        var zoomFlyout = DropDownFlyout();
        foreach (double factor in ToolEffectCanvas.ZoomFactors)
        {
            var item = new MenuItem { Header = FormatZoom(factor) };
            item.Click += (_, _) => _canvas.SetZoom(factor);
            zoomFlyout.Items.Add(item);
        }
        zoomButton.Click += (_, _) => zoomFlyout.ShowAt(zoomButton);
        row.Children.Add(Group(Divider(), zoomOut, zoomButton, zoomIn));

        return new Border
        {
            Background = Res("StudioBg2") as IBrush,
            BorderBrush = Res("StudioBorder") as IBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(10, 7),
            Child = row,
        };
    }

    private Control BuildSizeField(ToolEffectSizeSetting size)
    {
        // One pill holds the value and its chevron, like a combo box, and the preset list
        // drops from the pill's left edge rather than from the 16px arrow.
        var pill = new Border
        {
            Classes = { "studio-pill" },
            Width = 66,
            Height = 26,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var dropdown = new Button
        {
            Classes = { "stepper-btn" },
            Width = 20,
            MinWidth = 20,
            Height = 24,
            MinHeight = 24,
            Content = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse("M0,0 L4,4 L8,0"),
                Stroke = Res("StudioTextMuted") as IBrush ?? Brushes.Gray,
                StrokeThickness = 1.4,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
            },
        };
        ToolTip.SetTip(dropdown, "Brush size presets");
        var flyout = DropDownFlyout();
        foreach (int preset in size.Presets)
        {
            var item = new MenuItem { Header = preset.ToString(CultureInfo.InvariantCulture) };
            item.Click += (_, _) => SetSizeText(preset);
            flyout.Items.Add(item);
        }
        dropdown.Click += (_, _) => flyout.ShowAt(pill);

        _sizeBox.Classes.Add("stepper-input");
        _sizeBox.Text = _config.GetInt(size.PropertyName).ToString(CultureInfo.InvariantCulture);
        _sizeBox.FontSize = 12;
        _sizeBox.FontFamily = new FontFamily("monospace");
        _sizeBox.TextAlignment = TextAlignment.Center;
        _sizeBox.VerticalAlignment = VerticalAlignment.Center;
        _sizeBox.VerticalContentAlignment = VerticalAlignment.Center;
        _sizeBox.TextChanged += (_, _) => SizeTextChanged();
        _sizeBox.LostFocus += (_, _) => CommitSizeText();
        _sizeBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitSizeText();
                e.Handled = true;
            }
        };
        DragScrub.Attach(_sizeBox, () => _config.GetInt(size.PropertyName), v => SetSizeText(Math.Clamp((int)Math.Round(v), 2, 1500)), 1);

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,20") };
        Grid.SetColumn(_sizeBox, 0);
        Grid.SetColumn(dropdown, 1);
        grid.Children.Add(_sizeBox);
        grid.Children.Add(dropdown);
        pill.Child = grid;
        return pill;
    }

    /// <summary>A menu that drops below its anchor, left edges aligned, and scrolls past a fixed height.</summary>
    private static MenuFlyout DropDownFlyout()
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        flyout.FlyoutPresenterClasses.Add("dropdown-list");
        return flyout;
    }

    private Control BuildPalette()
    {
        var stack = new StackPanel { Spacing = 3, Margin = new Thickness(0, 6) };
        // A tool with a single mode has nothing to pick, so it gets no mode buttons.
        foreach (var mode in _layout.Modes.Count > 1 ? _layout.Modes : Array.Empty<ToolEffectMode>())
        {
            var button = new Button
            {
                Classes = { "palette-tool" },
                Width = 34,
                Height = 34,
                MinWidth = 34,
                MinHeight = 34,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = (mode.IconId is { } iconId ? ToolIcons.CreateToolIcon(iconId, 19) : null) ?? IconView(mode.IconPng) ?? (Control)new TextBlock
                {
                    Text = mode.Name.Length > 0 ? mode.Name[..1] : "?",
                    FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            ToolTip.SetTip(button, mode.Name);
            Avalonia.Automation.AutomationProperties.SetName(button, mode.Name);
            string id = mode.Id;
            button.Click += (_, _) => SelectMode(id, updateClass: true);
            _paletteButtons.Add((button, id));
            stack.Children.Add(button);
        }

        if (_layout.SupportsStateFiles)
        {
            stack.Children.Add(new Border
            {
                Height = 1,
                Margin = new Thickness(4, 6),
                Background = Res("StudioBorder") as IBrush,
            });
            stack.Children.Add(PaletteAction("open", "Load " + _layout.StateFileDescription.ToLowerInvariant(), async () => await LoadStateAsync()));
            stack.Children.Add(PaletteAction("save", "Save " + _layout.StateFileDescription.ToLowerInvariant(), async () => await SaveStateAsync()));
        }

        var scroller = new ScrollViewer
        {
            Content = stack,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };
        return new Border
        {
            Background = Res("StudioBg2") as IBrush,
            BorderBrush = Res("StudioBorder") as IBrush,
            BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(6, 0),
            Child = scroller,
        };
    }

    private Button PaletteAction(string iconId, string tip, Func<Task> action)
    {
        var button = new Button
        {
            Classes = { "palette-tool" },
            Width = 34,
            Height = 34,
            MinWidth = 34,
            MinHeight = 34,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = ToolIcons.CreateActionIcon(iconId, 17),
        };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        button.Click += async (_, _) => await action();
        return button;
    }

    private Button ToolbarButton(string iconId, string tip, Action action)
    {
        var button = new Button
        {
            Classes = { "icon-btn" },
            Width = 26,
            Height = 26,
            MinWidth = 26,
            MinHeight = 26,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = ToolIcons.CreateActionIcon(iconId, 15),
        };
        ToolTip.SetTip(button, tip);
        Avalonia.Automation.AutomationProperties.SetName(button, tip);
        button.Click += (_, _) => action();
        return button;
    }

    private Button ColorSwatchButton(ToolEffectColorSetting setting)
    {
        var color = _config.GetColor(setting.PropertyName);
        var swatch = new Border
        {
            Width = 34,
            Height = 16,
            CornerRadius = new CornerRadius(3),
            BorderThickness = new Thickness(1),
            BorderBrush = Res("StudioBorderStrong") as IBrush,
            Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
        };
        var button = new Button
        {
            Height = 26,
            MinHeight = 26,
            Padding = new Thickness(5, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = swatch,
        };
        ToolTip.SetTip(button, setting.Label.TrimEnd(':'));
        button.Click += async (_, _) =>
        {
            var dialog = new ColorPickerDialog(_config.GetColor(setting.PropertyName));
            if (!await dialog.ShowDialog<bool>(this)) return;
            var picked = dialog.SelectedColor;
            swatch.Background = new SolidColorBrush(Color.FromArgb(picked.A, picked.R, picked.G, picked.B));
            _config[setting.PropertyName] = picked;
            ApplyConfig();
        };
        return button;
    }

    private static TextBlock Label(string text) => new()
    {
        Text = text,
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(2, 0, 0, 0),
    };

    private Control Divider() => new Border
    {
        Width = 1,
        Height = 20,
        Margin = new Thickness(4, 0),
        Background = Res("StudioBorderStrong") as IBrush,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private Control? IconView(byte[]? png, double size = 16)
    {
        if (png is null) return null;
        var bitmap = TryBitmap(png);
        if (bitmap is null) return null;
        return new Image
        {
            Source = bitmap,
            Width = size,
            Height = size,
            Stretch = Stretch.Uniform,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
    }

    private Bitmap? TryBitmap(byte[] png)
    {
        string key = Convert.ToBase64String(png);
        if (_iconCache.TryGetValue(key, out var cached)) return cached;
        try
        {
            using var stream = new MemoryStream(png);
            var bitmap = new Bitmap(stream);
            _iconCache[key] = bitmap;
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private void SizeTextChanged()
    {
        if (_syncingSize) return;
        if (!int.TryParse(_sizeBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)) return;
        if (value < 2 || value > 1500) return;
        ApplySize(value);
    }

    private void CommitSizeText()
    {
        int value = int.TryParse(_sizeBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed)
            ? Math.Clamp(parsed, 2, 1500)
            : _layout.Size is { } size ? _config.GetInt(size.PropertyName) : 0;
        SetSizeText(value);
    }

    private void SetSizeText(int value)
    {
        _syncingSize = true;
        _sizeBox.Text = value.ToString(CultureInfo.InvariantCulture);
        _syncingSize = false;
        ApplySize(value);
    }

    private void ApplySize(int value)
    {
        if (_layout.Size is not { } size) return;
        _config[size.PropertyName] = value;
        _canvas.BrushSize = value;
        ApplyConfig();
    }

    private void AddToSize(int delta)
    {
        if (_layout.Size is not { } size) return;
        int current = _config.GetInt(size.PropertyName);
        SetSizeText(Math.Clamp(current + delta, 2, 1500));
    }

    private void ApplyConfig()
    {
        _session.Configure(new EffectConfig(_config));
        if (_session.RedrawOnConfigure) Refresh(_preview.Bounds);
    }

    private async Task LoadStateAsync()
    {
        if (!_layout.SupportsStateFiles) return;
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Load " + _layout.StateFileDescription.ToLowerInvariant(),
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType(_layout.StateFileDescription)
                {
                    Patterns = new[] { "*." + _layout.StateFileExtension },
                },
            },
        });
        if (files.Count == 0) return;
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(files[0].Path.LocalPath);
            Refresh(_session.LoadState(bytes));
            UpdateHistoryButtons();
            Status($"Loaded {Path.GetFileName(files[0].Path.LocalPath)}.");
        }
        catch (Exception ex)
        {
            Status($"Could not load the file: {ex.Message}");
        }
    }

    private async Task SaveStateAsync()
    {
        if (!_layout.SupportsStateFiles) return;
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save " + _layout.StateFileDescription.ToLowerInvariant(),
            SuggestedFileName = _layout.StateFileDefaultName + "." + _layout.StateFileExtension,
            DefaultExtension = _layout.StateFileExtension,
            FileTypeChoices = new[]
            {
                new FilePickerFileType(_layout.StateFileDescription)
                {
                    Patterns = new[] { "*." + _layout.StateFileExtension },
                },
            },
            ShowOverwritePrompt = true,
        });
        if (file is null) return;
        try
        {
            await File.WriteAllBytesAsync(file.Path.LocalPath, _session.SaveState());
            Status($"Saved {Path.GetFileName(file.Path.LocalPath)}.");
        }
        catch (Exception ex)
        {
            Status($"Could not save the file: {ex.Message}");
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        bool typing = FocusManager?.GetFocusedElement() is TextBox;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            switch (e.Key)
            {
                case Key.Z:
                    Undo();
                    e.Handled = true;
                    return;
                case Key.Y:
                    Redo();
                    e.Handled = true;
                    return;
                case Key.OemOpenBrackets:
                    AddToSize(-5);
                    e.Handled = true;
                    return;
                case Key.OemCloseBrackets:
                    AddToSize(+5);
                    e.Handled = true;
                    return;
            }
        }
        if (!typing)
        {
            if (e.Key == Key.OemOpenBrackets || e.Key == Key.Subtract)
            {
                AddToSize(-1);
                e.Handled = true;
            }
            else if (e.Key == Key.OemCloseBrackets || e.Key == Key.Add)
            {
                AddToSize(+1);
                e.Handled = true;
            }
        }
        if (e.Key == Key.Space) _canvas.SpacePan = true;
    }

    private void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space) _canvas.SpacePan = false;
    }

    private static string FormatZoom(double zoom) => (zoom * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%";

    /// <summary>
    /// A theme resource for the active theme. The window is not attached to the theme yet while its controls are
    /// built, so the lookup goes through the application's theme variant rather than the window's own.
    /// </summary>
    private object? Res(string key)
    {
        var app = Application.Current;
        if (app is not null && app.TryFindResource(key, app.ActualThemeVariant, out var value)) return value;
        return this.FindResource(key);
    }

    /// <summary>One toolbar setting (label + control): the toolbar wraps between settings, never inside one.</summary>
    private static StackPanel Group(params Control?[] children)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
        foreach (var child in children)
        {
            if (child is null) continue;
            child.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(child);
        }
        return panel;
    }
}

/// <summary>Toolbar strip that wraps onto a second line when the window is too narrow for every setting.</summary>
internal sealed class ToolbarRow : WrapPanel
{
    public ToolbarRow()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
        {
            if (child is Layoutable layoutable) layoutable.Margin = new Thickness(0, 2, 6, 2);
        }
        return base.MeasureOverride(availableSize);
    }
}

/// <summary>
/// A compact percentage bar standing in for the original tools' SliderControl: a filled left portion with the
/// value printed over it, drawn with the studio theme's well, accent and border brushes.
/// </summary>
public sealed class PercentBar : Control
{
    private double _value;
    private bool _dragging;

    public PercentBar(double value)
    {
        _value = Math.Clamp(value, 0, 1);
        VerticalAlignment = VerticalAlignment.Center;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public double Minimum { get; set; }

    public double Value
    {
        get => _value;
        set
        {
            double next = Math.Clamp(value, Minimum, 1);
            if (Math.Abs(next - _value) < 1e-9) return;
            _value = next;
            InvalidateVisual();
            ValueChanged?.Invoke(_value);
        }
    }

    public event Action<double>? ValueChanged;

    private IBrush Res(string key, IBrush fallback)
        => this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = new Rect(Bounds.Size);
        context.DrawRectangle(Res("StudioBg0", Brushes.Black), null, rect, 4, 4);
        if (_value > 0)
        {
            using (context.PushClip(new RoundedRect(rect, 4)))
                context.DrawRectangle(Res("StudioAccentBrush", Brushes.DodgerBlue), null, new Rect(0, 0, rect.Width * _value, rect.Height));
        }
        context.DrawRectangle(null, new Pen(Res("StudioBorderStrong", Brushes.Gray), 1), rect.Deflate(0.5), 4, 4);
        var text = new FormattedText(
            (int)Math.Round(_value * 100) + "%",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Inter", FontStyle.Normal, FontWeight.SemiBold),
            10,
            _value > 0.18 ? Brushes.White : Res("StudioText", Brushes.White));
        context.DrawText(text, new Point(6, Math.Max(1, (Bounds.Height - text.Height) / 2)));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        SetFromX(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        SetFromX(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        SetFromX(e.GetPosition(this).X);
        e.Handled = true;
    }

    private void SetFromX(double x)
    {
        if (Bounds.Width <= 0) return;
        Value = Math.Clamp(x / Bounds.Width, Minimum, 1);
    }
}
