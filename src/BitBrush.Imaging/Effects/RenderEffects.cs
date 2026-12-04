using BitBrush.Core;

namespace BitBrush.Imaging;

internal static class PixelNoise
{
    public static double Hash(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695040);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return h / (double)uint.MaxValue;
        }
    }

    public static double Value(double x, double y, int seed)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        double a = Hash(x0, y0, seed), b = Hash(x0 + 1, y0, seed);
        double c = Hash(x0, y0 + 1, seed), d = Hash(x0 + 1, y0 + 1, seed);
        return (a + (b - a) * fx) + ((c + (d - c) * fx) - (a + (b - a) * fx)) * fy;
    }
}

public sealed class AddNoiseEffect : EffectBase
{
    public AddNoiseEffect()
    {
        Add(EffectProperty.Int("Intensity", "Intensity", 64, 0, 100));
        Add(EffectProperty.Int("Saturation", "Color Saturation", 100, 0, 400));
        Add(EffectProperty.Double("Coverage", "Coverage", 100.0, 0.0, 100.0, 1, "%"));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "add-noise";
    public override string Name => "Add Noise";
    public override string Category => "Noise";
    public override string Description => "Adds random grain, with control over its intensity, colour saturation and how much of the picture it covers.";

    public override void Render(EffectRenderRequest r)
    {
        double intensity = r.Config.GetInt("Intensity") / 100.0 * 127;
        double sat = r.Config.GetInt("Saturation") / 100.0;
        double coverage = r.Config.GetDouble("Coverage") / 100.0;
        int seed = r.Config.GetInt("Seed");
        MapPixels(r, (c, x, y) =>
        {
            if (PixelNoise.Hash(x, y, seed + 77) > coverage) return c;
            double mono = (PixelNoise.Hash(x, y, seed) * 2 - 1) * intensity;
            double nr = mono + (PixelNoise.Hash(x, y, seed + 1) * 2 - 1) * intensity * sat * 0.2;
            double ng = mono + (PixelNoise.Hash(x, y, seed + 2) * 2 - 1) * intensity * sat * 0.2;
            double nb = mono + (PixelNoise.Hash(x, y, seed + 3) * 2 - 1) * intensity * sat * 0.2;
            return new ColorBgra(ByteMath.Clamp(c.B + nb), ByteMath.Clamp(c.G + ng), ByteMath.Clamp(c.R + nr), c.A);
        });
    }
}

public sealed class CloudsEffect : EffectBase
{
    public CloudsEffect()
    {
        Add(EffectProperty.Int("Scale", "Scale", 250, 2, 1000));
        Add(EffectProperty.Double("Power", "Roughness", 0.5, 0.0, 1.0, 0.01));
        Add(EffectProperty.Action("Seed", "Randomize"));
        Add(EffectProperty.Enum("MixMode", "Blend Mode", 0, "Normal", "Multiply", "Additive", "Screen", "Overlay"));
        Add(EffectProperty.PaletteColorProperty("Color1", "Color 1", PaletteColor.Primary));
        Add(EffectProperty.PaletteColorProperty("Color2", "Color 2", PaletteColor.Secondary));
    }

    public override string Id => "clouds";
    public override string Name => "Clouds";
    public override string Category => "Render";
    public override string Description => "Renders soft cloud noise between two colours, and can blend it with the picture.";

