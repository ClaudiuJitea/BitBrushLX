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
