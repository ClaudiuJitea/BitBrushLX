using BitBrush.Core;

namespace BitBrush.Imaging;

internal static class BlurHelpers
{
    // Samples are bilinear and spaced at most ~1 px apart along each pixel's blur path (scaled by quality), so
    // long blurs no longer break into visible copies of the image.
    /// <summary>Clamped bilinear tap returning premultiplied channels (inlined: this is the blurs' hot loop).</summary>
    private static (double B, double G, double R, double A) Tap(Surface src, double x, double y)
    {
        int w = src.Width, h = src.Height;
        double tx = Math.Clamp(x - 0.5, 0, w - 1), ty = Math.Clamp(y - 0.5, 0, h - 1);
        int x0 = (int)tx, y0 = (int)ty;
        int x1 = x0 + 1 < w ? x0 + 1 : x0, y1 = y0 + 1 < h ? y0 + 1 : y0;
        double fx = tx - x0, fy = ty - y0;
        var px = src.Pixels;
        var c00 = px[y0 * w + x0]; var c10 = px[y0 * w + x1]; var c01 = px[y1 * w + x0]; var c11 = px[y1 * w + x1];
        double w00 = (1 - fx) * (1 - fy) * c00.A, w10 = fx * (1 - fy) * c10.A, w01 = (1 - fx) * fy * c01.A, w11 = fx * fy * c11.A;
        const double inv = 1 / 255.0;
        return ((c00.B * w00 + c10.B * w10 + c01.B * w01 + c11.B * w11) * inv,
                (c00.G * w00 + c10.G * w10 + c01.G * w01 + c11.G * w11) * inv,
                (c00.R * w00 + c10.R * w10 + c01.R * w01 + c11.R * w11) * inv,
                (w00 + w10 + w01 + w11) * inv);
    }

    public static void Directional(Surface src, Surface dst, double angle, double distance, bool centered, int maxSamples = 256, CancellationToken ct = default)
    {
        double rad = angle * Math.PI / 180.0;
        double dx = Math.Cos(rad), dy = Math.Sin(rad);
        int n = Math.Clamp((int)Math.Ceiling(distance) + 1, 2, maxSamples);
        Parallel.For(0, src.Height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = 0; x < src.Width; x++)
            {
                double b = 0, g = 0, r = 0, a = 0;
                for (int i = 0; i < n; i++)
                {
                    double t = centered ? (i / (double)(n - 1) - 0.5) * distance : i / (double)(n - 1) * distance;
                    var s = Tap(src, x + 0.5 + dx * t, y + 0.5 + dy * t);
                    b += s.B; g += s.G; r += s.R; a += s.A;
                }
                dst[x, y] = EffectMath.ColorFromPremul(b / n, g / n, r / n, a / n);
            }
        });
    }

    public static void Zoom(Surface src, Surface dst, double offsetX, double offsetY, double scale, double exponent, int quality, CancellationToken ct = default)
    {
        Parallel.For(0, src.Height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = 0; x < src.Width; x++)
            {
                double px = x + 0.5 - offsetX, py = y + 0.5 - offsetY;
                double length = Math.Sqrt(px * px + py * py) * scale;
                int n = Math.Clamp((int)Math.Ceiling(length * quality / 6.0), 2, 12 * quality);
                double b = 0, g = 0, r = 0, a = 0, wsum = 0;
                for (int i = 0; i < n; i++)
                {
                    double t = i / (double)(n - 1);
                    double s = 1 - t * scale;
                    var c = Tap(src, offsetX + px * s, offsetY + py * s);
                    double w = Math.Pow(1 - t, exponent - 1);
                    b += c.B * w; g += c.G * w; r += c.R * w; a += c.A * w; wsum += w;
                }
                dst[x, y] = wsum > 0 ? EffectMath.ColorFromPremul(b / wsum, g / wsum, r / wsum, a / wsum) : ColorBgra.Transparent;
            }
        });
    }

    public static void Radial(Surface src, Surface dst, double angleDegrees, double offsetX, double offsetY, int quality, CancellationToken ct = default)
    {
        double total = angleDegrees * Math.PI / 180.0;
        Parallel.For(0, src.Height, new ParallelOptions { CancellationToken = ct }, y =>
        {
            for (int x = 0; x < src.Width; x++)
            {
                double dx = x + 0.5 - offsetX, dy = y + 0.5 - offsetY;
                double arc = Math.Sqrt(dx * dx + dy * dy) * total;
                int n = Math.Clamp((int)Math.Ceiling(arc * quality / 6.0), 2, 12 * quality);
                double b = 0, g = 0, r = 0, a = 0;
                for (int i = 0; i < n; i++)
                {
                    double ang = (i / (double)(n - 1) - 0.5) * total;
                    double cs = Math.Cos(ang), sn = Math.Sin(ang);
                    var c = Tap(src, offsetX + dx * cs - dy * sn, offsetY + dx * sn + dy * cs);
                    b += c.B; g += c.G; r += c.R; a += c.A;
                }
                dst[x, y] = EffectMath.ColorFromPremul(b / n, g / n, r / n, a / n);
            }
        });
    }
}