    public override void Render(EffectRenderRequest r)
    {
        var noise = new EffectMath.NoiseField(r.Config.GetInt("Seed"));
        double scale = Math.Max(2, r.Config.GetInt("Scale"));
        double power = r.Config.GetDouble("Power");
        var c1 = r.Config.GetColor("Color1");
        var c2 = r.Config.GetColor("Color2");
        int mode = r.Config.GetInt("MixMode");
        var modeEnum = mode switch { 1 => LayerBlendMode.Multiply, 2 => LayerBlendMode.Additive, 3 => LayerBlendMode.Screen, 4 => LayerBlendMode.Overlay, _ => LayerBlendMode.Normal };
        MapPixels(r, (c, x, y) =>
        {
            double n = noise.Fractal(x / scale, y / scale, 6);
            n = Math.Pow(n, 1.0 + power);
            var cloud = ColorBgra.Lerp(c2, c1, n);
            cloud = cloud.WithAlpha(255);
            return BlendOps.Blend(c, cloud, modeEnum, 255);
        });
    }
}

public sealed class TurbulenceEffect : EffectBase
{
    public TurbulenceEffect()
    {
        Add(EffectProperty.Int("Octaves", "Octaves", 4, 1, 15));
        Add(EffectProperty.Double("Period", "Period", 100.0, 0.1, 1024.0, 0.1));
        Add(EffectProperty.Int("Size", "Size", 4096, 1, 4096));
        Add(EffectProperty.Double("Noise", "Noise", 0.5, 0.0, 1.0, 0.01));
        Add(EffectProperty.Action("Seed", "Randomize"));
        Add(EffectProperty.Enum("MixMode", "Blend Mode", 0, "Normal", "Multiply", "Additive", "Screen", "Overlay"));
    }

    public override string Id => "turbulence";
    public override string Name => "Turbulence";
    public override string Category => "Render";
    public override string Description => "Renders swirling, marbled noise, blended with the picture.";

    public override void Render(EffectRenderRequest r)
    {
        // The Randomize button counts from 0; the first pattern stays the one seed 1 always gave.
        var noise = new EffectMath.NoiseField(r.Config.GetInt("Seed") + 1);
        int octaves = r.Config.GetInt("Octaves");
        double period = Math.Max(0.1, r.Config.GetDouble("Period"));
        // Size is the tile size: the pattern repeats every Size pixels (4096 = effectively no repeat).
        int size = Math.Max(1, r.Config.GetInt("Size"));
        double mix = r.Config.GetDouble("Noise");
        int mode = r.Config.GetInt("MixMode");
        var modeEnum = mode switch { 1 => LayerBlendMode.Multiply, 2 => LayerBlendMode.Additive, 3 => LayerBlendMode.Screen, 4 => LayerBlendMode.Overlay, _ => LayerBlendMode.Normal };
        MapPixels(r, (c, x, y) =>
        {
            int tx = x % size, ty = y % size;
            double t = noise.Turbulence(tx / period + ty / period * 0.01, ty / period, octaves);
            byte v = ByteMath.Clamp(t * 255 * (1 - mix) + EffectMath.Luminance(c) * 255 * mix);
            var turb = new ColorBgra(v, v, v, c.A);
            return BlendOps.Blend(c, turb, modeEnum, 255);
        });
    }
}

public sealed class JuliaFractalEffect : EffectBase
{
    public JuliaFractalEffect()
    {
        Add(EffectProperty.Double("Factor", "Factor", 4.0, 1.0, 10.0, 0.1));
        Add(EffectProperty.Double("Zoom", "Zoom", 1.0, 0.1, 50.0, 0.1));
        Add(EffectProperty.Angle("Angle", "Angle", 0.0, -180, 180));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
        Add(EffectProperty.Enum("MixMode", "Blend Mode", 0, "Normal", "Multiply", "Additive", "Screen", "Overlay"));
    }

    public override string Id => "julia-fractal";
    public override string Name => "Julia Fractal";
    public override string Category => "Render";
    public override string Description => "Renders a colourful Julia set fractal.";

