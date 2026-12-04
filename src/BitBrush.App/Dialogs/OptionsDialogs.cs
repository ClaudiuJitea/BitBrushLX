using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BitBrush.App.Controls;
using BitBrush.App.Services;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.IO;

namespace BitBrush.App.Dialogs;

public sealed class SaveOptionsDialog : Window
{
    private readonly IFileType _type;
    private readonly Document _document;
    private readonly StudioTrackSlider _quality;
    private readonly CheckBox _lossless;
    private readonly ComboBox _bitDepth;
    private readonly TextBlock _estimated;
    private readonly SaveOptions _options = new();
    private CancellationTokenSource? _estimateCts;

    public SaveOptionsDialog(IFileType type, Document document)
    {
        _type = type;
        _document = document;
        Title = $"Save Options — {type.Name}";
        Dlg.InitModal(this, 460);

        var qualityRow = Dlg.SliderRow("Quality", 90, 1, 100, 1, "0", out _quality, out var qualityReadout, 110);
        qualityReadout.Text = "90%";
        _quality.ValueChanged += v => qualityReadout.Text = $"{(int)Math.Round(v)}%";

        _lossless = new CheckBox { Content = "Lossless compression", IsChecked = false, FontSize = 12 };
        _bitDepth = new ComboBox
        {
            ItemsSource = new[] { "24-bit (RGB)", "32-bit (RGBA)" },
            SelectedIndex = 1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _estimated = new TextBlock
        {
            Text = "Estimated size: computing…",
            FontSize = 11.5,
            FontFamily = new FontFamily("monospace"),
            Opacity = 0.88,
        };

        var sections = new StackPanel { Spacing = 12 };

        var headerCard = Dlg.Card(
            new TextBlock { Text = type.Name, FontWeight = FontWeight.SemiBold, FontSize = 14 },
            new TextBlock
            {
                Text = type.Id == "bblx"
                    ? "Layers, blend modes, opacity, selection metadata and document resolution are preserved."
                    : "Saving to this format flattens all visible layers into a single image.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Opacity = 0.72,
            });
        sections.Children.Add(headerCard);

        var optionRows = new List<Control>();
        if (type.Id is "jpeg" or "webp")
        {
            optionRows.Add(qualityRow);
            if (type.Id == "webp") optionRows.Add(_lossless);
        }
        if (type.Id is "png" or "bmp" or "tga" or "tiff" or "dds" or "ico")
        {
            optionRows.Add(Dlg.FormRow("Bit depth", _bitDepth, 110));
        }
        if (optionRows.Count > 0)
        {
            sections.Children.Add(Dlg.Section("Encoding", optionRows.ToArray()));
        }

        sections.Children.Add(Dlg.Card(_estimated));

        Content = Dlg.Shell(sections,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("Save", () => Close(true), primary: true));

        _quality.ValueChanged += _ => ScheduleEstimate();
        _lossless.IsCheckedChanged += (_, _) => ScheduleEstimate();
        _bitDepth.SelectionChanged += (_, _) => ScheduleEstimate();
        Closed += (_, _) => _estimateCts?.Cancel();
        ScheduleEstimate();
    }

    public SaveOptions Options
    {
        get
        {
            _options.Quality = (int)Math.Round(_quality.Value);
            _options.Lossless = _lossless.IsChecked == true;
            _options.BitDepth = _bitDepth.SelectedIndex == 0 ? SaveBitDepth.TwentyFour : SaveBitDepth.ThirtyTwo;
            return _options;
        }
    }

    private async void ScheduleEstimate()
    {
        _estimateCts?.Cancel();
        var cts = new CancellationTokenSource();
        _estimateCts = cts;
        _estimated.Text = "Estimated size: computing…";
        await Task.Delay(220, cts.Token).ContinueWith(_ => { });
        if (cts.IsCancellationRequested) return;
        var opts = Options;
        var snapshot = new SaveOptions
        {
            Quality = opts.Quality,
            Lossless = opts.Lossless,
            BitDepth = opts.BitDepth,
            FormatSpecific = opts.FormatSpecific,
        };
        try
        {
            var size = await Task.Run(() =>
            {
                using var ms = new MemoryStream();
                _type.Write(ms, _document, snapshot);
                return ms.Length;
            }, cts.Token);
            if (!cts.IsCancellationRequested)
                _estimated.Text = $"Estimated size: {size / 1024.0:0.0} KiB ({size:N0} bytes)";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _estimated.Text = $"Estimated size: unavailable ({ex.Message})";
        }
    }
}

public sealed class SaveFormatDialog : Window
{
    private readonly ComboBox _format;
    private readonly IReadOnlyList<IFileType> _types;

    public SaveFormatDialog(IReadOnlyList<IFileType> types, IFileType? suggested = null)
    {
        _types = types;
        Title = "Choose Image Format";
        Dlg.InitModal(this, 420);

        int idx = suggested is null ? 0 : Math.Max(0, types.ToList().FindIndex(t => string.Equals(t.Id, suggested.Id, StringComparison.OrdinalIgnoreCase)));
        _format = new ComboBox
        {
            ItemsSource = types.Select(t => $"{t.Name} ({string.Join(", ", t.Extensions)})").ToArray(),
            SelectedIndex = idx,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var body = Dlg.Section("Save Format",
            Dlg.FormRow("File format", _format, 100));
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("Continue", () => Close(true), primary: true));
    }

