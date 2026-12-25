using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BitBrush.App.Controls;
using BitBrush.App.Services;
using BitBrush.Core;

namespace BitBrush.App.Dialogs;

internal static class Dlg
{
    public static void InitModal(Window w, double width, bool autoHeight = true, bool focusFirstField = true)
    {
        w.Classes.Add("studio-modal");
        w.Width = width;
        w.CanResize = false;
        w.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (BrandIconService.WindowIcon is { } windowIcon) w.Icon = windowIcon;
        if (autoHeight) w.SizeToContent = SizeToContent.Height;
        if (focusFirstField) w.Opened += (_, _) => FocusFirstField(w);
    }

    /// <summary>Put the keyboard into the first text field, ready to type over it, or else on the default button.</summary>
    private static void FocusFirstField(Window w)
    {
        var controls = w.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.IsEffectivelyEnabled).ToList();
        if (controls.OfType<TextBox>().FirstOrDefault(t => !t.IsReadOnly) is { } field)
        {
            field.Focus();
            field.SelectAll();
        }
        else controls.OfType<Button>().FirstOrDefault(b => b.IsDefault)?.Focus();
    }

    public static Button MakeButton(string text, Action click, bool primary = false, bool isCancel = false)
    {
        var button = new Button
        {
            Content = text,
            Classes = { "dialog-btn" },
            IsDefault = primary,
            IsCancel = isCancel,
        };
        if (primary) button.Classes.Add("accent");
        button.Click += (_, _) => click();
        return button;
    }

    public static StudioNumberStepper Stepper(double value, double min, double max, double increment = 1, double width = 148)
        => new(value, min, max, increment, increment < 0.1 ? "0.00" : increment < 1 ? "0.0" : "0")
        {
            Width = width,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

    public static Control FormRow(string label, Control control, double labelWidth = 140)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions($"{labelWidth},*"), MinHeight = 28 };
        var tb = new TextBlock
        {
            Text = label,
            FontSize = 12,
            Opacity = 0.82,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(tb, 0);
        Grid.SetColumn(control, 1);
        grid.Children.Add(tb);
        grid.Children.Add(control);
        return grid;
    }

    public static Control SliderRow(string label, double value, double min, double max, double step, string format,
        out StudioTrackSlider slider, out TextBlock readout, double labelWidth = 140)
    {
        slider = new StudioTrackSlider(value, min, max, step)
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Width = double.NaN,
        };
        readout = new TextBlock
        {
            Text = value.ToString(format, CultureInfo.InvariantCulture),
            FontSize = 11.5,
            FontFamily = new FontFamily("monospace"),
            Width = 44,
            TextAlignment = TextAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.88,
        };
        var r = readout;
        slider.ValueChanged += v => r.Text = v.ToString(format, CultureInfo.InvariantCulture);

        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        Grid.SetColumn(slider, 0);
        Grid.SetColumn(readout, 2);
        row.Children.Add(slider);
        row.Children.Add(readout);
        return FormRow(label, row, labelWidth);
    }

    public static Border Card(params Control[] rows)
    {
        var stack = new StackPanel { Spacing = 8 };
        foreach (var r in rows) stack.Children.Add(r);
        return new Border
        {
            Classes = { "dialog-card" },
            Child = stack,
        };
    }

    public static StackPanel Section(string title, params Control[] rows) => new()
    {
        Spacing = 4,
        Children =
        {
            new TextBlock { Text = title.ToUpperInvariant(), Classes = { "dialog-section" } },
            Card(rows),
        },
    };

    /// <summary>A dialog with something at the left of the button row. Not an overload of Shell: the first button would bind to it.</summary>
    public static Control ShellWithLeftFooter(Control body, Control? leftFooter, params Control[] rightButtons)
    {
        var right = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        foreach (var b in rightButtons) right.Children.Add(b);

        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        if (leftFooter is not null)
        {
            Grid.SetColumn(leftFooter, 0);
            footerGrid.Children.Add(leftFooter);
        }
        Grid.SetColumn(right, 2);
        footerGrid.Children.Add(right);

        var footer = new Border
        {
            Classes = { "dialog-footer" },
            Child = footerGrid,
        };

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        if (body is Border bdr)
        {
            bdr.Padding = new Thickness(18, 16);
            root.Children.Add(bdr);
        }
        else
        {
            root.Children.Add(new Border { Padding = new Thickness(18, 16), Child = body });
        }
        return root;
    }

    public static Control Shell(Control body, params Control[] rightButtons) => ShellWithLeftFooter(body, null, rightButtons);
}

