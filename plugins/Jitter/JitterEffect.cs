using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.Jitter;

/// <summary>
/// Port of the Paint.NET "Jitter" distortion effect to the BitBrushLX plugin API.
/// </summary>
/// <remarks>
/// The original fills a table with random sideways offsets, one run of entries per band,
/// and then shifts every pixel along the chosen angle by the offset for its row (or its
/// column, once the angle leaves the diagonal band). Everything here follows it: the
/// table fill, the axis branch, the two taps used for anti-aliasing, and the odd
/// "subtract one from the minimum distance" step before the table is built. The table is
/// as long as the selection's bounding box is wide or tall, the anti-alias tap is mixed with
/// Paint.NET's BlendColorsWFP, and the Primary / Secondary edge modes use the palette colours.
/// </remarks>
public sealed class JitterPlugin : IEffectPlugin
{
    public string Id => "ports.jitter";

    public string Name => "Jitter";

    public string Version => "1.1.0";

    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new JitterEffect() };
}

/// <summary>Slides each row or column sideways by a random amount.</summary>
public sealed class JitterEffect : EffectBase
{
    private enum EdgeMode
    {
        None,
        Wrap,
        Reflect,
        Primary,
        Secondary
    }

    // The original reseeds itself from the clock once per effect instance, so the same
    // settings give a different arrangement each time the effect is created.
    private readonly byte _instanceSeed = (byte)DateTime.Now.Ticks;

    public JitterEffect()
    {
        Add(EffectProperty.Int("MaxDistance", "Maximum Distance", 2, 1, 500));
        Add(EffectProperty.Int("MinDistance", "Minimum Distance", 0, 0, 500));
        Add(EffectProperty.Int("Width", "Width", 1, 1, 100));
        Add(EffectProperty.Int("Spacing", "Spacing", 0, 0, 100));
        Add(EffectProperty.Angle("Angle", "Angle", 0.0));
        Add(EffectProperty.Enum("Edge", "Edge Behavior", 0, "None", "Wrap", "Reflect", "Primary", "Secondary"));
        Add(EffectProperty.Bool("AA", "Anti-alias", true));
        Add(EffectProperty.Action("Seed", "Randomize"));
    }

    public override string Id => "port.jitter";

    public override string Name => "Jitter";

    public override string Category => "Distort";

    public override string Description =>
        "Slides each row or column sideways by a random amount, repeating in bands.";

