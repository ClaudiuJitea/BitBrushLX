// Twist — BitBrushLX port of pyrochild's "Twist" tool for Paint.NET (reverse-engineered with ilspycmd).
//
// Twist is an interactive tool: you press on the picture and, while the button is held, the pixels under a
// round brush keep turning around the pointer. The port is a host-driven interactive effect, like Liquify:
// the host draws the canvas, toolbar, zoom, undo and redo; this file is TwistRenderer.
//
//   * Mouse down: the brush buffer (B, G, R, A floats) is loaded from the picture under the brush, and the
//     strength mask is RoundBrush.CreateBrush(Size, Center, Edge, Hole); then one twist dab runs.
//   * Mouse move: the buffer is reloaded at the new position (moving alone does not twist).
//   * Mouse hold (every 50 ms while pressed, moving or not): every brush pixel is sampled bilinearly at its own
//     position turned by "offset" around the pointer, buffer = buffer·(1 − mask) + sample·mask, and the buffer
//     is written back with +0.5 rounding (edge pixels clamped, exactly as the original).
//   * offset = GetOffset(Size, Smoothness): the original's fitted polynomial; the middle button or Ctrl+click
//     turns the other way (here: Ctrl + left button, or the right button).
//
// Settings and defaults are the original's: Size 30 (preset list 2…300), Edge 0, Center 1, Hole 0, Smoothness 1.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.Twist;

public sealed class TwistPlugin : IEffectPlugin
{
    public string Id => "ports.twist";
    public string Name => "Twist";
    public string Version => "2.0.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new TwistEffect() };
}

/// <summary>Interactive twist brush.</summary>
public sealed class TwistEffect : EffectBase, IInteractiveEffect
{
    private static readonly int[] BrushSizes =
    {
        2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 20, 25, 30, 35, 40, 45,
        50, 60, 70, 80, 90, 100, 125, 150, 200, 300,
    };

    private static ToolEffectLayout? _layout;