    public override void Render(EffectRenderRequest r)
    {
        double factor = r.Config.GetDouble("Factor");
        double zoom = r.Config.GetDouble("Zoom");
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        int mode = r.Config.GetInt("MixMode");
        var modeEnum = mode switch { 1 => LayerBlendMode.Multiply, 2 => LayerBlendMode.Additive, 3 => LayerBlendMode.Screen, 4 => LayerBlendMode.Overlay, _ => LayerBlendMode.Normal };
        // c = 0.7885·e^{i(θ+2.66)}: at the default angle this is about (−0.70, 0.36), the classic connected,
        // swirling Julia set (a positive real c gives only scattered dust, which rendered as a flat field).
        double cx = Math.Cos(angle + 2.66) * 0.7885, cy = Math.Sin(angle + 2.66) * 0.7885;
        int q = Math.Clamp(r.Config.GetInt("Quality"), 1, 4);
        double scale = 1.5 / Math.Max(0.1, zoom) / (Math.Min(r.Source.Width, r.Source.Height) * 0.5);
        MapPixels(r, (c, x, y) =>
        {
            // Quality supersamples q×q per pixel; the escape count is smoothed so bands blend.
            double acc = 0;
            for (int sj = 0; sj < q; sj++)
                for (int si = 0; si < q; si++)
                {
                    double zx = (x + (si + 0.5) / q - r.Source.Width / 2.0) * scale;
                    double zy = (y + (sj + 0.5) / q - r.Source.Height / 2.0) * scale;
                    int i = 0; const int max = 96;
                    for (; i < max; i++)
                    {
                        double nx = zx * zx - zy * zy + cx * factor / 4;
                        double ny = 2 * zx * zy + cy * factor / 4;
                        zx = nx; zy = ny;
                        if (zx * zx + zy * zy > 16) break;
                    }
                    double mu = i >= max ? max : i + 1 - Math.Log(Math.Log(Math.Max(1.0001, Math.Sqrt(zx * zx + zy * zy)))) / Math.Log(2);
                    acc += Math.Clamp(mu / max, 0, 1);
                }
            double v = acc / (q * q);
            var frac = ColorBgra.FromNormalized(0.5 + 0.5 * Math.Cos(6.28318 * (v * 3 + 0.0)), 0.5 + 0.5 * Math.Cos(6.28318 * (v * 3 + 0.33)), 0.5 + 0.5 * Math.Cos(6.28318 * (v * 3 + 0.67)));
            return BlendOps.Blend(c, frac, modeEnum, 255);
        });
    }
}

public sealed class MandelbrotFractalEffect : EffectBase
{
    public MandelbrotFractalEffect()
    {
        Add(EffectProperty.Double("Factor", "Factor", 1.0, 1.0, 10.0, 0.1));
        Add(EffectProperty.Double("Zoom", "Zoom", 10.0, 0.0, 100.0, 0.1));
        Add(EffectProperty.Angle("Angle", "Angle", 0.0, -180, 180));
        Add(EffectProperty.Int("Quality", "Quality", 3, 1, 4));
        Add(EffectProperty.Enum("MixMode", "Blend Mode", 0, "Normal", "Multiply", "Additive", "Screen", "Overlay"));
        Add(EffectProperty.Bool("InvertColors", "Invert Colors", false));
    }

    public override string Id => "mandelbrot-fractal";
    public override string Name => "Mandelbrot Fractal";
    public override string Category => "Render";
    public override string Description => "Renders the Mandelbrot set fractal.";

