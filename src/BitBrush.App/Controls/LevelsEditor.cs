using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BitBrush.Core;
using BitBrush.Imaging;

namespace BitBrush.App.Controls;

/// <summary>
/// Editor for <see cref="LevelsEffect"/>, laid out after Paint.NET's Levels dialog: the input histogram with a
/// black/white point slider, the output histogram with a black/gray/white slider, number boxes for each, and
/// Red/Green/Blue check boxes that choose which channels an edit changes. Writes straight into the config.
/// </summary>
public sealed class LevelsEditor : StackPanel
{
    private static readonly Color[] ChannelColors = { Color.FromRgb(235, 70, 70), Color.FromRgb(60, 190, 90), Color.FromRgb(70, 130, 245) };
    private static readonly string[] ChannelNames = { "Red", "Green", "Blue" };

    private readonly EffectConfig _config;
    private readonly Action _changed;
    private readonly bool[] _mask = { true, true, true };
    private readonly HistogramView _inputHistogram = new();
    private readonly HistogramView _outputHistogram = new();
    private readonly MarkerBar _inputBar = new(2);
    private readonly MarkerBar _outputBar = new(3);
    private readonly StudioNumberStepper _inBlack = new(0, 0, 254, 1, "0") { Width = 92 };
    private readonly StudioNumberStepper _inWhite = new(255, 1, 255, 1, "0") { Width = 92 };
    private readonly StudioNumberStepper _outBlack = new(0, 0, 255, 1, "0") { Width = 92 };
    private readonly StudioNumberStepper _gamma = new(1, 0.1, 10, 0.01, "0.00") { Width = 92 };
    private readonly StudioNumberStepper _outWhite = new(255, 0, 255, 1, "0") { Width = 92 };
    private long[][]? _source;
    private bool _syncing;

    public LevelsEditor(EffectConfig config, Action changed)
    {
        _config = config;
        _changed = changed;
        Spacing = 6;

        _inputBar.MarkerColors = new[] { Colors.Black, Colors.White };
        _outputBar.MarkerColors = new[] { Colors.Black, Color.FromRgb(128, 128, 128), Colors.White };
        _inputBar.MarkerMoved += (i, v) => Edit(i == 0 ? Field.InBlack : Field.InWhite, v);
        _outputBar.MarkerMoved += (i, v) => Edit(i switch { 0 => Field.OutBlack, 1 => Field.Gray, _ => Field.OutWhite }, v);
        _inBlack.ValueChanged += v => Edit(Field.InBlack, v);
        _inWhite.ValueChanged += v => Edit(Field.InWhite, v);
        _outBlack.ValueChanged += v => Edit(Field.OutBlack, v);
        _gamma.ValueChanged += v => Edit(Field.Gamma, v);
        _outWhite.ValueChanged += v => Edit(Field.OutWhite, v);

        var auto = new Button { Content = "Auto", Classes = { "dialog-btn" } };
        ToolTip.SetTip(auto, "Stretch each checked channel to the full range and balance its midtones");
        auto.Click += (_, _) => Auto();
        var reset = new Button { Content = "Reset", Classes = { "dialog-btn" } };
        reset.Click += (_, _) =>
        {
            foreach (var p in new LevelsEffect().Properties) _config[p.Name] = EffectConfig.InitialValue(p);
            Refresh();
            _changed();
        };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { auto, reset } };
        var inputCaption = Caption("Input");
        inputCaption.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumn(buttons, 1);
        header.Children.Add(inputCaption);
        header.Children.Add(buttons);
        Children.Add(header);
        Children.Add(_inputHistogram);
        Children.Add(_inputBar);
        Children.Add(Boxes(("Black", _inBlack), ("White", _inWhite)));
        Children.Add(new Border { Height = 8 });
        Children.Add(Caption("Output"));
        Children.Add(_outputHistogram);
        Children.Add(_outputBar);
        Children.Add(Boxes(("Black", _outBlack), ("Gamma", _gamma), ("White", _outWhite)));
        Children.Add(new Border { Height = 8 });