    public IFileType SelectedType => _types[Math.Clamp(_format.SelectedIndex, 0, _types.Count - 1)];
}

public sealed class SettingsDialog : Window
{
    private readonly ComboBox _theme;
    private readonly StudioTrackSlider _checker;
    private readonly CheckBox _grid;
    private readonly CheckBox _rulers;
    private readonly CheckBox _autosave;
    private readonly ComboBox _units;
    private readonly ComboBox _resampling;
    private readonly StudioNumberStepper _autosaveSeconds;
    private readonly CheckBox _updates;

    public SettingsDialog()
    {
        Title = "Settings";
        Dlg.InitModal(this, 490);
        var settings = App.Settings;

        _theme = new ComboBox { ItemsSource = new[] { "Dark", "Light", "Default" }, SelectedItem = settings.Theme, HorizontalAlignment = HorizontalAlignment.Stretch };
        var checkerRow = Dlg.SliderRow("Checkerboard", settings.CheckerboardBrightness, 0.15, 0.9, 0.01, "0.00", out _checker, out _, 145);
        _grid = new CheckBox { Content = "Show pixel grid when zoomed in", IsChecked = settings.ShowPixelGrid, FontSize = 12 };
        _rulers = new CheckBox { Content = "Show canvas rulers", IsChecked = settings.ShowRulers, FontSize = 12 };
        _autosave = new CheckBox { Content = "Enable crash recovery autosave", IsChecked = settings.AutosaveRecovery, FontSize = 12 };
        _autosaveSeconds = Dlg.Stepper(settings.AutosaveSeconds, 10, 3600, 10, 128);
        _updates = new CheckBox { Content = "Check for updates on startup (once a day)", IsChecked = settings.CheckForUpdates, FontSize = 12 };
        _units = new ComboBox
        {
            ItemsSource = new[] { "Pixels", "Inches", "Centimeters" },
            SelectedItem = SettingsMapper.UnitLabel(SettingsMapper.ParseUnit(settings.Units)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _resampling = new ComboBox
        {
            ItemsSource = new[] { "Nearest Neighbor", "Bilinear", "Bicubic", "Lanczos", "Supersampling", "Adaptive (High Quality)" },
            SelectedItem = SettingsMapper.ResamplingLabel(SettingsMapper.ParseResampling(settings.DefaultResampling)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        var body = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Section("Appearance",
                    Dlg.FormRow("Theme", _theme, 145),
                    checkerRow,
                    _grid,
                    _rulers),
                Dlg.Section("Recovery",
                    _autosave,
                    Dlg.FormRow("Autosave interval (s)", _autosaveSeconds, 145)),
                Dlg.Section("Defaults",
                    Dlg.FormRow("Measurement units", _units, 145),
                    Dlg.FormRow("Resampling filter", _resampling, 145)),
                Dlg.Section("Updates",
                    _updates),
            },
        };
        Content = Dlg.Shell(body,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("OK", () => Close(true), primary: true));
    }

    public void Apply()
    {
        var s = App.Settings;
        s.Theme = _theme.SelectedItem as string ?? "Dark";
        s.CheckerboardBrightness = _checker.Value;
        s.ShowPixelGrid = _grid.IsChecked == true;
        s.ShowRulers = _rulers.IsChecked == true;
        s.AutosaveRecovery = _autosave.IsChecked == true;
        s.AutosaveSeconds = (int)Math.Round(_autosaveSeconds.Value);
        s.CheckForUpdates = _updates.IsChecked == true;
        s.Units = _units.SelectedItem as string ?? "Pixels";
        s.DefaultResampling = _resampling.SelectedItem as string ?? "Adaptive (High Quality)";
        App.SettingsService.Save(s);
        App.ApplyTheme(s.Theme);
    }
}

/// <summary>
/// What the effect dialog needs to preview in context: the active layer's pixels, the selection, the whole
/// layer stack (so the thumbnail shows the composite the user sees, not the active layer alone) and a hook
/// that pushes the full-resolution result onto the canvas while the dialog is open.
/// </summary>
public sealed class EffectPreviewContext
{
    public required Surface Original { get; init; }
    public SelectionMask? Selection { get; init; }
    public IReadOnlyList<Layer> Layers { get; init; } = Array.Empty<Layer>();
    public int ActiveIndex { get; init; } = -1;
    public Surface? Clipboard { get; init; }
    public Func<string, Surface?>? LoadImage { get; init; }

    /// <summary>Show a full-size layer result on the canvas; null restores the original pixels.</summary>
    public Action<Surface?, RectI>? ShowOnCanvas { get; init; }
}

/// <summary>
/// Auto-generated effect configuration dialog. One control per typed property, live preview on a reduced
/// copy of the source, reset and progress.
/// </summary>
public sealed class EffectDialog : Window
{
    private const int ThumbnailMax = 900;

    private readonly BitBrush.Imaging.IEffect _effect;
    private readonly Surface _source;
    private readonly SelectionMask? _selection;
    private readonly EffectPreviewContext _context;
    private readonly EffectConfig _config;
    private readonly EffectContext _effectContext;
    private readonly Dictionary<string, Control> _editors = new();
    private readonly Image _preview;
    private readonly CheckBox _previewEnabled;
    private readonly CheckBox _showOriginal;
    private readonly ProgressBar _progress;
    private readonly TextBlock _status;
    private readonly DispatcherTimer _debounce;
    private readonly StackPanel _propertiesPanel;
    private CancellationTokenSource? _renderCts;
    private Task<ThumbnailBase>? _thumbnailBase;
    private WriteableBitmap? _originalThumb;
    private WriteableBitmap? _resultThumb;
    private Surface? _result;
    private int _configVersion;
    private int _resultVersion = -1;
    private bool _closed;

    /// <summary>Downscaled copies of every layer, prepared once per dialog for thumbnail compositing.</summary>
    private sealed record ThumbnailBase(int Width, int Height, List<(Surface? Surface, LayerBlendMode Mode, byte Opacity)> Layers);

    public EffectDialog(BitBrush.Imaging.IEffect effect, Surface source, SelectionMask? selection)
        : this(effect, new EffectPreviewContext { Original = source, Selection = selection })
    {
    }

    public EffectDialog(BitBrush.Imaging.IEffect effect, EffectPreviewContext context)
    {
        _effect = effect;
        _context = context;
        _source = context.Original;
        // The clip mask; effects that draw outside the selection still see it in _effectContext.Selection.
        _selection = EffectRenderer.ClipFor(effect, context.Selection);
        _config = EffectRegistry.CreateConfig(effect);
        _effectContext = new EffectContext
        {
            Layers = _context.Layers
                .Select(l => new EffectLayerSource
                {
                    Name = l.Name,
                    Surface = l.Surface,
                    Visible = l.Visible,
                    Opacity = l.Opacity,
                    BlendMode = l.BlendMode,
                })
                .ToArray(),
            ActiveLayerIndex = _context.ActiveIndex,
            Selection = _context.Selection,
            Clipboard = _context.Clipboard,
            LoadImage = _context.LoadImage,
        };
        Title = effect.Name;
        Dlg.InitModal(this, 820, autoHeight: false);
        Height = 600;
        MinWidth = 680;
        MinHeight = 480;
        CanResize = true;

        _preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(10) };
        RenderOptions.SetBitmapInterpolationMode(_preview, BitmapInterpolationMode.HighQuality);
        _previewEnabled = new CheckBox { Content = "Live preview", IsChecked = true, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_previewEnabled, "Render the effect on the canvas and in this preview as you change settings");
        _previewEnabled.IsCheckedChanged += (_, _) =>
        {
            if (_previewEnabled.IsChecked == true) StartPreview();
            else { _renderCts?.Cancel(); ShowCurrent(); }
        };
        _showOriginal = new CheckBox { Content = "Show original", IsChecked = false, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_showOriginal, "Temporarily compare against the unmodified image");
        _showOriginal.IsCheckedChanged += (_, _) => ShowCurrent();
        _progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 3, IsVisible = false, Margin = new Thickness(0, 6, 0, 0) };
        _status = new TextBlock { FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); StartPreview(); };