    public override void Render(EffectRenderRequest r)
    {
        double zoom = Math.Max(0.5, r.Config.GetDouble("Zoom"));
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        double factor = r.Config.GetDouble("Factor");
        bool invert = r.Config.GetBool("InvertColors");
        int mode = r.Config.GetInt("MixMode");
        var modeEnum = mode switch { 1 => LayerBlendMode.Multiply, 2 => LayerBlendMode.Additive, 3 => LayerBlendMode.Screen, 4 => LayerBlendMode.Overlay, _ => LayerBlendMode.Normal };
        double ca = Math.Cos(angle), sa = Math.Sin(angle);
        int q = Math.Clamp(r.Config.GetInt("Quality"), 1, 4);
        // Square pixels: scale by the shorter side so the set is not stretched on non-square images.
        double unit = factor / (Math.Min(r.Source.Width, r.Source.Height) * 0.5);
        MapPixels(r, (c, x, y) =>
        {
            double acc = 0;
            for (int sj = 0; sj < q; sj++)
                for (int si = 0; si < q; si++)
                {
                    double px = (x + (si + 0.5) / q - r.Source.Width / 2.0) * unit;
                    double py = (y + (sj + 0.5) / q - r.Source.Height / 2.0) * unit;
                    double zx = px * ca - py * sa, zy = px * sa + py * ca;
                    zx = zx * 10 / zoom - 0.75; zy = zy * 10 / zoom;
                    double cr = zx, ci = zy;
                    int i = 0; const int max = 128;
                    for (; i < max; i++)
                    {
                        double nx = zx * zx - zy * zy + cr;
                        double ny = 2 * zx * zy + ci;
                        zx = nx; zy = ny;
                        if (zx * zx + zy * zy > 16) break;
                    }
                    double mu = i >= max ? max : i + 1 - Math.Log(Math.Log(Math.Max(1.0001, Math.Sqrt(zx * zx + zy * zy)))) / Math.Log(2);
                    acc += Math.Clamp(mu / max, 0, 1);
                }
            double v = acc / (q * q);
            if (invert) v = 1 - v;
            double t = Math.Sqrt(v);
            var frac = ColorBgra.FromNormalized(Math.Clamp(t * 2.2 - 0.6, 0, 1), Math.Clamp(t * 1.6 - 0.1, 0, 1), Math.Clamp(0.35 + t * 1.2, 0, 1));
            return BlendOps.Blend(c, frac, modeEnum, 255);
        });
    }
}

public sealed class GlowEffect : EffectBase
{
    public GlowEffect()
    {
        Add(EffectProperty.Double("Glow", "Radius", 6.0, 1.0, 20.0, 0.5));
        Add(EffectProperty.Int("Brightness", "Brightness", 10, -100, 100));
        Add(EffectProperty.Int("Contrast", "Contrast", 10, -100, 100));
    }

    public override string Id => "glow";
    public override string Name => "Glow";
    public override string Category => "Photo";
    public override string Description => "Adds a soft glow by blurring the picture and blending it back brighter.";

    public override void Render(EffectRenderRequest r)
    {
        var bright = new Surface(r.Source.Width, r.Source.Height);
        double b = r.Config.GetInt("Brightness") / 100.0;
        double c = r.Config.GetInt("Contrast") / 100.0;
        for (int i = 0; i < r.Source.Pixels.Length; i++)
        {
            var p = r.Source.Pixels[i];
            bright.Pixels[i] = new ColorBgra(
                ByteMath.Clamp((p.B / 255.0 + b - 0.5) * (1 + c) * 255 + 127),
                ByteMath.Clamp((p.G / 255.0 + b - 0.5) * (1 + c) * 255 + 127),
                ByteMath.Clamp((p.R / 255.0 + b - 0.5) * (1 + c) * 255 + 127), p.A);
        }
        var blurred = new Surface(r.Source.Width, r.Source.Height);
        EffectMath.GaussianBlur(bright, blurred, r.Config.GetDouble("Glow"), r.CancellationToken);
        MapPixels(new EffectRenderRequest { Source = r.Source, Destination = r.Destination, Config = r.Config, Roi = r.Roi, CancellationToken = r.CancellationToken },
            (p, x, y) => BlendOps.Blend(p, blurred[x, y], LayerBlendMode.Screen, 200));
    }
}

public sealed class DropShadowEffect : EffectBase
{
    public DropShadowEffect()
    {
        Add(EffectProperty.Double("BlurRadius", "Shadow Radius", 10.0, 0.0, 100.0, 0.5));
        Add(EffectProperty.Double("Distance", "Distance", 10.0, 0.0, 100.0, 0.5));
        Add(EffectProperty.Angle("Angle", "Angle", -45.0, -180, 180));
        Add(EffectProperty.Double("Opacity", "Opacity", 0.75, 0.0, 1.0, 0.01));
        Add(EffectProperty.Color("Color", "Color", ColorBgra.Black));
        Add(EffectProperty.Bool("ShadowOnly", "Only Draw Shadow", false));
    }

    public override string Id => "drop-shadow";
    public override string Name => "Drop Shadow";
    public override string Category => "Object";
    public override string Description => "Draws a soft shadow behind the layer's opaque shape, offset by distance and angle.";

