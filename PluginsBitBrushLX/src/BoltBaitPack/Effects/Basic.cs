using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.IO;
using PluginsBitBrushLX.BoltBaitPack.Support;
using PluginsBitBrushLX.Shared;

namespace PluginsBitBrushLX.BoltBaitPack.Effects;

public abstract class BoltEffect : EffectBase
{
    protected static RectI Roi(EffectRenderRequest r) => r.Roi.Intersect(r.Source.Bounds);

    protected static void Copy(EffectRenderRequest r)
    {
        if (!ReferenceEquals(r.Source, r.Destination)) r.Destination.CopyPixelsFrom(r.Source);
    }

    protected static EffectFileSpec ImageSpec => new("Images", new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.gif", "*.webp", "*.tif", "*.tiff" });

    /// <summary>An image file that defaults to the clipboard image while no file is chosen.</summary>
    protected static EffectFileSpec ClipboardImageSpec => ImageSpec with { AllowClipboard = true };

    /// <summary>The chosen image file, or a copy of the clipboard image when no file is chosen; null when neither exists.</summary>
    protected static Surface? LoadImageOrClipboard(EffectRenderRequest r, string path)
        => string.IsNullOrWhiteSpace(path) ? r.Context.Clipboard?.Clone() : LoadImage(path);

    protected static Surface? LoadImage(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return null;
        try
        {
            var loaded = ImageIO.Load(path);
            using var document = loaded.Document;
            return document.Flatten();
        }
        catch { return null; }
    }
}

public sealed class FlipHorizontalEffect : BoltEffect
{
    public override string Id => "pluginsbitbrushlx.boltbait.flip.horizontal";
    public override string Name => "Flip Horizontal";
    public override string Category => "Object";
    public override string Description => "Mirrors the current layer or selection horizontally.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (roi.IsEmpty) return;
        var src = r.Source; var dst = r.Destination;
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            for (int x = roi.X; x < roi.Right; x++)
                dst[x, y] = src[roi.Right - 1 - (x - roi.X), y];
        }
        r.Progress?.Report(1);
    }
}

public sealed class FlipVerticalEffect : BoltEffect
{
    public override string Id => "pluginsbitbrushlx.boltbait.flip.vertical";
    public override string Name => "Flip Vertical";
    public override string Category => "Object";
    public override string Description => "Mirrors the current layer or selection vertically.";
    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        if (roi.IsEmpty) return;
        var src = r.Source; var dst = r.Destination;
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            for (int x = roi.X; x < roi.Right; x++)
                dst[x, y] = src[x, roi.Bottom - 1 - (y - roi.Y)];
        }
        r.Progress?.Report(1);
    }
}

public sealed class AlphaToGrayEffect : BoltEffect
{
    public AlphaToGrayEffect()
    {
        Add(EffectProperty.Bool("Invert", "Invert mask", false));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.alpha2gray";
    public override string Name => "Switch Alpha to Gray";
    public override string Category => "Object";
    public override string Description => "Turns the layer's alpha channel into a grayscale mask. White is opaque, black is transparent.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        bool invert = r.Config.GetBool("Invert");
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                byte a = r.Source[x, y].A;
                if (invert) a = (byte)(255 - a);
                r.Destination[x, y] = new ColorBgra(a, a, a, 255);
            }
        r.Progress?.Report(1);
    }
}

public sealed class GrayToAlphaEffect : BoltEffect
{
    public GrayToAlphaEffect()
    {
        Add(EffectProperty.Enum("Method", "Gray becomes", 0, "Transparent (white keeps content)", "Opaque (black keeps content)"));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.gray2alpha";
    public override string Name => "Switch Gray to Alpha";
    public override string Category => "Object";
    public override string Description => "Converts grayscale brightness into transparency, leaving a solid mask colour.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        bool invert = r.Config.GetInt("Method") == 1;
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var c = r.Source[x, y];
                int gray = (c.R * 299 + c.G * 587 + c.B * 114) / 1000;
                byte a = (byte)(invert ? gray : 255 - gray);
                r.Destination[x, y] = new ColorBgra(0, 0, 0, a);
            }
        r.Progress?.Report(1);
    }
}