public sealed class GaussianBlurEffect : EffectBase
{
    public GaussianBlurEffect()
    {
        Add(EffectProperty.Double("Radius", "Radius", 2.0, 0.0, 100.0, 0.1, "pixels"));
        Add(EffectProperty.Double("GammaBoost", "Gamma Boost", 0.0, -0.99, 2.0, 0.01));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "gaussian-blur";
    public override string Name => "Gaussian Blur";
    public override string Category => "Blurs";
    public override string Description => "Smooths the picture with a soft, natural-looking blur.";

    public override void Render(EffectRenderRequest r)
    {
        // Quality widens the kernel tail (1.5σ .. 4σ); Gamma Boost blurs in gamma space so highlights bloom.
        double extent = r.Config.GetInt("Quality") switch { 1 => 1.5, 2 => 2.25, 3 => 3.0, _ => 4.0 };
        double radius = r.Config.GetDouble("Radius");
        int quality = r.Config.GetInt("Quality");
        EffectMath.WithGamma(r.Source, r.Destination, 1 + r.Config.GetDouble("GammaBoost"), (s, d) =>
        {
            // Large radii: three box passes approximate the Gaussian within a few percent at O(1) per pixel.
            // Quality 4 always uses the exact kernel.
            if (radius > 16 && quality < 4) EffectMath.GaussianBoxApprox(s, d, radius, r.CancellationToken);
            else EffectMath.GaussianBlur(s, d, radius, extent, r.CancellationToken);
        });
        r.Progress?.Report(1);
    }
}

public sealed class BokehBlurEffect : EffectBase
{
    public BokehBlurEffect()
    {
        Add(EffectProperty.Double("Radius", "Radius", 25.0, 0.0, 100.0, 0.5, "pixels"));
        Add(EffectProperty.Double("GammaBoost", "Gamma Boost", 0.0, -0.99, 2.0, 0.01));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "bokeh-blur";
    public override string Name => "Bokeh Blur";
    public override string Category => "Blurs";
    public override string Description => "Blurs like an out-of-focus camera lens, turning highlights into soft discs.";

    public override void Render(EffectRenderRequest r)
    {
        // A true lens (disc) kernel: highlights become discs rather than soft Gaussian blobs. Gamma Boost makes
        // bright areas dominate, which is what gives bokeh its glowing circles; Quality feathers the disc edge.
        double radius = r.Config.GetDouble("Radius");
        int quality = r.Config.GetInt("Quality");
        EffectMath.WithGamma(r.Source, r.Destination, 1 + r.Config.GetDouble("GammaBoost"),
            (s, d) => EffectMath.DiscBlur(s, d, radius, quality, r.CancellationToken));
        r.Progress?.Report(1);
    }
}

public sealed class MotionBlurEffect : EffectBase
{
    public MotionBlurEffect()
    {
        Add(EffectProperty.Double("Angle", "Angle", 25.0, -180.0, 180.0, 1, "°"));
        Add(EffectProperty.Double("Distance", "Distance", 10.0, 1.0, 500.0, 1, "pixels"));
        Add(EffectProperty.Bool("Centered", "Centered", true));
    }

    public override string Id => "motion-blur";
    public override string Name => "Motion Blur";
    public override string Category => "Blurs";
    public override string Description => "Smears the picture along a direction, like a moving subject or camera.";