    public override void Render(EffectRenderRequest r)
    {
        var color = r.Config.GetColor("Color");
        double opacity = r.Config.GetDouble("Opacity");
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        double distance = r.Config.GetDouble("Distance");
        int dx = (int)Math.Round(Math.Cos(angle) * distance);
        int dy = (int)Math.Round(Math.Sin(angle) * distance);
        var mask = new Surface(r.Source.Width, r.Source.Height);
        for (int y = 0; y < r.Source.Height; y++)
            for (int x = 0; x < r.Source.Width; x++)
            {
                byte a = r.Source[x, y].A;
                if (a == 0) continue;
                int tx = x + dx, ty = y + dy;
                if ((uint)tx < (uint)mask.Width && (uint)ty < (uint)mask.Height)
                    mask[tx, ty] = new ColorBgra(color.B, color.G, color.R, (byte)(a * opacity));
            }
        var blurred = new Surface(r.Source.Width, r.Source.Height);
        EffectMath.GaussianBlur(mask, blurred, Math.Max(0.1, r.Config.GetDouble("BlurRadius")), r.CancellationToken);
        bool shadowOnly = r.Config.GetBool("ShadowOnly");
        MapPixels(r, (c, x, y) =>
        {
            var shadow = blurred[x, y];
            var composed = BlendOps.Blend(shadow, c, LayerBlendMode.Normal, 255);
            return shadowOnly ? shadow : composed;
        });
    }
}

public sealed class VignetteEffect : EffectBase
{
    public VignetteEffect()
    {
        Add(EffectProperty.Double("Radius", "Radius", 0.5, 0.1, 4.0, 0.01));
        Add(EffectProperty.Double("Strength", "Strength", 1.0, 0.0, 1.0, 0.01));
        Add(EffectProperty.Point("Offset", "Center", 0.5, 0.5));
    }

    public override string Id => "vignette";
    public override string Name => "Vignette";
    public override string Category => "Photo";
    public override string Description => "Darkens the picture towards the edges around a centre point.";

    public override void Render(EffectRenderRequest r)
    {
        var p = r.Config.GetPoint("Offset");
        double radius = r.Config.GetDouble("Radius");
        double strength = r.Config.GetDouble("Strength");
        double aspect = r.Source.Width / (double)r.Source.Height;
        MapPixels(r, (c, x, y) =>
        {
            double nx = (x / (double)r.Source.Width - p.X) * aspect;
            double ny = y / (double)r.Source.Height - p.Y;
            double d = Math.Sqrt(nx * nx + ny * ny) / radius;
            double f = Math.Clamp(1 - EffectMath.SmoothStep(0.35, 1.0, d) * strength, 0, 1);
            return new ColorBgra((byte)(c.B * f), (byte)(c.G * f), (byte)(c.R * f), c.A);
        });
    }
}

public sealed class OutlineEffect : EffectBase
{
    public OutlineEffect()
    {
        Add(EffectProperty.Int("Thickness", "Thickness", 3, 1, 70, "pixels"));
        Add(EffectProperty.Int("Intensity", "Intensity", 50, 0, 100));
        Add(EffectProperty.Int("Quality", "Quality", 8, 1, 9));
    }

    public override string Id => "outline";
    public override string Name => "Outline";
    public override string Category => "Stylize";
    public override string Description => "Darkens the edges between areas of colour, like an inked outline.";

