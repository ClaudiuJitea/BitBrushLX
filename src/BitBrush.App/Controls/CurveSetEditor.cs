using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using BitBrush.Core;
using BitBrush.Imaging;

namespace BitBrush.App.Controls;

/// <summary>
/// Editor for an <see cref="EffectCurveSet"/>, modelled on pyrochild's Curves+ dialog: a channel-mode list
/// (with In/Out channel pickers for Advanced), Spline / Linear / Pencil drawing, per-channel check boxes that
/// choose which curves a drag edits, presets and Reset, above a square transfer graph. Each mode keeps its
/// own curves while you switch between modes, as the original's separate curve controls did.
/// </summary>
public sealed class CurveSetEditor : StackPanel
{
    private readonly EffectCurveSetSpec _spec;
    private readonly Dictionary<int, List<SortedList<int, int>>> _curvesByMode = new();
    private readonly Dictionary<int, bool[]> _maskByMode = new();
    private readonly CurveGraph _graph;
    private readonly ComboBox _mode;
    private readonly ComboBox _input;
    private readonly ComboBox _output;
    private readonly StackPanel _advancedRow;
    private readonly WrapPanel _channelRow;
    private readonly TextBlock _coordinates;
    private readonly TextBlock _tip;
    private readonly List<Button> _drawButtons = new();
    private int _drawMode;
    private bool _suspend;

    public CurveSetEditor(EffectCurveSet value, EffectCurveSetSpec spec)
    {
        _spec = spec;
        Spacing = 8;
        _graph = new CurveGraph(spec.Entries);
        _coordinates = new TextBlock { FontSize = 11, Opacity = 0.7, FontFamily = new FontFamily("monospace"), MinWidth = 80 };

        _mode = new ComboBox { ItemsSource = spec.Modes.Select(m => m.Name).ToArray(), MinWidth = 150 };
        _mode.SelectionChanged += (_, _) =>
        {
            if (_suspend || _mode.SelectedIndex < 0) return;
            SwitchMode(_mode.SelectedIndex);
            Publish();
        };

        _input = new ComboBox { ItemsSource = spec.AdvancedChannels, MinWidth = 110 };
        _output = new ComboBox { ItemsSource = spec.AdvancedChannels, MinWidth = 110 };
        _input.SelectionChanged += (_, _) => { if (!_suspend) Publish(); };
        _output.SelectionChanged += (_, _) => { if (!_suspend) Publish(); };
        _advancedRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            Children = { Caption("In:"), _input, Caption("Out:"), _output },
        };

        var drawRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        string[] icons = { "curve-spline", "curve-linear", "curve-pencil" };
        for (int i = 0; i < spec.DrawModes.Count; i++)
        {
            int mode = i;
            var button = new Button
            {
                Classes = { "icon-btn" },
                Width = 28,
                Height = 26,
                MinWidth = 28,
                MinHeight = 26,
                Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Content = ToolIcons.CreateActionIcon(i < icons.Length ? icons[i] : "properties", 16),
            };
            ToolTip.SetTip(button, spec.DrawModes[i]);
            button.Click += (_, _) =>
            {
                SetDrawMode(mode);
                Publish();
            };
            _drawButtons.Add(button);
            drawRow.Children.Add(button);
        }

        var presets = new ComboBox { PlaceholderText = "Presets", MinWidth = 140 };
        presets.ItemsSource = spec.Presets.Select(p => p.Name).ToArray();
        presets.SelectionChanged += (_, _) =>
        {
            if (presets.SelectedIndex < 0) return;
            Load(spec.Presets[presets.SelectedIndex].Curves);
            Publish();
        };

        var reset = new Button { Content = "Reset", Padding = new Thickness(12, 4) };
        reset.Click += (_, _) =>
        {
            int mode = _mode.SelectedIndex;
            _graph.Curves = DefaultCurves(mode);
            if (_drawMode == CurveMath.Pencil) _graph.ExpandForPencil(CurveMath.Spline);
            _curvesByMode[mode] = _graph.Curves;
            Publish();
        };

