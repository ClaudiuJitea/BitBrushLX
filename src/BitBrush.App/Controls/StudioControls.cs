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
                e.Handled = true;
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

        SetValue(value, notify: false);
    }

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