    public override void Render(EffectRenderRequest r)
    {
        // Edges are where the local luminance range (max − min over a window of the given thickness) is large;
        // those pixels are inked towards black. Works on opaque images too — the previous version only reacted to
        // alpha edges and left photos untouched. Quality sharpens the ink transition (low = soft, high = crisp).
        int thickness = r.Config.GetInt("Thickness");
        double intensity = r.Config.GetInt("Intensity") / 100.0;
        double gain = 1 + r.Config.GetInt("Quality") * 0.6;
        int w = r.Source.Width, h = r.Source.Height;
        var lum = new byte[w * h];
        for (int i = 0; i < lum.Length; i++) lum[i] = EffectMath.ToByte(EffectMath.Luminance(r.Source.Pixels[i]) * 255);
        int radius = Math.Max(1, (thickness + 1) / 2);
        var hi = Morph.Filter(lum, w, h, radius, max: true);
        var lo = Morph.Filter(lum, w, h, radius, max: false);
        MapPixels(r, (c, x, y) =>
        {
            int i = y * w + x;
            double range = (hi[i] - lo[i]) / 255.0;
            // Ink the darker side of each edge, strongest at the dark extreme, so lines hug edges instead of
            // flooding every pixel within the window.
            double mid = (hi[i] + lo[i]) / 2.0;
            double side = range <= 0 ? 0 : Math.Clamp((mid - lum[i]) / (range * 127.5) + 0.5, 0, 1);
            double ink = Math.Clamp(range * gain - 0.15, 0, 1) * intensity * 2 * side;
            return ColorBgra.Lerp(c, new ColorBgra(0, 0, 0, c.A), Math.Clamp(ink, 0, 1));
        });
    }
}

/// <summary>Square-window grey dilation/erosion with monotonic deques (O(1) per pixel for any radius).</summary>
internal static class Morph
{
    public static byte[] Filter(byte[] src, int w, int h, int radius, bool max)
    {
        var tmp = new byte[src.Length];
        var dst = new byte[src.Length];
        Parallel.For(0, h, y => Pass(src, tmp, y * w, 1, w, radius, max));
        Parallel.For(0, w, x => Pass(tmp, dst, x, w, h, radius, max));
        return dst;
    }

    private static void Pass(byte[] src, byte[] dst, int start, int stride, int n, int radius, bool max)
    {
        var dq = new int[n];
        int head = 0, tail = 0;
        bool Better(byte a, byte b) => max ? a >= b : a <= b;
        int next = 0;
        for (int i = 0; i < n; i++)
        {
            int limit = Math.Min(n - 1, i + radius);
            for (; next <= limit; next++)
            {
                byte v = src[start + next * stride];
                while (tail > head && Better(v, src[start + dq[tail - 1] * stride])) tail--;
                dq[tail++] = next;
            }
            while (dq[head] < i - radius) head++;
            dst[start + i * stride] = src[start + dq[head] * stride];
        }
    }
}

public sealed class EdgeDetectEffect : EffectBase
{
    public EdgeDetectEffect()
    {
        Add(EffectProperty.Double("Strength", "Strength", 0.5, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("BlurRadius", "Blurring", 0.0, 0.0, 10.0, 0.1));
        Add(EffectProperty.Enum("Algorithm", "Algorithm", 0, "Sobel", "Prewitt", "Laplacian"));
        Add(EffectProperty.Bool("OverlayEdges", "Overlay Edges", false));
    }

    public override string Id => "edge-detect";
    public override string Name => "Edge Detect";
    public override string Category => "Stylize";
    public override string Description => "Finds edges and shows them as bright lines on dark, or overlays them on the picture.";

    public override void Render(EffectRenderRequest r)
    {
        Surface source = r.Source;
        if (r.Config.GetDouble("BlurRadius") > 0.05)
        {
            var blurred = new Surface(r.Source.Width, r.Source.Height);
            EffectMath.GaussianBlur(r.Source, blurred, r.Config.GetDouble("BlurRadius"), r.CancellationToken);
            source = blurred;
        }
        int alg = r.Config.GetInt("Algorithm");
        double strength = r.Config.GetDouble("Strength");
        bool overlay = r.Config.GetBool("OverlayEdges");
        var gray = new double[source.Width * source.Height];
        Parallel.For(0, source.Height, y =>
        {
            for (int x = 0; x < source.Width; x++) gray[y * source.Width + x] = EffectMath.Luminance(source[x, y]);
        });
        MapPixels(new EffectRenderRequest { Source = source, Destination = r.Destination, Config = r.Config, Roi = r.Roi, CancellationToken = r.CancellationToken },
            (c, x, y) =>
            {
                double G(int dx, int dy) => gray[Math.Clamp(y + dy, 0, source.Height - 1) * source.Width + Math.Clamp(x + dx, 0, source.Width - 1)];
                double gx, gy;
                if (alg == 2) { gx = G(-1, -1) + G(0, -1) + G(1, -1) - G(-1, 1) - G(0, 1) - G(1, 1); gy = G(-1, -1) + G(-1, 0) + G(-1, 1) - G(1, -1) - G(1, 0) - G(1, 1); }
                else if (alg == 1) { gx = G(-1, -1) + G(0, -1) + G(1, -1) - G(-1, 1) - G(0, 1) - G(1, 1); gy = G(-1, -1) + G(-1, 0) + G(-1, 1) - G(1, -1) - G(1, 0) - G(1, 1); }
                else { gx = -G(-1, -1) + G(1, -1) - 2 * G(-1, 0) + 2 * G(1, 0) - G(-1, 1) + G(1, 1); gy = -G(-1, -1) - 2 * G(0, -1) - G(1, -1) + G(-1, 1) + 2 * G(0, 1) + G(1, 1); }
                byte v = ByteMath.Clamp(Math.Sqrt(gx * gx + gy * gy) * 255 * strength * 2);
                var edge = new ColorBgra(v, v, v, c.A);
                return overlay ? BlendOps.Blend(c, edge, LayerBlendMode.Multiply, 255) : edge;
            });
    }
}

public sealed class EmbossEffect : EffectBase
{
    public EmbossEffect() => Add(EffectProperty.Angle("Angle", "Angle", 0.0, 0, 360));
    public override string Id => "emboss";
    public override string Name => "Emboss";
    public override string Category => "Stylize";
    public override string Description => "Turns the picture into a grey relief, as if pressed into metal, lit from the chosen angle.";