public sealed class NewImageDialog : Window
{
    private readonly StudioNumberStepper _width;
    private readonly StudioNumberStepper _height;
    private readonly StudioNumberStepper _dpi;
    private readonly ComboBox _unit;
    private readonly ComboBox _background;

    public NewImageDialog()
    {
        Title = "New Image";
        Dlg.InitModal(this, 410);
        // Starts from the defaults in Settings > New image.
        var settings = App.Settings;
        _width = Dlg.Stepper(Math.Clamp(settings.NewImageWidth, 1, 100000), 1, 100000);
        _height = Dlg.Stepper(Math.Clamp(settings.NewImageHeight, 1, 100000), 1, 100000);
        _dpi = Dlg.Stepper(Math.Clamp(settings.NewImageDpi, 1, 1200), 1, 1200);
        _unit = new ComboBox
        {
            ItemsSource = new[] { "Pixels", "Inches", "Centimeters" },
            SelectedIndex = (int)Services.SettingsMapper.ParseUnit(App.Settings.Units),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _background = new ComboBox { ItemsSource = Services.SettingsMapper.BackgroundLabels, SelectedIndex = Services.SettingsMapper.BackgroundIndex(settings.NewImageBackground), HorizontalAlignment = HorizontalAlignment.Stretch };

        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Section("Dimensions",
                    Dlg.FormRow("Width (px)", _width),
                    Dlg.FormRow("Height (px)", _height),
                    Dlg.FormRow("Resolution (DPI)", _dpi),
                    Dlg.FormRow("Units", _unit)),
                Dlg.Section("Canvas",
                    Dlg.FormRow("Background", _background)),
            },
        };
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("Create", () => Close(true), primary: true));
    }

    public int ImageWidth => (int)_width.Value;
    public int ImageHeight => (int)_height.Value;
    public double Dpi => _dpi.Value;
    public MeasurementUnit Unit => _unit.SelectedIndex switch { 1 => MeasurementUnit.Inch, 2 => MeasurementUnit.Centimeter, _ => MeasurementUnit.Pixel };
    public int BackgroundIndex => _background.SelectedIndex;
}

public sealed class ResizeDialog : Window
{
    private readonly StudioNumberStepper _width;
    private readonly StudioNumberStepper _height;
    private readonly StudioNumberStepper _percent;
    private readonly CheckBox _aspect;
    private readonly CheckBox _gamma;
    private readonly ComboBox _mode;
    private readonly ComboBox _resampling;
    private readonly int _originalWidth;
    private readonly int _originalHeight;
    private bool _updating;

    public ResizeDialog(int width, int height, ResamplingAlgorithm current)
    {
        _originalWidth = width;
        _originalHeight = height;
        Title = "Resize Image";
        Dlg.InitModal(this, 450);

        _width = Dlg.Stepper(width, 1, 100000);
        _height = Dlg.Stepper(height, 1, 100000);
        _percent = Dlg.Stepper(100, 1, 10000);
        _aspect = new CheckBox { Content = "Maintain aspect ratio", IsChecked = true, FontSize = 12 };
        _gamma = new CheckBox { Content = "Use gamma correction", IsChecked = false, FontSize = 12 };
        _mode = new ComboBox { ItemsSource = new[] { "By absolute size", "By percentage" }, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        _resampling = new ComboBox
        {
            ItemsSource = Services.SettingsMapper.ResamplingChoices.Select(c => c.Label).ToArray(),
            SelectedIndex = Services.SettingsMapper.ResamplingIndex(current),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Section("Dimensions",
                    Dlg.FormRow("Mode", _mode),
                    Dlg.FormRow("Width (px)", _width),
                    Dlg.FormRow("Height (px)", _height),
                    Dlg.FormRow("Scale (%)", _percent),
                    _aspect),
                Dlg.Section("Quality",
                    Dlg.FormRow("Resampling", _resampling),
                    _gamma),
            },
        };
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("Resize", () => Close(true), primary: true));