        // Left parameter inspector
        var headerStack = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    Children =
                    {
                        new TextBlock { Text = effect.Name, FontSize = 15, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center },
                        new Border
                        {
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(6, 2),
                            [!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("StudioAccentSoft"),
                            VerticalAlignment = VerticalAlignment.Center,
                            Child = new TextBlock { Text = effect.Category, FontSize = 10, FontWeight = FontWeight.SemiBold, [!TextBlock.ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("StudioAccentText") },
                        },
                    },
                },
            },
        };
        if (!string.IsNullOrWhiteSpace(effect.Description))
        {
            headerStack.Children.Add(new TextBlock
            {
                Text = effect.Description,
                FontSize = 11.5,
                Opacity = 0.68,
                TextWrapping = TextWrapping.Wrap,
            });
        }
        var headerBorder = new Border
        {
            Padding = new Thickness(16, 14, 16, 12),
            BorderThickness = new Thickness(0, 0, 0, 1),
            [!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("StudioBorder"),
            Child = headerStack,
        };

        _propertiesPanel = new StackPanel { Spacing = 10, Margin = new Thickness(16, 12) };
        foreach (var property in effect.Properties)
        {
            _propertiesPanel.Children.Add(BuildEditor(property));
        }
        if (effect is CurvesEffect) AddCurveEditor();
        if (effect is PosterizeEffect) LinkPosterizeSliders();
        if (effect.Properties.Count == 0)
        {
            _propertiesPanel.Children.Add(Dlg.Card(new TextBlock
            {
                Text = "This effect has no configurable parameters. Click Apply to run it.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Opacity = 0.72,
            }));
        }

        var leftScroll = new ScrollViewer
        {
            Content = _propertiesPanel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var leftDock = new DockPanel();
        DockPanel.SetDock(headerBorder, Dock.Top);
        leftDock.Children.Add(headerBorder);
        leftDock.Children.Add(leftScroll);

        var leftPane = new Border
        {
            BorderThickness = new Thickness(0, 0, 1, 0),
            [!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("StudioBorder"),
            Child = leftDock,
        };

        // Right preview pane
        var previewTopBar = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            Margin = new Thickness(0, 0, 0, 8),
        };
        var previewControls = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children = { _previewEnabled, _showOriginal },
        };
        Grid.SetColumn(previewControls, 0);
        var dimText = new TextBlock
        {
            Text = $"{_source.Width} × {_source.Height} px",
            FontSize = 11,
            FontFamily = new FontFamily("monospace"),
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(dimText, 2);
        previewTopBar.Children.Add(previewControls);
        previewTopBar.Children.Add(dimText);

        var previewFrame = new Border
        {
            [!Border.BackgroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("StudioCanvasBg"),
            [!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("StudioBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Child = _preview,
        };

        var previewPanel = new DockPanel { Margin = new Thickness(14) };
        var previewFooter = new StackPanel { Children = { _progress, _status } };
        DockPanel.SetDock(previewTopBar, Dock.Top);
        DockPanel.SetDock(previewFooter, Dock.Bottom);
        previewPanel.Children.Add(previewTopBar);
        previewPanel.Children.Add(previewFooter);
        previewPanel.Children.Add(previewFrame);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("340,*") };
        Grid.SetColumn(leftPane, 0);
        Grid.SetColumn(previewPanel, 1);
        body.Children.Add(leftPane);
        body.Children.Add(previewPanel);

        // Footer bar
        var resetButton = Dlg.MakeButton("Reset", () =>
        {
            foreach (var p in effect.Properties) _config[p.Name] = EffectConfig.InitialValue(p);
            RebuildEditorValues();
            _configVersion++;
            StartPreview();
        });
        resetButton.IsVisible = effect.Properties.Count > 0;

        var rightButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
                Dlg.MakeButton("Apply", () => Close(true), primary: true),
            },
        };
        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(resetButton, 0);
        Grid.SetColumn(rightButtons, 2);
        footerGrid.Children.Add(resetButton);
        footerGrid.Children.Add(rightButtons);

        var footer = new Border { Classes = { "dialog-footer" }, Child = footerGrid };
        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(body);
        Content = root;

        _thumbnailBase = Task.Run(BuildThumbnailBase);
        WirePointPicking();
        Opened += (_, _) => StartPreview();
        Closed += (_, _) =>
        {
            _closed = true;
            _debounce.Stop();
            _renderCts?.Cancel();
        };
    }

    public EffectConfig Config => _config;

    /// <summary>
    /// The full-resolution layer result for the settings the dialog closed with, if the live preview had
    /// already finished rendering them; the caller can commit it instead of rendering again. Ownership passes
    /// to the caller.
    /// </summary>
    public Surface? TakeFinalResult()
    {
        if (_result is null || _resultVersion != _configVersion) return null;
        var r = _result;
        _result = null;
        return r;
    }

    private Control BuildEditor(EffectProperty p)
    {
        Control editor;
        switch (p.Type)
        {
            case EffectPropertyType.Bool:
            {
                var cb = new CheckBox { Content = p.DisplayName, IsChecked = _config.GetBool(p.Name), FontSize = 12 };
                cb.IsCheckedChanged += (_, _) => { _config[p.Name] = cb.IsChecked == true; SchedulePreview(); };
                _editors[p.Name] = cb;
                return Dlg.Card(cb);
            }
            case EffectPropertyType.Enum:
            {
                var choices = p.Choices ?? Array.Empty<string>();
                int idx = Math.Clamp(_config.GetInt(p.Name), 0, Math.Max(0, choices.Length - 1));
                var combo = new ComboBox { ItemsSource = choices, SelectedIndex = idx, HorizontalAlignment = HorizontalAlignment.Stretch };
                combo.SelectionChanged += (_, _) => { if (combo.SelectedIndex >= 0) { _config[p.Name] = combo.SelectedIndex; SchedulePreview(); } };
                editor = combo;
                break;
            }
            case EffectPropertyType.Color:
            {
                var color = _config.GetColor(p.Name);
                var swatch = new Border
                {
                    Width = 22,
                    Height = 22,
                    CornerRadius = new CornerRadius(4),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                    Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B)),
                };
                var hexText = new TextBlock
                {
                    Text = $"#{color.ToHex()}",
                    FontSize = 11.5,
                    FontFamily = new FontFamily("monospace"),
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var rowContent = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                Grid.SetColumn(swatch, 0);
                hexText.Margin = new Thickness(8, 0);
                Grid.SetColumn(hexText, 1);
                var editHint = new TextBlock { Text = "Edit…", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(editHint, 2);
                rowContent.Children.Add(swatch);
                rowContent.Children.Add(hexText);
                rowContent.Children.Add(editHint);

                var button = new Button
                {
                    Content = rowContent,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Padding = new Thickness(8, 5),
                };
                button.Click += async (_, _) =>
                {
                    var dlg = new ColorPickerDialog(color);
                    if (await dlg.ShowDialog<bool>(this))
                    {
                        color = dlg.SelectedColor;
                        swatch.Background = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
                        hexText.Text = $"#{color.ToHex()}";
                        _config[p.Name] = color;
                        SchedulePreview();
                    }
                };
                editor = button;
                break;
            }
            case EffectPropertyType.Point:
            {
                var point = _config.GetPoint(p.Name);
                var x = new StudioNumberStepper(point.X, -10000, 10000, 0.01, "0.00") { HorizontalAlignment = HorizontalAlignment.Stretch, Width = double.NaN };
                var y = new StudioNumberStepper(point.Y, -10000, 10000, 0.01, "0.00") { HorizontalAlignment = HorizontalAlignment.Stretch, Width = double.NaN };
                x.ValueChanged += _ => { _config[p.Name] = new PointD(x.Value, y.Value); SchedulePreview(); };
                y.ValueChanged += _ => { _config[p.Name] = new PointD(x.Value, y.Value); SchedulePreview(); };
                var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,10,Auto,*") };
                var lx = new TextBlock { Text = "X", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                var ly = new TextBlock { Text = "Y", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                Grid.SetColumn(lx, 0); Grid.SetColumn(x, 1);
                Grid.SetColumn(ly, 3); Grid.SetColumn(y, 4);
                panel.Children.Add(lx); panel.Children.Add(x);
                panel.Children.Add(ly); panel.Children.Add(y);
                editor = panel;
                break;
            }
            case EffectPropertyType.Layer:
            {
                var names = _context.Layers.Select(l => l.Name).ToArray();
                int idx = names.Length == 0 ? 0 : Math.Clamp(Convert.ToInt32(p.DefaultValue), 0, names.Length - 1);
                var combo = new ComboBox
                {
                    ItemsSource = names.Length > 0 ? names : new[] { "(current layer)" },
                    SelectedIndex = idx,
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                };
                combo.SelectionChanged += (_, _) =>
                {
                    if (combo.SelectedIndex < 0) return;
                    _config[p.Name] = combo.SelectedIndex;
                    SchedulePreview();
                };
                editor = combo;
                break;
            }
            case EffectPropertyType.String:
            {
                var tb = new TextBox { Text = _config.GetString(p.Name), HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
                tb.TextChanged += (_, _) => { _config[p.Name] = tb.Text ?? string.Empty; SchedulePreview(); };
                editor = tb;
                break;
            }
            case EffectPropertyType.Action:
            {
                var button = new Button { Content = p.DisplayName, Classes = { "dialog-btn" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                button.Click += (_, _) => { _config[p.Name] = _config.GetInt(p.Name) + 1; SchedulePreview(); };
                _editors[p.Name] = button;
                return Dlg.Card(button);
            }
            case EffectPropertyType.File:
            {
                var spec = p.Spec as EffectFileSpec;
                // A spec that allows the clipboard uses the copied image while no file is chosen.
                var clip = spec is { AllowClipboard: true } ? _context.Clipboard : null;
                bool allowClipboard = spec is { AllowClipboard: true };
                string Label(string path) => !string.IsNullOrEmpty(path) || !allowClipboard ? FileLabel(path)
                    : clip is null ? "Clipboard has no image: choose a file" : $"Clipboard image ({clip.Width} × {clip.Height})";
                var pathText = new TextBlock
                {
                    Text = Label(_config.GetString(p.Name)),
                    FontSize = 12,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center,
                };
                var browse = new Button { Content = "Browse…", Classes = { "dialog-btn" } };
                browse.Click += async (_, _) =>
                {
                    var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                    {
                        Title = p.DisplayName,
                        AllowMultiple = false,
                        FileTypeFilter = spec is null
                            ? null
                            : new[] { new Avalonia.Platform.Storage.FilePickerFileType(spec.Description) { Patterns = spec.Patterns.ToArray() } },
                    });
                    if (files.Count == 0) return;
                    string path = files[0].Path.LocalPath;
                    pathText.Text = Label(path);
                    ToolTip.SetTip(pathText, path);
                    _config[p.Name] = path;
                    SchedulePreview();
                };
                var clear = new Button { Content = allowClipboard ? "Use clipboard" : "Clear", Classes = { "dialog-btn" } };
                clear.Click += (_, _) =>
                {
                    pathText.Text = Label(string.Empty);
                    ToolTip.SetTip(pathText, null);
                    _config[p.Name] = string.Empty;
                    SchedulePreview();
                };
                var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto,6,Auto") };
                Grid.SetColumn(pathText, 0);
                Grid.SetColumn(browse, 2);
                Grid.SetColumn(clear, 4);
                panel.Children.Add(pathText);
                panel.Children.Add(browse);
                panel.Children.Add(clear);
                editor = panel;
                break;
            }
            case EffectPropertyType.Gradient:
            {
                var spec = p.Spec as EffectGradientSpec;
                var gradientEditor = new GradientEditor(_config.GetGradient(p.Name))
                {
                    PickColor = async initial =>
                    {
                        var dlg = new ColorPickerDialog(initial);
                        return await dlg.ShowDialog<bool>(this) ? dlg.SelectedColor : null;
                    },
                };
                gradientEditor.GradientChanged += g => { _config[p.Name] = g; SchedulePreview(); };
                var stack = new StackPanel { Spacing = 6 };
                if (spec is { Presets.Count: > 0 })
                {
                    var presets = new ComboBox
                    {
                        PlaceholderText = "Presets",
                        ItemsSource = spec.Presets.Select(x => x.Name).ToArray(),
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                    };
                    presets.SelectionChanged += (_, _) =>
                    {
                        if (presets.SelectedIndex < 0) return;
                        var g = spec.Presets[presets.SelectedIndex].Gradient;
                        gradientEditor.Gradient = g;
                        _config[p.Name] = g;
                        SchedulePreview();
                    };
                    stack.Children.Add(presets);
                }
                stack.Children.Add(gradientEditor);
                stack.Children.Add(new TextBlock
                {
                    Text = "Double-click to add or change a colour; drag a colour to move it; right-click for more.",
                    FontSize = 10.5,
                    Opacity = 0.6,
                    TextWrapping = TextWrapping.Wrap,
                });
                editor = stack;
                break;
            }
            case EffectPropertyType.CurveSet:
            {
                if (p.Spec is not EffectCurveSetSpec spec) goto default;
                var curves = new CurveSetEditor(_config.GetCurveSet(p.Name), spec);
                curves.ValueChanged += v => { _config[p.Name] = v; SchedulePreview(); };
                var source = _source;
                _ = Task.Run(() => CurveHistograms(source, spec)).ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully) Dispatcher.UIThread.Post(() => curves.SetHistogram(mode => mode < t.Result.Length ? t.Result[mode] : null));
                });
                editor = curves;
                break;
            }
            case EffectPropertyType.Int:
            case EffectPropertyType.Angle:
            default:
            {
                double def = _config.GetDouble(p.Name);
                double max = p.Max > p.Min ? p.Max : p.Min + 1;
                double step = p.Type == EffectPropertyType.Int ? 1 : (p.Step > 0 ? p.Step : 0.01);
                string fmt = p.Type == EffectPropertyType.Int ? "0" : (step < 0.1 ? "0.00" : step < 1 ? "0.0" : "0");

                var slider = new StudioTrackSlider(def, p.Min, max, step)
                {
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    Width = double.NaN,
                };
                var stepper = new StudioNumberStepper(def, p.Min, max, step, fmt) { Width = 100 };
                bool syncing = false;
                slider.ValueChanged += v =>
                {
                    if (syncing) return;
                    syncing = true;
                    stepper.Value = v;
                    _config[p.Name] = p.Type == EffectPropertyType.Int ? (int)Math.Round(v) : v;
                    syncing = false;
                    SchedulePreview();
                };
                stepper.ValueChanged += v =>
                {
                    if (syncing) return;
                    syncing = true;
                    slider.Value = v;
                    _config[p.Name] = p.Type == EffectPropertyType.Int ? (int)Math.Round(v) : v;
                    syncing = false;
                    SchedulePreview();
                };
                var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,10,Auto") };
                Grid.SetColumn(slider, 0);
                Grid.SetColumn(stepper, 2);
                panel.Children.Add(slider);
                panel.Children.Add(stepper);
                editor = panel;
                break;
            }
        }
        _editors[p.Name] = editor;
        return Row(p.DisplayName, editor, p);
    }

    private static string FileLabel(string path) => string.IsNullOrEmpty(path) ? "No file chosen" : System.IO.Path.GetFileName(path);

    /// <summary>
    /// Per-mode source histograms for a curves editor, by channel name: Red/Green/Blue/Alpha are the plain
    /// channels, Luminosity uses the luma weights, Cyan/Magenta/Yellow are the inverted primaries.
    /// </summary>
    private static long[][]?[] CurveHistograms(Surface source, EffectCurveSetSpec spec)
    {
        var r = new long[256]; var g = new long[256]; var b = new long[256]; var a = new long[256]; var l = new long[256];
        var px = source.Pixels;
        int step = Math.Max(1, px.Length / 2_000_000);
        for (int i = 0; i < px.Length; i += step)
        {
            var c = px[i];
            a[c.A]++;
            if (c.A == 0) continue;
            r[c.R]++; g[c.G]++; b[c.B]++;
            l[(7471 * c.B + 38470 * c.G + 19595 * c.R) >> 16]++;
        }
        long[]? Pick(string name) => name switch
        {
            "Red" => r, "Green" => g, "Blue" => b, "Alpha" => a, "Luminosity" => l,
            "Cyan" => r.Reverse().ToArray(), "Magenta" => g.Reverse().ToArray(), "Yellow" => b.Reverse().ToArray(),
            _ => null,
        };
        return spec.Modes.Select(m =>
        {
            var hist = m.Channels.Select(ch => Pick(ch.Name)).ToArray();
            return hist.All(h => h is not null) ? hist.Select(h => h!).ToArray() : null;
        }).ToArray();
    }

    private static Control Row(string label, Control editor, EffectProperty property)
    {
        string? unit = property.Units ?? (property.Type == EffectPropertyType.Angle ? "°" : null);
        var stack = new StackPanel { Spacing = 6 };
        stack.Children.Add(new TextBlock
        {
            Text = unit is null ? label : $"{label} ({unit})",
            FontSize = 11.5,
            FontWeight = FontWeight.SemiBold,
            Opacity = 0.85,
        });
        stack.Children.Add(editor);
        return Dlg.Card(stack);
    }

    private void RebuildEditorValues()
    {
        _propertiesPanel.Children.Clear();
        _editors.Clear();
        foreach (var p in _effect.Properties) _propertiesPanel.Children.Add(BuildEditor(p));
        if (_effect is CurvesEffect) AddCurveEditor();
        if (_effect is PosterizeEffect) LinkPosterizeSliders();
    }

    /// <summary>
    /// Effects with a centre/offset point (Bulge, Twist, Zoom Blur…) can have it placed by clicking or dragging on
    /// the preview, instead of typing normalised coordinates.
    /// </summary>
    private void WirePointPicking()
    {
        var point = _effect.Properties.FirstOrDefault(p => p.Type == EffectPropertyType.Point && p.Name != "Anchor");
        if (point is null) return;
        ToolTip.SetTip(_preview, $"Click or drag to set {point.DisplayName.ToLowerInvariant()}");
        _preview.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Cross);
        bool dragging = false;
        void SetFrom(Avalonia.Input.PointerEventArgs e)
        {
            if (_preview.Source is not { } img) return;
            // Image is Stretch.Uniform: find the drawn rectangle inside the control.
            var b = _preview.Bounds;
            double scale = Math.Min(b.Width / img.Size.Width, b.Height / img.Size.Height);
            double dw = img.Size.Width * scale, dh = img.Size.Height * scale;
            double ox = (b.Width - dw) / 2, oy = (b.Height - dh) / 2;
            var pos = e.GetPosition(_preview);
            double nx = Math.Clamp((pos.X - ox) / dw, 0, 1), ny = Math.Clamp((pos.Y - oy) / dh, 0, 1);
            _config[point.Name] = new PointD(Math.Round(nx, 3), Math.Round(ny, 3));
            if (_editors.TryGetValue(point.Name, out var ed) && ed is Grid g)
            {
                var steppers = g.Children.OfType<StudioNumberStepper>().ToArray();
                if (steppers.Length == 2) { steppers[0].Value = Math.Round(nx, 3); steppers[1].Value = Math.Round(ny, 3); }
            }
            SchedulePreview();
        }
        _preview.PointerPressed += (_, e) => { dragging = true; e.Pointer.Capture(_preview); SetFrom(e); };
        _preview.PointerMoved += (_, e) => { if (dragging) SetFrom(e); };
        _preview.PointerReleased += (_, e) => { dragging = false; e.Pointer.Capture(null); };
    }

    private bool _linking;

    /// <summary>With "Linked" on, the four Posterize level sliders move together (the effect reads one value).</summary>
    private void LinkPosterizeSliders()
    {
        var names = new[] { "RedLevels", "GreenLevels", "BlueLevels", "AlphaLevels" };
        var sliders = names.Select(n => _editors.TryGetValue(n, out var e) && e is Grid g ? g.Children.OfType<StudioTrackSlider>().FirstOrDefault() : null).ToArray();
        for (int i = 0; i < sliders.Length; i++)
        {
            var me = sliders[i];
            if (me is null) continue;
            string name = names[i];
            me.ValueChanged += v =>
            {
                if (_linking || !_config.GetBool("LinkLevels")) return;
                _linking = true;
                foreach (var other in sliders) if (other is not null && !ReferenceEquals(other, me)) other.Value = v;
                // The effect reads RedLevels when linked; keep it in step whichever slider moved.
                _config["RedLevels"] = (int)Math.Round(v);
                _linking = false;
            };
        }
    }

    private CurveEditor? _curveEditor;
    private Task<long[]>? _histogram;

    /// <summary>Put an interactive transfer-curve graph above the Curves sliders; both edit the same values.</summary>
    private void AddCurveEditor()
    {
        var names = CurvesEffect.ControlNames;
        _curveEditor = new CurveEditor(
            CurvesEffect.ControlInputs,
            i => _config.GetDouble(names[i]),
            (i, y) =>
            {
                // Drive the slider so the stepper, the config and the preview all follow one path.
                if (_editors.TryGetValue(names[i], out var editor) && editor is Grid g && g.Children.OfType<StudioTrackSlider>().FirstOrDefault() is { } slider)
                    slider.Value = y;
                else
                {
                    _config[names[i]] = y;
                    SchedulePreview();
                }
            },
            x => CurvesEffect.Evaluate(names.Select(_config.GetDouble).ToArray(), x));
        _propertiesPanel.Children.Insert(0, Dlg.Card(_curveEditor));
        var source = _source;
        _histogram ??= Task.Run(() =>
        {
            var counts = new long[256];
            var px = source.Pixels;
            int step = Math.Max(1, px.Length / 2_000_000);
            for (int i = 0; i < px.Length; i += step)
            {
                var c = px[i];
                if (c.A == 0) continue;
                counts[(c.R * 54 + c.G * 183 + c.B * 19) >> 8]++;
            }
            return counts;
        });
        var editorRef = _curveEditor;
        _histogram.ContinueWith(t =>
        {
            if (t.IsCompletedSuccessfully) Dispatcher.UIThread.Post(() => editorRef.SetHistogram(t.Result));
        });
    }

    private void SchedulePreview()
    {
        _configVersion++;
        _curveEditor?.InvalidateVisual();
        if (_previewEnabled.IsChecked != true) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private ThumbnailBase BuildThumbnailBase()
    {
        double scale = Math.Min(1.0, ThumbnailMax / (double)Math.Max(_source.Width, _source.Height));
        int tw = Math.Max(1, (int)Math.Round(_source.Width * scale));
        int th = Math.Max(1, (int)Math.Round(_source.Height * scale));
        var layers = new List<(Surface?, LayerBlendMode, byte)>();
        if (_context.ActiveIndex < 0 || _context.Layers.Count == 0)
        {
            layers.Add((null, LayerBlendMode.Normal, 255));
        }
        else
        {
            for (int i = 0; i < _context.Layers.Count; i++)
            {
                var layer = _context.Layers[i];
                if (i == _context.ActiveIndex)
                {
                    // The active layer slot is filled per preview with the rendered result. Hidden or transparent,
                    // it still is: previewing an effect on an invisible layer would otherwise show nothing.
                    layers.Add((null, LayerBlendMode.Normal, layer.Visible && layer.Opacity > 0 ? layer.Opacity : (byte)255));
                    continue;
                }
                if (!layer.Visible || layer.Opacity == 0) continue;
                var scaled = scale >= 1 ? layer.Surface.Clone() : Resampler.Resample(layer.Surface, tw, th, ResamplingAlgorithm.Bilinear);
                layers.Add((scaled, layer.BlendMode, layer.Opacity));
            }
        }
        return new ThumbnailBase(tw, th, layers);
    }

    private static WriteableBitmap ComposeThumbnail(ThumbnailBase thumb, Surface active)
    {
        using var scaledActive = active.Width == thumb.Width && active.Height == thumb.Height
            ? active.Clone()
            : Resampler.Resample(active, thumb.Width, thumb.Height, ResamplingAlgorithm.Bilinear);
        using var bg = new Surface(thumb.Width, thumb.Height);
        var light = new ColorBgra(222, 222, 226, 255);
        var dark = new ColorBgra(178, 178, 186, 255);
        var dst = bg.Pixels;
        int w = thumb.Width;
        for (int y = 0; y < thumb.Height; y++)
        {
            for (int x = 0; x < w; x++)
            {
                var acc = ((x / 8 + y / 8) & 1) == 0 ? light : dark;
                foreach (var (surface, mode, opacity) in thumb.Layers)
                {
                    var src = (surface ?? scaledActive).Pixels[y * w + x];
                    if (src.A == 0) continue;
                    acc = BlendOps.Blend(acc, src, mode, opacity);
                }
                dst[y * w + x] = acc;
            }
        }
        return BitmapHelper.ToWriteableBitmap(bg);
    }

    /// <summary>Show either the original or the latest result, on the canvas and in the thumbnail.</summary>
    private void ShowCurrent()
    {
        if (_closed) return;
        bool original = _showOriginal.IsChecked == true || _previewEnabled.IsChecked != true || _result is null;
        _preview.Source = original ? _originalThumb ?? _resultThumb : _resultThumb;
        _context.ShowOnCanvas?.Invoke(original ? null : _result, PreviewRegion);
    }

    private RectI PreviewRegion => _selection?.GetBounds() ?? _source.Bounds;

    private async void StartPreview()
    {
        if (_closed) return;
        var thumbTask = _thumbnailBase!;
        if (_originalThumb is null)
        {
            try
            {
                var tb = await thumbTask;
                _originalThumb ??= await Task.Run(() => ComposeThumbnail(tb, _source));
                if (_resultThumb is null) _preview.Source = _originalThumb;
            }
            catch (Exception ex)
            {
                _status.Text = ex.Message;
                return;
            }
        }
        if (_previewEnabled.IsChecked != true || _closed) { ShowCurrent(); return; }

        _renderCts?.Cancel();
        var cts = new CancellationTokenSource();
        _renderCts = cts;
        int version = _configVersion;
        var config = new EffectConfig(_config);
        var selection = _selection;
        var source = _source;
        var effect = _effect;
        _progress.Value = 0;
        _progress.IsVisible = true;
        _status.Text = "Rendering…";
        var started = DateTime.UtcNow;
        var progress = new Progress<double>(v => { if (_renderCts == cts) _progress.Value = Math.Clamp(v, 0, 1); });
        try
        {
            var tb = await thumbTask;
            var (result, thumb) = await Task.Run(() =>
            {
                RectI? roi = selection?.GetBounds();
                using var rendered = EffectRenderer.Render(effect, source, config, roi, cts.Token, progress, _effectContext);
                cts.Token.ThrowIfCancellationRequested();
                var full = source.Clone();
                EffectRenderer.ApplyMasked(full, rendered, selection);
                cts.Token.ThrowIfCancellationRequested();
                return (full, ComposeThumbnail(tb, full));
            }, cts.Token);
            if (cts.IsCancellationRequested || _closed)
            {
                result.Dispose();
                return;
            }
            _result?.Dispose();
            _result = result;
            _resultVersion = version;
            _resultThumb = thumb;
            ShowCurrent();
            _status.Text = $"Preview rendered in {(DateTime.UtcNow - started).TotalMilliseconds:0} ms at full resolution";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _status.Text = $"Preview failed: {ex.Message}";
            ToolTip.SetTip(_preview, ex.Message);
        }
        finally
        {
            if (_renderCts == cts) _progress.IsVisible = false;
        }
    }
}
