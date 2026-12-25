using BitBrush.Core;

namespace BitBrush.Imaging;

/// <summary>Saturation that acts most on dull colors and spares skin tones and colors that are already strong.</summary>
public sealed class VibranceEffect : EffectBase
{
    public VibranceEffect()
    {
        Add(EffectProperty.Int("Vibrance", "Vibrance", 0, -100, 100));
        Add(EffectProperty.Int("Saturation", "Saturation", 0, -100, 100));
    }

    public override string Id => "vibrance";
    public override string Name => "Vibrance";
    public override string Category => "Adjustments";
    public override string Description => "Strengthens dull colors more than vivid ones, so a picture gets livelier without turning garish.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double vibrance = r.Config.GetInt("Vibrance") / 100.0;
        double saturation = r.Config.GetInt("Saturation") / 100.0;
        MapPixels(r, (c, _, _) =>
        {
            int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
            double current = max == 0 ? 0 : (max - min) / (double)max;
            // Reddish-orange hues are mostly skin: change them half as much.
            double skin = c.R == max && c.G >= c.B && max > min ? 1 - 0.5 * (1 - Math.Abs((c.G - c.B) / (double)(max - min) - 0.5) * 2) : 1;
            double factor = Math.Max(0, 1 + saturation + vibrance * (1 - current) * skin);
            double gray = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            return new ColorBgra(ByteMath.Clamp(gray + (c.B - gray) * factor), ByteMath.Clamp(gray + (c.G - gray) * factor), ByteMath.Clamp(gray + (c.R - gray) * factor), c.A);
        });
    }
}

public sealed class ThresholdEffect : EffectBase
{
    public ThresholdEffect()
    {
        Add(EffectProperty.Int("Level", "Level", 128, 0, 255));
        Add(EffectProperty.Int("Softness", "Softness", 0, 0, 100));
        Add(EffectProperty.Bool("Invert", "Swap black and white", false));
    }

    public override string Id => "threshold";
    public override string Name => "Threshold";
    public override string Category => "Adjustments";
    public override string Description => "Turns the picture into pure black and white, split at a brightness level; useful for scans and line art.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        double level = r.Config.GetInt("Level");
        double soft = r.Config.GetInt("Softness") * 1.28;
        bool invert = r.Config.GetBool("Invert");
        MapPixels(r, (c, _, _) =>
        {
            double gray = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
            double t = soft < 0.5 ? (gray >= level ? 1 : 0) : Math.Clamp((gray - level) / (2 * soft) + 0.5, 0, 1);
            byte v = (byte)Math.Round((invert ? 1 - t : t) * 255);
            return new ColorBgra(v, v, v, c.A);
        });
    }
}

/// <summary>Each output channel as a weighted sum of the red, green and blue input.</summary>
public sealed class ChannelMixerEffect : EffectBase
{
    private static readonly string[] Channels = { "Red", "Green", "Blue" };

    public ChannelMixerEffect()
    {
        foreach (var output in Channels)
            foreach (var input in Channels)
                Add(EffectProperty.Int($"{output}From{input}", $"{output} from {input.ToLowerInvariant()}", output == input ? 100 : 0, -200, 200, "%"));
        Add(EffectProperty.Bool("Monochrome", "Monochrome (uses the red settings)", false));
    }

    public override string Id => "channel-mixer";
    public override string Name => "Channel Mixer";
    public override string Category => "Adjustments";
    public override string Description => "Builds each color channel from a mix of red, green and blue, for color shifts and custom black and white.";
    public override bool IsAdjustment => true;

    public override void Render(EffectRenderRequest r)
    {
        var m = new double[9];
        for (int o = 0; o < 3; o++)
            for (int i = 0; i < 3; i++) m[o * 3 + i] = r.Config.GetInt($"{Channels[o]}From{Channels[i]}") / 100.0;
        if (r.Config.GetBool("Monochrome"))
        {
            Array.Copy(m, 0, m, 3, 3);
            Array.Copy(m, 0, m, 6, 3);
        }
        MapPixels(r, (c, _, _) => new ColorBgra(
            ByteMath.Clamp(m[6] * c.R + m[7] * c.G + m[8] * c.B),
            ByteMath.Clamp(m[3] * c.R + m[4] * c.G + m[5] * c.B),
            ByteMath.Clamp(m[0] * c.R + m[1] * c.G + m[2] * c.B), c.A));
    }
}

public sealed class HighPassEffect : EffectBase
{
    public HighPassEffect()
    {
        Add(EffectProperty.Double("Radius", "Radius", 4.0, 0.5, 100.0, 0.5));
        Add(EffectProperty.Double("Strength", "Strength", 1.0, 0.1, 5.0, 0.1));
        Add(EffectProperty.Bool("Gray", "Gray only", true));
    }

    public override string Id => "high-pass";
    public override string Name => "High Pass";
    public override string Category => "Photo";
    public override string Description => "Keeps only fine detail on neutral gray. On a copy of the layer set to Overlay it sharpens without color fringes.";

    public override void Render(EffectRenderRequest r)
    {
        double strength = r.Config.GetDouble("Strength");
        bool gray = r.Config.GetBool("Gray");
        using var blurred = new Surface(r.Source.Width, r.Source.Height);
        EffectMath.GaussianBlur(r.Source, blurred, r.Config.GetDouble("Radius"), r.CancellationToken);
        MapPixels(r, (c, x, y) =>
        {
            var low = blurred[x, y];
            double b = (c.B - low.B) * strength, g = (c.G - low.G) * strength, red = (c.R - low.R) * strength;
            if (gray) b = g = red = 0.299 * red + 0.587 * g + 0.114 * b;
            return new ColorBgra(ByteMath.Clamp(128 + b), ByteMath.Clamp(128 + g), ByteMath.Clamp(128 + red), c.A);
        });
    }
}