        _width.ValueChanged += _ => SyncFromWidth();
        _height.ValueChanged += _ => SyncFromHeight();
        _percent.ValueChanged += _ => SyncFromPercent();
        _mode.SelectionChanged += (_, _) =>
        {
            bool pct = _mode.SelectedIndex == 1;
            _percent.IsEnabled = pct;
            _percent.Opacity = pct ? 1.0 : 0.45;
            _width.IsEnabled = !pct;
            _width.Opacity = pct ? 0.45 : 1.0;
            _height.IsEnabled = !pct;
            _height.Opacity = pct ? 0.45 : 1.0;
        };
        _percent.IsEnabled = false;
        _percent.Opacity = 0.45;
    }

    private void SyncFromWidth()
    {
        if (_updating || _aspect.IsChecked != true) return;
        _updating = true;
        _height.Value = Math.Max(1, Math.Round(_width.Value * _originalHeight / _originalWidth));
        _updating = false;
    }

    private void SyncFromHeight()
    {
        if (_updating || _aspect.IsChecked != true) return;
        _updating = true;
        _width.Value = Math.Max(1, Math.Round(_height.Value * _originalWidth / _originalHeight));
        _updating = false;
    }

    private void SyncFromPercent()
    {
        if (_updating) return;
        _updating = true;
        double p = _percent.Value / 100.0;
        _width.Value = Math.Max(1, Math.Round(_originalWidth * p));
        _height.Value = Math.Max(1, Math.Round(_originalHeight * p));
        _updating = false;
    }

    public int NewWidth => _mode.SelectedIndex == 1
        ? Math.Max(1, (int)Math.Round(_originalWidth * _percent.Value / 100.0))
        : (int)_width.Value;
    public int NewHeight => _mode.SelectedIndex == 1
        ? Math.Max(1, (int)Math.Round(_originalHeight * _percent.Value / 100.0))
        : (int)_height.Value;
    public bool GammaCorrect => _gamma.IsChecked == true;
    public ResamplingAlgorithm Algorithm => Services.SettingsMapper.ResamplingChoices[Math.Max(0, _resampling.SelectedIndex)].Algorithm;
}

public sealed class CanvasSizeDialog : Window
{
    private readonly StudioNumberStepper _width;
    private readonly StudioNumberStepper _height;
    private readonly ComboBox _fill;
    private readonly Button[] _anchorButtons = new Button[9];
    private int _anchorIndex = 4;

    public CanvasSizeDialog(int width, int height)
    {
        Title = "Canvas Size";
        Dlg.InitModal(this, 430);
        _width = Dlg.Stepper(width, 1, 100000);
        _height = Dlg.Stepper(height, 1, 100000);
        _fill = new ComboBox { ItemsSource = new[] { "White", "Transparent", "Secondary color" }, SelectedIndex = 2, HorizontalAlignment = HorizontalAlignment.Stretch };

        string[] arrows = { "↖", "↑", "↗", "←", "•", "→", "↙", "↓", "↘" };
        string[] names = { "Top-left", "Top", "Top-right", "Left", "Center", "Right", "Bottom-left", "Bottom", "Bottom-right" };
        var anchorGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        for (int i = 0; i < 9; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Classes = { "anchor-cell" },
                Content = new TextBlock { Text = arrows[i], FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                Margin = new Thickness(1.5),
            };
            ToolTip.SetTip(btn, names[i]);
            btn.Click += (_, _) => SelectAnchor(idx);
            Grid.SetRow(btn, i / 3);
            Grid.SetColumn(btn, i % 3);
            _anchorButtons[i] = btn;
            anchorGrid.Children.Add(btn);
        }
        SelectAnchor(4);

        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Section("New Canvas Dimensions",
                    Dlg.FormRow("Width (px)", _width),
                    Dlg.FormRow("Height (px)", _height)),
                Dlg.Section("Anchor & Fill",
                    Dlg.FormRow("Anchor position", anchorGrid),
                    Dlg.FormRow("Extended area fill", _fill)),
            },
        };
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("Apply", () => Close(true), primary: true));
    }

    private void SelectAnchor(int index)
    {
        _anchorIndex = index;
        for (int i = 0; i < 9; i++)
        {
            if (i == index)
            {
                if (!_anchorButtons[i].Classes.Contains("anchor-active"))
                    _anchorButtons[i].Classes.Add("anchor-active");
            }
            else
            {
                _anchorButtons[i].Classes.Remove("anchor-active");
            }
        }
    }

    public int NewWidth => (int)_width.Value;
    public int NewHeight => (int)_height.Value;
    public int AnchorIndex => _anchorIndex;
    public int FillIndex => _fill.SelectedIndex;
}