    public override void Render(EffectRenderRequest r)
    {
        BlurHelpers.Directional(r.Source, r.Destination, r.Config.GetDouble("Angle"), r.Config.GetDouble("Distance"), r.Config.GetBool("Centered"), ct: r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class RadialBlurEffect : EffectBase
{
    public RadialBlurEffect()
    {
        Add(EffectProperty.Double("Angle", "Angle", 2.0, 0.0, 360.0, 1, "°"));
        Add(EffectProperty.Point("Offset", "Center", 0.5, 0.5));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "radial-blur";
    public override string Name => "Radial Blur";
    public override string Category => "Blurs";
    public override string Description => "Spins the picture around a centre point, like a rotating object.";

    public override void Render(EffectRenderRequest r)
    {
        var p = r.Config.GetPoint("Offset");
        BlurHelpers.Radial(r.Source, r.Destination, r.Config.GetDouble("Angle"), p.X * r.Source.Width, p.Y * r.Source.Height, r.Config.GetInt("Quality"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class ZoomBlurEffect : EffectBase
{
    public ZoomBlurEffect()
    {
        Add(EffectProperty.Double("Distance", "Distance", 25.0, 0.0, 100.0, 1));
        Add(EffectProperty.Double("AlphaExponent", "Focus", 2.0, 1.0, 10.0, 0.1));
        Add(EffectProperty.Point("Offset", "Center", 0.5, 0.5));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
    }

    public override string Id => "zoom-blur";
    public override string Name => "Zoom Blur";
    public override string Category => "Blurs";
    public override string Description => "Streaks the picture outwards from a centre point, like zooming the lens during exposure.";

    public override void Render(EffectRenderRequest r)
    {
        var p = r.Config.GetPoint("Offset");
        BlurHelpers.Zoom(r.Source, r.Destination, p.X * r.Source.Width, p.Y * r.Source.Height,
            r.Config.GetDouble("Distance") / 100.0, r.Config.GetDouble("AlphaExponent"), r.Config.GetInt("Quality"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class UnfocusEffect : EffectBase
{
    public UnfocusEffect() => Add(EffectProperty.Int("Radius", "Radius", 4, 1, 200, "pixels"));
    public override string Id => "unfocus";
    public override string Name => "Unfocus";
    public override string Category => "Blurs";
    public override string Description => "Blurs evenly within a circle, like a defocused lens without highlight discs.";

    public override void Render(EffectRenderRequest r)
    {
        EffectMath.BoxBlur(r.Source, r.Destination, r.Config.GetInt("Radius"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class SquareBlurEffect : EffectBase
{
    public SquareBlurEffect()
    {
        Add(EffectProperty.Double("Radius", "Radius", 6.0, 0.0, 300.0, 1, "pixels"));
        Add(EffectProperty.Double("GammaBoost", "Gamma Boost", 0.0, -0.99, 2.0, 0.01));
    }

    public override string Id => "square-blur";
    public override string Name => "Square Blur";
    public override string Category => "Blurs";
    public override string Description => "Averages each pixel with a square neighbourhood; a fast box blur.";

    public override void Render(EffectRenderRequest r)
    {
        int radius = (int)Math.Round(r.Config.GetDouble("Radius"));
        EffectMath.WithGamma(r.Source, r.Destination, 1 + r.Config.GetDouble("GammaBoost"),
            (s, d) => EffectMath.BoxBlur(s, d, radius, r.CancellationToken));
        r.Progress?.Report(1);
    }
}

public sealed class FragmentBlurEffect : EffectBase
{
    public FragmentBlurEffect()
    {
        Add(EffectProperty.Int("Fragments", "Fragment Count", 4, 2, 200));
        Add(EffectProperty.Int("Distance", "Distance", 8, 0, 400, "pixels"));
        Add(EffectProperty.Double("Rotation", "Rotation", 0.0, 0.0, 360.0, 1, "°"));
    }

    public override string Id => "fragment-blur";
    public override string Name => "Fragment Blur";
    public override string Category => "Blurs";
    public override string Description => "Blends several offset copies of the picture arranged in a circle, giving a shaky, multiplied look.";

    public override void Render(EffectRenderRequest r)
    {
        int n = r.Config.GetInt("Fragments");
        double dist = r.Config.GetInt("Distance");
        double rot = r.Config.GetDouble("Rotation") * Math.PI / 180;
        Parallel.For(0, r.Source.Height, new ParallelOptions { CancellationToken = r.CancellationToken }, y =>
        {
            for (int x = 0; x < r.Source.Width; x++)
            {
                double b = 0, g = 0, rr = 0, a = 0;
                for (int i = 0; i < n; i++)
                {
                    double ang = rot + i * 2 * Math.PI / n;
                    // Offsets past the edge repeat the edge pixel, so an opaque picture keeps opaque borders.
                    var c = r.Source[Math.Clamp((int)Math.Round(x + Math.Cos(ang) * dist), 0, r.Source.Width - 1), Math.Clamp((int)Math.Round(y + Math.Sin(ang) * dist), 0, r.Source.Height - 1)];
                    double aa = c.A / 255.0; b += c.B * aa; g += c.G * aa; rr += c.R * aa; a += aa;
                }
                r.Destination[x, y] = EffectMath.ColorFromPremul(b / n, g / n, rr / n, a / n);
            }
        });
        r.Progress?.Report(1);
    }
}

public sealed class MedianBlurEffect : EffectBase
{
    public MedianBlurEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 10, 0, 100, "pixels"));
        Add(EffectProperty.Int("Percentile", "Percentile", 50, 0, 100));
        Add(EffectProperty.Int("Quality", "Quality", 8, 1, 9));
    }

    public override string Id => "median-blur";
    public override string Name => "Median Blur";
    public override string Category => "Blurs";
    public override string Description => "Replaces each pixel with a percentile of its neighbourhood: removes speckles and rounds corners while keeping edges.";

    public override void Render(EffectRenderRequest r)
    {
        // Quality 8-9 ranks every neighbourhood row; lower settings sample fewer rows for speed.
        int quality = r.Config.GetInt("Quality");
        EffectMath.Median(r.Source, r.Destination, r.Config.GetInt("Radius"), r.Config.GetInt("Percentile"), r.CancellationToken,
            rowStep: Math.Max(1, 9 - quality));
        r.Progress?.Report(1);
    }
}

public sealed class MedianEffect : EffectBase
{
    public MedianEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 10, 1, 200, "pixels"));
        Add(EffectProperty.Int("Percentile", "Percentile", 50, 0, 100));
    }

    public override string Id => "median";
    public override string Name => "Median";
    public override string Category => "Blurs";
    public override string Description => "Replaces each pixel with a percentile of its neighbourhood; good for removing dust and noise.";

    public override void Render(EffectRenderRequest r)
    {
        EffectMath.Median(r.Source, r.Destination, r.Config.GetInt("Radius"), r.Config.GetInt("Percentile"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class SketchBlurEffect : EffectBase
{
    public SketchBlurEffect()
    {
        Add(EffectProperty.Double("Radius", "Radius", 25.0, 0.0, 100.0, 1, "pixels"));
        Add(EffectProperty.Int("Percentile", "Percentile", 50, 0, 100));
        Add(EffectProperty.Int("Smoothness", "Smoothness", 3, 1, 20));
    }

    public override string Id => "sketch-blur";
    public override string Name => "Sketch Blur";
    public override string Category => "Blurs";
    public override string Description => "Smooths the picture into soft, painterly shapes: a median filter followed by a light blur.";

    public override void Render(EffectRenderRequest r)
    {
        EffectMath.Median(r.Source, r.Destination, (int)r.Config.GetDouble("Radius"), r.Config.GetInt("Percentile"), r.CancellationToken);
        var tmp = new Surface(r.Source.Width, r.Source.Height);
        tmp.CopyFrom(r.Destination);
        EffectMath.GaussianBlur(tmp, r.Destination, r.Config.GetInt("Smoothness") / 2.0, r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class SurfaceBlurEffect : EffectBase
{
    public SurfaceBlurEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 6, 1, 50, "pixels"));
        Add(EffectProperty.Int("Threshold", "Threshold", 15, 1, 100));
    }

    public override string Id => "surface-blur";
    public override string Name => "Surface Blur";
    public override string Category => "Blurs";
    public override string Description => "Smooths flat areas while keeping edges sharp; differences above the threshold are treated as edges.";

    public override void Render(EffectRenderRequest r)
    {
        EffectMath.Bilateral(r.Source, r.Destination, r.Config.GetInt("Radius"), r.Config.GetInt("Threshold") / 100.0, r.CancellationToken);
        r.Progress?.Report(1);
    }
}

public sealed class ReduceNoiseEffect : EffectBase
{
    public ReduceNoiseEffect()
    {
        Add(EffectProperty.Int("Radius", "Radius", 10, 0, 50, "pixels"));
        Add(EffectProperty.Double("Strength", "Strength", 0.4, 0.0, 1.0, 0.01));
    }

    public override string Id => "reduce-noise";
    public override string Name => "Reduce Noise";
    public override string Category => "Noise";
    public override string Description => "Reduces grain and colour noise while keeping detail, by the chosen strength.";

    public override void Render(EffectRenderRequest r)
    {
        EffectMath.Bilateral(r.Source, r.Destination, r.Config.GetInt("Radius"), r.Config.GetDouble("Strength"), r.CancellationToken);
        r.Progress?.Report(1);
    }
}
