using BitBrush.Core;
using BitBrush.Imaging;
using PluginsBitBrushLX.DpyPack.Shared;

namespace PluginsBitBrushLX.DpyPack.Effects;

/// <summary>
/// Perspective: vertical or horizontal perspective and trapezoid distortion. Ratio 1 and 2 scale the top
/// and bottom (or left and right) edge, Ratio 3 the height (or width); the uncovered area is transparent.
/// </summary>
public sealed class PerspectiveEffect : EffectBase
{
    public PerspectiveEffect()
    {
        Add(EffectProperty.Enum("Mode", "Direction", 0, "Vertical perspective", "Horizontal perspective", "Vertical trapezoid", "Horizontal trapezoid"));
        Add(EffectProperty.Double("Ratio1", "Ratio 1: top or left", 1.0, 0.01, 16.0, 0.01));
        Add(EffectProperty.Bool("Linked", "Link ratio 1 and ratio 2", false));
        Add(EffectProperty.Double("Ratio2", "Ratio 2: bottom or right", 1.0, 0.01, 16.0, 0.01).DisabledIf("Linked", true));
        Add(EffectProperty.Double("Ratio3", "Ratio 3: height or width", 1.0, 0.01, 16.0, 0.01));
        Add(EffectProperty.Bool("HighQuality", "High quality (smooth edges)", true));
    }

    public override string Id => "pluginsbitbrushlx.dpy.perspective";
    public override string Name => "Perspective";
    public override string Category => "Distort";
    public override string Description => "Tilts the layer in perspective or squeezes it into a trapezoid, vertically or horizontally.";

    public override void Render(EffectRenderRequest request)
    {
        double ratio1 = request.Config.GetDouble("Ratio1");
        double ratio2 = request.Config.GetDouble("Ratio2");
        double ratio3 = request.Config.GetDouble("Ratio3");
        int mode = request.Config.GetInt("Mode");
        bool highQuality = request.Config.GetBool("HighQuality");
        // Linking has to happen before anything is derived from ratio 2 (the port applied it too late).
        if (request.Config.GetBool("Linked")) ratio2 = ratio1;

        var src = request.Source;
        var dst = request.Destination;
        var roi = request.Roi.Intersect(src.Bounds);
        if (roi.IsEmpty) return;
        if (ratio1 == 1.0 && ratio2 == 1.0 && ratio3 == 1.0)
        {
            CopySource(request);
            return;
        }

        double inv1 = (1.0 - ratio1) / ratio1;
        double inv2 = (1.0 - ratio2) / ratio2;
        double inv3 = 1.0 / ratio3;
        int right = dst.Width, bottom = dst.Height;
        double num10 = bottom * (1 + inv2);
        double num11 = right * (1 + inv2);
        // A shrunk edge gets an anti-aliased border: samples on the outer row and column count as transparent.
        bool softBorder = ratio1 < 1.0 || ratio2 < 1.0;

        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            for (int x = roi.X; x < roi.Right; x++)
            {
                double sx, sy;
                switch (mode)
                {
                    case 0:
                    {
                        double f = 1.0 / (ratio1 + (ratio2 - ratio1) * inv3 * y / bottom);
                        sx = f * (x - right / 2) + right / 2;
                        if (ratio1 <= ratio2)
                            sy = (inv1 + 1) / (1 / (y / ratio3) + (inv1 - inv2) / num10) * bottom / num10;
                        else
                            sy = y / ratio3 * (1 + inv1) / (1 - y / ratio3 * (inv2 - inv1) / num10) / (1 + inv2);
                        break;
                    }
                    case 1:
                    {
                        double f = 1.0 / (ratio1 + (ratio2 - ratio1) * inv3 * x / right);
                        sy = f * (y - bottom / 2) + bottom / 2;
                        if (ratio1 <= ratio2)
                            sx = (inv1 + 1) / (1 / (x / ratio3) + (inv1 - inv2) / num11) * right / num11;
                        else
                            sx = x / ratio3 * (1 + inv1) / (1 - x / ratio3 * (inv2 - inv1) / num11) / (1 + inv2);
                        break;
                    }
                    case 2:
                    {
                        double f = 1.0 / (ratio1 + (ratio2 - ratio1) * inv3 * y / bottom);
                        sx = f * (x - right / 2) + right / 2;
                        sy = inv3 * y;
                        break;
                    }
                    default:
                    {
                        double f = 1.0 / (ratio1 + (ratio2 - ratio1) * inv3 * x / right);
                        sy = f * (y - bottom / 2) + bottom / 2;
                        sx = inv3 * x;
                        break;
                    }
                }

                if (!(sx >= 0 && sx < right && sy >= 0 && sy < bottom))
                {
                    dst[x, y] = ColorBgra.Transparent;
                    continue;
                }
                if (!highQuality)
                {
                    dst[x, y] = Sampling.At(src, (int)(sx + 0.5), (int)(sy + 0.5));
                    continue;
                }

                int x0 = (int)sx, y0 = (int)sy;
                int x1 = Math.Min(x0 + 1, right - 1), y1 = Math.Min(y0 + 1, bottom - 1);
                double fx = sx - x0, fy = sy - y0;
                ColorBgra c1 = src[x0, y0], c2 = src[x1, y0], c3 = src[x0, y1], c4 = src[x1, y1];
                if (softBorder)
                {
                    if (x0 == 0) { c1 = c1.WithAlpha(0); c3 = c3.WithAlpha(0); }
                    if (y0 == 0) { c1 = c1.WithAlpha(0); c2 = c2.WithAlpha(0); }
                    if (x1 == right - 1) { c2 = c2.WithAlpha(0); c4 = c4.WithAlpha(0); }
                    if (y1 == bottom - 1) { c3 = c3.WithAlpha(0); c4 = c4.WithAlpha(0); }
                }
                var acc = new ColorAccumulator();
                acc.Add(c1, (1 - fx) * (1 - fy));
                acc.Add(c2, fx * (1 - fy));
                acc.Add(c3, (1 - fx) * fy);
                acc.Add(c4, fx * fy);
                dst[x, y] = acc.Result();
            }
            request.Progress?.Report((y - roi.Y + 1) / (double)roi.Height);
        }
    }
}

