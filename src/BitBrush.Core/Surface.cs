using System.Runtime.InteropServices;

namespace BitBrush.Core;

/// <summary>Integer rectangle, half-open on Max. Used by dirty-region tracking.</summary>
public readonly record struct RectI(int X, int Y, int Width, int Height)
{
    public static readonly RectI Empty = new(0, 0, 0, 0);

    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public long Area => (long)Width * Height;

    public static RectI FromLtrb(int l, int t, int r, int b) => new(l, t, Math.Max(0, r - l), Math.Max(0, b - t));

    public RectI Intersect(RectI other)
    {
        int l = Math.Max(X, other.X);
        int t = Math.Max(Y, other.Y);
        int r = Math.Min(Right, other.Right);
        int b = Math.Min(Bottom, other.Bottom);
        return r <= l || b <= t ? Empty : FromLtrb(l, t, r, b);
    }

    public RectI Union(RectI other)
    {
        if (IsEmpty) return other;
        if (other.IsEmpty) return this;
        return FromLtrb(Math.Min(X, other.X), Math.Min(Y, other.Y), Math.Max(Right, other.Right), Math.Max(Bottom, other.Bottom));
    }

    public RectI Inflate(int px) => FromLtrb(X - px, Y - px, Right + px, Bottom + px);

    public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;

    public RectI Clamp(int width, int height)
    {
        int l = Math.Clamp(X, 0, width);
        int t = Math.Clamp(Y, 0, height);
        int r = Math.Clamp(Right, 0, width);
        int b = Math.Clamp(Bottom, 0, height);
        return FromLtrb(l, t, r, b);
    }

    public static RectI Bounds(int width, int height) => new(0, 0, width, height);
}

/// <summary>
/// Dense 32bpp straight-alpha surface. The tile size is a compositor constant; storage is contiguous for
/// cache-friendly hot loops.
/// </summary>
public sealed class Surface : IDisposable
{
    public const int TileSize = 256;

    private ColorBgra[] _pixels;

    public Surface(int width, int height, ColorBgra? fill = null)
    {
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Surface dimensions must be positive.");
        Width = width;
        Height = height;
        _pixels = new ColorBgra[checked(width * height)];
        if (fill is { } c && c != ColorBgra.Zero)
        {
            Array.Fill(_pixels, c);
        }
    }

    public int Width { get; }
    public int Height { get; }
    public int PixelCount => Width * Height;
    public RectI Bounds => RectI.Bounds(Width, Height);
    public ColorBgra[] Pixels => _pixels;

    public Span<ColorBgra> Span => _pixels.AsSpan();
    public ReadOnlySpan<ColorBgra> ReadOnlySpan => _pixels.AsSpan();

    public ref ColorBgra this[int x, int y] => ref _pixels[y * Width + x];