public sealed class LayerPropertiesDialog : Window
{
    private readonly TextBox _name;
    private readonly CheckBox _visible;
    private readonly CheckBox _locked;
    private readonly CheckBox _clipped;
    private readonly LayerBlendMode?[] _modes;
    private readonly StudioTrackSlider _opacity;
    private readonly ComboBox _blend;
    private readonly StudioNumberStepper _frameDelay;

    /// <param name="animation">Offer how long the layer is shown when the image is saved as an animation.</param>
    public LayerPropertiesDialog(ILayerItem item, bool animation = false)
    {
        var layer = item as Layer;
        Title = layer is null ? "Folder Properties" : "Layer Properties";
        Dlg.InitModal(this, 410);
        _name = new TextBox { Text = item.Name, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
        _visible = new CheckBox { Content = layer is null ? "Folder is visible" : "Layer is visible", IsChecked = item.Visible, FontSize = 12 };
        _locked = new CheckBox { Content = "Lock transparency: paint only on what is already there", IsChecked = layer?.LockTransparency == true, IsVisible = layer is not null, FontSize = 12 };
        _clipped = new CheckBox { Content = "Clip to the layer below: show only where that has pixels", IsChecked = layer?.Clipped == true, IsVisible = layer is not null, FontSize = 12 };
        _frameDelay = Dlg.Stepper(layer?.FrameDelay ?? 0, 0, 60000, 10);
        ToolTip.SetTip(_frameDelay, "How long the layer is shown as a frame of an animated GIF; 0 uses the time chosen when saving");
        var opacityRow = Dlg.SliderRow("Opacity", item.Opacity, 0, 255, 1, "0", out _opacity, out var opacityReadout, 110);
        opacityReadout.Text = $"{(int)Math.Round(item.Opacity * 100 / 255.0)}%";
        _opacity.ValueChanged += v =>
        {
            opacityReadout.Text = $"{(int)Math.Round(v * 100 / 255)}%";
            PreviewChanged?.Invoke();
        };
        _modes = BlendChoices(item);
        _blend = new ComboBox
        {
            ItemsSource = _modes.Select(BlendName).ToArray(),
            SelectedIndex = Array.IndexOf(_modes, layer is null ? ((LayerFolder)item).BlendMode : layer.BlendMode),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _blend.SelectionChanged += (_, _) => PreviewChanged?.Invoke();
        _visible.IsCheckedChanged += (_, _) => PreviewChanged?.Invoke();

        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Section("General",
                    Dlg.FormRow("Name", _name, 110),
                    _visible,
                    _locked,
                    _clipped),
                Dlg.Section("Compositing",
                    Dlg.FormRow("Blend mode", _blend, 110),
                    opacityRow),
            },
        };
        if (animation && layer is not null) body.Children.Add(Dlg.Section("Animation", Dlg.FormRow("Frame time (ms)", _frameDelay, 110)));
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("OK", () => Close(true), primary: true));
    }

    /// <summary>Raised whenever visibility, blend mode or opacity changes, so the canvas can preview it live.</summary>
    public event Action? PreviewChanged;

    /// <summary>A folder can also pass its layers through, which is null.</summary>
    internal static LayerBlendMode?[] BlendChoices(ILayerItem item)
    {
        var modes = Enum.GetValues<LayerBlendMode>().Select(m => (LayerBlendMode?)m);
        return (item is LayerFolder ? modes.Prepend(null) : modes).ToArray();
    }

    internal static string BlendName(LayerBlendMode? mode) => mode?.DisplayName() ?? "Pass Through";

    public string? LayerName => string.IsNullOrWhiteSpace(_name.Text) ? null : _name.Text!.Trim();
    public bool Clipped => _clipped.IsChecked == true;
    public bool ResultVisible => _visible.IsChecked == true;
    public bool LockTransparency => _locked.IsChecked == true;
    public int FrameDelay => (int)Math.Round(_frameDelay.Value);
    public byte ResultOpacity => (byte)Math.Round(_opacity.Value);
    public LayerBlendMode? BlendMode => _modes[Math.Max(0, _blend.SelectedIndex)];
}

