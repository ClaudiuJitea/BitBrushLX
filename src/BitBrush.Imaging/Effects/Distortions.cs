using BitBrush.Core;

namespace BitBrush.Imaging;

/// <summary>How a warp samples outside the source image.</summary>
internal enum WarpEdge
{
    Clamp = 0,
    Reflect = 1,
    Wrap = 2,
    Transparent = 3,
}

/// <summary>Texture filter for a warp.</summary>
internal enum WarpSampling
{
    Nearest = 0,
    Bilinear = 1,
    Bicubic = 2,
}

/// <summary>
/// Inverse-mapping warp shared by the Distort effects. The mapping receives and returns coordinates in
/// continuous image space where pixel (x, y) covers [x, x+1) × [y, y+1) and its centre is (x+0.5, y+0.5).
/// Quality supersamples each output pixel on a q×q grid (anti-aliasing strong distortions); the edge mode
/// decides what lies outside the image.
/// </summary>
internal static class Warp
{
    public static void Apply(EffectRenderRequest r, Func<double, double, (double X, double Y)> inverse,
        WarpEdge edge = WarpEdge.Clamp, int quality = 1, WarpSampling sampling = WarpSampling.Bilinear)
    {
        var src = r.Source;
        var dst = r.Destination;
        var roi = r.Roi.IsEmpty ? src.Bounds : r.Roi;
        int q = Math.Clamp(quality, 1, 5);
        double inv = 1.0 / (q * q);
        Parallel.For(roi.Y, roi.Bottom, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = roi.X; x < roi.Right; x++)
            {
                if (q == 1)
                {
                    var (sx, sy) = inverse(x + 0.5, y + 0.5);
                    dst[x, y] = Sample(src, sx, sy, edge, sampling);
                    continue;
                }
                double b = 0, g = 0, rr = 0, a = 0;
                for (int j = 0; j < q; j++)
                {
                    for (int i = 0; i < q; i++)
                    {
                        var (sx, sy) = inverse(x + (i + 0.5) / q, y + (j + 0.5) / q);
                        var c = Sample(src, sx, sy, edge, sampling);
                        double ca = c.A / 255.0;
                        b += c.B * ca; g += c.G * ca; rr += c.R * ca; a += ca;
                    }
                }
                dst[x, y] = EffectMath.ColorFromPremul(b * inv, g * inv, rr * inv, a * inv);
            }
        });
        r.Progress?.Report(1);
    }

    /// <summary>Sample at a continuous image-space position (pixel centres at +0.5).</summary>
    public static ColorBgra Sample(Surface src, double x, double y, WarpEdge edge, WarpSampling sampling)
    {
        // Texel-index space: texel k has its centre at k.
        double tx = x - 0.5, ty = y - 0.5;
        switch (sampling)
        {
            case WarpSampling.Nearest:
                return Fetch(src, (int)Math.Floor(x), (int)Math.Floor(y), edge);
            case WarpSampling.Bicubic:
            {
                int x0 = (int)Math.Floor(tx), y0 = (int)Math.Floor(ty);
                double fx = tx - x0, fy = ty - y0;
                Span<double> wx = stackalloc double[4];
                Span<double> wy = stackalloc double[4];
                CubicWeights(fx, wx);
                CubicWeights(fy, wy);
                double b = 0, g = 0, r = 0, a = 0;
                for (int j = 0; j < 4; j++)
                {
                    for (int i = 0; i < 4; i++)
                    {
                        var c = Fetch(src, x0 - 1 + i, y0 - 1 + j, edge);
                        double w = wx[i] * wy[j];
                        double ca = c.A / 255.0 * w;
                        b += c.B * ca; g += c.G * ca; r += c.R * ca; a += ca;
                    }
                }
                return EffectMath.ColorFromPremul(b, g, r, Math.Clamp(a, 0, 1));
            }
            default:
            {
                int x0 = (int)Math.Floor(tx), y0 = (int)Math.Floor(ty);
                double fx = tx - x0, fy = ty - y0;
                var c00 = Fetch(src, x0, y0, edge);
                var c10 = Fetch(src, x0 + 1, y0, edge);
                var c01 = Fetch(src, x0, y0 + 1, edge);
                var c11 = Fetch(src, x0 + 1, y0 + 1, edge);
                double w00 = (1 - fx) * (1 - fy), w10 = fx * (1 - fy), w01 = (1 - fx) * fy, w11 = fx * fy;
                double a00 = c00.A / 255.0 * w00, a10 = c10.A / 255.0 * w10, a01 = c01.A / 255.0 * w01, a11 = c11.A / 255.0 * w11;
                // Premultiplied so transparent neighbours do not bleed their (meaningless) colour in.
                return EffectMath.ColorFromPremul(
                    c00.B * a00 + c10.B * a10 + c01.B * a01 + c11.B * a11,
                    c00.G * a00 + c10.G * a10 + c01.G * a01 + c11.G * a11,
                    c00.R * a00 + c10.R * a10 + c01.R * a01 + c11.R * a11,
                    a00 + a10 + a01 + a11);
            }
        }
    }

    private static void CubicWeights(double t, Span<double> w)
    {
        // Catmull-Rom.
        double t2 = t * t, t3 = t2 * t;
        w[0] = 0.5 * (-t3 + 2 * t2 - t);
        w[1] = 0.5 * (3 * t3 - 5 * t2 + 2);
        w[2] = 0.5 * (-3 * t3 + 4 * t2 + t);
        w[3] = 0.5 * (t3 - t2);
    }

    public static ColorBgra Fetch(Surface src, int x, int y, WarpEdge edge)
    {
        int w = src.Width, h = src.Height;
        if ((uint)x < (uint)w && (uint)y < (uint)h) return src[x, y];
        switch (edge)
        {
            case WarpEdge.Transparent:
                return ColorBgra.Transparent;
            case WarpEdge.Wrap:
                return src[((x % w) + w) % w, ((y % h) + h) % h];
            case WarpEdge.Reflect:
                return src[Mirror(x, w), Mirror(y, h)];
            default:
                return src[Math.Clamp(x, 0, w - 1), Math.Clamp(y, 0, h - 1)];
        }
    }

    private static int Mirror(int v, int n)
    {
        if (n == 1) return 0;
        int period = 2 * n;
        int m = ((v % period) + period) % period;
        return m < n ? m : period - 1 - m;
    }
}

