using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace BitBrush.App.Controls;

/// <summary>Compact unified number stepper pill (- | value | +) for the tool options bar.</summary>
public sealed class StudioNumberStepper : Border
{
    private readonly TextBox _input;
    private double _value;
    private bool _updating;

    public StudioNumberStepper(double value, double min, double max, double increment = 1, string format = "0")
    {
        Minimum = min;
        Maximum = max;
        Increment = increment;
        FormatString = format;

        Classes.Add("studio-pill");
        Width = 104;
        Height = 28;
        VerticalAlignment = VerticalAlignment.Center;

        var dec = new Button
        {
            Classes = { "stepper-btn" },
            Content = ToolIcons.CreateActionIcon("minus", 10),
        };
        var inc = new Button
        {
            Classes = { "stepper-btn" },
            Content = ToolIcons.CreateActionIcon("add", 10),
        };
        _input = new TextBox
        {
            Classes = { "stepper-input" },
            FontSize = 11.5,
            FontFamily = new FontFamily("monospace"),
            TextAlignment = TextAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("24,*,24") };
        Grid.SetColumn(dec, 0);
        Grid.SetColumn(_input, 1);
        Grid.SetColumn(inc, 2);
        grid.Children.Add(dec);
        grid.Children.Add(_input);
        grid.Children.Add(inc);
        Child = grid;

        dec.Click += (_, _) => SetValue(_value - Increment, notify: true);
        inc.Click += (_, _) => SetValue(_value + Increment, notify: true);
        _input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                CommitInput();
                // In a dialog, Enter goes on to the default button; on the options bar it gives the keyboard back to the canvas.
                if (EnterPressed is not null) { EnterPressed(); e.Handled = true; }
            }
            else if (e.Key == Key.Up)
            {
                SetValue(_value + Increment, notify: true);
                e.Handled = true;
            }
            else if (e.Key == Key.Down)
            {
                SetValue(_value - Increment, notify: true);
                e.Handled = true;
            }
        };
        _input.TextChanged += (_, _) =>
        {
            if (_updating) return;
            if (double.TryParse(_input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
                parsed >= Minimum && parsed <= Maximum)
            {
                double normalized = Increment >= 1 ? Math.Round(parsed) : parsed;
                if (Math.Abs(_value - normalized) > 1e-6)
                {
                    _value = normalized;
                    ValueChanged?.Invoke(_value);
                }
            }
        };
        _input.LostFocus += (_, _) => CommitInput();
        DragScrub.Attach(_input, () => _value, v => SetValue(v, notify: true), Increment);

        SetValue(value, notify: false);
    }

    // Type selectors match the exact style key, so without this the Border.studio-pill
    // style (background, outline, rounded corners) never reaches the stepper.
    protected override Type StyleKeyOverride => typeof(Border);

    public double Minimum { get; }
    public double Maximum { get; }
    public double Increment { get; }
    public string FormatString { get; }

    public double Value
    {
        get => _value;
        set => SetValue(value, notify: false);
    }

    public event Action<double>? ValueChanged;

    /// <summary>Set by a host that has its own use for Enter once the value has been taken over.</summary>
    public Action? EnterPressed { get; set; }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        SetValue(_value + (e.Delta.Y >= 0 ? Increment : -Increment), notify: true);
        e.Handled = true;
    }

    private void CommitInput()
    {
        if (double.TryParse(_input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed))
        {
            SetValue(parsed, notify: true);
        }
        else
        {
            SyncText();
        }
    }

    private void SetValue(double value, bool notify)
    {
        double clamped = Math.Clamp(value, Minimum, Maximum);
        if (Increment >= 1) clamped = Math.Round(clamped);
        bool changed = Math.Abs(_value - clamped) > 1e-6;
        _value = clamped;
        SyncText();
        if (notify && changed) ValueChanged?.Invoke(_value);
    }

    private void SyncText()
    {
        if (_updating) return;
        _updating = true;
        _input.Text = _value.ToString(FormatString, CultureInfo.InvariantCulture);
        _updating = false;
    }
}

/// <summary>Sleek horizontal studio slider with filled accent track and centered crisp thumb.</summary>
public sealed class StudioTrackSlider : Control
{
    private static readonly IBrush DarkTrack = new SolidColorBrush(Color.FromRgb(56, 61, 78));
    private static readonly IBrush LightTrack = new SolidColorBrush(Color.FromRgb(206, 212, 224));
    private static readonly IBrush ActiveTrack = new SolidColorBrush(Color.FromRgb(59, 130, 246));
    private static readonly IPen ThumbRing = new Pen(new SolidColorBrush(Color.FromRgb(37, 99, 235)), 2);
    private double _value;
    private bool _dragging;