public sealed class ColorPickerDialog : Window
{
    private readonly ColorEditor _editor;

    public ColorPickerDialog(ColorBgra initial, bool showAlpha = true)
    {
        Title = "Choose Color";
        Dlg.InitModal(this, 340);
        _editor = new ColorEditor(showAlpha) { Color = initial };
        Content = Dlg.Shell(new Border { Child = _editor },
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("OK", () => Close(true), primary: true));
    }

    public ColorBgra SelectedColor => _editor.Color;
}

public sealed class AboutDialog : Window
{
    public AboutDialog(string version)
    {
        Title = "About BitBrushLX";
        Dlg.InitModal(this, 450);

        Control aboutIcon;
        if (BrandIconService.UiBitmap is { } aboutBmp)
        {
            var img = new Image { Source = aboutBmp, Width = 48, Height = 48, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapInterpolationMode(img, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
            aboutIcon = img;
        }
        else
        {
            aboutIcon = ToolIcons.CreateActionIcon("logo", 48);
        }

        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children =
            {
                aboutIcon,
                new StackPanel
                {
                    Spacing = 2,
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Text = "BitBrushLX", FontSize = 20, FontWeight = FontWeight.Bold },
                        new TextBlock { Text = $"Version {version} · Linux-first raster editor", FontSize = 12, Opacity = 0.72 },
                    },
                },
            },
        };

        var infoCard = Dlg.Card(
            new TextBlock
            {
                Text = "BitBrushLX — a Linux-first raster image editor. Code, assets, strings and the .bblx format are original to BitBrushLX.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                LineHeight = 18,
                Opacity = 0.86,
            },
            new TextBlock
            {
                Text = "Licence: MIT. Third-party components are listed in docs/THIRD-PARTY.md.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Opacity = 0.65,
            });

        const string projectUrl = "https://github.com/ClaudiuJitea/BitBrushLX";
        var link = new TextBlock
        {
            Text = projectUrl,
            FontSize = 12,
            TextDecorations = TextDecorations.Underline,
            Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        link.Bind(TextBlock.ForegroundProperty, link.GetResourceObservable("StudioAccentBrush"));
        ToolTip.SetTip(link, "Open the project page in your browser");
        link.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(link).Properties.IsLeftButtonPressed) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("xdg-open", projectUrl) { UseShellExecute = false }); }
            catch (Exception) { /* No browser launcher available; the URL stays visible to copy. */ }
        };
        var linkRow = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                new TextBlock { Text = "Project page", FontSize = 11.5, Opacity = 0.65 },
                link,
            },
        };

        var body = new StackPanel { Spacing = 14, Children = { header, infoCard, linkRow } };
        Content = Dlg.Shell(body, Dlg.MakeButton("Close", Close, primary: true, isCancel: true));
    }
}

public sealed class ProgressDialog : Window
{
    private readonly ProgressBar _bar;
    private readonly TextBlock _status;
    private readonly CancellationTokenSource _cts = new();

    public ProgressDialog(string title, string message)
    {
        Title = title;
        Dlg.InitModal(this, 410);
        _bar = new ProgressBar { Minimum = 0, Maximum = 1, Value = 0, Height = 6, CornerRadius = new CornerRadius(3) };
        _status = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };

        var body = new StackPanel
        {
            Spacing = 12,
            Children = { _status, _bar },
        };
        Content = Dlg.Shell(body, Dlg.MakeButton("Cancel", Close, isCancel: true));
        Closing += (_, _) => _cts.Cancel(); // also when closed with the window's own button; harmless once finished
    }

    public CancellationToken Token => _cts.Token;

    public void Report(double value)
    {
        if (Dispatcher.UIThread.CheckAccess()) { _bar.Value = Math.Clamp(value, 0, 1); _status.Text = $"Rendering… {value * 100:0}%"; }
        else Dispatcher.UIThread.Post(() => { _bar.Value = Math.Clamp(value, 0, 1); _status.Text = $"Rendering… {value * 100:0}%"; });
    }
}

public sealed class ConfirmDialog : Window
{
    private bool _result;