internal static class EdgeChoices
{
    public static readonly string[] Names = { "Clamp", "Reflect", "Wrap", "Transparent" };
}

public sealed class BulgeEffect : EffectBase
{
    public BulgeEffect()
    {
        Add(EffectProperty.Double("Strength", "Strength", 0.45, -3.0, 1.0, 0.01));
        Add(EffectProperty.Point("Offset", "Center", 0.5, 0.5));
        Add(EffectProperty.Enum("BorderEdgeMode", "Edge Behavior", 0, "Clamp", "Reflect", "Wrap", "Transparent"));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "bulge";
    public override string Name => "Bulge";
    public override string Category => "Distort";
    public override string Description => "Pushes the picture outwards from a centre point (or pinches it inwards with negative strength).";

    public override void Render(EffectRenderRequest r)
    {
        var p = r.Config.GetPoint("Offset");
        double cx = p.X * r.Source.Width, cy = p.Y * r.Source.Height;
        double strength = r.Config.GetDouble("Strength");
        double maxR = Math.Max(cx, Math.Max(cy, Math.Max(r.Source.Width - cx, r.Source.Height - cy)));
        Warp.Apply(r, (x, y) =>
        {
            double dx = x - cx, dy = y - cy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double norm = dist / maxR;
            if (norm <= 0 || norm >= 1) return (x, y);
            double nl = Math.Pow(norm, 1.0 + strength * 0.8);
            double scale = nl / norm;
            return (cx + dx * scale, cy + dy * scale);
        }, (WarpEdge)r.Config.GetInt("BorderEdgeMode"), r.Config.GetInt("Quality"));
    }
}

public sealed class DentsEffect : EffectBase
{
    public DentsEffect()
    {
        Add(EffectProperty.Double("NoiseScale", "Scale", 25.0, 0.0, 200.0, 1));
        Add(EffectProperty.Double("NoiseRefraction", "Refraction", 50.0, 0.0, 200.0, 1));
        Add(EffectProperty.Double("NoiseDetail", "Detail", 10.0, 0.0, 100.0, 1));
        Add(EffectProperty.Double("NoiseTurbulence", "Turbulence", 10.0, 0.0, 100.0, 1));
        Add(EffectProperty.Angle("NoiseAngle", "Angle", 0.0));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "dents";
    public override string Name => "Dents";
    public override string Category => "Distort";
    public override string Description => "Distorts the picture with random, liquid-like ripples and dents.";

    public override void Render(EffectRenderRequest r)
    {
        var noise = new EffectMath.NoiseField(r.Config.GetInt("Seed"));
        double scale = Math.Max(1, r.Config.GetDouble("NoiseScale"));
        double refraction = r.Config.GetDouble("NoiseRefraction");
        double detail = r.Config.GetDouble("NoiseDetail");
        double turbulence = r.Config.GetDouble("NoiseTurbulence");
        double angle = r.Config.GetDouble("NoiseAngle") * Math.PI / 180;
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        double amp = refraction * (0.5 + detail / 100.0) * (1 + turbulence / 100.0);
        int w = r.Source.Width, h = r.Source.Height;
        // The noise field is smooth, so it is evaluated once per pixel centre into a displacement map; the warp's
        // supersamples then reuse it (they still anti-alias the texture lookups). Evaluating fractal noise for
        // every supersample made this effect several times slower than any other distortion.
        var roi = r.Roi.IsEmpty ? r.Source.Bounds : r.Roi;
        var dx = new float[w * h];
        var dy = new float[w * h];
        Parallel.For(roi.Y, roi.Bottom, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = roi.X; x < roi.Right; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                double rx = px * ca - py * sa, ry = px * sa + py * ca;
                dx[y * w + x] = (float)((noise.Fractal(rx / scale + 13.7, ry / scale + 7.1, 4) * 2 - 1) * amp);
                dy[y * w + x] = (float)((noise.Fractal(rx / scale + 91.3, ry / scale + 41.9, 4) * 2 - 1) * amp);
            }
        });
        Warp.Apply(r, (x, y) =>
        {
            int i = Math.Clamp((int)y, 0, h - 1) * w + Math.Clamp((int)x, 0, w - 1);
            return (x + dx[i], y + dy[i]);
        }, WarpEdge.Clamp, r.Config.GetInt("Quality"));
    }
}

