using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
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
    private readonly List<CheckBox> _iconSizes = new();
    private readonly ComboBox _photoInfo;
    private readonly List<PhotoInfoMode> _photoInfoModes = new();
    private readonly ComboBox _content;
    private readonly StudioNumberStepper _frameDelay;
    private readonly CheckBox _sameDelay;
    private readonly CheckBox _loop;
    private AnimationPreview? _preview;
    private CancellationTokenSource? _estimateCts;
    private Task _estimating = Task.CompletedTask;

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

        _photoInfoModes.Add(PhotoInfoMode.Keep);
        if (PhotoInfo.HasLocation(document)) _photoInfoModes.Add(PhotoInfoMode.KeepWithoutLocation);
        _photoInfoModes.Add(PhotoInfoMode.Remove);
        _photoInfo = new ComboBox
        {
            ItemsSource = _photoInfoModes.Select(m => m switch
            {
                PhotoInfoMode.Keep => "Keep all of it",
                PhotoInfoMode.KeepWithoutLocation => "Keep, but not the place",
                _ => "Do not store it",
            }).ToArray(),
            SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        // An opened animation, or layers with a time of their own, are frames; other layers are more likely one picture.
        var plan = LayerPlan.Of(document);
        var delays = Enumerable.Range(0, plan.Count).Select(plan.FrameDelay).ToList();
        bool frames = delays.Count(d => d > 0) > 1;
        _content = new ComboBox
        {
            ItemsSource = new[] { "One picture of all layers", $"Animation of {plan.Count} frames" },
            SelectedIndex = frames ? 1 : 0,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _frameDelay = Dlg.Stepper(frames ? delays.First(d => d > 0) : 100, 20, 60000, 10);
        ToolTip.SetTip(_frameDelay, "How long a frame is shown. Browsers slow down anything faster than 20 ms");
        _sameDelay = new CheckBox { Content = "Use this time for every frame", IsChecked = !frames, FontSize = 12, IsVisible = frames };
        _loop = new CheckBox { Content = "Repeat forever", IsChecked = true, FontSize = 12 };

        var sections = new StackPanel { Spacing = 12 };

        var headerCard = Dlg.Card(
            new TextBlock { Text = type.Name, FontWeight = FontWeight.SemiBold, FontSize = 14 },
            new TextBlock
            {
                Text = type.Id == "bblx"
                    ? "Layers, blend modes, opacity, selection metadata and document resolution are preserved."
                    : type.Id == "gif"
                        ? "At most 256 colors per picture. Every visible layer can become a frame of an animation, from the bottom layer to the top one."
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
        if (type.Id == "ico")
        {
            var suggested = IcoFileType.SuggestSizes(document.Width, document.Height);
            var sizes = new WrapPanel();
            foreach (int size in IcoFileType.StandardSizes.Union(suggested).OrderBy(s => s))
            {
                var check = new CheckBox { Content = $"{size} px", Tag = size, IsChecked = suggested.Contains(size), FontSize = 12, Width = 96 };
                check.IsCheckedChanged += (_, _) => ScheduleEstimate();
                _iconSizes.Add(check);
                sizes.Children.Add(check);
            }
            optionRows.Add(new TextBlock
            {
                Text = "The file holds the picture in each of these sizes; the desktop picks the one it needs. A picture that is not square is centered.",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11.5,
                Opacity = 0.72,
            });
            optionRows.Add(sizes);
        }
        if (type.Id is "png" or "bmp" or "tga" or "tiff" or "dds")
        {
            optionRows.Add(Dlg.FormRow("Bit depth", _bitDepth, 110));
        }
        if (optionRows.Count > 0)
        {
            sections.Children.Add(Dlg.Section(type.Id == "ico" ? "Sizes" : "Encoding", optionRows.ToArray()));
        }

        if (type.Id is "jpeg" or "png" or "webp" && PhotoInfo.Has(document))
        {
            sections.Children.Add(Dlg.Section("Photo information",
                Dlg.FormRow("Stored details", _photoInfo, 110),
                new TextBlock
                {
                    Text = _photoInfoModes.Contains(PhotoInfoMode.KeepWithoutLocation)
                        ? "The date, the camera and the place where the photo was taken. Leave out the place before you share it with strangers."
                        : "The date, the camera and its settings, as they came with the photo.",
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 11.5,
                    Opacity = 0.72,
                }));
        }
        if (type.Id == "gif" && plan.Count > 1)
        {
            _preview = new AnimationPreview(plan, document.Width, document.Height);
            var timing = new StackPanel { Spacing = 8, Children = { Dlg.FormRow("Frame time (ms)", _frameDelay, 110), _sameDelay, _loop, _preview } };
            void ShowTiming()
            {
                bool animate = _content.SelectedIndex == 1;
                timing.IsVisible = animate;
                _preview.Play(animate ? Options : null);
            }
            _content.SelectionChanged += (_, _) => { ShowTiming(); ScheduleEstimate(); };
            // Times do not change the size of the file.
            _frameDelay.ValueChanged += _ => ShowTiming();
            _sameDelay.IsCheckedChanged += (_, _) => ShowTiming();
            _loop.IsCheckedChanged += (_, _) => ShowTiming();
            ShowTiming();
            sections.Children.Add(Dlg.Section("Content", Dlg.FormRow("Save as", _content, 110), timing));
        }

        sections.Children.Add(Dlg.Card(_estimated));

        Content = Dlg.Shell(sections,
            Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            Dlg.MakeButton("Save", () => Close(true), primary: true));

        _quality.ValueChanged += _ => ScheduleEstimate();
        _lossless.IsCheckedChanged += (_, _) => ScheduleEstimate();
        _bitDepth.SelectionChanged += (_, _) => ScheduleEstimate();
        _photoInfo.SelectionChanged += (_, _) => ScheduleEstimate();
        Closed += (_, _) =>
        {
            _estimateCts?.Cancel();
            _preview?.Stop();
        };
        ScheduleEstimate();
    }

    /// <summary>What is chosen at the moment, as an object of its own that later changes do not touch.</summary>
    public SaveOptions Options => new()
    {
        Quality = (int)Math.Round(_quality.Value),
        Lossless = _lossless.IsChecked == true,
        IconSizes = _iconSizes.Where(c => c.IsChecked == true).Select(c => (int)c.Tag!).ToList(),
        BitDepth = _bitDepth.SelectedIndex == 0 ? SaveBitDepth.TwentyFour : SaveBitDepth.ThirtyTwo,
        PhotoInfo = _photoInfoModes[Math.Max(0, _photoInfo.SelectedIndex)],
        Animate = _type.Id == "gif" && _content.SelectedIndex == 1,
        FrameDelay = (int)Math.Round(_frameDelay.Value),
        SameDelay = _sameDelay.IsChecked == true,
        Loop = _loop.IsChecked == true,
    };

    private async void ScheduleEstimate()
    {
        _estimateCts?.Cancel();
        var cts = new CancellationTokenSource();
        _estimateCts = cts;
        _estimated.Text = "Estimated size: computing…";
        await Task.Delay(220, cts.Token).ContinueWith(_ => { });
        // A file that is being written cannot be stopped half way. Several at once would only use up the memory.
        while (!_estimating.IsCompleted) await _estimating.ContinueWith(_ => { });
        if (cts.IsCancellationRequested) return;
        var chosen = Options;
        try
        {
            var writing = Task.Run(() =>
            {
                using var ms = new MemoryStream();
                _type.Write(ms, _document, chosen);
                return ms.Length;
            }, cts.Token);
            _estimating = writing;
            var size = await writing;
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

/// <summary>Plays the layers of an image as it would be saved, small.</summary>
internal sealed class AnimationPreview : Border
{
    private const int Size = 200;
    private readonly Image _image = new() { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
    private readonly IReadOnlyList<int> _delays;
    private readonly DispatcherTimer _timer = new();
    private readonly List<Bitmap> _frames = new();
    private readonly CancellationTokenSource _closed = new();
    private SaveOptions? _options;
    private int _frame;

    public AnimationPreview(LayerPlan plan, int width, int height)
    {
        Height = 150;
        HorizontalAlignment = HorizontalAlignment.Center;
        Child = _image;
        _delays = Enumerable.Range(0, plan.Count).Select(plan.FrameDelay).ToList();
        _timer.Tick += (_, _) => Next();
        Render(plan, width, height);
    }

    public Bitmap? Current => _image.Source as Bitmap;

    /// <summary>Start again with these options; null shows nothing.</summary>
    public void Play(SaveOptions? options)
    {
        _options = options;
        _frame = 0;
        ShowFrame();
    }

    public void Stop()
    {
        _closed.Cancel();
        _timer.Stop();
    }

    private async void Render(LayerPlan plan, int width, int height)
    {
        try
        {
            for (int i = 0; i < plan.Count; i++)
            {
                int index = i;
                using var small = await Task.Run(() =>
                {
                    var picture = plan.RenderFrame(index, width, height);
                    double scale = Size / (double)Math.Max(picture.Width, picture.Height);
                    if (scale >= 1) return picture;
                    using (picture)
                        return Resampler.Resample(picture, Math.Max(1, (int)(picture.Width * scale)), Math.Max(1, (int)(picture.Height * scale)), ResamplingAlgorithm.SuperSampling);
                }, _closed.Token);
                if (_closed.IsCancellationRequested) return;
                _frames.Add(BitmapHelper.ToThumbnail(small, Size));
                if (_frames.Count == 1) ShowFrame();
            }
        }
        catch (OperationCanceledException)
        {
            // The window is closed.
        }
    }

    private void ShowFrame()
    {
        _timer.Stop();
        if (_options is not { } options || _frames.Count == 0 || _closed.IsCancellationRequested) return;
        _frame = Math.Min(_frame, _frames.Count - 1);
        _image.Source = _frames[_frame];
        int delay = options.SameDelay || _delays[_frame] <= 0 ? options.FrameDelay : _delays[_frame];
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Max(20, delay));
        _timer.Start();
    }

    private void Next()
    {
        // While frames are still being prepared, those that are ready are repeated.
        bool last = _frame + 1 >= _frames.Count;
        if (last && _frames.Count == _delays.Count && _options is { Loop: false }) { _timer.Stop(); return; }
        _frame = last ? 0 : _frame + 1;
        ShowFrame();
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
    private readonly ComboBox _canvasPosition;
    private readonly StudioNumberStepper _newWidth;
    private readonly StudioNumberStepper _newHeight;
    private readonly StudioNumberStepper _newDpi;
    private readonly ComboBox _newBackground;

    public SettingsDialog()
    {
        Title = "Settings";
        Dlg.InitModal(this, 900);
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
            ItemsSource = SettingsMapper.ResamplingChoices.Select(c => c.Label).ToArray(),
            SelectedIndex = SettingsMapper.ResamplingIndex(SettingsMapper.ParseResampling(settings.DefaultResampling)),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        _canvasPosition = new ComboBox
        {
            ItemsSource = new[] { "Top-left corner", "Centered" },
            SelectedIndex = SettingsMapper.IsTopLeft(settings.CanvasPosition) ? 0 : 1,
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };
        _newWidth = Dlg.Stepper(Math.Clamp(settings.NewImageWidth, 1, 100000), 1, 100000, 1, 128);
        _newHeight = Dlg.Stepper(Math.Clamp(settings.NewImageHeight, 1, 100000), 1, 100000, 1, 128);
        _newDpi = Dlg.Stepper(Math.Clamp(settings.NewImageDpi, 1, 1200), 1, 1200, 1, 128);
        _newBackground = new ComboBox
        {
            ItemsSource = SettingsMapper.BackgroundLabels,
            SelectedIndex = SettingsMapper.BackgroundIndex(settings.NewImageBackground),
            HorizontalAlignment = HorizontalAlignment.Stretch,
        };

        // Two columns keep the dialog short enough for small screens: app behaviour on the left,
        // canvas and new-image settings on the right.
        var left = new StackPanel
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
                Dlg.Section("Updates",
                    _updates),
            },
        };
        var right = new StackPanel
        {
            Spacing = 12,
            Children =
            {
                Dlg.Section("Canvas",
                    Dlg.FormRow("Canvas position", _canvasPosition, 145)),
                Dlg.Section("New image",
                    Dlg.FormRow("Width (px)", _newWidth, 145),
                    Dlg.FormRow("Height (px)", _newHeight, 145),
                    Dlg.FormRow("Resolution (DPI)", _newDpi, 145),
                    Dlg.FormRow("Background", _newBackground, 145)),
                Dlg.Section("Defaults",
                    Dlg.FormRow("Measurement units", _units, 145),
                    Dlg.FormRow("Resampling filter", _resampling, 145)),
            },
        };
        Grid.SetColumn(right, 2);
        var body = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,16,*"),
            Children = { left, right },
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
        s.CanvasPosition = _canvasPosition.SelectedIndex == 1 ? "Centered" : "TopLeft";
        s.NewImageWidth = (int)Math.Round(_newWidth.Value);
        s.NewImageHeight = (int)Math.Round(_newHeight.Value);
        s.NewImageDpi = Math.Round(_newDpi.Value);
        s.NewImageBackground = _newBackground.SelectedItem as string ?? "White";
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
/// Auto-generated effect configuration dialog, laid out like Paint.NET's property-based dialogs: a compact
/// column of settings (label, control, reset arrow), with the live preview drawn on the canvas itself rather
/// than in a second copy of the image inside the dialog.
/// </summary>
public sealed class EffectDialog : Window
{
    private const int PanThumbMax = 320;

    private readonly BitBrush.Imaging.IEffect _effect;
    private readonly Surface _source;
    private readonly SelectionMask? _selection;
    private readonly EffectPreviewContext _context;
    private readonly EffectConfig _config;
    private readonly EffectContext _effectContext;
    private readonly Dictionary<string, Control> _editors = new();
    private readonly ProgressBar _progress;
    private readonly TextBlock _status;
    private readonly DispatcherTimer _debounce;
    private readonly Grid _propertiesPanel;
    private readonly double _columnWidth;
    /// <summary>How many columns the settings are spread over, decided once on the first measure.</summary>
    private int _columns = 1;
    private bool _columnsDecided;
    /// <summary>The column each layout unit (keyed by its first property) went to, kept across row rebuilds.</summary>
    private readonly Dictionary<EffectProperty, int> _unitColumn = new();
    private readonly List<(EffectProperty Key, Control Unit)> _units = new();
    private const double ColumnGap = 24;
    private const double PanelMarginX = 16;
    /// <summary>Tests: the screen working-area height to lay out for, instead of the real screen's.</summary>
    public static double? ScreenHeightOverride { get; set; }
    private CancellationTokenSource? _renderCts;
    private Task<WriteableBitmap>? _panThumb;
    private Surface? _result;
    private int _configVersion;
    private int _resultVersion = -1;
    private bool _closed;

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
                    Visible = l.IsShown,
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
        // Wide editors (curves, gradients) get a little more room; everything else is a narrow column.
        bool wide = effect is LevelsEffect || effect.Properties.Any(p => p.Type is EffectPropertyType.CurveSet or EffectPropertyType.Gradient);
        Dlg.InitModal(this, wide ? 440 : 380);
        _columnWidth = Width - 2 * PanelMarginX;
        MaxHeight = 760;

        _progress = new ProgressBar { Minimum = 0, Maximum = 1, Height = 2, MinHeight = 2, IsVisible = false };
        _status = new TextBlock { FontSize = 11, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); StartPreview(); };

        _propertiesPanel = new Grid { Margin = new Thickness(PanelMarginX, 14, PanelMarginX, 16) };
        BuildRows();

        var scroll = new ScrollViewer
        {
            Content = _propertiesPanel,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                Dlg.MakeButton("OK", () => Close(true), primary: true),
                Dlg.MakeButton("Cancel", () => Close(false), isCancel: true),
            },
        };
        var footerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,Auto") };
        Grid.SetColumn(_status, 0);
        Grid.SetColumn(buttons, 2);
        footerGrid.Children.Add(_status);
        footerGrid.Children.Add(buttons);
        var footer = new Border { Classes = { "dialog-footer" }, Child = footerGrid };

        var root = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(_progress, Dock.Bottom);
        root.Children.Add(footer);
        root.Children.Add(_progress);
        root.Children.Add(scroll);
        Content = root;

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

    private readonly Dictionary<EffectProperty, Control> _rows = new();

    /// <summary>Grey out the settings whose rule (<see cref="EffectProperty.EnabledWhen"/>) does not hold.</summary>
    private void UpdateEnabled()
    {
        foreach (var (p, row) in _rows)
        {
            bool enabled = p.EnabledWhen?.Holds(_config) ?? true;
            row.IsEnabled = enabled;
            row.Opacity = enabled ? 1 : 0.4;
        }
    }

    private void BuildRows()
    {
        foreach (var child in _propertiesPanel.Children.OfType<Panel>()) child.Children.Clear();
        _propertiesPanel.Children.Clear();
        _editors.Clear();
        _rows.Clear();
        _units.Clear();
        if (_effect is LevelsEffect)
        {
            // Levels has its own editor (histograms and point sliders) instead of one row per property.
            var levels = new LevelsEditor(_config, SchedulePreview);
            var source = _source;
            _ = Task.Run(() => RgbHistograms(source)).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) Dispatcher.UIThread.Post(() => levels.SetHistogram(t.Result));
            });
            _propertiesPanel.Children.Add(levels);
            return;
        }
        var props = _effect.Properties;
        for (int i = 0; i < props.Count; i++)
        {
            var property = props[i];
            var row = BuildEditor(property);
            _rows[property] = row;
            // Two check boxes in a row share one line, side by side.
            if (property.Type == EffectPropertyType.Bool && i + 1 < props.Count && props[i + 1].Type == EffectPropertyType.Bool)
            {
                var next = props[++i];
                var nextRow = BuildEditor(next);
                _rows[next] = nextRow;
                var pair = new Grid { ColumnDefinitions = new ColumnDefinitions("*,12,*") };
                Grid.SetColumn(nextRow, 2);
                pair.Children.Add(row);
                pair.Children.Add(nextRow);
                _units.Add((property, pair));
                continue;
            }
            // A row without a caption continues the setting above it, so the two never land in different columns.
            if (_units.Count > 0 && string.IsNullOrEmpty(property.DisplayName) && property.Type != EffectPropertyType.Action)
            {
                var (key, prev) = _units[^1];
                if (prev is not StackPanel { Tag: "glued" } glued)
                {
                    glued = new StackPanel { Spacing = 14, Tag = "glued", Children = { prev } };
                    _units[^1] = (key, glued);
                }
                glued.Children.Add(row);
                continue;
            }
            _units.Add((property, row));
        }
        PlaceUnits();
        if (_effect is PosterizeEffect) LinkPosterizeSliders();
        UpdateEnabled();
    }

    /// <summary>Put the layout units into <see cref="_columns"/> stacked columns, each unit in its remembered column.</summary>
    private void PlaceUnits()
    {
        foreach (var child in _propertiesPanel.Children.OfType<Panel>()) child.Children.Clear();
        _propertiesPanel.Children.Clear();
        _propertiesPanel.ColumnDefinitions.Clear();
        var stacks = new StackPanel[_columns];
        for (int c = 0; c < _columns; c++)
        {
            if (c > 0) _propertiesPanel.ColumnDefinitions.Add(new ColumnDefinition(ColumnGap, GridUnitType.Pixel));
            _propertiesPanel.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            stacks[c] = new StackPanel { Spacing = 14 };
            Grid.SetColumn(stacks[c], 2 * c);
            _propertiesPanel.Children.Add(stacks[c]);
        }
        foreach (var (key, unit) in _units)
            stacks[Math.Clamp(_unitColumn.GetValueOrDefault(key), 0, _columns - 1)].Children.Add(unit);
    }

    /// <summary>
    /// On the first measure (styles applied, rows sized), spread the settings over more columns, and widen the
    /// dialog, when one column would be taller than the screen leaves room for: every option stays in view
    /// without scrolling.
    /// </summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (!_columnsDecided && _units.Count > 1)
        {
            _columnsDecided = true;
            var heights = new double[_units.Count];
            for (int i = 0; i < _units.Count; i++)
            {
                _units[i].Unit.Measure(new Size(_columnWidth, double.PositiveInfinity));
                heights[i] = _units[i].Unit.DesiredSize.Height;
            }
            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            double screenHeight = ScreenHeightOverride ?? (screen is null ? 900 : screen.WorkingArea.Height / screen.Scaling);
            double screenWidth = screen is null ? 1600 : screen.WorkingArea.Width / screen.Scaling;
            double maxWindow = Math.Max(MaxHeight, screenHeight - 60);
            // Title bar, footer, progress bar and the panel's own margins.
            double room = maxWindow - 120;
            int maxColumns = Math.Clamp((int)((screenWidth - 40) / (_columnWidth + ColumnGap)), 1, 3);
            int columns = 1;
            int[] split = Split(heights, 1, out double tallest);
            while (tallest > room && columns < maxColumns)
            {
                columns++;
                split = Split(heights, columns, out tallest);
            }
            if (columns > 1)
            {
                _columns = columns;
                for (int i = 0; i < _units.Count; i++) _unitColumn[_units[i].Key] = split[i];
                PlaceUnits();
                // Width set during layout does not resize the window: fix the panel's width and let the
                // window size itself around it.
                _propertiesPanel.Width = columns * _columnWidth + (columns - 1) * ColumnGap;
                Width = double.NaN;
                SizeToContent = SizeToContent.WidthAndHeight;
                MaxHeight = maxWindow;
            }
            else if (tallest > MaxHeight - 120)
            {
                // One column still fits once the dialog may use the screen's height.
                MaxHeight = maxWindow;
            }
        }
        return base.MeasureOverride(availableSize);
    }

    /// <summary>
    /// Cut the units, in order, into <paramref name="columns"/> runs with the shortest tallest column; returns
    /// each unit's column and that height.
    /// </summary>
    private static int[] Split(double[] heights, int columns, out double tallest)
    {
        const double spacing = 14;
        int n = heights.Length;
        // best[k, i]: the smallest tallest column for the first i units in k columns.
        var best = new double[columns + 1, n + 1];
        var cut = new int[columns + 1, n + 1];
        for (int k = 0; k <= columns; k++)
            for (int i = 0; i <= n; i++) best[k, i] = double.PositiveInfinity;
        best[0, 0] = 0;
        for (int k = 1; k <= columns; k++)
        {
            for (int i = 0; i <= n; i++)
            {
                double run = 0;
                for (int j = i; j >= 0; j--)
                {
                    // Units j..i-1 form column k.
                    if (j < i) run += heights[j] + (j < i - 1 ? spacing : 0);
                    if (double.IsPositiveInfinity(best[k - 1, j])) continue;
                    double v = Math.Max(best[k - 1, j], run);
                    if (v < best[k, i]) { best[k, i] = v; cut[k, i] = j; }
                }
            }
        }
        tallest = best[columns, n];
        var result = new int[n];
        for (int k = columns, i = n; k >= 1; k--)
        {
            int j = cut[k, i];
            for (int u = j; u < i; u++) result[u] = k - 1;
            i = j;
        }
        return result;
    }

    /// <summary>Put one setting back to its default; the rows are rebuilt from the config.</summary>
    private void ResetProperty(EffectProperty p)
    {
        _config[p.Name] = EffectConfig.InitialValue(p);
        BuildRows();
        SchedulePreview();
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
                return cb;
            }
            case EffectPropertyType.Point:
            {
                editor = PointEditor(p);
                break;
            }
            case EffectPropertyType.Angle:
            {
                double max = p.Max > p.Min ? p.Max : p.Min + 360;
                var dial = new StudioAngleDial(_config.GetDouble(p.Name), p.Min, max);
                var (slider, stepper, sliderRow) = SliderWithStepper(p, _config.GetDouble(p.Name), p.Min, max, 1, "0");
                bool syncing = false;
                dial.ValueChanged += v => { if (syncing) return; syncing = true; slider.Value = v; syncing = false; };
                slider.ValueChanged += v => { if (syncing) return; syncing = true; dial.Value = v; syncing = false; };
                stepper.ValueChanged += v => { if (syncing) return; syncing = true; dial.Value = v; syncing = false; };
                var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,10,*") };
                Grid.SetColumn(dial, 0);
                Grid.SetColumn(sliderRow, 2);
                panel.Children.Add(dial);
                panel.Children.Add(sliderRow);
                editor = panel;
                break;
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
                StudioColorWheel? wheel = p.ColorWheel ? new StudioColorWheel { Color = color } : null;
                void Show(ColorBgra c)
                {
                    color = c;
                    swatch.Background = new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B));
                    hexText.Text = $"#{c.ToHex()}";
                    _config[p.Name] = c;
                    SchedulePreview();
                }
                button.Click += async (_, _) =>
                {
                    var dlg = new ColorPickerDialog(color);
                    if (await dlg.ShowDialog<bool>(this))
                    {
                        Show(dlg.SelectedColor);
                        if (wheel is not null) wheel.Color = color;
                    }
                };
                if (wheel is null)
                {
                    editor = button;
                    break;
                }
                // Colour-wheel style (Paint.NET plugins): the wheel inline, the swatch button beside it for exact values.
                wheel.ColorChanged += Show;
                editHint.IsVisible = false;
                button.VerticalAlignment = VerticalAlignment.Bottom;
                var wheelRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,12,*") };
                Grid.SetColumn(wheel, 0);
                Grid.SetColumn(button, 2);
                wheelRow.Children.Add(wheel);
                wheelRow.Children.Add(button);
                editor = wheelRow;
                break;
            }
            case EffectPropertyType.Layer:
            {
                var names = _context.Layers.Select(l => l.Name).ToArray();
                int idx = names.Length == 0 ? 0 : Math.Clamp(_config.GetInt(p.Name), 0, names.Length - 1);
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
                if (p.Multiline)
                {
                    // Enter starts a new line here instead of pressing the default OK button.
                    tb.AcceptsReturn = true;
                    tb.TextWrapping = TextWrapping.Wrap;
                    tb.MinHeight = 66;
                    tb.MaxHeight = 140;
                    tb.Height = double.NaN;
                    tb.VerticalContentAlignment = VerticalAlignment.Top;
                    ScrollViewer.SetVerticalScrollBarVisibility(tb, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
                }
                tb.TextChanged += (_, _) => { _config[p.Name] = (tb.Text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n'); SchedulePreview(); };
                editor = tb;
                break;
            }
            case EffectPropertyType.Action:
            {
                var button = new Button { Content = p.DisplayName, Classes = { "dialog-btn" }, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                button.Click += (_, _) => { _config[p.Name] = _config.GetInt(p.Name) + 1; SchedulePreview(); };
                _editors[p.Name] = button;
                return button;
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
            default:
            {
                double max = p.Max > p.Min ? p.Max : p.Min + 1;
                double step = p.Type == EffectPropertyType.Int ? 1 : (p.Step > 0 ? p.Step : 0.01);
                string fmt = p.Type == EffectPropertyType.Int ? "0" : (step < 0.1 ? "0.00" : step < 1 ? "0.0" : "0");
                editor = SliderWithStepper(p, _config.GetDouble(p.Name), p.Min, max, step, fmt).Row;
                break;
            }
        }
        _editors[p.Name] = editor;
        // A curve set carries its own mode list and Reset button, so it needs no caption row.
        if (p.Type == EffectPropertyType.CurveSet) return editor;
        bool resettable = p.Type is not (EffectPropertyType.String or EffectPropertyType.File or EffectPropertyType.Layer);
        return Row(p, editor, resettable ? () => ResetProperty(p) : null);
    }

    /// <summary>
    /// The slider and number box pair every numeric setting uses, kept in step and writing the config. The
    /// returned grid holds the slider (stretching) and the box; it is also what <see cref="_editors"/> keeps.
    /// </summary>
    private (StudioTrackSlider Slider, StudioNumberStepper Stepper, Grid Row) SliderWithStepper(
        EffectProperty p, double value, double min, double max, double step, string fmt)
    {
        var slider = new StudioTrackSlider(value, min, max, step) { HorizontalAlignment = HorizontalAlignment.Stretch, Width = double.NaN };
        var stepper = new StudioNumberStepper(value, min, max, step, fmt) { Width = 92 };
        bool syncing = false;
        void Set(double v)
        {
            _config[p.Name] = p.Type == EffectPropertyType.Int ? (int)Math.Round(v) : v;
            SchedulePreview();
        }
        slider.ValueChanged += v =>
        {
            if (syncing) return;
            syncing = true;
            stepper.Value = v;
            syncing = false;
            Set(v);
        };
        stepper.ValueChanged += v =>
        {
            if (syncing) return;
            syncing = true;
            slider.Value = v;
            syncing = false;
            Set(v);
        };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(slider, 0);
        Grid.SetColumn(stepper, 2);
        row.Children.Add(slider);
        row.Children.Add(stepper);
        return (slider, stepper, row);
    }

    /// <summary>
    /// A point setting: a small copy of the image to click or drag the point onto (for points that are a place
    /// on the image), and X/Y boxes for exact values.
    /// </summary>
    private Control PointEditor(EffectProperty p)
    {
        var point = _config.GetPoint(p.Name);
        bool centered = p.PointSpace == PointSpace.Centered;
        double min = centered ? -1 : p.PointSpace == PointSpace.Free ? -10000 : 0;
        double max = centered ? 1 : p.PointSpace == PointSpace.Free ? 10000 : 1;
        // Some effects let a point go past the image edge; widen the boxes rather than clamp a default.
        min = Math.Min(min, Math.Min(point.X, point.Y));
        max = Math.Max(max, Math.Max(point.X, point.Y));
        var x = new StudioNumberStepper(point.X, min, max, 0.01, "0.00") { HorizontalAlignment = HorizontalAlignment.Stretch, Width = double.NaN };
        var y = new StudioNumberStepper(point.Y, min, max, 0.01, "0.00") { HorizontalAlignment = HorizontalAlignment.Stretch, Width = double.NaN };
        var boxes = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,12,Auto,*") };
        var lx = new TextBlock { Text = "X", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var ly = new TextBlock { Text = "Y", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        Grid.SetColumn(lx, 0); Grid.SetColumn(x, 1);
        Grid.SetColumn(ly, 3); Grid.SetColumn(y, 4);
        boxes.Children.Add(lx); boxes.Children.Add(x);
        boxes.Children.Add(ly); boxes.Children.Add(y);

        StudioPanPicker? picker = null;
        if (p.PointSpace != PointSpace.Free)
        {
            picker = new StudioPanPicker();
            (double, double) ToFraction(double vx, double vy) => centered ? ((vx + 1) / 2, (vy + 1) / 2) : (vx, vy);
            picker.Fraction = ToFraction(point.X, point.Y);
            _panThumb ??= Task.Run(BuildPanThumb);
            var pickerRef = picker;
            _panThumb.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) Dispatcher.UIThread.Post(() => pickerRef.Image = t.Result);
            });
            picker.FractionChanged += (fx, fy) =>
            {
                double vx = Math.Round(centered ? fx * 2 - 1 : fx, 3), vy = Math.Round(centered ? fy * 2 - 1 : fy, 3);
                x.Value = vx;
                y.Value = vy;
                _config[p.Name] = new PointD(vx, vy);
                SchedulePreview();
            };
            x.ValueChanged += _ => pickerRef.Fraction = ToFraction(x.Value, y.Value);
            y.ValueChanged += _ => pickerRef.Fraction = ToFraction(x.Value, y.Value);
        }
        x.ValueChanged += _ => { _config[p.Name] = new PointD(x.Value, y.Value); SchedulePreview(); };
        y.ValueChanged += _ => { _config[p.Name] = new PointD(x.Value, y.Value); SchedulePreview(); };

        var stack = new StackPanel { Spacing = 6 };
        if (picker is not null) stack.Children.Add(picker);
        stack.Children.Add(boxes);
        return stack;
    }

    /// <summary>The source layer over a checkerboard, small enough for the point picker.</summary>
    private WriteableBitmap BuildPanThumb()
    {
        double scale = Math.Min(1.0, PanThumbMax / (double)Math.Max(_source.Width, _source.Height));
        int tw = Math.Max(1, (int)Math.Round(_source.Width * scale));
        int th = Math.Max(1, (int)Math.Round(_source.Height * scale));
        using var scaled = scale >= 1 ? _source.Clone() : Resampler.Resample(_source, tw, th, ResamplingAlgorithm.Bilinear);
        var light = new ColorBgra(222, 222, 226, 255);
        var dark = new ColorBgra(178, 178, 186, 255);
        var px = scaled.Pixels;
        for (int yy = 0; yy < th; yy++)
        {
            for (int xx = 0; xx < tw; xx++)
            {
                var bg = ((xx / 6 + yy / 6) & 1) == 0 ? light : dark;
                var c = px[yy * tw + xx];
                px[yy * tw + xx] = c.A == 255 ? c : BlendOps.Blend(bg, c, LayerBlendMode.Normal, 255);
            }
        }
        return BitmapHelper.ToWriteableBitmap(scaled);
    }

    private static string FileLabel(string path) => string.IsNullOrEmpty(path) ? "No file chosen" : System.IO.Path.GetFileName(path);

    /// <summary>Red, green and blue histograms of the visible pixels, sampled on large images.</summary>
    private static long[][] RgbHistograms(Surface source)
    {
        var r = new long[256]; var g = new long[256]; var b = new long[256];
        var px = source.Pixels;
        int step = Math.Max(1, px.Length / 2_000_000);
        for (int i = 0; i < px.Length; i += step)
        {
            var c = px[i];
            if (c.A == 0) continue;
            r[c.R]++; g[c.G]++; b[c.B]++;
        }
        return new[] { r, g, b };
    }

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

    /// <summary>One setting: its name (and unit) over the control, with a small reset arrow on the right.</summary>
    private static Control Row(EffectProperty property, Control editor, Action? reset)
    {
        string label = property.DisplayName;
        string? unit = property.Units ?? (property.Type == EffectPropertyType.Angle ? "°" : null);
        // No caption: the control continues the setting above it (Paint.NET's blank display name).
        if (property.Type == EffectPropertyType.Action) return editor;
        if (string.IsNullOrEmpty(label)) return new Border { Child = editor, Margin = new Thickness(0, -6, 0, 0) };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), MinHeight = 18 };
        var title = new TextBlock
        {
            Text = unit is null ? label : $"{label} ({unit})",
            FontSize = 12,
            Opacity = 0.85,
            VerticalAlignment = VerticalAlignment.Center,
        };
        header.Children.Add(title);
        if (reset is not null)
        {
            var button = new Button
            {
                Content = ToolIcons.CreateActionIcon("reset-value", 12),
                Classes = { "stepper-btn" },
                Width = 22,
                Height = 18,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(button, $"Reset {label.ToLowerInvariant()} to its default");
            button.Click += (_, _) => reset();
            Grid.SetColumn(button, 1);
            header.Children.Add(button);
        }
        return new StackPanel { Spacing = 5, Children = { header, editor } };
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

    private void SchedulePreview()
    {
        _configVersion++;
        UpdateEnabled();
        _debounce.Stop();
        _debounce.Start();
    }

    private RectI PreviewRegion => _selection?.GetBounds() ?? _source.Bounds;

    /// <summary>Render the current settings at full resolution and show them on the canvas.</summary>
    private async void StartPreview()
    {
        if (_closed) return;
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
        var progress = new Progress<double>(v => { if (_renderCts == cts) _progress.Value = Math.Clamp(v, 0, 1); });
        try
        {
            var result = await Task.Run(() =>
            {
                RectI? roi = selection?.GetBounds();
                using var rendered = EffectRenderer.Render(effect, source, config, roi, cts.Token, progress, _effectContext);
                cts.Token.ThrowIfCancellationRequested();
                var full = source.Clone();
                EffectRenderer.ApplyMasked(full, rendered, selection);
                return full;
            }, cts.Token);
            if (cts.IsCancellationRequested || _closed)
            {
                result.Dispose();
                return;
            }
            _result?.Dispose();
            _result = result;
            _resultVersion = version;
            _context.ShowOnCanvas?.Invoke(_result, PreviewRegion);
            _status.Text = string.Empty;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _status.Text = $"Preview failed: {ex.Message}";
            ToolTip.SetTip(_status, ex.Message);
        }
        finally
        {
            if (_renderCts == cts) _progress.IsVisible = false;
        }
    }
}
