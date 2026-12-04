namespace PluginsBitBrushLX.BoltBaitPack.Support;

/// <summary>
/// Distances to the edge of a shape mask (a 0–255 coverage per pixel, "inside" at half coverage and above),
/// for effects that work along a selection or silhouette edge. The canvas border counts as outside, so a shape
/// that fills the whole canvas still has an edge along it.
/// </summary>
internal sealed class ShapeDistance
{
    private const int None = int.MinValue;

    private ShapeDistance(int width, int height, bool[] inside, int[] siteX, int[] siteY)
    {
        Width = width;
        Height = height;
        Inside = inside;
        SiteX = siteX;
        SiteY = siteY;
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Whether each pixel is inside the shape.</summary>
    public bool[] Inside { get; }

    /// <summary>
    /// For each pixel, the nearest pixel on the other side of the edge (an outside pixel for an inside one and
    /// the reverse); may lie one pixel beyond the canvas. <see cref="int.MinValue"/> when there is none.
    /// </summary>
    public int[] SiteX { get; }
    public int[] SiteY { get; }

    public static ShapeDistance Build(byte[] shape, int width, int height, CancellationToken ct = default)
    {
        int n = width * height;
        var inside = new bool[n];
        for (int i = 0; i < n; i++) inside[i] = shape[i] >= 128;
        var siteX = new int[n];
        var siteY = new int[n];
        // Two passes of 8SSEDT: one finds the nearest outside pixel for inside pixels, one the reverse.
        Propagate(inside, width, height, wantInside: true, siteX, siteY, ct);
        Propagate(inside, width, height, wantInside: false, siteX, siteY, ct);
        return new ShapeDistance(width, height, inside, siteX, siteY);
    }

    /// <summary>Euclidean distance from pixel (x, y) to its nearest pixel across the edge; +∞ when there is none.</summary>
    public double Distance(int x, int y)
    {
        int i = y * Width + x;
        if (SiteX[i] == None) return double.PositiveInfinity;
        double dx = SiteX[i] - x, dy = SiteY[i] - y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    private static void Propagate(bool[] inside, int w, int h, bool wantInside, int[] siteX, int[] siteY, CancellationToken ct)
    {
        // Pixels of the class being processed start without a site; pixels of the other class are their own
        // site. Only the processed class's entries are written, so the two passes share the arrays.
        var sx = new int[w * h];
        var sy = new int[w * h];
        for (int i = 0; i < sx.Length; i++)
        {
            if (inside[i] == wantInside) { sx[i] = None; sy[i] = None; }
            else { sx[i] = i % w; sy[i] = i / w; }
        }
        // The canvas border is outside: inside pixels on the border see a site just beyond it.
        if (wantInside)
        {
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    if (!inside[i] || (x != 0 && y != 0 && x != w - 1 && y != h - 1)) continue;
                    int bx = x, by = y;
                    // Nearest virtual outside pixel: one step past the closest border.
                    int dl = x, dr = w - 1 - x, dt = y, db = h - 1 - y;
                    int m = Math.Min(Math.Min(dl, dr), Math.Min(dt, db));
                    if (m == dl) bx = -1; else if (m == dr) bx = w; else if (m == dt) by = -1; else by = h;
                    sx[i] = bx; sy[i] = by;
                }
        }

        void Try(int x, int y, int nx, int ny)
        {
            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) return;
            int ni = ny * w + nx;
            if (sx[ni] == None) return;
            int i = y * w + x;
            long ndx = sx[ni] - x, ndy = sy[ni] - y;
            long nd = ndx * ndx + ndy * ndy;
            if (sx[i] != None)
            {
                long cdx = sx[i] - x, cdy = sy[i] - y;
                if (cdx * cdx + cdy * cdy <= nd) return;
            }
            sx[i] = sx[ni]; sy[i] = sy[ni];
        }

        for (int y = 0; y < h; y++)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = 0; x < w; x++)
            {
                if (inside[y * w + x] != wantInside) continue;
                Try(x, y, x - 1, y); Try(x, y, x - 1, y - 1); Try(x, y, x, y - 1); Try(x, y, x + 1, y - 1);
            }
            for (int x = w - 1; x >= 0; x--)
                if (inside[y * w + x] == wantInside) Try(x, y, x + 1, y);
        }
        for (int y = h - 1; y >= 0; y--)
        {
            ct.ThrowIfCancellationRequested();
            for (int x = w - 1; x >= 0; x--)
            {
                if (inside[y * w + x] != wantInside) continue;
                Try(x, y, x + 1, y); Try(x, y, x + 1, y + 1); Try(x, y, x, y + 1); Try(x, y, x - 1, y + 1);
            }
            for (int x = 0; x < w; x++)
                if (inside[y * w + x] == wantInside) Try(x, y, x - 1, y);
        }
        for (int i = 0; i < sx.Length; i++)
            if (inside[i] == wantInside) { siteX[i] = sx[i]; siteY[i] = sy[i]; }
    }
}