public sealed class TwistEffect : EffectBase
{
    public TwistEffect()
    {
        Add(EffectProperty.Int("Amount", "Amount", 30, -200, 200));
        Add(EffectProperty.Double("Scale", "Size", 1.0, 0.01, 2.0, 0.01));
        Add(EffectProperty.Point("Offset", "Center", 0.5, 0.5));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "twist";
    public override string Name => "Twist";
    public override string Category => "Distort";
    public override string Description => "Twists the picture around a centre point, strongest at the middle.";

    public override void Render(EffectRenderRequest r)
    {
        var p = r.Config.GetPoint("Offset");
        double cx = p.X * r.Source.Width, cy = p.Y * r.Source.Height;
        double amount = r.Config.GetDouble("Amount") * Math.PI / 180.0;
        double scale = r.Config.GetDouble("Scale");
        double maxR = Math.Min(r.Source.Width, r.Source.Height) * 0.5 * scale;
        Warp.Apply(r, (x, y) =>
        {
            double dx = x - cx, dy = y - cy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist < 1e-6) return (x, y);
            double t = Math.Clamp(1 - dist / maxR, 0, 1);
            double ang = amount * t * t;
            double cs = Math.Cos(ang), sn = Math.Sin(ang);
            return (cx + dx * cs - dy * sn, cy + dx * sn + dy * cs);
        }, WarpEdge.Clamp, r.Config.GetInt("Quality"));
    }
}