    public override void Render(EffectRenderRequest r)
    {
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        int dx = (int)Math.Round(Math.Cos(angle)), dy = (int)Math.Round(Math.Sin(angle));
        MapPixels(r, (c, x, y) =>
        {
            double a = EffectMath.Luminance(r.Source[Math.Clamp(x - dx, 0, r.Source.Width - 1), Math.Clamp(y - dy, 0, r.Source.Height - 1)]);
            double b = EffectMath.Luminance(r.Source[Math.Clamp(x + dx, 0, r.Source.Width - 1), Math.Clamp(y + dy, 0, r.Source.Height - 1)]);
            byte v = ByteMath.Clamp(128 + (a - b) * 255);
            return new ColorBgra(v, v, v, c.A);
        });
    }
}

public sealed class ReliefEffect : EffectBase
{
    public ReliefEffect() => Add(EffectProperty.Angle("Angle", "Angle", 45.0, -180, 180));
    public override string Id => "relief";
    public override string Name => "Relief";
    public override string Category => "Stylize";
    public override string Description => "Turns the picture into a mid-grey relief whose raised edges keep a tint of the original colours.";

    public override void Render(EffectRenderRequest r)
    {
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        int dx = (int)Math.Round(Math.Cos(angle) * 2), dy = (int)Math.Round(Math.Sin(angle) * 2);
        MapPixels(r, (c, x, y) =>
        {
            var a = r.Source[Math.Clamp(x - dx, 0, r.Source.Width - 1), Math.Clamp(y - dy, 0, r.Source.Height - 1)];
            var b = r.Source[Math.Clamp(x + dx, 0, r.Source.Width - 1), Math.Clamp(y + dy, 0, r.Source.Height - 1)];
            return new ColorBgra(
                ByteMath.Clamp(128 + (a.B - b.B)), ByteMath.Clamp(128 + (a.G - b.G)),
                ByteMath.Clamp(128 + (a.R - b.R)), c.A);
        });
    }
}

public sealed class SharpenEffect : EffectBase
{
    public SharpenEffect()
    {
        Add(EffectProperty.Double("Amount", "Amount", 2.0, 0.0, 10.0, 0.1));
        Add(EffectProperty.Double("Threshold", "Threshold", 0.0, 0.0, 1.0, 0.01));
    }