    public StudioTrackSlider() : this(0, 0, 100, 1) { }

    public StudioTrackSlider(double value, double minimum, double maximum, double step = 1)
    {
        Minimum = minimum;
        Maximum = maximum;
        Step = step > 0 ? step : 1;
        _value = Math.Clamp(value, minimum, maximum);
        Width = 96;
        Height = 22;
        VerticalAlignment = VerticalAlignment.Center;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Minimum { get; set; }
    public double Maximum { get; set; } = 100;
    public double Step { get; set; } = 1;

    public double Value
    {
        get => _value;
        set
        {
            double clamped = Math.Clamp(value, Minimum, Math.Max(Minimum, Maximum));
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

        bool light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        const double pad = 7;
        const double trackH = 4;
        double trackW = Math.Max(4, Bounds.Width - pad * 2);
        double trackY = (Bounds.Height - trackH) / 2;
        var fullRect = new Rect(pad, trackY, trackW, trackH);
        context.DrawRectangle(light ? LightTrack : DarkTrack, null, fullRect, 2, 2);

        double span = Math.Max(1e-6, Maximum - Minimum);
        double t = Math.Clamp((_value - Minimum) / span, 0, 1);
        double fillW = t * trackW;
        if (fillW > 0.5)
        {
            context.DrawRectangle(ActiveTrack, null, new Rect(pad, trackY, fillW, trackH), 2, 2);
        }

        double cx = pad + fillW;
        double cy = Bounds.Height / 2;
        context.DrawEllipse(Brushes.White, ThumbRing, new Point(cx, cy), 5.5, 5.5);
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
        double delta = Step > 0 ? Step : 1;
        Value += e.Delta.Y >= 0 ? delta : -delta;
        e.Handled = true;
    }

    private void UpdateFromX(double x)
    {
        const double pad = 7;
        double trackW = Math.Max(1, Bounds.Width - pad * 2);
        double t = Math.Clamp((x - pad) / trackW, 0, 1);
        double raw = Minimum + t * (Maximum - Minimum);
        if (Step > 0)
        {
            raw = Minimum + Math.Round((raw - Minimum) / Step) * Step;
        }
        Value = Math.Clamp(raw, Minimum, Maximum);
    }
}

/// <summary>
/// Round angle chooser: a dial with a needle. 0° points right and angles grow counter-clockwise; the value
/// stays within the property's range ([-180, 180] or [0, 360]). Shift snaps to 15° steps.
/// </summary>
public sealed class StudioAngleDial : Control
{
    private static readonly IBrush Needle = new SolidColorBrush(Color.FromRgb(59, 130, 246));
    private double _value;
    private bool _dragging;

    public StudioAngleDial(double value, double minimum, double maximum)
    {
        Minimum = minimum;
        Maximum = maximum;
        _value = Math.Clamp(value, minimum, maximum);
        Width = 44;
        Height = 44;
        Cursor = new Cursor(StandardCursorType.Hand);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public double Minimum { get; }
    public double Maximum { get; }

    public double Value
    {
        get => _value;
        set
        {
            double clamped = Math.Clamp(value, Minimum, Maximum);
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
        bool light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
        var center = new Point(Bounds.Width / 2, Bounds.Height / 2);
        double r = Math.Min(Bounds.Width, Bounds.Height) / 2 - 1.5;
        var face = new SolidColorBrush(light ? Color.FromRgb(236, 239, 245) : Color.FromRgb(34, 38, 50));
        var rim = new Pen(new SolidColorBrush(light ? Color.FromRgb(190, 196, 210) : Color.FromRgb(70, 76, 94)), 1);
        context.DrawEllipse(face, rim, center, r, r);
        // Quarter ticks.
        for (int i = 0; i < 4; i++)
        {
            double a = i * Math.PI / 2;
            var outer = new Point(center.X + Math.Cos(a) * r, center.Y - Math.Sin(a) * r);
            var inner = new Point(center.X + Math.Cos(a) * (r - 4), center.Y - Math.Sin(a) * (r - 4));
            context.DrawLine(rim, inner, outer);
        }
        double rad = _value * Math.PI / 180;
        var tip = new Point(center.X + Math.Cos(rad) * (r - 3), center.Y - Math.Sin(rad) * (r - 3));
        context.DrawLine(new Pen(Needle, 2, lineCap: PenLineCap.Round), center, tip);
        context.DrawEllipse(Needle, null, center, 2.5, 2.5);
        context.DrawEllipse(Brushes.White, new Pen(Needle, 1.5), tip, 3, 3);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        SetFrom(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        SetFrom(e);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        Value += e.Delta.Y >= 0 ? 1 : -1;
        e.Handled = true;
    }

    private void SetFrom(PointerEventArgs e)
    {
        var pos = e.GetPosition(this);
        double dx = pos.X - Bounds.Width / 2, dy = Bounds.Height / 2 - pos.Y;
        if (dx * dx + dy * dy < 4) return;
        double deg = Math.Atan2(dy, dx) * 180 / Math.PI; // -180..180
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) deg = Math.Round(deg / 15) * 15;
        else deg = Math.Round(deg);
        // Bring the angle into the property's range: try the equivalent turns before clamping.
        foreach (double candidate in new[] { deg, deg + 360, deg - 360 })
        {
            if (candidate >= Minimum && candidate <= Maximum) { Value = candidate; return; }
        }
        Value = deg;
    }
}

/// <summary>
/// Click-to-place picker for a point effect property: a small copy of the image with a crosshair at the
/// point. Coordinates are reported in 0..1 image fractions; the caller maps them to the property's space.
/// </summary>
public sealed class StudioPanPicker : Control
{
    private static readonly IPen CrossDark = new Pen(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0)), 3);
    private static readonly IPen CrossLight = new Pen(Brushes.White, 1.2);
    private Avalonia.Media.Imaging.Bitmap? _image;
    private double _x = 0.5, _y = 0.5;
    private bool _dragging;

    public StudioPanPicker()
    {
        Height = 120;
        Cursor = new Cursor(StandardCursorType.Cross);
        ClipToBounds = true;
    }

    public Avalonia.Media.Imaging.Bitmap? Image
    {
        get => _image;
        set { _image = value; InvalidateVisual(); }
    }

    /// <summary>The point as fractions of the image; values outside 0..1 are drawn at the edge.</summary>
    public (double X, double Y) Fraction
    {
        get => (_x, _y);
        set { _x = value.X; _y = value.Y; InvalidateVisual(); }
    }

    public event Action<double, double>? FractionChanged;

    private Rect ImageRect()
    {
        double iw = _image?.Size.Width ?? 4, ih = _image?.Size.Height ?? 3;
        double scale = Math.Min(Bounds.Width / iw, Bounds.Height / ih);
        double w = iw * scale, h = ih * scale;
        return new Rect((Bounds.Width - w) / 2, (Bounds.Height - h) / 2, w, h);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var rect = ImageRect();
        if (_image is not null) context.DrawImage(_image, new Rect(_image.Size), rect);
        else context.DrawRectangle(new SolidColorBrush(Color.FromArgb(40, 128, 128, 128)), null, rect);
        context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)), 1), rect);
        double px = rect.X + Math.Clamp(_x, 0, 1) * rect.Width, py = rect.Y + Math.Clamp(_y, 0, 1) * rect.Height;
        foreach (var pen in new[] { CrossDark, CrossLight })
        {
            context.DrawLine(pen, new Point(px - 8, py), new Point(px - 3, py));
            context.DrawLine(pen, new Point(px + 3, py), new Point(px + 8, py));
            context.DrawLine(pen, new Point(px, py - 8), new Point(px, py - 3));
            context.DrawLine(pen, new Point(px, py + 3), new Point(px, py + 8));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        SetFrom(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        SetFrom(e);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void SetFrom(PointerEventArgs e)
    {
        var rect = ImageRect();
        var pos = e.GetPosition(this);
        _x = Math.Clamp((pos.X - rect.X) / Math.Max(1, rect.Width), 0, 1);
        _y = Math.Clamp((pos.Y - rect.Y) / Math.Max(1, rect.Height), 0, 1);
        InvalidateVisual();
        FractionChanged?.Invoke(_x, _y);
    }
}

/// <summary>
/// Inline colour wheel for an effect colour, like Paint.NET's property colour wheel: hue around the circle,
/// saturation from the centre out, and a brightness bar beside it. Alpha is kept as it is.
/// </summary>
public sealed class StudioColorWheel : Control
{
    private const double BarWidth = 12;
    private const double Gap = 10;
    private Avalonia.Media.Imaging.WriteableBitmap? _wheel;
    private double _h, _s, _v = 1;
    private byte _alpha = 255;
    private int _drag; // 0 none, 1 wheel, 2 brightness bar

    public StudioColorWheel()
    {
        Width = 92 + Gap + BarWidth;
        Height = 92;
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public event Action<BitBrush.Core.ColorBgra>? ColorChanged;

    public BitBrush.Core.ColorBgra Color
    {
        get => FromHsv(_h, _s, _v, _alpha);
        set
        {
            (_h, _s, _v) = ToHsv(value);
            _alpha = value.A;
            InvalidateVisual();
        }
    }

    private double Diameter => Math.Min(Bounds.Height, Bounds.Width - Gap - BarWidth);

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double d = Diameter;
        if (d < 8) return;
        int size = (int)Math.Round(d);
        if (_wheel is null || _wheel.PixelSize.Width != size) _wheel = BuildWheel(size);
        context.DrawImage(_wheel, new Rect(0, 0, size, size));
        double r = d / 2;
        double angle = _h * Math.PI / 180;
        var marker = new Point(r + Math.Cos(angle) * _s * (r - 1), r - Math.Sin(angle) * _s * (r - 1));
        context.DrawEllipse(null, new Pen(Brushes.Black, 2.5), marker, 4.5, 4.5);
        context.DrawEllipse(null, new Pen(Brushes.White, 1.2), marker, 4.5, 4.5);

        var bar = new Rect(d + Gap, 0, BarWidth, d);
        var pure = FromHsv(_h, _s, 1, 255);
        var brush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Avalonia.Media.Color.FromRgb(pure.R, pure.G, pure.B), 0), new GradientStop(Colors.Black, 1) },
        };
        context.DrawRectangle(brush, new Pen(new SolidColorBrush(Avalonia.Media.Color.FromArgb(90, 128, 128, 128)), 1), bar, 3, 3);
        double y = (1 - _v) * d;
        context.DrawRectangle(Brushes.White, new Pen(Brushes.Black, 1), new Rect(bar.X - 2, Math.Clamp(y - 2, -1, d - 3), BarWidth + 4, 4), 1, 1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var p = e.GetPosition(this);
        _drag = p.X > Diameter + Gap / 2 ? 2 : 1;
        e.Pointer.Capture(this);
        Update(p);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag == 0) return;
        Update(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag == 0) return;
        _drag = 0;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void Update(Point p)
    {
        double d = Diameter, r = d / 2;
        if (_drag == 2)
        {
            _v = Math.Clamp(1 - p.Y / d, 0, 1);
        }
        else
        {
            double dx = p.X - r, dy = r - p.Y;
            _s = Math.Clamp(Math.Sqrt(dx * dx + dy * dy) / (r - 1), 0, 1);
            double h = Math.Atan2(dy, dx) * 180 / Math.PI;
            _h = h < 0 ? h + 360 : h;
            // Picking on the wheel at zero brightness would look like nothing happened.
            if (_v < 0.05) _v = 1;
        }
        InvalidateVisual();
        ColorChanged?.Invoke(Color);
    }

    private static Avalonia.Media.Imaging.WriteableBitmap BuildWheel(int size)
    {
        using var surface = new BitBrush.Core.Surface(size, size);
        double r = size / 2.0;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - r, dy = r - (y + 0.5);
                double dist = Math.Sqrt(dx * dx + dy * dy);
                // One pixel of anti-aliasing at the rim.
                double cover = Math.Clamp(r - dist, 0, 1);
                if (cover <= 0) continue;
                double h = Math.Atan2(dy, dx) * 180 / Math.PI;
                surface[x, y] = FromHsv(h < 0 ? h + 360 : h, Math.Min(1, dist / (r - 1)), 1, (byte)Math.Round(cover * 255));
            }
        }
        return BitBrush.App.Services.BitmapHelper.ToWriteableBitmap(surface);
    }

    private static (double H, double S, double V) ToHsv(BitBrush.Core.ColorBgra c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), delta = max - min;
        double h = 0;
        if (delta > 0)
        {
            if (max == r) h = 60 * (((g - b) / delta) % 6);
            else if (max == g) h = 60 * ((b - r) / delta + 2);
            else h = 60 * ((r - g) / delta + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : delta / max, max);
    }

    private static BitBrush.Core.ColorBgra FromHsv(double h, double s, double v, byte alpha)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        (double r, double g, double b) = (h % 360) switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static byte B(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        return new BitBrush.Core.ColorBgra(B(b + m), B(g + m), B(r + m), alpha);
    }
}