        var channels = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < 3; i++)
        {
            int ch = i;
            var box = new CheckBox
            {
                IsChecked = true,
                FontSize = 12,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    Children =
                    {
                        new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(ChannelColors[i]), VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = ChannelNames[i], VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            };
            ToolTip.SetTip(box, $"Edits change the {ChannelNames[i].ToLowerInvariant()} channel");
            box.IsCheckedChanged += (_, _) => { _mask[ch] = box.IsChecked == true; Refresh(); };
            channels.Children.Add(box);
        }
        var channelsCaption = new TextBlock { Text = "Channels", FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        channels.Children.Insert(0, channelsCaption);
        Children.Add(channels);

        Refresh();
    }

    /// <summary>Source histograms of red, green and blue, 256 counts each.</summary>
    public void SetHistogram(long[][] rgb)
    {
        _source = rgb;
        Refresh();
    }

    private enum Field { InBlack, InWhite, OutBlack, Gray, Gamma, OutWhite }

    /// <summary>The channels an edit changes: the checked ones, or all three when none is checked.</summary>
    private IEnumerable<int> Edited => _mask.Any(m => m) ? Enumerable.Range(0, 3).Where(i => _mask[i]) : Enumerable.Range(0, 3);

    /// <summary>The channel whose values the controls show: the first edited one.</summary>
    private int Shown => Edited.First();

    private int Get(string name, int ch) => LevelsEffect.Channel(_config.GetColor(name), ch);

    private void Set(string name, int ch, int value)
        => _config[name] = LevelsEffect.WithChannel(_config.GetColor(name), ch, (byte)Math.Clamp(value, 0, 255));

    private void Edit(Field field, double value)
    {
        if (_syncing) return;
        foreach (int ch in Edited)
        {
            int v = (int)Math.Round(value);
            switch (field)
            {
                case Field.InBlack: Set("InputBlack", ch, Math.Min(v, Get("InputWhite", ch) - 1)); break;
                case Field.InWhite: Set("InputWhite", ch, Math.Max(v, Get("InputBlack", ch) + 1)); break;
                case Field.OutBlack: Set("OutputBlack", ch, v); break;
                case Field.OutWhite: Set("OutputWhite", ch, v); break;
                case Field.Gamma: _config[LevelsEffect.GammaNames[ch]] = Math.Clamp(value, 0.1, 10); break;
                case Field.Gray:
                {
                    // The gray marker sits where a mid-level input lands; moving it solves for the gamma.
                    int lo = Get("OutputBlack", ch), hi = Get("OutputWhite", ch);
                    if (hi == lo) break;
                    // Mid-level lands at t = 0.5^(1/gamma) of the output range, so gamma = ln 0.5 / ln t.
                    double t = Math.Clamp((value - lo) / (hi - lo), 0.01, 0.99);
                    _config[LevelsEffect.GammaNames[ch]] = Math.Clamp(Math.Round(Math.Log(0.5) / Math.Log(t), 2), 0.1, 10);
                    break;
                }
            }
        }
        Refresh();
        _changed();
    }

    private void Auto()
    {
        if (_source is null) return;
        foreach (int ch in Edited)
        {
            var hist = _source[ch];
            long total = hist.Sum();
            if (total == 0) continue;
            long cut = total / 1000;
            int lo = 0, hi = 255;
            for (long acc = 0; lo < 254 && acc + hist[lo] <= cut; lo++) acc += hist[lo];
            for (long acc = 0; hi > lo + 1 && acc + hist[hi] <= cut; hi--) acc += hist[hi];
            double mean = 0;
            for (int i = 0; i < 256; i++) mean += i * (double)hist[i];
            mean /= total;
            // Gamma that brings the channel's mean to mid-level: t^(1/gamma) = 0.5.
            double t = Math.Clamp((mean - lo) / Math.Max(1, hi - lo), 0.05, 0.95);
            Set("InputBlack", ch, lo);
            Set("InputWhite", ch, hi);
            Set("OutputBlack", ch, 0);
            Set("OutputWhite", ch, 255);
            _config[LevelsEffect.GammaNames[ch]] = Math.Clamp(Math.Round(Math.Log(t) / Math.Log(0.5), 2), 0.5, 2.0);
        }
        Refresh();
        _changed();
    }

    /// <summary>Show the config: number boxes and markers for the shown channel, histograms for the edited ones.</summary>
    private void Refresh()
    {
        _syncing = true;
        int ch = Shown;
        int inB = Get("InputBlack", ch), inW = Get("InputWhite", ch);
        int outB = Get("OutputBlack", ch), outW = Get("OutputWhite", ch);
        double gamma = _config.GetDouble(LevelsEffect.GammaNames[ch]);
        _inBlack.Value = inB;
        _inWhite.Value = inW;
        _outBlack.Value = outB;
        _outWhite.Value = outW;
        _gamma.Value = gamma;
        _inputBar.Values = new double[] { inB, inW };
        _outputBar.Values = new double[] { outB, LevelsEffect.Apply((inB + inW) / 2.0, inB, inW, gamma, outB, outW), outW };
        _syncing = false;

        var edited = Edited.ToArray();
        var tint = edited.Length == 1 ? ChannelColors[edited[0]] : Colors.White;
        _inputBar.Tint = tint;
        _outputBar.Tint = tint;
        if (_source is null) return;
        var tables = LevelsEffect.Tables(_config);
        var output = new long[3][];
        for (int c = 0; c < 3; c++)
        {
            output[c] = new long[256];
            for (int i = 0; i < 256; i++) output[c][tables[c][i]] += _source[c][i];
        }
        _inputHistogram.Set(_source, edited, ChannelColors);
        _outputHistogram.Set(output, edited, ChannelColors);
    }

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 12, FontWeight = FontWeight.SemiBold, Opacity = 0.85 };

    private static Control Boxes(params (string Label, StudioNumberStepper Box)[] boxes)
    {
        var grid = new Grid { Margin = new Thickness(0, 2, 0, 0) };
        for (int i = 0; i < boxes.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var cell = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                HorizontalAlignment = i == 0 ? HorizontalAlignment.Left : i == boxes.Length - 1 ? HorizontalAlignment.Right : HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = boxes[i].Label, FontSize = 11, Opacity = 0.65, VerticalAlignment = VerticalAlignment.Center },
                    boxes[i].Box,
                },
            };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }
        return grid;
    }

    /// <summary>Overlaid channel histograms, scaled to the tallest bar of the channels shown.</summary>
    private sealed class HistogramView : Control
    {
        private long[][]? _counts;
        private int[] _channels = Array.Empty<int>();
        private Color[] _colors = Array.Empty<Color>();

        public HistogramView()
        {
            Height = 72;
            ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        }

        public void Set(long[][] counts, int[] channels, Color[] colors)
        {
            _counts = counts;
            _channels = channels;
            _colors = colors;
            InvalidateVisual();
        }

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            bool light = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;
            var rect = new Rect(Bounds.Size);
            context.DrawRectangle(new SolidColorBrush(light ? Color.FromRgb(240, 242, 247) : Color.FromRgb(24, 27, 36)),
                new Pen(new SolidColorBrush(light ? Color.FromRgb(205, 210, 222) : Color.FromRgb(58, 63, 80)), 1), rect, 4, 4);
            if (_counts is null || _channels.Length == 0) return;
            // Scale to the tallest bar, ignoring the two end bins (clipped pixels pile up there) and capping
            // lone spikes at a few times the average bar, so one flat colour does not flatten everything else.
            long max = 1, sum = 0, used = 0;
            foreach (int ch in _channels)
                for (int i = 1; i < 255; i++)
                {
                    long n = _counts[ch][i];
                    max = Math.Max(max, n);
                    if (n > 0) { sum += n; used++; }
                }
            if (used > 0) max = Math.Max(1, Math.Min(max, 4 * sum / used));
            double w = rect.Width - 2, h = rect.Height - 4;
            foreach (int ch in _channels)
            {
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(1, rect.Height - 2), true);
                    for (int i = 0; i < 256; i++)
                    {
                        double v = Math.Min(1, _counts[ch][i] / (double)max);
                        g.LineTo(new Point(1 + i / 255.0 * w, rect.Height - 2 - v * h));
                    }
                    g.LineTo(new Point(1 + w, rect.Height - 2));
                    g.EndFigure(true);
                }
                var c = _channels.Length == 1 || _colors.Length <= ch ? (_colors.Length > ch ? _colors[ch] : Colors.Gray) : _colors[ch];
                context.DrawGeometry(new SolidColorBrush(c, _channels.Length == 1 ? 0.7 : 0.45), null, geometry);
            }
        }
    }

    /// <summary>A gradient bar with draggable triangle markers below it, one per level (0..255).</summary>
    private sealed class MarkerBar : Control
    {
        private const double Pad = 6;
        private const double BarHeight = 10;
        private double[] _values;
        private int _drag = -1;

        public MarkerBar(int count)
        {
            _values = new double[count];
            Height = 24;
            Cursor = new Cursor(StandardCursorType.Hand);
        }

        public Color[] MarkerColors { get; set; } = Array.Empty<Color>();

        public Color Tint { get; set; } = Colors.White;

        public double[] Values
        {
            get => _values;
            set { _values = value; InvalidateVisual(); }
        }

        public event Action<int, double>? MarkerMoved;

        private double X(double level) => Pad + level / 255.0 * (Bounds.Width - 2 * Pad);

        public override void Render(DrawingContext context)
        {
            base.Render(context);
            var bar = new Rect(Pad, 0, Math.Max(1, Bounds.Width - 2 * Pad), BarHeight);
            var gradient = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Colors.Black, 0), new GradientStop(Tint, 1) },
            };
            context.DrawRectangle(gradient, new Pen(new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)), 1), bar, 2, 2);
            var outline = new Pen(new SolidColorBrush(Color.FromRgb(140, 146, 160)), 1);
            for (int i = 0; i < _values.Length; i++)
            {
                double x = X(_values[i]);
                var geometry = new StreamGeometry();
                using (var g = geometry.Open())
                {
                    g.BeginFigure(new Point(x, BarHeight + 1), true);
                    g.LineTo(new Point(x + 6, BarHeight + 12));
                    g.LineTo(new Point(x - 6, BarHeight + 12));
                    g.EndFigure(true);
                }
                var fill = i < MarkerColors.Length ? MarkerColors[i] : Colors.Gray;
                context.DrawGeometry(new SolidColorBrush(fill), i == _drag ? new Pen(new SolidColorBrush(Color.FromRgb(59, 130, 246)), 1.5) : outline, geometry);
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || _values.Length == 0) return;
            double x = e.GetPosition(this).X;
            // Nearest marker; on a tie (markers on top of each other) prefer the one that can move that way.
            int best = 0;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < _values.Length; i++)
            {
                double d = Math.Abs(X(_values[i]) - x);
                if (d < bestDistance - 0.5 || (Math.Abs(d - bestDistance) <= 0.5 && x > X(_values[i]))) { best = i; bestDistance = d; }
            }
            _drag = best;
            e.Pointer.Capture(this);
            Move(x);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_drag < 0) return;
            Move(e.GetPosition(this).X);
            e.Handled = true;
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_drag < 0) return;
            _drag = -1;
            e.Pointer.Capture(null);
            InvalidateVisual();
            e.Handled = true;
        }

        private void Move(double x)
        {
            double level = Math.Clamp((x - Pad) / Math.Max(1, Bounds.Width - 2 * Pad) * 255, 0, 255);
            MarkerMoved?.Invoke(_drag, level);
        }
    }
}