public sealed class ApplyMaskEffect : BoltEffect
{
    public ApplyMaskEffect()
    {
        Add(EffectProperty.Enum("MaskType", "Mask source", 0, "Shades of gray", "Alpha"));
        Add(EffectProperty.Enum("Method", "Apply as", 0, "Replace", "Minimum", "Multiply"));
        Add(EffectProperty.Bool("Invert", "Invert mask", false));
        Add(EffectProperty.File("MaskFile", "Mask image (empty: current layer)", ImageSpec));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.applymask";
    public override string Name => "Apply Mask";
    public override string Category => "Object";
    public override string Description => "Uses a grayscale or alpha mask to set, clamp or multiply the layer's transparency.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        int maskType = r.Config.GetInt("MaskType");
        int method = r.Config.GetInt("Method");
        bool invert = r.Config.GetBool("Invert");
        using var loaded = LoadImage(r.Config.GetString("MaskFile"));
        var maskSource = loaded is { Width: > 0 } ? loaded : r.Source;
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                var mc = maskSource.Width == r.Source.Width && maskSource.Height == r.Source.Height
                    ? maskSource[x, y] : Compat.GetBilinearSample(maskSource, x * maskSource.Width / (float)r.Source.Width, y * maskSource.Height / (float)r.Source.Height);
                int m = maskType == 0 ? (mc.R * 299 + mc.G * 587 + mc.B * 114) / 1000 : mc.A;
                if (invert) m = 255 - m;
                var s = r.Source[x, y];
                byte a = method switch
                {
                    1 => (byte)Math.Min(s.A, m),
                    2 => (byte)(s.A * m / 255),
                    _ => (byte)m,
                };
                r.Destination[x, y] = s.WithAlpha(a);
            }
        r.Progress?.Report(1);
    }
}

public sealed class PasteAlphaEffect : BoltEffect, IClipboardAwareEffect
{
    public PasteAlphaEffect()
    {
        Add(EffectProperty.Enum("Source", "Alpha source", 0, "Luminance", "Alpha"));
        Add(EffectProperty.Enum("Method", "Alpha becomes", 0, "Replace", "Minimum", "Multiply"));
        Add(EffectProperty.Point("Placement", "Placement", 0, 0, PointSpace.Centered));
        Add(EffectProperty.Double("Zoom", "Zoom", 1.0, 0.01, 10.0, 0.01));
        Add(EffectProperty.Bool("NearestNeighbor", "Nearest neighbour", false));
        Add(EffectProperty.Bool("Invert", "Invert", false));
        Add(EffectProperty.File("AlphaFile", "Alpha image", ClipboardImageSpec));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.pastealpha";
    public override string Name => "Paste Alpha";
    public override string Category => "Object";
    public override string Description => "Uses the clipboard image's (or an image file's) brightness or alpha as this layer's transparency.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        using var image = LoadImageOrClipboard(r, r.Config.GetString("AlphaFile"));
        if (image is null) { Copy(r); r.Progress?.Report(1); return; } // nothing to paste: leave the layer as it is
        int sourceMode = r.Config.GetInt("Source");
        int method = r.Config.GetInt("Method");
        var placement = r.Config.GetPoint("Placement");
        placement = new PointD(Math.Clamp(placement.X, -1, 1), Math.Clamp(placement.Y, -1, 1));
        double zoom = Math.Max(0.01, r.Config.GetDouble("Zoom"));
        bool nearest = r.Config.GetBool("NearestNeighbor");
        bool invert = r.Config.GetBool("Invert");
        // Placement picks the point of the layer (or selection) where the image's centre goes; (0, 0) centres it.
        double ax = roi.X + (placement.X + 1) * 0.5 * roi.Width, ay = roi.Y + (placement.Y + 1) * 0.5 * roi.Height;
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                double u = (x + 0.5 - ax) / zoom + image.Width / 2.0 - 0.5, v = (y + 0.5 - ay) / zoom + image.Height / 2.0 - 0.5;
                if (nearest) { u = Math.Round(u); v = Math.Round(v); }
                var c = Compat.GetBilinearSample(image, (float)u, (float)v);
                int m = sourceMode == 0 ? (c.R * 299 + c.G * 587 + c.B * 114) / 1000 : c.A;
                if (invert) m = 255 - m;
                var s = r.Source[x, y];
                byte a = method switch
                {
                    1 => (byte)Math.Min(s.A, m),
                    2 => (byte)(s.A * m / 255),
                    _ => (byte)m,
                };
                r.Destination[x, y] = s.WithAlpha(a);
            }
        r.Progress?.Report(1);
    }
}