    public override void Render(EffectRenderRequest r)
    {
        RectI roi = r.Roi.Intersect(r.Source.Bounds);
        if (roi.IsEmpty)
        {
            return;
        }

        Surface src = r.Source;
        Surface dst = r.Destination;

        bool antialias = r.Config.GetBool("AA");
        EdgeMode edge = (EdgeMode)Math.Clamp(r.Config.GetInt("Edge"), 0, 4);

        // The original drops the minimum distance by one before it uses it.
        int minDistance = r.Config.GetInt("MinDistance") - 1;
        int maxDistance = r.Config.GetInt("MaxDistance");
        int band = Math.Clamp(r.Config.GetInt("Width"), 1, 100);
        int spacing = Math.Clamp(r.Config.GetInt("Spacing"), 0, 100);
        double angleDeg = r.Config.GetDouble("Angle");
        double angleRad = angleDeg * (Math.PI / 180.0);

        // An angle that is not a whole multiple of ninety degrees lets the shift run along
        // a slope instead of straight across, so the original allows one pixel more.
        if (angleDeg % 90.0 != 0.0)
        {
            maxDistance++;
        }

        if (maxDistance < minDistance)
        {
            maxDistance = minDistance;
        }

        // The original sizes the table from the selection's bounding box, not the picture.
        int len = Math.Max(1, Math.Max(roi.Height, roi.Width));
        int[] distances = new int[len];

        // Each band of "Width" entries shares one offset, and "Spacing" entries are left
        // at zero between the bands.
        int step = band + spacing;
        var random = new Random((byte)(r.Config.GetInt("Seed") ^ _instanceSeed));

        for (int i = 0; i < distances.Length; i += step)
        {
            int offset = random.Next(-(maxDistance - minDistance), maxDistance - minDistance + 1);
            offset += minDistance * Math.Sign(offset);

            for (int j = 0; j < step && i + j < distances.Length; j++)
            {
                if (j < band)
                {
                    distances[i + j] = offset;
                }
            }
        }

        // Strictly between 45 and 135 degrees the table is indexed by the column and the
        // run is measured across the slope; everywhere else it is indexed by the row.
        bool columnIndexed = Math.Abs(angleDeg) > 45.0 && Math.Abs(angleDeg) < 135.0;
        double slope = columnIndexed
            ? Math.Tan((90.0 - angleDeg) * (Math.PI / 180.0))
            : Math.Tan(angleRad);
        double cos = Math.Cos(-angleRad);
        double sin = Math.Sin(-angleRad);

        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            r.CancellationToken.ThrowIfCancellationRequested();

            for (int x = roi.X; x < roi.Right; x++)
            {
                double along = columnIndexed ? (slope * y) + x : (slope * x) + y;
                int index = Math.Clamp((int)Math.Floor(Math.Abs(along) % len), 0, len - 1);
                int offset = distances[index];

                // Whole-pixel sampling: the original floors to a column and a row.
                int sampleX = (int)Math.Floor((cos * offset) + x);
                int sampleY = (int)Math.Floor((sin * offset) + y);
                ColorBgra value = SampleOutside(src, sampleX, sampleY, edge);

                if (antialias)
                {
                    // How far this pixel sits between one table slot and the next, used to
                    // mix a second sample in. The original floors the first tap's whole sum
                    // but casts the second tap's product before adding the pixel
                    // coordinate; that difference is kept.
                    double fraction = Math.Clamp((Math.Abs(along) % len) - index, 0.0, 1.0);
                    int nextOffset = distances[Math.Clamp(index + 1, 0, len - 1)];
                    int nextX = (int)(cos * nextOffset) + x;
                    int nextY = (int)(sin * nextOffset) + y;
                    ColorBgra neighbour = SampleOutside(src, nextX, nextY, edge);
                    value = Pdn.BlendColorsWFP(new[] { value, neighbour }, new[] { 1.0 - fraction, fraction });
                }

                dst[x, y] = value;
            }
        }

        r.Progress?.Report(1.0);
    }

    /// <summary>
    /// Reads a pixel, applying the chosen edge behaviour when the position is outside the
    /// image. The resulting index is clamped: the original's wrap and reflect formulas
    /// stay in range for the small offsets its own limits allow, but not for every value.
    /// </summary>
    private static ColorBgra SampleOutside(Surface src, int x, int y, EdgeMode edge)
    {
        int width = src.Width;
        int height = src.Height;

        if (x >= 0 && x < width && y >= 0 && y < height)
        {
            return src[x, y];
        }

        switch (edge)
        {
            case EdgeMode.Wrap:
                return src[
                    Math.Clamp(Wrap(x, width), 0, width - 1),
                    Math.Clamp(Wrap(y, height), 0, height - 1)];

            case EdgeMode.Reflect:
                return src[
                    Math.Clamp(Reflect(x, width), 0, width - 1),
                    Math.Clamp(Reflect(y, height), 0, height - 1)];

            case EdgeMode.Primary:
                return EffectEnvironment.PrimaryColor;

            case EdgeMode.Secondary:
                return EffectEnvironment.SecondaryColor;

            default:
                return ColorBgra.Transparent;
        }
    }

    /// <summary>The original's wrapping rule, kept as written.</summary>
    private static int Wrap(int v, int dim) => Math.Abs((v + (v < dim ? dim : 0)) % dim);

    /// <summary>The original's reflection rule, kept as written.</summary>
    private static int Reflect(int v, int dim)
    {
        int last = dim - 1;
        return Math.Abs(last - Math.Abs(v - last));
    }
}