public sealed class ChromaticAberrationEffect : EffectBase
{
    public ChromaticAberrationEffect()
    {
        Add(EffectProperty.Double("Amount", "Amount", 6.0, -50.0, 50.0, 0.5, "px"));
        Add(EffectProperty.Enum("Mode", "Direction", 0, "From the center", "Along an angle"));
        Add(EffectProperty.Angle("Angle", "Angle", 0));
    }

    public override string Id => "chromatic-aberration";
    public override string Name => "Chromatic Aberration";
    public override string Category => "Photo";
    public override string Description => "Shifts red and blue apart like a cheap lens, growing towards the corners, or evenly for a glitch look. Negative amounts reduce existing fringes.";

    public override void Render(EffectRenderRequest r)
    {
        double amount = r.Config.GetDouble("Amount");
        bool radial = r.Config.GetInt("Mode") == 0;
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        double cx = r.Source.Width / 2.0, cy = r.Source.Height / 2.0, reach = Math.Max(1, Math.Sqrt(cx * cx + cy * cy));
        MapPixels(r, (c, x, y) =>
        {
            double dx = radial ? (x + 0.5 - cx) / reach * amount : Math.Cos(angle) * amount;
            double dy = radial ? (y + 0.5 - cy) / reach * amount : -Math.Sin(angle) * amount;
            var red = Sample(r.Source, x - dx, y - dy);
            var blue = Sample(r.Source, x + dx, y + dy);
            return new ColorBgra(blue.B, c.G, red.R, Math.Max(c.A, Math.Max(red.A, blue.A)));
        });
    }

    private static (byte B, byte R, byte A) Sample(Surface s, double x, double y)
    {
        x = Math.Clamp(x, 0, s.Width - 1);
        y = Math.Clamp(y, 0, s.Height - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, s.Width - 1), y1 = Math.Min(y0 + 1, s.Height - 1);
        double fx = x - x0, fy = y - y0;
        var (a, b, c, d) = (s[x0, y0], s[x1, y0], s[x0, y1], s[x1, y1]);
        double Mix(double p, double q, double u, double v) => (p * (1 - fx) + q * fx) * (1 - fy) + (u * (1 - fx) + v * fx) * fy;
        return ((byte)Math.Round(Mix(a.B, b.B, c.B, d.B)), (byte)Math.Round(Mix(a.R, b.R, c.R, d.R)), (byte)Math.Round(Mix(a.A, b.A, c.A, d.A)));
    }
}

public sealed class TiltShiftEffect : EffectBase
{
    public TiltShiftEffect()
    {
        Add(EffectProperty.Double("Radius", "Blur radius", 12.0, 1.0, 100.0, 0.5));
        Add(EffectProperty.Point("Center", "Focus", 0.5, 0.5));
        Add(EffectProperty.Int("Focus", "Sharp area", 20, 0, 100, "%"));
        Add(EffectProperty.Int("Transition", "Transition", 25, 1, 100, "%"));
        Add(EffectProperty.Angle("Angle", "Angle", 0));
        Add(EffectProperty.Int("Saturation", "Color boost", 20, 0, 100));
    }

    public override string Id => "tilt-shift";
    public override string Name => "Tilt-Shift";
    public override string Category => "Blurs";
    public override string Description => "Keeps a band in focus and blurs the rest, which makes a real scene look like a miniature model.";

    public override void Render(EffectRenderRequest r)
    {
        double radius = r.Config.GetDouble("Radius");
        var center = r.Config.GetPoint("Center");
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180;
        double sharp = r.Config.GetInt("Focus") / 200.0 * r.Source.Height;
        double transition = Math.Max(1, r.Config.GetInt("Transition") / 100.0 * r.Source.Height);
        double boost = 1 + r.Config.GetInt("Saturation") / 100.0;
        double cx = center.X * r.Source.Width, cy = center.Y * r.Source.Height, nx = Math.Sin(angle), ny = Math.Cos(angle);
        // Three blur levels, mixed by distance: a single blurred copy would show through as a ghost in the transition.
        using var low = new Surface(r.Source.Width, r.Source.Height);
        using var mid = new Surface(r.Source.Width, r.Source.Height);
        using var high = new Surface(r.Source.Width, r.Source.Height);
        EffectMath.GaussianBlur(r.Source, low, radius / 4, r.CancellationToken);
        EffectMath.GaussianBlur(r.Source, mid, radius / 2, r.CancellationToken);
        EffectMath.GaussianBlur(r.Source, high, radius, r.CancellationToken);
        MapPixels(r, (c, x, y) =>
        {
            double distance = Math.Abs((x + 0.5 - cx) * nx + (y + 0.5 - cy) * ny);
            double level = Math.Clamp((distance - sharp) / transition, 0, 1) * 3;
            var mixed = level switch
            {
                <= 0 => c,
                < 1 => ColorBgra.Lerp(c, low[x, y], level),
                < 2 => ColorBgra.Lerp(low[x, y], mid[x, y], level - 1),
                _ => ColorBgra.Lerp(mid[x, y], high[x, y], level - 2),
            };
            double gray = 0.299 * mixed.R + 0.587 * mixed.G + 0.114 * mixed.B;
            return new ColorBgra(ByteMath.Clamp(gray + (mixed.B - gray) * boost), ByteMath.Clamp(gray + (mixed.G - gray) * boost), ByteMath.Clamp(gray + (mixed.R - gray) * boost), mixed.A);
        });
    }
}