public sealed class FillFromFileEffect : BoltEffect
{
    public FillFromFileEffect()
    {
        Add(EffectProperty.File("FileName", "Image file", ImageSpec));
        Add(EffectProperty.Point("Placement", "Placement", 0, 0, PointSpace.Centered));
        Add(EffectProperty.Double("Zoom", "Zoom", 1.0, 0.06, 16.0, 0.01));
        Add(EffectProperty.Bool("NearestNeighbor", "Nearest neighbour", false));
        Add(EffectProperty.Enum("Tiling", "Tiling", 0, "None", "Tiling", "Horizontal mirror", "Vertical mirror", "Both mirror"));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.fill.file";
    public override string Name => "From File";
    public override string Category => "Object";
    public override string Description => "Fills the layer or selection with an image file at a chosen placement, scale and tiling.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        using var image = LoadImage(r.Config.GetString("FileName"));
        if (image is null) { Copy(r); r.Progress?.Report(1); return; }
        FillRenderer.Render(r, image, roi);
    }
}

public sealed class FillFromClipboardEffect : BoltEffect, IClipboardAwareEffect
{
    public FillFromClipboardEffect()
    {
        Add(EffectProperty.File("ClipboardImage", "Image", ClipboardImageSpec));
        Add(EffectProperty.Point("Placement", "Placement", 0, 0, PointSpace.Centered));
        Add(EffectProperty.Double("Zoom", "Zoom", 1.0, 0.06, 16.0, 0.01));
        Add(EffectProperty.Bool("NearestNeighbor", "Nearest neighbour", false));
        Add(EffectProperty.Enum("Tiling", "Tiling", 0, "None", "Tiling", "Horizontal mirror", "Vertical mirror", "Both mirror"));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.fill.clipboard";
    public override string Name => "From Clipboard";
    public override string Category => "Object";
    public override string Description => "Fills the layer or selection with the clipboard image (or a chosen file) at a chosen placement, scale and tiling.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        using var image = LoadImageOrClipboard(r, r.Config.GetString("ClipboardImage"));
        if (image is null) { Copy(r); r.Progress?.Report(1); return; }
        FillRenderer.Render(r, image, roi);
    }
}

internal static class FillRenderer
{
    public static void Render(EffectRenderRequest r, Surface image, RectI roi)
    {
        var placement = r.Config.GetPoint("Placement");
        placement = new PointD(Math.Clamp(placement.X, -1, 1), Math.Clamp(placement.Y, -1, 1));
        double zoom = Math.Max(0.001, r.Config.GetDouble("Zoom"));
        bool nearest = r.Config.GetBool("NearestNeighbor");
        int tiling = r.Config.GetInt("Tiling");
        // Placement picks the point of the layer (or selection) where the image's centre goes; (0, 0) centres it.
        double ax = roi.X + (placement.X + 1) * 0.5 * roi.Width, ay = roi.Y + (placement.Y + 1) * 0.5 * roi.Height;
        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                double u = (x + 0.5 - ax) / zoom + image.Width / 2.0 - 0.5, v = (y + 0.5 - ay) / zoom + image.Height / 2.0 - 0.5;
                if (tiling >= 1)
                {
                    u = Wrap(u, image.Width, tiling is 2 or 4);
                    v = Wrap(v, image.Height, tiling is 3 or 4);
                }
                if (nearest) { u = Math.Round(u); v = Math.Round(v); }
                r.Destination[x, y] = Compat.GetBilinearSample(image, (float)u, (float)v);
            }
        r.Progress?.Report(1);
    }

    private static double Wrap(double v, int size, bool mirror)
    {
        if (size <= 0) return 0;
        double m = v % (2.0 * size);
        if (m < 0) m += 2.0 * size;
        if (mirror && m >= size) m = 2.0 * size - m - 1;
        return m % size;
    }
}