    public ColorBgra GetPixel(int x, int y)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return ColorBgra.Transparent;
        return _pixels[y * Width + x];
    }

    public void SetPixel(int x, int y, ColorBgra color)
    {
        if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
        _pixels[y * Width + x] = color;
    }

    public void Clear(ColorBgra color = default) => Array.Fill(_pixels, color);

    /// <summary>Copy an equal-sized surface's pixels without allocating.</summary>
    public void CopyPixelsFrom(Surface source)
    {
        if (source.Pixels.Length != _pixels.Length) throw new ArgumentException("Surface sizes must match.", nameof(source));
        source.Pixels.AsSpan().CopyTo(_pixels);
    }

    /// <summary>Copy only <paramref name="rect"/> from an equally sized surface (used to undo a live preview cheaply).</summary>
    public void CopyPixelsFrom(Surface source, RectI rect)
    {
        if (source.Width != Width || source.Height != Height) throw new ArgumentException("Surface sizes must match.", nameof(source));
        rect = rect.Intersect(Bounds);
        if (rect.IsEmpty) return;
        if (rect.X == 0 && rect.Width == Width)
        {
            source.Pixels.AsSpan(rect.Y * Width, rect.Height * Width).CopyTo(_pixels.AsSpan(rect.Y * Width));
            return;
        }
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            int start = y * Width + rect.X;
            source.Pixels.AsSpan(start, rect.Width).CopyTo(_pixels.AsSpan(start));
        }
    }

    /// <summary>Give every pixel in <paramref name="rect"/> the transparency it had in <paramref name="before"/>, and what was fully transparent its old value.</summary>
    public void RestoreAlpha(Surface before, RectI rect)
    {
        rect = rect.Intersect(Bounds);
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            for (int i = y * Width + rect.X, end = i + rect.Width; i < end; i++)
            {
                var old = before._pixels[i];
                // Erased pixels have no color to keep.
                _pixels[i] = old.A == 0 || _pixels[i].A == 0 ? old : _pixels[i].WithAlpha(old.A);
            }
        }
    }

    public void Fill(RectI rect, ColorBgra color)
    {
        rect = rect.Intersect(Bounds);
        if (rect.IsEmpty) return;
        if (rect.Width == Width)
        {
            Array.Fill(_pixels, color, rect.Y * Width, rect.Height * Width);
            return;
        }
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            Array.Fill(_pixels, color, y * Width + rect.X, rect.Width);
        }
    }

    public Surface Clone()
    {
        var copy = new Surface(Width, Height);
        Array.Copy(_pixels, copy._pixels, _pixels.Length);
        return copy;
    }

    public Surface Clone(RectI rect)
    {
        rect = rect.Intersect(Bounds);
        var copy = new Surface(Math.Max(1, rect.Width), Math.Max(1, rect.Height));
        if (rect.IsEmpty) return copy;
        for (int y = 0; y < rect.Height; y++)
        {
            Array.Copy(_pixels, (rect.Y + y) * Width + rect.X, copy._pixels, y * rect.Width, rect.Width);
        }
        return copy;
    }

    public void CopyFrom(Surface source, RectI? destination = null)
    {
        var dest = destination ?? new RectI(0, 0, Math.Min(Width, source.Width), Math.Min(Height, source.Height));
        dest = dest.Intersect(Bounds);
        if (dest.IsEmpty) return;
        int w = Math.Min(dest.Width, source.Width);
        int h = Math.Min(dest.Height, source.Height);
        for (int y = 0; y < h; y++)
        {
            Array.Copy(source._pixels, y * source.Width, _pixels, (dest.Y + y) * Width + dest.X, w);
        }
    }

    public void CopyRectFrom(Surface source, RectI sourceRect, int destX, int destY)
    {
        sourceRect = sourceRect.Intersect(source.Bounds);
        if (sourceRect.IsEmpty) return;
        for (int y = 0; y < sourceRect.Height; y++)
        {
            int dy = destY + y;
            if ((uint)dy >= (uint)Height) continue;
            int copy = Math.Min(sourceRect.Width, Width - destX);
            if (copy <= 0) continue;
            Array.Copy(source._pixels, (sourceRect.Y + y) * source.Width + sourceRect.X, _pixels, dy * Width + destX, copy);
        }
    }

    /// <summary>Copy rectangle to another surface at dest origin (clipped).</summary>
    public void BlitTo(Surface dest, int destX, int destY, RectI? sourceRect = null)
    {
        var src = (sourceRect ?? Bounds).Intersect(Bounds);
        if (src.IsEmpty) return;
        int l = Math.Max(0, -destX);
        int t = Math.Max(0, -destY);
        int r = Math.Min(src.Width, dest.Width - destX);
        int b = Math.Min(src.Height, dest.Height - destY);
        if (r <= l || b <= t) return;
        for (int y = t; y < b; y++)
        {
            Array.Copy(_pixels, (src.Y + y) * Width + src.X + l, dest._pixels, (destY + y) * dest.Width + destX + l, r - l);
        }
    }

    public void Dispose() => _pixels = Array.Empty<ColorBgra>();

    /// <summary>Reinterpret the surface as raw BGRA bytes (little-endian).</summary>
    public ReadOnlySpan<byte> AsBytes() => MemoryMarshal.AsBytes(_pixels.AsSpan());

    public static Surface FromBytes(int width, int height, ReadOnlySpan<byte> bgra)
    {
        var s = new Surface(width, height);
        bgra[..Math.Min(bgra.Length, s._pixels.Length * 4)].CopyTo(MemoryMarshal.AsBytes(s._pixels.AsSpan()));
        return s;
    }
}
