using BitBrush.Core;
using BitBrush.Imaging;

namespace PluginsBitBrushLX.DpyPack.Effects;

/// <summary>Alpha_to_0: every pixel fully transparent, its colour kept (Alpha to 255 brings it back).</summary>
public sealed class AlphaTo0Effect : EffectBase
{
    public override string Id => "pluginsbitbrushlx.dpy.alphato0";
    public override string Name => "Alpha to 0";
    public override string Category => "Object";
    public override string Description => "Makes every pixel fully transparent but keeps its colour, so Alpha to 255 can bring it back.";

    public override void Render(EffectRenderRequest request) =>
        MapPixels(request, (c, _, _) => new ColorBgra(c.B, c.G, c.R, 0));
}

/// <summary>Alpha_to_255: every pixel fully opaque, revealing the colour stored under transparency.</summary>
public sealed class AlphaTo255Effect : EffectBase
{
    public override string Id => "pluginsbitbrushlx.dpy.alphato255";
    public override string Name => "Alpha to 255";
    public override string Category => "Object";
    public override string Description => "Makes every pixel fully opaque, revealing the colour stored in transparent areas.";

    public override void Render(EffectRenderRequest request) =>
        MapPixels(request, (c, _, _) => new ColorBgra(c.B, c.G, c.R, 255));
}

/// <summary>
/// AA's_Assistant: rebuilds anti-aliased object edges. The alpha channel is optionally softened with the
/// original weighted 5x5 kernel, then reshaped by gamma, sharpness and offset; colours are kept.
/// </summary>
public sealed class AAsAssistantEffect : EffectBase
{
    // The original kernel: 1 on the centre cross, 0.7 on the diagonals, 0.5 / 0.35 on the outer ring.
    private static readonly (int Dx, int Dy, double W)[] Kernel = BuildKernel();

    public AAsAssistantEffect()
    {
        Add(EffectProperty.Bool("Soften", "Soften the edges", true));
        Add(EffectProperty.Double("Sharpness", "Sharpness", 2.0, 1.0, 3.0, 0.01));
        Add(EffectProperty.Double("Gamma", "Gamma", 2.0, 0.5, 2.0, 0.01));
        Add(EffectProperty.Double("Offset", "Offset", 1.0, 0.0, 1.0, 0.01));
    }

    public override string Id => "pluginsbitbrushlx.dpy.aasassistant";
    public override string Name => "AA's Assistant";
    public override string Category => "Object";
    public override string Description => "Rebuilds anti-aliased edges of an object: softens the alpha silhouette, then shapes it with gamma, sharpness and offset.";

    private static (int, int, double)[] BuildKernel()
    {
        var k = new List<(int, int, double)>();
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                k.Add((dx, dy, dx != 0 && dy != 0 ? 0.7 : 1.0));
        foreach (int s in new[] { -2, 2 })
        {
            k.Add((s, 0, 0.5)); k.Add((s, -1, 0.35)); k.Add((s, 1, 0.35));
            k.Add((0, s, 0.5)); k.Add((-1, s, 0.35)); k.Add((1, s, 0.35));
        }
        return k.ToArray();
    }

    public override void Render(EffectRenderRequest request)
    {
        bool soften = request.Config.GetBool("Soften");
        double sharpness = request.Config.GetDouble("Sharpness");
        double gamma = request.Config.GetDouble("Gamma");
        double offset = request.Config.GetDouble("Offset");
        var src = request.Source;
        var dst = request.Destination;
        var bounds = request.Roi.Intersect(src.Bounds);
        if (bounds.IsEmpty) return;
        double sub = Math.Max(0, offset * (255.0 - 255.0 / sharpness));

        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                double alpha;
                if (soften)
                {
                    // Samples outside the selection are left out and the weights renormalised, which is what
                    // the original's separate edge and corner kernels (÷9.0, ÷5.4, ÷3.7) approximate.
                    double sum = 0, weight = 0;
                    foreach (var (dx, dy, w) in Kernel)
                    {
                        int sx = x + dx, sy = y + dy;
                        if (sx < bounds.X || sx >= bounds.Right || sy < bounds.Y || sy >= bounds.Bottom) continue;
                        sum += src[sx, sy].A * w;
                        weight += w;
                    }
                    alpha = sum / weight;
                }
                else
                {
                    alpha = src[x, y].A;
                }

                alpha = 255.0 * Math.Pow(alpha / 255.0, gamma);
                alpha = Math.Clamp(sharpness * alpha - sub, 0, 255);
                var c = src[x, y];
                dst[x, y] = new ColorBgra(c.B, c.G, c.R, (byte)(alpha + 0.5));
            }
            request.Progress?.Report((y - bounds.Y + 1) / (double)bounds.Height);
        }
    }
}

/// <summary>
/// 1px Expansion: grows opaque areas by one pixel in all eight directions. A pixel that is not fully
/// opaque but touches opaque ones takes their average colour, fully opaque; opaque pixels are unchanged.
/// </summary>
public sealed class PxExpansionEffect : EffectBase
{
    public override string Id => "pluginsbitbrushlx.dpy.pxexpansion";
    public override string Name => "1px Expansion";
    public override string Category => "Object";
    public override string Description => "Grows opaque areas by one pixel in every direction, filling the new edge with the neighbouring colours.";

    public override void Render(EffectRenderRequest request)
    {
        var src = request.Source;
        var dst = request.Destination;
        var bounds = request.Roi.Intersect(src.Bounds);
        if (bounds.IsEmpty) return;

        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                var c = src[x, y];
                if (c.A == 255)
                {
                    dst[x, y] = c;
                    continue;
                }
                int b = 0, g = 0, r = 0, n = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int sy = y + dy;
                    if (sy < bounds.Y || sy >= bounds.Bottom) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int sx = x + dx;
                        if ((dx == 0 && dy == 0) || sx < bounds.X || sx >= bounds.Right) continue;
                        var nb = src[sx, sy];
                        if (nb.A != 255) continue;
                        b += nb.B; g += nb.G; r += nb.R; n++;
                    }
                }
                dst[x, y] = n == 0 ? c : new ColorBgra((byte)((b + n / 2) / n), (byte)((g + n / 2) / n), (byte)((r + n / 2) / n), 255);
            }
            request.Progress?.Report((y - bounds.Y + 1) / (double)bounds.Height);
        }
    }
}