/// <summary>
/// Rotate/Zoom+: rotates and zooms the selection about its centre with bicubic (adjustable soft to
/// sharp), bilinear or nearest-neighbour resampling. Areas uncovered by the transform become transparent.
/// </summary>
public sealed class RotateZoomPlusEffect : EffectBase
{
    public RotateZoomPlusEffect()
    {
        Add(EffectProperty.Angle("Angle", "Angle", 0, -180, 180));
        Add(EffectProperty.Double("Zoom", "Zoom", 1.0, 0.1, 16.0, 0.01));
        Add(EffectProperty.Enum("Resampling", "Resampling", 0, "Bicubic", "Bilinear", "Nearest neighbor"));
        Add(EffectProperty.Double("Sharpness", "Bicubic: soft ↔ sharp", 0.75, 0.5, 2.0, 0.01).EnabledIf("Resampling", 0));
    }

    public override string Id => "pluginsbitbrushlx.dpy.rotatezoom";
    public override string Name => "Rotate / Zoom+";
    public override string Category => "Distort";
    public override string Description => "Rotates and zooms the selection about its centre, with a choice of bicubic (soft to sharp), bilinear or pixel-exact resampling.";

    public override void Render(EffectRenderRequest request)
    {
        double zoom = request.Config.GetDouble("Zoom");
        double angle = request.Config.GetDouble("Angle");
        int resampling = request.Config.GetInt("Resampling");
        double sharpness = request.Config.GetDouble("Sharpness");
        var src = request.Source;
        var dst = request.Destination;
        var bounds = request.Roi.Intersect(src.Bounds);
        if (bounds.IsEmpty) return;

        int cx = bounds.Width / 2 + bounds.X;
        int cy = bounds.Height / 2 + bounds.Y;
        double radians = Math.PI * angle / 180.0;
        double cos = Math.Cos(radians), sin = Math.Sin(radians);
        int right = src.Width, bottom = src.Height;

        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                double rx = (x - cx) * cos - (y - cy) * sin;
                double ry = (x - cx) * sin + (y - cy) * cos;
                double sx = rx / zoom + cx;
                double sy = ry / zoom + cy;
                if (!(sx >= 0 && sx < right && sy >= 0 && sy < bottom))
                {
                    dst[x, y] = ColorBgra.Transparent;
                    continue;
                }
                dst[x, y] = resampling switch
                {
                    0 => Sampling.Bicubic(src, sx, sy, sharpness),
                    1 => Sampling.Bilinear(src, sx, sy),
                    _ => Sampling.At(src, (int)Math.Round(sx), (int)Math.Round(sy)),
                };
            }
            request.Progress?.Report((y - bounds.Y + 1) / (double)bounds.Height);
        }
    }
}
