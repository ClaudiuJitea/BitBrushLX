using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BitBrush.Core;

namespace BitBrush.App.Controls;

/// <summary>Compact RGBA/HSV/hex colour editor with custom interactive gradient channel bars.</summary>
public sealed class ColorEditor : UserControl
{
    private readonly Border _preview;
    private readonly ColorChannelBar _r;
    private readonly ColorChannelBar _g;
    private readonly ColorChannelBar _b;
    private readonly ColorChannelBar _a;
    private readonly ColorChannelBar _h;
    private readonly ColorChannelBar _s;
    private readonly ColorChannelBar _v;
    private readonly TextBox _hex;
    private readonly SvPlane _plane;
    private readonly ColorChannelBar _pickHue;
    private readonly ColorChannelBar _pickAlpha;
    private ColorBgra _color = ColorBgra.Black;
    private bool _updating;
    // Hue and saturation are undefined for greys/black; remember the last meaningful ones so dragging the
    // value down to black and back does not snap the hue to red.
    private double _hue;
    private double _sat;

    public ColorEditor() : this(true, compact: true) { }

    /// <param name="compact">
    /// Inspector layout: a saturation/value plane with hue and alpha strips, and a Picker/RGB/HSV switch so only one
    /// group of controls takes space. The non-compact (dialog) layout shows the plane and every slider.
    /// </param>
    public ColorEditor(bool showAlpha, bool compact = false)
    {
        var panel = new StackPanel { Spacing = 2 };
        _plane = new SvPlane { Height = compact ? 112 : 150, Margin = new Thickness(0, 0, 0, 6) };
        _plane.Changed += (sv, vv) => FromPlane(sv, vv);
        _pickHue = MakeBar(360);
        _pickHue.Height = 14;
        _pickAlpha = MakeBar(255, checkerboard: true);
        _pickAlpha.Height = 14;

        _r = MakeBar(255);
        _g = MakeBar(255);
        _b = MakeBar(255);
        _a = MakeBar(255, checkerboard: true);
        _h = MakeBar(360);
        _s = MakeBar(100);
        _v = MakeBar(100);
        _pickHue.ValueChanged += v => { if (!_updating) { _hue = v; FromPlane(_plane.S, _plane.V); } };
        _pickAlpha.ValueChanged += v => { if (!_updating) { _a.Value = v; } };

        var pickerGroup = new StackPanel { Spacing = 6 };
        pickerGroup.Children.Add(_plane);
        pickerGroup.Children.Add(_pickHue);
        if (showAlpha) pickerGroup.Children.Add(_pickAlpha);
        var rgbGroup = new StackPanel { Spacing = 2 };
        rgbGroup.Children.Add(Row("R", _r));
        rgbGroup.Children.Add(Row("G", _g));
        rgbGroup.Children.Add(Row("B", _b));
        if (showAlpha) rgbGroup.Children.Add(Row("A", _a));
        var hsvGroup = new StackPanel { Spacing = 2 };
        hsvGroup.Children.Add(Row("H", _h));
        hsvGroup.Children.Add(Row("S", _s));
        hsvGroup.Children.Add(Row("V", _v));

        if (compact)
        {
            var groups = new Control[] { pickerGroup, rgbGroup, hsvGroup };
            var segmented = new SegmentedSwitch("Picker", "RGB", "HSV") { Margin = new Thickness(0, 0, 0, 8) };
            segmented.SelectionChanged += i => { for (int k = 0; k < groups.Length; k++) groups[k].IsVisible = k == i; };
            rgbGroup.IsVisible = hsvGroup.IsVisible = false;
            panel.Children.Add(segmented);
            panel.Children.Add(pickerGroup);
            panel.Children.Add(rgbGroup);
            panel.Children.Add(hsvGroup);
        }
        else
        {
            pickerGroup.Children.Remove(_pickAlpha);
            pickerGroup.Margin = new Thickness(0, 0, 0, 8);
            panel.Children.Add(pickerGroup);
            panel.Children.Add(rgbGroup);
            panel.Children.Add(new Border { Classes = { "divider-h" }, Margin = new Thickness(0, 3) });
            panel.Children.Add(hsvGroup);
        }

        _h.TrackBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Avalonia.Media.Color.FromRgb(255, 0, 0), 0.00),
                new GradientStop(Avalonia.Media.Color.FromRgb(255, 255, 0), 1.0 / 6.0),
                new GradientStop(Avalonia.Media.Color.FromRgb(0, 255, 0), 2.0 / 6.0),
                new GradientStop(Avalonia.Media.Color.FromRgb(0, 255, 255), 3.0 / 6.0),
                new GradientStop(Avalonia.Media.Color.FromRgb(0, 0, 255), 4.0 / 6.0),
                new GradientStop(Avalonia.Media.Color.FromRgb(255, 0, 255), 5.0 / 6.0),
                new GradientStop(Avalonia.Media.Color.FromRgb(255, 0, 0), 1.00),
            },
        };

        _pickHue.TrackBrush = _h.TrackBrush;
        _preview = new Border
        {
            Height = 24,
            CornerRadius = new CornerRadius(5),
            BorderBrush = new SolidColorBrush(Avalonia.Media.Color.FromArgb(90, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(8, 0, 0, 0),
        };
        _hex = new TextBox
        {
            Watermark = "AARRGGBB",
            FontSize = 11.5,
            FontFamily = new FontFamily("monospace"),
            MinHeight = 26,
            Padding = new Thickness(6, 3),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _hex.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyHex(); };
        _hex.LostFocus += (_, _) => ApplyHex();

        var footer = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,110,*"),
            Margin = new Thickness(0, 4, 0, 0),
        };
        var hexLabel = new TextBlock
        {
            Text = "HEX",
            FontSize = 10,
            FontWeight = FontWeight.SemiBold,
            Opacity = 0.58,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        var hash = new TextBlock
        {
            Text = "#",
            FontSize = 11.5,
            FontFamily = new FontFamily("monospace"),
            Opacity = 0.6,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 4, 0),
        };
        Grid.SetColumn(hexLabel, 0);
        Grid.SetColumn(hash, 1);
        Grid.SetColumn(_hex, 2);
        Grid.SetColumn(_preview, 3);
        footer.Children.Add(hexLabel);
        footer.Children.Add(hash);
        footer.Children.Add(_hex);
        footer.Children.Add(_preview);
        panel.Children.Add(footer);

        Content = panel;
        _r.ValueChanged += _ => FromSliders();
        _g.ValueChanged += _ => FromSliders();
        _b.ValueChanged += _ => FromSliders();
        _a.ValueChanged += _ => FromSliders();
        _h.ValueChanged += _ => FromHsvSliders();
        _s.ValueChanged += _ => FromHsvSliders();
        _v.ValueChanged += _ => FromHsvSliders();
        UpdateUi();
    }

    public event EventHandler<ColorBgra>? ColorChanged;

    public bool ShowPreview
    {
        get => _preview.IsVisible;
        set => _preview.IsVisible = value;
    }

    public ColorBgra Color
    {
        get => _color;
        set
        {
            if (_color == value) return;
            _color = value;
            UpdateUi();
            ColorChanged?.Invoke(this, _color);
        }
    }

    private static ColorChannelBar MakeBar(double max, bool checkerboard = false) => new()
    {
        Maximum = max,
        ShowCheckerboard = checkerboard,
        Height = 18,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static Control Row(string label, ColorChannelBar bar)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("16,*,30"), Height = 20 };
        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 10.5,
            FontWeight = FontWeight.SemiBold,
            Opacity = 0.72,
        };
        Grid.SetColumn(text, 0);

        bar.Margin = new Thickness(2, 0);
        Grid.SetColumn(bar, 1);

        var value = new TextBlock
        {
            Text = ((int)Math.Round(bar.Value)).ToString(),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 10.5,
            FontFamily = new FontFamily("monospace"),
            TextAlignment = TextAlignment.Right,
            Opacity = 0.85,
        };
        bar.ValueChanged += v => value.Text = ((int)Math.Round(v)).ToString();
        Grid.SetColumn(value, 2);

        grid.Children.Add(text);
        grid.Children.Add(bar);
        grid.Children.Add(value);
        return grid;
    }

    private void FromSliders()
    {
        if (_updating) return;
        _color = new ColorBgra((byte)Math.Round(_b.Value), (byte)Math.Round(_g.Value), (byte)Math.Round(_r.Value), (byte)Math.Round(_a.Value));
        UpdateUi(updateSliders: false);
        ColorChanged?.Invoke(this, _color);
    }

    private void UpdateUi(bool updateSliders = true)
    {
        _updating = true;
        if (updateSliders)
        {
            _r.Value = _color.R;
            _g.Value = _color.G;
            _b.Value = _color.B;
            _a.Value = _color.A;
        }
        var (h, sat, val) = RgbToHsv(_color);
        if (val > 0.004 && sat > 0.004) _hue = h;
        if (val > 0.004) _sat = sat;
        h = _hue;
        sat = val > 0.004 ? sat : _sat;
        _h.Value = h;
        _s.Value = sat * 100;
        _v.Value = val * 100;
        _plane.Hue = h;
        _plane.S = sat;
        _plane.V = val;
        _plane.InvalidateVisual();
        _pickHue.Value = h;
        _pickAlpha.Value = _color.A;

        _r.TrackBrush = HorizontalGradient(
            Avalonia.Media.Color.FromRgb(0, _color.G, _color.B),
            Avalonia.Media.Color.FromRgb(255, _color.G, _color.B));
        _g.TrackBrush = HorizontalGradient(
            Avalonia.Media.Color.FromRgb(_color.R, 0, _color.B),
            Avalonia.Media.Color.FromRgb(_color.R, 255, _color.B));
        _b.TrackBrush = HorizontalGradient(
            Avalonia.Media.Color.FromRgb(_color.R, _color.G, 0),
            Avalonia.Media.Color.FromRgb(_color.R, _color.G, 255));
        _a.TrackBrush = HorizontalGradient(
            Avalonia.Media.Color.FromArgb(0, _color.R, _color.G, _color.B),
            Avalonia.Media.Color.FromArgb(255, _color.R, _color.G, _color.B));
        _pickAlpha.TrackBrush = _a.TrackBrush;

        var fullHue = HsvToRgb(h / 360.0, 1.0, Math.Max(0.25, val), 255);
        var grayVal = HsvToRgb(h / 360.0, 0.0, val, 255);
        _s.TrackBrush = HorizontalGradient(
            Avalonia.Media.Color.FromRgb(grayVal.R, grayVal.G, grayVal.B),
            Avalonia.Media.Color.FromRgb(fullHue.R, fullHue.G, fullHue.B));

        var maxVal = HsvToRgb(h / 360.0, sat, 1.0, 255);
        _v.TrackBrush = HorizontalGradient(
            Colors.Black,
            Avalonia.Media.Color.FromRgb(maxVal.R, maxVal.G, maxVal.B));

        var pureHue = HsvToRgb(h / 360.0, 1.0, 1.0, 255);
        _r.ThumbAccent = Avalonia.Media.Color.FromRgb(_color.R, _color.G, _color.B);
        _g.ThumbAccent = Avalonia.Media.Color.FromRgb(_color.R, _color.G, _color.B);
        _b.ThumbAccent = Avalonia.Media.Color.FromRgb(_color.R, _color.G, _color.B);
        _a.ThumbAccent = Avalonia.Media.Color.FromRgb(_color.R, _color.G, _color.B);
        _h.ThumbAccent = Avalonia.Media.Color.FromRgb(pureHue.R, pureHue.G, pureHue.B);
        _pickHue.ThumbAccent = _h.ThumbAccent;
        _pickAlpha.ThumbAccent = _a.ThumbAccent;
        _pickHue.InvalidateVisual();
        _pickAlpha.InvalidateVisual();
        _s.ThumbAccent = Avalonia.Media.Color.FromRgb(_color.R, _color.G, _color.B);
        _v.ThumbAccent = Avalonia.Media.Color.FromRgb(_color.R, _color.G, _color.B);

        _r.InvalidateVisual();
        _g.InvalidateVisual();
        _b.InvalidateVisual();
        _a.InvalidateVisual();
        _h.InvalidateVisual();
        _s.InvalidateVisual();
        _v.InvalidateVisual();

        _preview.Background = new SolidColorBrush(Avalonia.Media.Color.FromArgb(_color.A, _color.R, _color.G, _color.B));
        _hex.Text = _color.ToHex();
        _updating = false;
    }

    private static LinearGradientBrush HorizontalGradient(Avalonia.Media.Color start, Avalonia.Media.Color end) => new()
    {
        StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(start, 0),
            new GradientStop(end, 1),
        },
    };

    private void FromPlane(double s, double v)
    {
        if (_updating) return;
        _sat = s;
        var rgb = HsvToRgb(_hue / 360.0, s, v, _color.A);
        _updating = true;
        _color = rgb;
        _r.Value = rgb.R; _g.Value = rgb.G; _b.Value = rgb.B;
        _updating = false;
        UpdateUi(updateSliders: false);
        ColorChanged?.Invoke(this, _color);
    }

    private void FromHsvSliders()
    {
        if (_updating) return;
        _hue = _h.Value;
        _sat = _s.Value / 100.0;
        _updating = true;
        var rgb = HsvToRgb(_h.Value / 360.0, _s.Value / 100.0, _v.Value / 100.0, _color.A);
        _color = rgb;
        _r.Value = rgb.R; _g.Value = rgb.G; _b.Value = rgb.B;
        _updating = false;
        UpdateUi(updateSliders: false);
        ColorChanged?.Invoke(this, _color);
    }

    private static (double H, double S, double V) RgbToHsv(ColorBgra c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double v = max, s = max <= 0 ? 0 : (max - min) / max;
        double h = 0;
        if (max - min > 1e-9)
        {
            double d = max - min;
            if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6;
        }
        return (h * 360.0, s, v);
    }

    private static ColorBgra HsvToRgb(double h, double s, double v, byte a)
    {
        h = ((h % 1) + 1) % 1;
        s = Math.Clamp(s, 0, 1); v = Math.Clamp(v, 0, 1);
        double c = v * s;
        double x = c * (1 - Math.Abs((h * 6) % 2 - 1));
        double m = v - c;
        double r, g, b;
        int sector = (int)Math.Floor(h * 6) % 6;
        (r, g, b) = sector switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return ColorBgra.FromNormalized(r + m, g + m, b + m, a);
    }

    private void ApplyHex()
    {
        try
        {
            var c = ColorBgra.FromHex(_hex.Text ?? string.Empty);
            Color = c;
        }
        catch (Exception)
        {
            _hex.Text = _color.ToHex();
        }
    }

    private sealed class ColorChannelBar : Control
    {
        private static readonly IBrush CheckerLight = new SolidColorBrush(Avalonia.Media.Color.FromRgb(180, 184, 196));
        private static readonly IBrush CheckerDark = new SolidColorBrush(Avalonia.Media.Color.FromRgb(92, 96, 112));
        private static readonly IPen TrackBorder = new Pen(new SolidColorBrush(Avalonia.Media.Color.FromArgb(65, 255, 255, 255)), 1);
        private static readonly IPen ThumbOuterRing = new Pen(new SolidColorBrush(Avalonia.Media.Color.FromArgb(170, 10, 12, 18)), 1.5);
        private double _value;
        private bool _dragging;

        public double Maximum { get; set; } = 255;
        public IBrush? TrackBrush { get; set; }
        public bool ShowCheckerboard { get; set; }
        public Avalonia.Media.Color ThumbAccent { get; set; } = Colors.White;

        public double Value
        {
            get => _value;
            set
            {
                double clamped = Math.Clamp(Math.Round(value), 0, Maximum);
                if (Math.Abs(_value - clamped) < 1e-6) return;
                _value = clamped;
                InvalidateVisual();
                ValueChanged?.Invoke(_value);
            }
        }

        public event Action<double>? ValueChanged;

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            if (Bounds.Width < 16 || Bounds.Height < 10) return;

            const double pad = 6;
            const double trackH = 10;
            double trackW = Math.Max(4, Bounds.Width - pad * 2);
            double trackY = (Bounds.Height - trackH) / 2;
            var trackRect = new Rect(pad, trackY, trackW, trackH);

            if (ShowCheckerboard)
            {
                using (context.PushClip(new RoundedRect(trackRect, trackH / 2)))
                {
                    context.FillRectangle(CheckerDark, trackRect);
                    const double cell = 5;
                    for (int row = 0; row * cell < trackH; row++)
                    {
                        for (int col = 0; col * cell < trackW; col++)
                        {
                            if (((row + col) & 1) == 0)
                            {
                                context.FillRectangle(CheckerLight, new Rect(pad + col * cell, trackY + row * cell, cell, cell));
                            }
                        }
                    }
                }
            }

            if (TrackBrush is not null)
            {
                context.DrawRectangle(TrackBrush, TrackBorder, trackRect, trackH / 2, trackH / 2);
            }

            double t = Maximum <= 0 ? 0 : Math.Clamp(_value / Maximum, 0, 1);
            double cx = pad + t * trackW;
            double cy = Bounds.Height / 2;
            context.DrawEllipse(Brushes.White, ThumbOuterRing, new Point(cx, cy), 6, 6);
            context.DrawEllipse(new SolidColorBrush(ThumbAccent), null, new Point(cx, cy), 3.2, 3.2);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _dragging = true;
            e.Pointer.Capture(this);
            UpdateFromX(e.GetPosition(this).X);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (!_dragging) return;
            UpdateFromX(e.GetPosition(this).X);
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (!_dragging) return;
            _dragging = false;
            e.Pointer.Capture(null);
            UpdateFromX(e.GetPosition(this).X);
            e.Handled = true;
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            Value += e.Delta.Y >= 0 ? 1 : -1;
            e.Handled = true;
        }

        private void UpdateFromX(double x)
        {
            const double pad = 6;
            double trackW = Math.Max(1, Bounds.Width - pad * 2);
            double t = Math.Clamp((x - pad) / trackW, 0, 1);
            Value = t * Maximum;
        }
    }

    /// <summary>Saturation (x) × value (y) plane for the current hue, with a draggable ring thumb.</summary>
    private sealed class SvPlane : Control
    {
        public double Hue { get; set; }
        public double S { get; set; }
        public double V { get; set; }
        public event Action<double, double>? Changed;
        private bool _dragging;

        public SvPlane()
        {
            Cursor = new Cursor(StandardCursorType.Cross);
            ClipToBounds = false;
        }

        public override void Render(DrawingContext context)
        {
            var rect = new Rect(Bounds.Size);
            var hue = HsvToRgb(Hue / 360.0, 1, 1, 255);
            var geometry = new RectangleGeometry(rect, 6, 6);
            using (context.PushGeometryClip(geometry))
            {
                context.FillRectangle(new SolidColorBrush(Avalonia.Media.Color.FromRgb(hue.R, hue.G, hue.B)), rect);
                context.FillRectangle(new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Avalonia.Media.Color.FromArgb(0, 255, 255, 255), 1) },
                }, rect);
                context.FillRectangle(new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Avalonia.Media.Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Colors.Black, 1) },
                }, rect);
            }
            context.DrawRectangle(null, new Pen(new SolidColorBrush(Avalonia.Media.Color.FromArgb(50, 255, 255, 255)), 1), rect, 6, 6);
            var c = new Point(S * rect.Width, (1 - V) * rect.Height);
            var current = HsvToRgb(Hue / 360.0, S, V, 255);
            context.DrawEllipse(new SolidColorBrush(Avalonia.Media.Color.FromRgb(current.R, current.G, current.B)),
                new Pen(Brushes.White, 2.2), c, 7, 7);
            context.DrawEllipse(null, new Pen(new SolidColorBrush(Avalonia.Media.Color.FromArgb(110, 0, 0, 0)), 1), c, 8.2, 8.2);
        }

        private void Update(Point p)
        {
            S = Math.Clamp(p.X / Math.Max(1, Bounds.Width), 0, 1);
            V = Math.Clamp(1 - p.Y / Math.Max(1, Bounds.Height), 0, 1);
            InvalidateVisual();
            Changed?.Invoke(S, V);
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            _dragging = true;
            e.Pointer.Capture(this);
            Update(e.GetPosition(this));
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_dragging) Update(e.GetPosition(this));
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _dragging = false;
            e.Pointer.Capture(null);
        }
    }
}

/// <summary>Pill-shaped segmented control (one option selected), styled by the "segment" classes.</summary>
public sealed class SegmentedSwitch : Border
{
    private readonly List<ToggleButton> _buttons = new();
    public event Action<int>? SelectionChanged;
    public int SelectedIndex { get; private set; }

    // Lets the Border.segmented style (track background, padding, height) apply to this subclass.
    protected override Type StyleKeyOverride => typeof(Border);

    public SegmentedSwitch(params string[] options)
    {
        Classes.Add("segmented");
        var grid = new Grid();
        for (int i = 0; i < options.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            int index = i;
            var b = new ToggleButton { Content = options[i], Classes = { "segment" }, IsChecked = i == 0 };
            b.Click += (_, _) => Select(index);
            Grid.SetColumn(b, i);
            grid.Children.Add(b);
            _buttons.Add(b);
        }
        Child = grid;
    }

    public void Select(int index)
    {
        SelectedIndex = index;
        for (int i = 0; i < _buttons.Count; i++) _buttons[i].IsChecked = i == index;
        SelectionChanged?.Invoke(index);
    }
}