        // Curves without presets or a choice of drawing (the built-in Curves) show only what they use.
        drawRow.IsVisible = spec.DrawModes.Count > 1;
        presets.IsVisible = spec.Presets.Count > 0;
        var top = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var c in new Control[] { _mode, drawRow, presets, reset })
        {
            c.Margin = new Thickness(0, 0, 10, 4);
            c.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(c);
        }

        _channelRow = new WrapPanel { Orientation = Orientation.Horizontal };
        _graph.Changed += Publish;
        _graph.PointerAt += (x, y) => _coordinates.Text = x < 0 ? string.Empty : $"({x}, {y})";
        _tip = new TextBlock { FontSize = 11, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Right, TextAlignment = TextAlignment.Right, TextWrapping = TextWrapping.Wrap };
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Grid.SetColumn(_tip, 1);
        footer.Children.Add(_coordinates);
        footer.Children.Add(_tip);

        Children.Add(top);
        Children.Add(_advancedRow);
        Children.Add(_channelRow);
        Children.Add(_graph);
        Children.Add(footer);

        Load(value);
    }

    public event Action<EffectCurveSet>? ValueChanged;

    public EffectCurveSet Value => new(
        _mode.SelectedIndex,
        _drawMode,
        Math.Max(0, _input.SelectedIndex),
        Math.Max(0, _output.SelectedIndex),
        _curvesByMode[_mode.SelectedIndex].Select(c => c.Select(kv => new CurvePoint(kv.Key, kv.Value))));

    /// <summary>Optional source histogram, one array of 256 counts per channel of the active mode.</summary>
    public void SetHistogram(Func<int, long[][]?> forMode)
    {
        _histogramSource = forMode;
        _graph.Histogram = forMode(_mode.SelectedIndex);
    }

    private Func<int, long[][]?>? _histogramSource;

    private void Load(EffectCurveSet value)
    {
        _suspend = true;
        int mode = Math.Clamp(value.Mode, 0, _spec.Modes.Count - 1);
        _curvesByMode[mode] = value.Curves.Count == _spec.Modes[mode].Channels.Count
            ? value.Curves.Select(c => new SortedList<int, int>(c.ToDictionary(p => p.X, p => p.Y))).ToList()
            : DefaultCurves(mode);
        _mode.SelectedIndex = mode;
        _input.SelectedIndex = Math.Clamp(value.InputChannel, 0, Math.Max(0, _spec.AdvancedChannels.Count - 1));
        _output.SelectedIndex = Math.Clamp(value.OutputChannel, 0, Math.Max(0, _spec.AdvancedChannels.Count - 1));
        _drawMode = Math.Clamp(value.DrawMode, 0, Math.Max(0, _spec.DrawModes.Count - 1));
        _graph.DrawMode = _drawMode;
        SwitchMode(mode);
        _suspend = false;
    }

    private List<SortedList<int, int>> DefaultCurves(int mode)
        => _spec.Modes[mode].Channels.Select(_ => new SortedList<int, int> { { 0, 0 }, { _spec.Entries - 1, _spec.Entries - 1 } }).ToList();

    private void SwitchMode(int mode)
    {
        if (!_curvesByMode.ContainsKey(mode))
        {
            _graph.Curves = DefaultCurves(mode);
            if (_drawMode == CurveMath.Pencil) _graph.ExpandForPencil(CurveMath.Spline);
            _curvesByMode[mode] = _graph.Curves;
        }
        var spec = _spec.Modes[mode];
        if (!_maskByMode.TryGetValue(mode, out var mask) || mask.Length != spec.Channels.Count)
        {
            mask = Enumerable.Repeat(true, spec.Channels.Count).ToArray();
            _maskByMode[mode] = mask;
        }
        _graph.Channels = spec.Channels;
        _graph.Mask = mask;
        _graph.Curves = _curvesByMode[mode];
        _graph.Histogram = _histogramSource?.Invoke(mode);
        _advancedRow.IsVisible = spec.Advanced;

        _channelRow.Children.Clear();
        _channelRow.IsVisible = spec.Channels.Count > 1;
        for (int i = 0; i < spec.Channels.Count; i++)
        {
            int channel = i;
            var color = spec.Channels[i].Color;
            var box = new CheckBox
            {
                IsChecked = mask[i],
                FontSize = 12,
                Margin = new Thickness(0, 0, 12, 0),
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 5,
                    Children =
                    {
                        new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B)), VerticalAlignment = VerticalAlignment.Center },
                        new TextBlock { Text = spec.Channels[i].Name, VerticalAlignment = VerticalAlignment.Center },
                    },
                },
            };
            box.IsCheckedChanged += (_, _) =>
            {
                mask[channel] = box.IsChecked == true;
                _graph.InvalidateVisual();
            };
            _channelRow.Children.Add(box);
        }
        UpdateDrawButtons();
    }

    private void SetDrawMode(int mode)
    {
        if (mode == _drawMode) return;
        _graph.ChangeDrawMode(mode);
        _drawMode = mode;
        _curvesByMode[_mode.SelectedIndex] = _graph.Curves;
        UpdateDrawButtons();
    }

    private void UpdateDrawButtons()
    {
        for (int i = 0; i < _drawButtons.Count; i++)
        {
            if (i == _drawMode) { if (!_drawButtons[i].Classes.Contains("active")) _drawButtons[i].Classes.Add("active"); }
            else _drawButtons[i].Classes.Remove("active");
        }
        _tip.Text = _drawMode == CurveMath.Pencil ? "Tip: Right-click to smooth the curve." : "Tip: Right-click to remove control points.";
    }

    private void Publish()
    {
        if (_suspend) return;
        _curvesByMode[_mode.SelectedIndex] = _graph.Curves;
        ValueChanged?.Invoke(Value);
    }

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The square graph: grid, optional histogram, identity diagonal and one curve per channel.</summary>
    private sealed class CurveGraph : Control
    {
        private readonly int _entries;
        private List<SortedList<int, int>> _curves = new();
        private List<SortedList<int, int>>? _beforePencil;
        private bool _usedPencil;
        private int[] _nearPoint = Array.Empty<int>();
        private bool[] _affects = Array.Empty<bool>();
        private (int X, int Y)[] _saved = Array.Empty<(int, int)>();
        private bool _tracking;
        private int _lastKey = -1;
        private int _lastValue;

        public CurveGraph(int entries)
        {
            _entries = entries;
            Height = 300;
            Focusable = true;
            Cursor = new Cursor(StandardCursorType.Cross);
        }

        public event Action? Changed;
        public event Action<int, int>? PointerAt;

        public IReadOnlyList<EffectCurveChannel> Channels { get; set; } = Array.Empty<EffectCurveChannel>();
        public bool[] Mask { get; set; } = Array.Empty<bool>();
        public int DrawMode { get; set; }

        public long[][]? Histogram
        {
            get => _histogram;
            set { _histogram = value; InvalidateVisual(); }
        }
        private long[][]? _histogram;

        public List<SortedList<int, int>> Curves
        {
            get => _curves;
            set
            {
                _curves = value;
                _nearPoint = Enumerable.Repeat(-1, value.Count).ToArray();
                InvalidateVisual();
            }
        }

        /// <summary>Entering Pencil turns every curve into one point per entry, as CurveControl.CurveDrawMode's setter does.</summary>
        public void ExpandForPencil(int fromMode)
        {
            _beforePencil = _curves;
            _usedPencil = false;
            var expanded = new List<SortedList<int, int>>();
            foreach (var curve in _curves)
            {
                var table = CurveMath.BuildTable(curve.Select(kv => new CurvePoint(kv.Key, kv.Value)).ToArray(), fromMode == CurveMath.Pencil ? CurveMath.Linear : fromMode, _entries);
                var list = new SortedList<int, int>(_entries);
                for (int i = 0; i < _entries; i++) list[i] = table[i];
                expanded.Add(list);
            }
            Curves = expanded;
        }

        public void ChangeDrawMode(int mode)
        {
            if (mode == CurveMath.Pencil)
            {
                ExpandForPencil(DrawMode);
            }
            else if (DrawMode == CurveMath.Pencil)
            {
                if (_usedPencil) Curves = _curves.Select(c => Simplify(c, mode)).ToList();
                else if (_beforePencil is not null) Curves = _beforePencil;
            }
            DrawMode = mode;
            InvalidateVisual();
        }

        /// <summary>CurveControl.SimplifyCurve: drop points greedily while the error stays within 50 (linear) or 200 (spline).</summary>
        private SortedList<int, int> Simplify(SortedList<int, int> curve, int mode)
        {
            int maxDelta = mode == CurveMath.Linear ? 50 : 200;
            var points = curve.Select(kv => new CurvePoint(kv.Key, kv.Value)).ToList();
            var filled = CurveMath.BuildTable(points, mode, _entries);
            while (points.Count > 2)
            {
                int best = -1;
                long bestError = long.MaxValue;
                for (int j = 1; j < points.Count - 1; j++)
                {
                    var trial = new List<CurvePoint>(points);
                    trial.RemoveAt(j);
                    long error = Compare(filled, trial, j - 1, mode);
                    if (error < bestError)
                    {
                        best = j;
                        bestError = error;
                    }
                }
                if (bestError > maxDelta) break;
                points.RemoveAt(best);
            }
            return new SortedList<int, int>(points.ToDictionary(p => p.X, p => p.Y));
        }

        private static long Compare(byte[] reference, List<CurvePoint> curve, int start, int mode)
        {
            long error = 0;
            int from = curve[start].X;
            int to = curve[Math.Min(start + 1, curve.Count - 1)].X;
            if (mode == CurveMath.Linear)
            {
                var a = curve[start];
                var b = curve[start + 1];
                for (int x = a.X; x < b.X; x++) error += Math.Abs(reference[x] - (int)(a.Y + (b.Y - a.Y) * (float)(x - a.X) / (b.X - a.X)));
            }
            else
            {
                var spline = new SplineInterpolator();
                foreach (var p in curve) spline.Add(p.X, p.Y);
                for (int x = from; x < to; x++) error += Math.Abs(reference[x] - CurveMath.ClampToByte(spline.Interpolate(x)));
            }
            return error;
        }

        private IBrush Res(string key, IBrush fallback)
            => this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

        private Rect Plot
        {
            get
            {
                double side = Math.Max(40, Math.Min(Bounds.Width, Bounds.Height) - 2);
                return new Rect((Bounds.Width - side) / 2, 1, side, side);
            }
        }

        private Point ToScreen(double x, double y)
        {
            var p = Plot;
            return new Point(p.X + x / (_entries - 1) * p.Width, p.Bottom - y / (_entries - 1) * p.Height);
        }

        private (int Key, int Value) FromScreen(Point point)
        {
            var p = Plot;
            int key = (int)Math.Clamp(0.5 + (point.X - p.X) * (_entries - 1) / (p.Width - 1), 0, _entries - 1);
            int value = (int)Math.Clamp(0.5 + _entries - 1 - (point.Y - p.Y) * (_entries - 1) / (p.Height - 1), 0, _entries - 1);
            return (key, value);
        }

        private Color ChannelColor(int channel)
        {
            var c = channel < Channels.Count ? Channels[channel].Color : ColorBgra.Black;
            // Dark curves (Luminosity, Alpha, Key) take the theme's text colour, like GetVisualColor.
            if (Math.Max(c.R, Math.Max(c.G, c.B)) < 80 && Res("StudioText", Brushes.Black) is ISolidColorBrush text) return text.Color;
            return Color.FromRgb(c.R, c.G, c.B);
        }

        public override void Render(DrawingContext context)
        {
            var p = Plot;
            context.DrawRectangle(Res("StudioBg0", Brushes.Black), new Pen(Res("StudioBorderStrong", Brushes.Gray), 1), p, 4, 4);
            var gridPen = new Pen(Res("StudioBorder", Brushes.Gray), 1);
            for (int i = 1; i < 4; i++)
            {
                double gx = p.X + p.Width * i / 4, gy = p.Y + p.Height * i / 4;
                context.DrawLine(gridPen, new Point(gx, p.Y), new Point(gx, p.Bottom));
                context.DrawLine(gridPen, new Point(p.X, gy), new Point(p.Right, gy));
            }

            if (_histogram is { } hist)
            {
                for (int c = 0; c < hist.Length && c < Channels.Count; c++)
                {
                    if (c < Mask.Length && !Mask[c]) continue;
                    long max = Math.Max(1, hist[c].Max());
                    var geo = new StreamGeometry();
                    using (var g = geo.Open())
                    {
                        g.BeginFigure(new Point(p.X, p.Bottom), true);
                        for (int i = 0; i < hist[c].Length; i++)
                            g.LineTo(new Point(p.X + i / (double)(hist[c].Length - 1) * p.Width, p.Bottom - Math.Sqrt(hist[c][i] / (double)max) * p.Height * 0.9));
                        g.LineTo(new Point(p.Right, p.Bottom));
                        g.EndFigure(true);
                    }
                    var color = ChannelColor(c);
                    context.DrawGeometry(new SolidColorBrush(Color.FromArgb(40, color.R, color.G, color.B)), null, geo);
                }
            }

            context.DrawLine(new Pen(Res("StudioBorderStrong", Brushes.Gray), 1, new DashStyle(new double[] { 3, 3 }, 0)), ToScreen(0, 0), ToScreen(_entries - 1, _entries - 1));

            for (int c = 0; c < _curves.Count; c++)
            {
                bool selected = c >= Mask.Length || Mask[c];
                var color = ChannelColor(c);
                var stroke = new SolidColorBrush(selected ? color : Color.FromArgb(110, color.R, color.G, color.B));
                var table = CurveMath.BuildTable(_curves[c].Select(kv => new CurvePoint(kv.Key, kv.Value)).ToArray(), DrawMode, _entries);
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(ToScreen(0, table[0]), false);
                    for (int i = 1; i < _entries; i++) g.LineTo(ToScreen(i, table[i]));
                    g.EndFigure(false);
                }
                context.DrawGeometry(null, new Pen(stroke, selected ? 1.8 : 1.2), geo);

                if (DrawMode == CurveMath.Pencil || !selected) continue;
                for (int i = 0; i < _curves[c].Count; i++)
                {
                    var pt = ToScreen(_curves[c].Keys[i], _curves[c].Values[i]);
                    bool near = c < _nearPoint.Length && _nearPoint[c] == i;
                    double r = near ? 5 : 3.5;
                    context.DrawEllipse(near ? stroke : Res("StudioBg0", Brushes.Black), new Pen(stroke, 1.6), pt, r, r);
                }
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            Focus();
            var props = e.GetCurrentPoint(this).Properties;
            var (key, _) = FromScreen(e.GetPosition(this));
            if (DrawMode == CurveMath.Pencil && props.IsRightButtonPressed)
            {
                Smooth();
                Changed?.Invoke();
                InvalidateVisual();
                e.Handled = true;
                return;
            }

            int channels = _curves.Count;
            _saved = Enumerable.Repeat((-1, 0), channels).ToArray();
            _tracking = props.IsLeftButtonPressed;
            _lastKey = key;
            bool anyNear = false;
            _affects = new bool[channels];
            bool removed = false;
            for (int j = 0; j < channels; j++)
            {
                int near = j < _nearPoint.Length ? _nearPoint[j] : -1;
                bool hasNear = near >= 0 && near < _curves[j].Count;
                int nearKey = hasNear ? _curves[j].Keys[near] : -1;
                anyNear |= hasNear;
                _affects[j] = hasNear;
                // A right-click on an inner point removes it.
                if (props.IsRightButtonPressed && Selected(j) && hasNear && nearKey > 0 && nearKey < _entries - 1 && DrawMode != CurveMath.Pencil)
                {
                    _curves[j].RemoveAt(near);
                    removed = true;
                }
            }
            if (!anyNear) for (int k = 0; k < channels; k++) _affects[k] = true;
            if (removed) Changed?.Invoke();
            if (_tracking) e.Pointer.Capture(this);
            OnMove(e.GetPosition(this), _tracking);
            e.Handled = true;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            bool down = e.GetCurrentPoint(this).Properties.IsLeftButtonPressed;
            if (_tracking && !down) _tracking = false;
            OnMove(e.GetPosition(this), _tracking);
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            _tracking = false;
            _lastKey = -1;
            e.Pointer.Capture(null);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            PointerAt?.Invoke(-1, -1);
        }

        private bool Selected(int channel) => channel >= Mask.Length || Mask[channel];

        /// <summary>CurveControl.OnMouseMove: drag the point under the pointer, or draw with the pencil, or highlight the nearest point.</summary>
        private void OnMove(Point position, bool tracking)
        {
            var (key, value) = FromScreen(position);
            bool changed = false;
            if (tracking)
            {
                for (int i = 0; i < _curves.Count; i++)
                {
                    var list = _curves[i];
                    _nearPoint[i] = -1;
                    if (!Selected(i) || !_affects[i]) continue;
                    if (DrawMode == CurveMath.Pencil)
                    {
                        int lo = Math.Min(key, _lastKey);
                        int hi = Math.Max(key, _lastKey);
                        int loValue = lo == key ? value : _lastValue;
                        int hiValue = hi == key ? value : _lastValue;
                        _usedPencil = true;
                        for (int j = lo; j <= hi; j++)
                            list[j] = hi != lo ? (int)(loValue + (hiValue - loValue) * (float)(j - lo) / (hi - lo)) : value;
                        changed = true;
                        continue;
                    }
                    int lastIndex = list.IndexOfKey(_lastKey);
                    if (_saved[i].X >= 0 && _saved[i].X != key)
                    {
                        // The dragged point slid past an existing one: put that one back.
                        list[_saved[i].X] = _saved[i].Y;
                        _saved[i] = (-1, 0);
                        changed = true;
                    }
                    else if (_lastKey > 0 && _lastKey < _entries - 1 && lastIndex >= 0 && key != _lastKey)
                    {
                        list.RemoveAt(lastIndex);
                    }
                    int existing = list.IndexOfKey(key);
                    if (existing >= 0 && key != _lastKey) _saved[i] = (key, list.Values[existing]);
                    if (existing < 0 || list[key] != value)
                    {
                        list[key] = value;
                        changed = true;
                    }
                    _nearPoint[i] = list.IndexOfKey(key);
                }
            }
            else
            {
                _nearPoint = new int[_curves.Count];
                for (int k = 0; k < _curves.Count; k++)
                {
                    int best = 30;
                    int index = -1;
                    if (Selected(k))
                    {
                        for (int l = 0; l < _curves[k].Count; l++)
                        {
                            int dx = _curves[k].Keys[l] - key;
                            int dy = _curves[k].Values[l] - value;
                            int d = dx * dx + dy * dy;
                            if (d < best)
                            {
                                best = d;
                                index = l;
                            }
                        }
                    }
                    _nearPoint[k] = index;
                }
            }
            _lastKey = key;
            _lastValue = value;
            PointerAt?.Invoke(key, value);
            InvalidateVisual();
            if (changed) Changed?.Invoke();
        }

        /// <summary>CurveControl.SmoothCurve: pull every inner point a quarter of the way towards the end-to-end line.</summary>
        private void Smooth()
        {
            if (DrawMode == CurveMath.Pencil) _usedPencil = true;
            for (int i = 0; i < _curves.Count; i++)
            {
                if (!Selected(i)) continue;
                var list = _curves[i];
                for (int j = 1; j < list.Count - 1; j++)
                {
                    float line = list.Values[0] + (list.Values[list.Count - 1] - list.Values[0]) * (list.Keys[j] / (float)(_entries - 1));
                    int current = list.Values[j];
                    int next = (int)(current + (line - current) * 0.25f + 0.25f);
                    if (next == current) next = (int)(0.5f + line);
                    list[list.Keys[j]] = next;
                }
            }
        }
    }
}