public sealed class SpherizeEffect : EffectBase
{
    public SpherizeEffect()
    {
        Add(EffectProperty.Double("Amount", "Amount", 50.0, -100.0, 100.0, 1));
        Add(EffectProperty.Double("Radius", "Radius", 100.0, 1.0, 100.0, 1, "%"));
        Add(EffectProperty.Point("Center", "Center", 0.5, 0.5));
        Add(EffectProperty.Enum("EdgeMode", "Edge Behavior", 0, "Clamp", "Reflect", "Wrap", "Transparent"));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "spherize";
    public override string Name => "Spherize";
    public override string Category => "Distort";
    public override string Description => "Wraps the picture around a sphere, magnifying (or shrinking) the middle.";

    public override void Render(EffectRenderRequest r)
    {
        var p = r.Config.GetPoint("Center");
        double cx = p.X * r.Source.Width, cy = p.Y * r.Source.Height;
        double radius = r.Config.GetDouble("Radius") / 100.0 * Math.Min(r.Source.Width, r.Source.Height) * 0.5;
        double amount = r.Config.GetDouble("Amount") / 100.0;
        Warp.Apply(r, (x, y) =>
        {
            double dx = x - cx, dy = y - cy;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            if (dist >= radius || dist < 1e-9) return (x, y);
            double norm = dist / radius;
            double mapped = Math.Pow(norm, 1 + amount) / norm;
            return (cx + dx * mapped, cy + dy * mapped);
        }, (WarpEdge)r.Config.GetInt("EdgeMode"), r.Config.GetInt("Quality"));
    }
}

public sealed class PolarInversionEffect : EffectBase
{
    public PolarInversionEffect()
    {
        Add(EffectProperty.Double("Scale", "Scale", 1.0, -8.0, 8.0, 0.1));
        Add(EffectProperty.Point("Offset", "Offset", 0.5, 0.5));
        Add(EffectProperty.Enum("BorderEdgeMode", "Edge Behavior", 1, "Clamp", "Reflect", "Wrap", "Transparent"));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "polar-inversion";
    public override string Name => "Polar Inversion";
    public override string Category => "Distort";
    public override string Description => "Turns the picture inside out around a centre point.";

    public override void Render(EffectRenderRequest r)
    {
        // Inversion in a circle of radius R about the centre: a point at distance d maps to distance R²/d,
        // turning the image inside out. Scale blends between identity (0) and full inversion (1); values
        // beyond ±1 exaggerate it and negative values mirror through the centre.
        var p = r.Config.GetPoint("Offset");
        double cx = p.X * r.Source.Width, cy = p.Y * r.Source.Height;
        double scale = r.Config.GetDouble("Scale");
        double radius = Math.Max(1, Math.Min(r.Source.Width, r.Source.Height) * 0.5);
        double r2 = radius * radius;
        Warp.Apply(r, (x, y) =>
        {
            double dx = x - cx, dy = y - cy;
            double d2 = Math.Max(1e-6, dx * dx + dy * dy);
            double k = 1 + scale * (r2 / d2 - 1);
            return (cx + dx * k, cy + dy * k);
        }, (WarpEdge)r.Config.GetInt("BorderEdgeMode"), r.Config.GetInt("Quality"));
    }
}

public sealed class TileReflectionEffect : EffectBase
{
    public TileReflectionEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle", 30.0, -180.0, 180.0));
        Add(EffectProperty.Double("TileSize", "Tile Size", 40.0, 1.0, 1600.0, 1, "pixels"));
        Add(EffectProperty.Double("Curvature", "Curvature", 8.0, -200.0, 200.0, 1));
        Add(EffectProperty.Point("Offset", "Offset", 0.5, 0.5));
        Add(EffectProperty.Enum("EdgeMode", "Edge Behavior", 0, "Clamp", "Reflect", "Wrap", "Transparent"));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "tile-reflection";
    public override string Name => "Tile Reflection";
    public override string Category => "Distort";
    public override string Description => "Covers the picture with rotated, curved glass tiles that reflect it.";

