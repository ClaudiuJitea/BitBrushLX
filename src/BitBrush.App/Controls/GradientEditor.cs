using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using BitBrush.Core;
using BitBrush.Imaging;

namespace BitBrush.App.Controls;

/// <summary>
/// Multi-stop gradient bar with draggable colour nubs, modelled on pyrochild's GradientControl: double-click an
/// empty spot to add a colour, double-click a nub to change it, drag a nub to move it, and right-click for
/// Add Color / Change Color / Remove / Spread / Reverse / Clear. Colours mix in linear light, exactly as the
/// effect evaluates the gradient. Drawn with the studio theme brushes so it follows Dark/Light.
/// </summary>
public sealed class GradientEditor : Control
{
    private const double NubSize = 7;
    private const double BarHeight = 26;
    private const double Pad = NubSize + 1;

    private EffectGradient _gradient;
    private int _selected = -1;
    private int _dragging = -1;
    private Point _lastPointer;

    public GradientEditor(EffectGradient gradient)
    {
        _gradient = gradient;
        Height = BarHeight + NubSize * 2 + 6;
        Focusable = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>Asks the host for a colour; returns null when the picker was cancelled.</summary>
    public Func<ColorBgra, Task<ColorBgra?>>? PickColor { get; set; }

    public event Action<EffectGradient>? GradientChanged;

    public EffectGradient Gradient
    {
        get => _gradient;
        set
        {
            _gradient = value;
            _selected = -1;
            InvalidateVisual();
        }
    }

    private Rect Bar => new(Pad, 2, Math.Max(10, Bounds.Width - 2 * Pad), BarHeight);

    private double NubX(int index) => Bar.X + _gradient.Stops[index].Position * Bar.Width;

    private double PositionAt(double x) => Math.Clamp((x - Bar.X) / Bar.Width, 0, 1);

    private int NubAt(Point p)
    {
        if (p.Y < Bar.Y + BarHeight * 0.5) return -1;
        int best = -1;
        double bestDistance = NubSize + 1.5;
        for (int i = 0; i < _gradient.Stops.Count; i++)
        {
            double d = Math.Abs(NubX(i) - p.X);
            if (d <= bestDistance)
            {
                best = i;
                bestDistance = d;
            }
        }
        return best;
    }

    private IBrush Res(string key, IBrush fallback)
        => this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;

    public override void Render(DrawingContext context)
    {
        var bar = Bar;
        // Checkerboard under the gradient so transparency reads, like the original's hatch.
        var light = new SolidColorBrush(Color.FromRgb(236, 238, 242));
        var dark = new SolidColorBrush(Color.FromRgb(190, 194, 202));
        using (context.PushClip(new RoundedRect(bar, 4)))
        {
            context.FillRectangle(light, bar);
            const double cell = 6;
            for (double y = bar.Y; y < bar.Bottom; y += cell)
            {
                for (double x = bar.X; x < bar.Right; x += cell)
                {
                    if ((((int)((x - bar.X) / cell) + (int)((y - bar.Y) / cell)) & 1) == 1)
                        context.FillRectangle(dark, new Rect(x, y, cell, cell));
                }
            }
            int columns = Math.Max(1, (int)Math.Ceiling(bar.Width));
            for (int i = 0; i <= columns; i++)
            {
                var c = _gradient.GetColor(i / (double)columns);
                context.FillRectangle(new SolidColorBrush(Color.FromArgb(c.A, c.R, c.G, c.B)), new Rect(bar.X + i, bar.Y, 1.5, bar.Height));
            }
        }
        context.DrawRectangle(null, new Pen(Res("StudioBorderStrong", Brushes.Gray), 1), bar, 4, 4);

        var outline = new Pen(Res("StudioText", Brushes.White), 1.2);
        var accent = new Pen(Res("StudioAccentBrush", Brushes.DodgerBlue), 2);
        for (int i = 0; i < _gradient.Stops.Count; i++)
        {
            double x = NubX(i);
            double top = bar.Bottom + 2;
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(new Point(x, top), true);
                g.LineTo(new Point(x + NubSize, top + NubSize));
                g.LineTo(new Point(x + NubSize, top + NubSize * 2));
                g.LineTo(new Point(x - NubSize, top + NubSize * 2));
                g.LineTo(new Point(x - NubSize, top + NubSize));
                g.EndFigure(true);
            }
            var c = _gradient.Stops[i].Color;
            context.DrawGeometry(new SolidColorBrush(Color.FromArgb(255, c.R, c.G, c.B)), i == _selected ? accent : outline, geometry);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        _lastPointer = p;
        int nub = NubAt(p);
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            _selected = nub;
            InvalidateVisual();
            ShowMenu(nub, p);
            e.Handled = true;
            return;
        }
        if (!props.IsLeftButtonPressed) return;
        if (e.ClickCount >= 2)
        {
            if (nub >= 0) _ = ChangeColorAsync(nub);
            else _ = AddColorAsync(PositionAt(p.X));
            e.Handled = true;
            return;
        }
        _selected = nub;
        _dragging = nub;
        if (nub >= 0) e.Pointer.Capture(this);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        _lastPointer = p;
        if (_dragging < 0) return;
        var stops = _gradient.Stops.ToList();
        var moved = stops[_dragging] with { Position = PositionAt(p.X) };
        stops.RemoveAt(_dragging);
        // Keep the dragged stop's identity while it passes its neighbours, as Gradient.SetPosition does.
        int index = 0;
        while (index < stops.Count && stops[index].Position <= moved.Position) index++;
        stops.Insert(index, moved);
        _gradient = new EffectGradient(stops);
        _dragging = index;
        _selected = index;
        InvalidateVisual();
        GradientChanged?.Invoke(_gradient);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _dragging = -1;
        e.Pointer.Capture(null);
    }