public sealed class DropShadowPlusEffect : BoltEffect
{
    public DropShadowPlusEffect()
    {
        Add(EffectProperty.Int("Distance", "Distance", 4, 0, 100));
        Add(EffectProperty.Angle("Angle", "Angle", -45.0));
        Add(EffectProperty.Double("Strength", "Strength", 0.75, 0.0, 1.0, 0.01));
        Add(EffectProperty.PaletteColorProperty("Color", "Shadow color", PaletteColor.Primary).AsColorWheel());
        Add(EffectProperty.Bool("OnlyShadow", "Shadow only", false));
        Add(EffectProperty.Int("Blur", "Blur radius", 0, 0, 100));
        Add(EffectProperty.Enum("AA", "Edges", 0, "Blurred", "Anti-aliased", "Aliased"));
    }

    public override string Id => "pluginsbitbrushlx.boltbait.dropshadowplus";
    public override string Name => "Drop Shadow+";
    public override string Category => "Object";
    public override string Description => "Draws a soft drop shadow from the layer's alpha, with distance, direction, blur and colour controls.";

    public override void Render(EffectRenderRequest r)
    {
        var roi = Roi(r);
        var src = r.Source; var dst = r.Destination;
        int distance = r.Config.GetInt("Distance");
        double angle = r.Config.GetDouble("Angle") * Math.PI / 180.0;
        double strength = r.Config.GetDouble("Strength");
        var color = r.Config.GetColor("Color").WithAlpha(255);
        bool only = r.Config.GetBool("OnlyShadow");
        int blur = r.Config.GetInt("Blur");
        // The original's AA choice: Blurred uses the blur radius, Anti-aliased and Aliased use a
        // hard silhouette. The host has no separate AA control, so this keeps the original setting useful.
        if (r.Config.GetInt("AA") != 0) blur = 0;
        int ox = (int)Math.Round(Math.Cos(angle) * distance);
        int oy = (int)Math.Round(-Math.Sin(angle) * distance);

        using var alpha = new Surface(src.Width, src.Height);
        for (int y = 0; y < src.Height; y++)
            for (int x = 0; x < src.Width; x++)
                alpha[x, y] = new ColorBgra(255, 255, 255, src[x, y].A);
        using var blurred = new Surface(src.Width, src.Height);
        if (blur > 0) Compat.GaussianBlur(alpha, blurred, src.Bounds, blur, r.CancellationToken);
        else blurred.CopyPixelsFrom(alpha);

        for (int y = roi.Y; y < roi.Bottom; y++)
            for (int x = roi.X; x < roi.Right; x++)
            {
                int sx = x - ox, sy = y - oy;
                byte a = (uint)sx < (uint)src.Width && (uint)sy < (uint)src.Height ? blurred[sx, sy].A : (byte)0;
                a = (byte)Math.Clamp((int)(a * strength), 0, 255);
                var shadow = color.WithAlpha(a);
                var pixel = only ? ColorBgra.Transparent : src[x, y];
                dst[x, y] = Compat.BlendOp(Compat.BlendMode.Normal, shadow, pixel);
            }
        r.Progress?.Report(1);
    }
}