    public override void Render(EffectRenderRequest r)
    {
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        double size = Math.Max(1, r.Config.GetDouble("TileSize"));
        double curvature = r.Config.GetDouble("Curvature") / 100.0;
        var p = r.Config.GetPoint("Offset");
        double ox = p.X * size, oy = p.Y * size;
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        Warp.Apply(r, (x, y) =>
        {
            // Into the rotated tile grid, then reflect each tile about its own centre like a glass block,
            // bulged by the curvature; finally back to image space.
            double rx = x * ca - y * sa + ox;
            double ry = x * sa + y * ca + oy;
            double tcx = (Math.Floor(rx / size) + 0.5) * size;
            double tcy = (Math.Floor(ry / size) + 0.5) * size;
            double lx = rx - tcx, ly = ry - tcy;
            double nx = lx / (size * 0.5), ny = ly / (size * 0.5);
            double k = 1 + curvature * (nx * nx + ny * ny);
            double sx = tcx - lx * k, sy = tcy - ly * k;
            sx -= ox; sy -= oy;
            return (sx * ca + sy * sa, -sx * sa + sy * ca);
        }, (WarpEdge)r.Config.GetInt("EdgeMode"), r.Config.GetInt("Quality"));
    }
}

public sealed class WavesEffect : EffectBase
{
    public WavesEffect()
    {
        Add(EffectProperty.Enum("Pattern", "Pattern", 0, "Horizontal", "Vertical", "Both", "Radial"));
        Add(EffectProperty.Enum("Waveform", "Waveform", 0, "Sine", "Triangle", "Sawtooth", "Square"));
        Add(EffectProperty.Double("Amplitude", "Amplitude", 10.0, -50.0, 50.0, 1));
        Add(EffectProperty.Double("WaveLength", "Wave Length", 40.0, 2.0, 400.0, 0.5, "pixels"));
        Add(EffectProperty.Int("Lobes", "Lobes", 6, 1, 64).EnabledIf("Pattern", 3));
        Add(EffectProperty.Double("Damping", "Damping", 0.0, 0.0, 100.0, 1));
        Add(EffectProperty.Angle("Angle", "Angle", 0.0));
        Add(EffectProperty.Angle("Phase", "Phase", 0.0));
        Add(EffectProperty.Point("Center", "Center", 0.5, 0.5));
        Add(EffectProperty.Enum("EdgeMode", "Edge Behavior", 0, "Clamp", "Reflect", "Wrap", "Transparent"));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "waves";
    public override string Name => "Waves";
    public override string Category => "Distort";
    public override string Description => "Ripples the picture with horizontal, vertical or radial waves of a chosen shape.";

    public override void Render(EffectRenderRequest r)
    {
        int pattern = r.Config.GetInt("Pattern");
        int waveform = r.Config.GetInt("Waveform");
        double amp = r.Config.GetDouble("Amplitude");
        double len = Math.Max(0.5, r.Config.GetDouble("WaveLength"));
        int lobes = r.Config.GetInt("Lobes");
        double damping = r.Config.GetDouble("Damping") / 100.0;
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        double phase = r.Config.GetDouble("Phase") * Math.PI / 180;
        var center = r.Config.GetPoint("Center");
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        double cxw = center.X * r.Source.Width, cyw = center.Y * r.Source.Height;
        double diag = Math.Sqrt(r.Source.Width * (double)r.Source.Width + r.Source.Height * (double)r.Source.Height);
        Warp.Apply(r, (x, y) =>
        {
            double dx = x - cxw;
            double dy = y - cyw;
            double dist = Math.Sqrt(dx * dx + dy * dy);
            double damp = Math.Exp(-damping * 4 * dist / Math.Max(1, diag));
            // Wave length is the period in pixels; measured from the centre in the rotated frame.
            double u = dx * ca + dy * sa, v2 = -dx * sa + dy * ca;
            double Wave(double v)
            {
                double t = v * 2 * Math.PI / len + phase;
                double s = waveform switch
                {
                    1 => 2 / Math.PI * Math.Asin(Math.Sin(t)),
                    2 => 2 * (t / (2 * Math.PI) - Math.Floor(t / (2 * Math.PI) + 0.5)),
                    3 => Math.Sin(t) >= 0 ? 1 : -1,
                    _ => Math.Sin(t),
                };
                return s * amp * damp;
            }
            double du = 0, dv = 0;
            if (pattern == 3)
            {
                // Radial ripples; Lobes modulates the amplitude around the centre.
                double theta = Math.Atan2(dy, dx);
                double rad = Wave(dist) * (lobes > 1 ? 0.5 + 0.5 * Math.Cos(lobes * theta) : 1);
                if (dist > 1e-6) { du = dx / dist * rad; dv = dy / dist * rad; }
                return (x + du, y + dv);
            }
            // Horizontal waves: rows ripple up and down along the horizontal axis (and vice versa).
            if (pattern == 0 || pattern == 2) dv = Wave(u);
            if (pattern == 1 || pattern == 2) du = Wave(v2);
            return (x + du * ca - dv * sa, y + du * sa + dv * ca);
        }, (WarpEdge)r.Config.GetInt("EdgeMode"), r.Config.GetInt("Quality"));
    }
}

public sealed class RotateZoomEffect : EffectBase
{
    public RotateZoomEffect()
    {
        Add(EffectProperty.Angle("RollAndRotate", "Angle", 0.0, 0.0, 360.0));
        Add(EffectProperty.Point("Offset", "Pan", 0.5, 0.5));
        Add(EffectProperty.Double("Zoom", "Zoom", 1.0, 0.06, 16.0, 0.01));
        Add(EffectProperty.Enum("SamplingMode", "Sampling", 1, "Nearest", "Bilinear", "Bicubic"));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
        Add(EffectProperty.Enum("TilingMode", "Tiling Mode", 0, "None", "Repeat", "Mirror"));
    }