    private void ShowMenu(int nub, Point at)
    {
        var menu = new ContextMenu();
        if (nub >= 0)
        {
            menu.Items.Add(Item("Change Color", () => _ = ChangeColorAsync(nub)));
            menu.Items.Add(Item("Remove", () => Set(_gradient.Stops.Where((_, i) => i != nub)), _gradient.Stops.Count > 1));
        }
        else
        {
            double position = PositionAt(at.X);
            menu.Items.Add(Item("Add Color", () => _ = AddColorAsync(position)));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Spread", () =>
        {
            int n = _gradient.Stops.Count;
            if (n > 1) Set(_gradient.Stops.Select((s, i) => s with { Position = i / (double)(n - 1) }));
        }));
        menu.Items.Add(Item("Reverse", () => Set(_gradient.Stops.Reverse().Select(s => s with { Position = 1.0 - s.Position }))));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Clear", () => Set(EffectGradient.BlackToWhite.Stops)));
        menu.Open(this);
    }

    private static MenuItem Item(string header, Action action, bool enabled = true)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => action();
        return item;
    }

    private void Set(IEnumerable<EffectGradientStop> stops)
    {
        _gradient = new EffectGradient(stops.ToArray());
        _selected = -1;
        InvalidateVisual();
        GradientChanged?.Invoke(_gradient);
    }

    private async Task AddColorAsync(double position)
    {
        if (PickColor is null) return;
        // The original opens its colour dialog on black for a new stop.
        var picked = await PickColor(ColorBgra.Black);
        if (picked is not { } color) return;
        Set(_gradient.Stops.Append(new EffectGradientStop(position, color)));
    }

    private async Task ChangeColorAsync(int index)
    {
        if (PickColor is null || index < 0 || index >= _gradient.Stops.Count) return;
        var picked = await PickColor(_gradient.Stops[index].Color);
        if (picked is not { } color) return;
        Set(_gradient.Stops.Select((s, i) => i == index ? s with { Color = color } : s));
    }
}