    /// <param name="preferNo">Enter means <paramref name="no"/>, as Escape does: the other button is only an extra.</param>
    public ConfirmDialog(string title, string message, string yes = "OK", string no = "Cancel", bool preferNo = false)
    {
        Title = title;
        Dlg.InitModal(this, 430);
        MaxHeight = 460;

        var msg = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12.5,
            LineHeight = 18,
        };
        var body = new ScrollViewer
        {
            MaxHeight = 320,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = msg,
        };

        var buttons = string.Equals(yes, no, StringComparison.OrdinalIgnoreCase)
            ? new Control[] { Dlg.MakeButton(yes, () => { _result = true; Close(true); }, primary: true, isCancel: true) }
            : new Control[]
            {
                Dlg.MakeButton(no, () => { _result = false; Close(false); }, primary: preferNo, isCancel: true),
                Dlg.MakeButton(yes, () => { _result = true; Close(true); }, primary: !preferNo),
            };
        // The button that Enter presses is the last one.
        if (preferNo) Array.Reverse(buttons);
        Content = Dlg.Shell(body, buttons);
    }

    public bool Result => _result;
}

public enum UnsavedChoice
{
    Save,
    DontSave,
    Cancel,
}

public sealed class UnsavedChangesDialog : Window
{
    private UnsavedChoice _choice = UnsavedChoice.Cancel;

    public UnsavedChangesDialog(string documentName)
    {
        Title = "Unsaved Changes";
        Dlg.InitModal(this, 430);

        var badge = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(18),
            Background = new SolidColorBrush(Color.FromArgb(40, 245, 158, 11)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(110, 245, 158, 11)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock
            {
                Text = "!",
                FontSize = 18,
                FontWeight = FontWeight.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(251, 191, 36)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };

        var textStack = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = $"Save changes to “{documentName}” before closing?", FontSize = 13, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "Your unsaved edits will be lost if you close without saving.", FontSize = 11.5, Opacity = 0.72, TextWrapping = TextWrapping.Wrap },
            },
        };

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,14,*") };
        Grid.SetColumn(badge, 0);
        Grid.SetColumn(textStack, 2);
        body.Children.Add(badge);
        body.Children.Add(textStack);

        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => { _choice = UnsavedChoice.Cancel; Close(); }, isCancel: true),
            Dlg.MakeButton("Don't Save", () => { _choice = UnsavedChoice.DontSave; Close(); }),
            Dlg.MakeButton("Save", () => { _choice = UnsavedChoice.Save; Close(); }, primary: true));
    }

    public UnsavedChoice Choice => _choice;
}

public enum UpdateChoice
{
    Later,
    Download,
    Skip,
}

/// <summary>Tells the user a newer release exists, with its notes, and offers the release page.</summary>
public sealed class UpdateDialog : Window
{
    public UpdateDialog(UpdateInfo update, Version current, bool offerSkip)
    {
        Title = "Update Available";
        Dlg.InitModal(this, 480);

        string published = update.PublishedAt is { } when ? $" · released {when.LocalDateTime:d MMM yyyy}" : "";
        var header = new StackPanel
        {
            Spacing = 3,
            Children =
            {
                new TextBlock { Text = $"{update.Name} is available", FontSize = 16, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = $"You have version {current.ToString(3)}; the latest is {update.Version.ToString(3)}{published}.",
                    FontSize = 12, Opacity = 0.72, TextWrapping = TextWrapping.Wrap,
                },
            },
        };

        var body = new StackPanel { Spacing = 12, Children = { header } };
        if (update.Notes.Length > 0)
        {
            body.Children.Add(Dlg.Section("What's new",
                new ScrollViewer
                {
                    MaxHeight = 220,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    Content = new TextBlock { Text = update.Notes, TextWrapping = TextWrapping.Wrap, FontSize = 12, LineHeight = 18, Opacity = 0.86 },
                }));
        }
        if (UpdateService.IsFlatpak)
        {
            body.Children.Add(new TextBlock
            {
                Text = "This copy runs as a Flatpak: install the update from your software centre or with “flatpak update”.",
                TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Opacity = 0.65,
            });
        }

        Control? skip = offerSkip ? Dlg.MakeButton("Skip This Version", () => Close(UpdateChoice.Skip)) : null;
        Content = Dlg.ShellWithLeftFooter(body, skip,
            Dlg.MakeButton("Later", () => Close(UpdateChoice.Later), isCancel: true),
            Dlg.MakeButton("Open Release Page", () => Close(UpdateChoice.Download), primary: true));
    }
}