    public override string Id => "sharpen";
    public override string Name => "Sharpen";
    public override string Category => "Photo";
    public override string Description => "Sharpens detail; Threshold leaves small differences such as noise untouched.";

    public override void Render(EffectRenderRequest r)
    {
        double amount = r.Config.GetDouble("Amount");
        double threshold = r.Config.GetDouble("Threshold") * 255;
        MapPixels(r, (c, x, y) =>
        {
            double b = 0, g = 0, rr = 0;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var s = r.Source.GetPixel(Math.Clamp(x + dx, 0, r.Source.Width - 1), Math.Clamp(y + dy, 0, r.Source.Height - 1));
                    b += s.B; g += s.G; rr += s.R;
                }
            b /= 9; g /= 9; rr /= 9;
            double diff = Math.Abs(c.B - b) + Math.Abs(c.G - g) + Math.Abs(c.R - rr);
            if (diff < threshold * 3) return c;
            return new ColorBgra(
                ByteMath.Clamp(c.B + (c.B - b) * amount), ByteMath.Clamp(c.G + (c.G - g) * amount),
                ByteMath.Clamp(c.R + (c.R - rr) * amount), c.A);
        });
    }
}

public sealed class MorphologyEffect : EffectBase
{
    public MorphologyEffect()
    {
        Add(EffectProperty.Enum("Mode", "Mode", 0, "Dilate", "Erode"));
        Add(EffectProperty.Int("Width", "Width", 5, 1, 100));
        Add(EffectProperty.Int("Height", "Height", 5, 1, 100).DisabledIf("Linked", true));
        Add(EffectProperty.Bool("Linked", "Linked", true));
    }

    public override string Id => "morphology";
    public override string Name => "Morphology";
    public override string Category => "Stylize";
    public override string Description => "Grows (dilate) or shrinks (erode) light areas by a rectangular neighbourhood.";

    public override void Render(EffectRenderRequest r)
    {
        // Rectangular dilate/erode ranked by luminance. A rectangle is separable, and picking the brightest
        // (or darkest) pixel is associative, so a row pass then a column pass with monotonic deques gives the exact
        // result at O(1) per pixel instead of O(width × height).
        int w = r.Config.GetInt("Width"), h = r.Config.GetBool("Linked") ? w : r.Config.GetInt("Height");
        bool dilate = r.Config.GetInt("Mode") == 0;
        int rx = Math.Max(0, w / 2), ry = Math.Max(0, h / 2);
        int W = r.Source.Width, H = r.Source.Height;
        var src = r.Source.Pixels;
        var key = new int[src.Length];
        for (int i = 0; i < src.Length; i++) key[i] = (int)Math.Round(EffectMath.Luminance(src[i]) * 65535);
        var rowPick = new int[src.Length];
        Parallel.For(0, H, y => Pass(key, rowPick, y * W, 1, W, rx, dilate, identity: true));
        var colPick = new int[src.Length];
        Parallel.For(0, W, x => Pass(key, colPick, x, W, H, ry, dilate, identity: false, rowPick));
        for (int i = 0; i < src.Length; i++) r.Destination.Pixels[i] = src[colPick[i]];
        r.Progress?.Report(1);
    }

    /// <summary>Sliding-window arg-max/arg-min along one line; writes the source index of the winner.</summary>
    private static void Pass(int[] key, int[] output, int start, int stride, int n, int radius, bool max, bool identity, int[]? previous = null)
    {
        int Index(int i) => identity ? start + i * stride : previous![start + i * stride];
        var dq = new int[n];
        int head = 0, tail = 0, next = 0;
        for (int i = 0; i < n; i++)
        {
            int limit = Math.Min(n - 1, i + radius);
            for (; next <= limit; next++)
            {
                int v = key[Index(next)];
                while (tail > head && (max ? v >= key[Index(dq[tail - 1])] : v <= key[Index(dq[tail - 1])])) tail--;
                dq[tail++] = next;
            }
            while (dq[head] < i - radius) head++;
            output[start + i * stride] = Index(dq[head]);
        }
    }
}