    public override string Id => "rotate-zoom";
    public override string Name => "Rotate / Zoom";
    public override string Category => "Distort";
    public override string Description => "Rotates, pans and zooms the layer, optionally tiling it to fill the edges.";

    public override void Render(EffectRenderRequest r)
    {
        double angle = r.Config.GetDouble("RollAndRotate") * Math.PI / 180;
        double zoom = Math.Max(0.01, r.Config.GetDouble("Zoom"));
        var p = r.Config.GetPoint("Offset");
        double cx = r.Source.Width / 2.0, cy = r.Source.Height / 2.0;
        double px = (p.X - 0.5) * r.Source.Width, py = (p.Y - 0.5) * r.Source.Height;
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        int tiling = r.Config.GetInt("TilingMode");
        Warp.Apply(r, (x, y) =>
        {
            double dx = (x - cx - px) / zoom, dy = (y - cy - py) / zoom;
            double sx = cx + dx * ca + dy * sa;
            double sy = cy - dx * sa + dy * ca;
            return (sx, sy);
        }, tiling switch { 1 => WarpEdge.Wrap, 2 => WarpEdge.Reflect, _ => WarpEdge.Transparent },
           r.Config.GetInt("Quality"), (WarpSampling)r.Config.GetInt("SamplingMode"));
    }

}

public sealed class StraightenEffect : EffectBase
{
    public StraightenEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle", 0.0, -45.0, 45.0));
        Add(EffectProperty.Enum("Sampling", "Sampling", 1, "Nearest", "Bilinear", "Bicubic"));
    }

    public override string Id => "straighten";
    public override string Name => "Straighten";
    public override string Category => "Distort";
    public override string Description => "Rotates the picture by a small angle to level a tilted horizon.";

    public override void Render(EffectRenderRequest r)
    {
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        double w = r.Source.Width, h = r.Source.Height;
        double cx = w / 2.0, cy = h / 2.0;
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        // Zoom in just enough that the rotated image still covers the whole canvas, so no empty corners
        // appear (the defining difference between Straighten and a plain rotate).
        double ac = Math.Abs(ca), as_ = Math.Abs(sa);
        double zoom = Math.Max((w * ac + h * as_) / w, (w * as_ + h * ac) / h);
        Warp.Apply(r, (x, y) =>
        {
            double dx = (x - cx) / zoom, dy = (y - cy) / zoom;
            return (cx + dx * ca - dy * sa, cy + dx * sa + dy * ca);
        }, WarpEdge.Clamp, 2, (WarpSampling)r.Config.GetInt("Sampling"));
    }
}