    public TwistEffect()
    {
        Add(EffectProperty.Int("Width", "Size", 30, 2, 1000, "px"));
        Add(EffectProperty.Double("Edge", "Edge", 0.0, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("Center", "Center", 1.0, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("Hole", "Hole", 0.0, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("Quality", "Smoothness", 1.0, 0.0, 1.0, 0.01));
    }

    public override string Id => "port.twist";
    public override string Name => "Twist";
    public override string Category => "Tools";
    public override string Description =>
        "Hold the button on the picture to twist it around the pointer. Ctrl + click (or the right button) twists the other way.";

    public ToolEffectLayout Interaction => _layout ??= new ToolEffectLayout
    {
        Title = "Twist by pyrochild",
        Modes = new[] { new ToolEffectMode("twist", "Twist", IconId: "warp-twist-left") },
        Size = new ToolEffectSizeSetting("Width", "Size:", BrushSizes),
        Percentages = new[]
        {
            new ToolEffectPercentSetting("Edge", "Edge:"),
            new ToolEffectPercentSetting("Center", "Center:"),
            new ToolEffectPercentSetting("Hole", "Hole:"),
            new ToolEffectPercentSetting("Quality", "Smoothness:"),
        },
        UsesRightButton = true,
        HoldIntervalMs = 50,
        Hint = "Hold the button on the picture to twist it. Ctrl + click or the right button twists the other way; [ and ] change the size.",
    };

    public IInteractiveEffectSession CreateSession(Surface source) => new TwistSession(source);

    public override void Render(EffectRenderRequest request) => CopySource(request);
}

internal sealed class TwistSession : PaintToolSession
{
    private int _size = 30;
    private float _edge, _center = 1f, _hole, _quality = 1f;

    private int _brushWidth;
    private double _offset;
    private float[] _brush = Array.Empty<float>();
    private float[] _strength = Array.Empty<float>();
    private float[] _invStrength = Array.Empty<float>();
    private int _x, _y;

    public TwistSession(Surface source) : base(source) => ModeId = "twist";

    public override void Configure(EffectConfig config)
    {
        _size = Math.Max(1, config.GetInt("Width"));
        _edge = (float)config.GetDouble("Edge");
        _center = (float)config.GetDouble("Center");
        _hole = (float)config.GetDouble("Hole");
        _quality = (float)config.GetDouble("Quality");
    }

    private static double GetOffset(int brushwidth, double quality) =>
        Math.PI / 4.0 - 1.4018734090237572E-15 / brushwidth - 0.39269908169872425 * quality
        + 6.692220969007831E-16 / (double)(brushwidth * brushwidth) - 0.3926990816987238 * quality * quality
        + 2.0000000000000004 * quality / brushwidth;

    protected override RectI OnDown(int x, int y, bool alternate)
    {
        _brushWidth = _size;
        int n = _brushWidth * _brushWidth;
        _brush = new float[n * 4];
        _offset = GetOffset(_brushWidth, _quality);
        if (alternate) _offset = -_offset;
        _strength = RoundBrush(_brushWidth, _center, _edge, _hole);
        _invStrength = new float[n];
        for (int i = 0; i < n; i++) _invStrength[i] = 1f - _strength[i];
        OnMove(x, y);
        return OnHold();
    }

    /// <summary>TwistRenderer.OnMouseMove: reload the brush buffer under the pointer.</summary>
    protected override RectI OnMove(int x, int y)
    {
        _x = x;
        _y = y;
        int left = x - _brushWidth / 2, top = y - _brushWidth / 2;
        var px = Working.Pixels;
        int k = 0;
        for (int i = 0; i < _brushWidth; i++)
        {
            int row = Math.Clamp(top + i, 0, Height - 1) * Width;
            for (int j = 0; j < _brushWidth; j++, k += 4)
            {
                var c = px[row + Math.Clamp(left + j, 0, Width - 1)];
                _brush[k] = c.B;
                _brush[k + 1] = c.G;
                _brush[k + 2] = c.R;
                _brush[k + 3] = c.A;
            }
        }
        return RectI.Empty;
    }

    /// <summary>TwistRenderer.OnMouseHold: one twist dab at the pointer.</summary>
    protected override RectI OnHold()
    {
        int w = _brushWidth;
        if (w <= 0) return RectI.Empty;
        int left = _x - w / 2, top = _y - w / 2;
        int k = 0, m = 0;
        for (int i = 0; i < w; i++)
        {
            int dy = i + top - _y;
            double dy2 = dy * dy;
            for (int j = 0; j < w; j++, k += 4, m++)
            {
                int dx = j + left - _x;
                double radius = Math.Sqrt(dy2 + dx * dx);
                double angle = Math.Atan2(dy, dx) + _offset;
                float sx = (float)(Math.Cos(angle) * radius) + _x;
                float sy = (float)(Math.Sin(angle) * radius) + _y;
                ColorBgra s = Pdn.GetBilinearSample(Working, sx, sy);
                float keep = _invStrength[m], take = _strength[m];
                _brush[k] = _brush[k] * keep + s.B * take;
                _brush[k + 1] = _brush[k + 1] * keep + s.G * take;
                _brush[k + 2] = _brush[k + 2] * keep + s.R * take;
                _brush[k + 3] = _brush[k + 3] * keep + s.A * take;
            }
        }

        var px = Working.Pixels;
        k = 0;
        for (int i = 0; i < w; i++)
        {
            int row = Math.Clamp(top + i, 0, Height - 1) * Width;
            for (int j = 0; j < w; j++, k += 4)
            {
                px[row + Math.Clamp(left + j, 0, Width - 1)] = new ColorBgra(
                    (byte)(_brush[k] + 0.5f), (byte)(_brush[k + 1] + 0.5f), (byte)(_brush[k + 2] + 0.5f), (byte)(_brush[k + 3] + 0.5f));
            }
        }

        // The pixels actually written: clamping pins an off-picture brush to the edge rows and columns.
        int x0 = Math.Clamp(left, 0, Width - 1), x1 = Math.Clamp(left + w - 1, 0, Width - 1);
        int y0 = Math.Clamp(top, 0, Height - 1), y1 = Math.Clamp(top + w - 1, 0, Height - 1);
        return RectI.FromLtrb(x0, y0, x1 + 1, y1 + 1);
    }
}
