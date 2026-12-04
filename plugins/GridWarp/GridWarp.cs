// Grid Warp — BitBrushLX port of pyrochild's "Grid Warp" for Paint.NET (reverse-engineered with ilspycmd).
//
// Grid Warp is interactive: a grid of handles (Width × Height cells, default 4 × 3) lies over the picture and
// dragging a handle bends the picture with it. The port is a host-driven interactive effect; this file carries
// over DisplacementGrid, DisplacementMesh and the dialog's mouse and paint handlers.
//
//   * Handles store offsets in grid units. SetPoint keeps a handle from crossing its neighbours (by 1/spacing)
//     and inside the grid, then UpdatePoint rebuilds the mesh around it: along each neighbouring column and
//     row a CosineInterpolator through the handles gives the edge offsets, which are interpolated linearly
//     across the cell and stored negated, as in the original.
//   * The picture is drawn by sampling the source bilinearly at (x + mesh.X, y + mesh.Y).
//   * Dragging: the handle under the pointer (a 9.5-screen-pixel square around it) is tracked; each move calls
//     SetPoint(i, j, mouse.X / spacingX − i, mouse.Y / spacingY − j).
//   * Changing the grid size clears the mesh. Grids save to and load from .warpgrid files in the original format
//     (handles across, handles down, then X, Y floats row by row); loading rebuilds the mesh from the handles.
//   * The overlay is the original's: grid lines through the handles along cosine curves, in the grid colour
//     (default black), and black handle dots, the hovered or dragged one hollow; the eye toggle hides it.
//
// Deviations
//   * The original's Undo and Redo buttons did nothing; here each handle drag is one undo step.
//   * One − / + pair per dimension instead of a shared pair that changed both (Ctrl still steps by 5 there).
//   * After loading a .warpgrid of another size the Width / Height fields keep their values until changed.

using System.Text;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.GridWarp;

public sealed class GridWarpPlugin : IEffectPlugin
{
    public string Id => "ports.gridwarp";
    public string Name => "Grid Warp";
    public string Version => "2.0.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new GridWarpEffect() };
}

/// <summary>Interactive grid warp.</summary>
public sealed class GridWarpEffect : EffectBase, IInteractiveEffect
{
    private static ToolEffectLayout? _layout;

    public GridWarpEffect()
    {
        Add(EffectProperty.Int("GridWidth", "Width", 4, 1, 100));
        Add(EffectProperty.Int("GridHeight", "Height", 3, 1, 100));
        Add(EffectProperty.Bool("ShowGrid", "Show grid", true));
        Add(EffectProperty.Color("GridColor", "Grid lines", new ColorBgra(0, 0, 0, 255)));
    }

    public override string Id => "port.gridwarp";
    public override string Name => "Grid Warp";
    public override string Category => "Tools";
    public override string Description => "Drag the handles of a grid laid over the picture to bend the picture with them.";

    public ToolEffectLayout Interaction => _layout ??= new ToolEffectLayout
    {
        Title = "Grid Warp by pyrochild",
        Modes = new[] { new ToolEffectMode("grid", "Grid", IconId: "grid-warp") },
        Numbers = new[]
        {
            new ToolEffectNumberSetting("GridWidth", "Grid:", 1, 100, "Fewer columns", "More columns"),
            new ToolEffectNumberSetting("GridHeight", "×", 1, 100, "Fewer rows", "More rows"),
        },
        Toggles = new[] { new ToolEffectToggleSetting("ShowGrid", "Show grid") },
        Colors = new[] { new ToolEffectColorSetting("GridColor", "Grid lines:") },
        SupportsStateFiles = true,
        StateFileExtension = "warpgrid",
        StateFileDescription = "Warp Grid",
        StateFileDefaultName = "Grid Warp",
        HoldIntervalMs = 100,
        Hint = "Drag a grid handle to warp the picture. Changing the grid size starts over.",
    };

    public IInteractiveEffectSession CreateSession(Surface source) => new GridWarpSession(source);

    public override void Render(EffectRenderRequest request) => CopySource(request);
}

/// <summary>pyrochild's CosineInterpolator.</summary>
internal sealed class CosineInterpolator
{
    private readonly SortedList<float, float> _points = new();

    public void Add(float x, float y) => _points[x] = y;

    public float Interpolate(float x)
    {
        var keys = _points.Keys;
        var values = _points.Values;
        if (x < keys[0]) return values[0];
        for (int i = 0; i < _points.Count - 1; i++)
        {
            if (keys[i + 1] > x)
            {
                float t = (x - keys[i]) / (keys[i + 1] - keys[i]);
                float f = (float)(1.0 - Math.Cos(t * Math.PI)) / 2f;
                return f * values[i + 1] + (1f - f) * values[i];
            }
        }
        return values[_points.Count - 1];
    }
}

internal sealed class GridWarpSession : IInteractiveEffectSession
{
    private const float HandleRadius = 4.5f;

    private readonly Surface _source;
    private readonly int _meshWidth, _meshHeight;
    private readonly float[] _meshX, _meshY;

    private int _width, _height, _handlesX, _handlesY;
    private float _xSpacing, _ySpacing, _delX, _delY;
    private float[,] _px = new float[0, 0], _py = new float[0, 0];

    private int _configWidth = -1, _configHeight = -1;
    private bool _showGrid = true;
    private ColorBgra _gridColor = new(0, 0, 0, 255);

    private (int X, int Y) _tracking = (-1, -1), _hovering = (-1, -1);
    private float _mouseX = -1000, _mouseY = -1000;
    private (float[,] X, float[,] Y)? _dragStart;
    private readonly List<(float[,] X, float[,] Y)> _undo = new(), _redo = new();

    public GridWarpSession(Surface source)
    {
        _source = source;
        _meshWidth = source.Width;
        _meshHeight = source.Height;
        _meshX = new float[_meshWidth * _meshHeight];
        _meshY = new float[_meshWidth * _meshHeight];
        SetSize(4, 3);
    }

    public string ModeId { get; set; } = "grid";
    public bool RedrawOnConfigure => true;
    public double ViewScale { get; set; } = 1;
    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;

    public void Configure(EffectConfig config)
    {
        _showGrid = config.GetBool("ShowGrid");
        _gridColor = config.GetColor("GridColor");
        int w = Math.Clamp(config.GetInt("GridWidth"), 1, 100), h = Math.Clamp(config.GetInt("GridHeight"), 1, 100);
        if (w == _configWidth && h == _configHeight) return;
        _configWidth = w;
        _configHeight = h;
        // OnGridChanged: a new size starts over with an undistorted mesh.
        if (w != _width || h != _height)
        {
            SetSize(w, h);
            Array.Clear(_meshX);
            Array.Clear(_meshY);
            _undo.Clear();
            _redo.Clear();
        }
    }

    /// <summary>DisplacementGrid.SetSize.</summary>
    private void SetSize(int width, int height)
    {
        _width = width;
        _height = height;
        _handlesX = width + 1;
        _handlesY = height + 1;
        _xSpacing = (_meshWidth - 1) / (float)width;
        _ySpacing = (_meshHeight - 1) / (float)height;
        _delX = 1f / _xSpacing;
        _delY = 1f / _ySpacing;
        _px = new float[_handlesX, _handlesY];
        _py = new float[_handlesX, _handlesY];
        _tracking = _hovering = (-1, -1);
    }

    // ---- DisplacementGrid ----

    private (int L, int T, int R, int B) NeighbourRange(int pi, int pj)
    {
        int l = pi - 1, r = pi + 2, t = pj - 1, b = pj + 2;
        if (l < 0) l = 0; else if (r > _handlesX) r = _handlesX;
        if (t < 0) t = 0; else if (b > _handlesY) b = _handlesY;
        return (l, t, r, b);
    }

    /// <summary>DisplacementGrid.SetPoint: move a handle, kept between its neighbours and inside the grid.</summary>
    private RectI SetPoint(int pi, int pj, float nx, float ny)
    {
        var (l, t, r, b) = NeighbourRange(pi, pj);
        int minX = _meshWidth, minY = _meshHeight, maxX = 0, maxY = 0;
        for (int i = t; i < b; i++)
        {
            for (int j = l; j < r; j++)
            {
                float hx = j + _px[j, i], hy = i + _py[j, i];
                int mx = (int)(hx * _xSpacing), my = (int)(hy * _ySpacing);
                if (mx < minX) minX = mx;
                if (mx > maxX) maxX = mx;
                if (my < minY) minY = my;
                if (my > maxY) maxY = my;
                if (j > pi && nx + pi > hx) nx = hx - pi - _delX;
                else if (j < pi && nx + pi < hx) nx = hx - pi + _delX;
                if (i > pj && ny + pj > hy) ny = hy - pj - _delY;
                else if (i < pj && ny + pj < hy) ny = hy - pj + _delY;
            }
        }
        if (minX < 0) minX = 0;
        if (maxX > _meshWidth) maxX = _meshWidth;
        if (minY < 0) minY = 0;
        if (maxY > _meshHeight) maxY = _meshHeight;
        if (nx + pi < 0f) nx = -pi; else if (nx + pi > _width) nx = _width - pi;
        if (ny + pj < 0f) ny = -pj; else if (ny + pj > _height) ny = _height - pj;
        _px[pi, pj] = nx;
        _py[pi, pj] = ny;
        return RectI.FromLtrb(minX, minY, maxX, maxY).Union(UpdatePoint(pi, pj));
    }

    /// <summary>DisplacementGrid.UpdatePoint: rebuild the mesh around a handle; returns the area changed.</summary>
    private RectI UpdatePoint(int px, int py)
    {
        var (l, t, r, b) = NeighbourRange(px, py);
        int minX = _meshWidth, minY = _meshHeight, maxX = 0, maxY = 0;
        if (px == 0) minX = 0; else if (px == _width) maxX = _meshWidth;
        if (py == 0) minY = 0; else if (py == _height) maxY = _meshHeight;
        for (int i = t; i < b; i++)
        {
            for (int j = l; j < r; j++)
            {
                int mx = (int)((j + _px[j, i]) * _xSpacing), my = (int)((i + _py[j, i]) * _ySpacing);
                if (mx < minX) minX = mx;
                if (mx > maxX) maxX = mx;
                if (my < minY) minY = my;
                if (my > maxY) maxY = my;
            }
        }
        if (minX < 0) minX = 0;
        if (maxX > _meshWidth) maxX = _meshWidth;
        if (minY < 0) minY = 0;
        if (maxY > _meshHeight) maxY = _meshHeight;
        UpdatePointVertical(py, t, minX, maxX);
        UpdatePointHorizontal(px, l, minY, maxY);
        return RectI.FromLtrb(minX, minY, maxX, maxY);
    }

    private CosineInterpolator Column(int column)
    {
        var c = new CosineInterpolator();
        for (int k = 0; k < _handlesY; k++) c.Add((k + _py[column, k]) * _ySpacing, _px[column, k] * _xSpacing);
        return c;
    }

    private CosineInterpolator Row(int row)
    {
        var c = new CosineInterpolator();
        for (int k = 0; k < _handlesX; k++) c.Add((k + _px[k, row]) * _xSpacing, _py[k, row] * _ySpacing);
        return c;
    }

    private void UpdatePointHorizontal(int px, int istart, int ystart, int yend)
    {
        var c1 = Column(istart);
        var c2 = c1;
        for (int j = px - 1; j < px + 1; j++)
        {
            if (j >= -1 && j < _width) c2 = Column(j + 1);
            float left = j * _xSpacing, right = (j + 1) * _xSpacing;
            for (int l = ystart; l < yend; l++)
            {
                float a = -c1.Interpolate(l), b = -c2.Interpolate(l);
                int s = (int)(left - a);
                int e = (int)(right - b) + 1;
                float length = e - s;
                if (s < 0) s = 0;
                if (e > _meshWidth) e = _meshWidth;
                int row = l * _meshWidth;
                for (int m = s; m < e; m++)
                {
                    float f = (m - s) / length;
                    _meshX[row + m] = f * b + (1f - f) * a;
                }
            }
            c1 = c2;
        }
    }

    private void UpdatePointVertical(int py, int jstart, int xstart, int xend)
    {
        var c1 = Row(jstart);
        var c2 = c1;
        for (int j = py - 1; j < py + 1; j++)
        {
            if (j >= -1 && j < _height) c2 = Row(j + 1);
            float top = j * _ySpacing, bottom = (j + 1) * _ySpacing;
            for (int l = xstart; l < xend; l++)
            {
                float a = -c1.Interpolate(l), b = -c2.Interpolate(l);
                int s = (int)(top - a);
                int e = (int)(bottom - b) + 1;
                float length = e - s;
                if (s < 0) s = 0;
                if (e > _meshHeight) e = _meshHeight;
                for (int m = s; m < e; m++)
                {
                    float f = (m - s) / length;
                    _meshY[m * _meshWidth + l] = f * b + (1f - f) * a;
                }
            }
            c1 = c2;
        }
    }

    /// <summary>DisplacementGrid.UpdateMesh: rebuild around every handle.</summary>
    private void UpdateMesh()
    {
        for (int i = 0; i < _handlesY; i++)
            for (int j = 0; j < _handlesX; j++)
                UpdatePoint(j, i);
    }

    // ---- pointer handling (ConfigDialog) ----

    private float SpacingX => (_meshWidth - 1) / (float)_width;
    private float SpacingY => (_meshHeight - 1) / (float)_height;
    private (float X, float Y) HandlePosition(int j, int i) => ((j + _px[j, i]) * SpacingX + 0.5f, (i + _py[j, i]) * SpacingY + 0.5f);

    private (int X, int Y) HandleAt(float x, float y)
    {
        var found = (-1, -1);
        float reach = (HandleRadius + 5f) / (float)Math.Max(ViewScale, 1e-3);
        for (int i = 0; i <= _height; i++)
        {
            for (int j = 0; j <= _width; j++)
            {
                var (hx, hy) = HandlePosition(j, i);
                if (Math.Abs(x - hx) <= reach && Math.Abs(y - hy) <= reach) found = (j, i);
            }
        }
        return found;
    }

    private RectI HandleRect((int X, int Y) handle)
    {
        if (handle.X < 0) return RectI.Empty;
        var (hx, hy) = HandlePosition(handle.X, handle.Y);
        int r = (int)Math.Ceiling((HandleRadius + 3f) / Math.Max(ViewScale, 1e-3)) + 2;
        return new RectI((int)hx - r, (int)hy - r, 2 * r + 1, 2 * r + 1);
    }

    private RectI OverlayMargin(RectI rect)
    {
        if (rect.IsEmpty) return rect;
        int m = (int)Math.Ceiling((HandleRadius + 12f) / Math.Max(ViewScale, 1e-3)) + 2;
        return new RectI(rect.X - m, rect.Y - m, rect.Width + 2 * m, rect.Height + 2 * m);
    }

    public RectI PointerDown(int x, int y)
    {
        _mouseX = x + 0.5f;
        _mouseY = y + 0.5f;
        _hovering = HandleAt(_mouseX, _mouseY);
        _tracking = _hovering;
        if (_tracking.X >= 0) _dragStart = ((float[,])_px.Clone(), (float[,])_py.Clone());
        return HandleRect(_tracking);
    }

    public RectI PointerMove(int x, int y)
    {
        _mouseX = x + 0.5f;
        _mouseY = y + 0.5f;
        if (_tracking.X > -1)
        {
            var (i, j) = _tracking;
            var dirty = SetPoint(i, j, x / SpacingX - i, y / SpacingY - j);
            return OverlayMargin(dirty.Union(HandleRect(_tracking)));
        }
        var previous = _hovering;
        _hovering = HandleAt(_mouseX, _mouseY);
        return previous == _hovering ? RectI.Empty : HandleRect(previous).Union(HandleRect(_hovering));
    }

    public RectI PointerHold() => RectI.Empty;

    public void PointerUp()
    {
        if (_tracking.X >= 0 && _dragStart is { } start)
        {
            _undo.Add(start);
            _redo.Clear();
        }
        _dragStart = null;
        _tracking = (-1, -1);
    }

    private RectI Restore((float[,] X, float[,] Y) state)
    {
        _px = (float[,])state.X.Clone();
        _py = (float[,])state.Y.Clone();
        Array.Clear(_meshX);
        Array.Clear(_meshY);
        UpdateMesh();
        return RectI.Bounds(_meshWidth, _meshHeight);
    }

    public RectI Undo()
    {
        if (_undo.Count == 0) return RectI.Empty;
        _redo.Add(((float[,])_px.Clone(), (float[,])_py.Clone()));
        var state = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        return Restore(state);
    }

    public RectI Redo()
    {
        if (_redo.Count == 0) return RectI.Empty;
        _undo.Add(((float[,])_px.Clone(), (float[,])_py.Clone()));
        var state = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        return Restore(state);
    }

    // ---- files (DisplacementGrid.Save / DisplacementGrid(Stream)) ----

    public byte[] SaveState()
    {
        using var memory = new MemoryStream();
        using (var writer = new BinaryWriter(memory, Encoding.UTF8, leaveOpen: true))
        {
            writer.Write(_handlesX);
            writer.Write(_handlesY);
            for (int i = 0; i < _handlesY; i++)
            {
                for (int j = 0; j < _handlesX; j++)
                {
                    writer.Write(_px[j, i]);
                    writer.Write(_py[j, i]);
                }
            }
        }
        return memory.ToArray();
    }

    public RectI LoadState(ReadOnlySpan<byte> state)
    {
        using var memory = new MemoryStream(state.ToArray());
        using var reader = new BinaryReader(memory);
        int hx = reader.ReadInt32(), hy = reader.ReadInt32();
        if (hx < 2 || hy < 2 || hx > 101 || hy > 101) throw new InvalidDataException("Not a valid warp grid file.");
        var px = new float[hx, hy];
        var py = new float[hx, hy];
        for (int i = 0; i < hy; i++)
        {
            for (int j = 0; j < hx; j++)
            {
                px[j, i] = reader.ReadSingle();
                py[j, i] = reader.ReadSingle();
            }
        }
        SetSize(hx - 1, hy - 1);
        _px = px;
        _py = py;
        _undo.Clear();
        _redo.Clear();
        UpdateMesh();
        return RectI.Bounds(_meshWidth, _meshHeight);
    }

    // ---- rendering ----

    public void Render(Surface destination, RectI roi, bool showFrozenTint)
    {
        roi = roi.Intersect(destination.Bounds).Intersect(RectI.Bounds(_meshWidth, _meshHeight));
        if (roi.IsEmpty) return;
        // DisplacementMesh.Render
        Parallel.For(roi.Y, roi.Bottom, y =>
        {
            int row = y * _meshWidth;
            int drow = y * destination.Width;
            for (int x = roi.X; x < roi.Right; x++)
            {
                destination.Pixels[drow + x] = Pdn.GetBilinearSample(_source, x + _meshX[row + x], y + _meshY[row + x]);
            }
        });
        if (showFrozenTint && _showGrid) DrawOverlay(destination, roi);
    }

    /// <summary>ConfigDialog.canvas_CanvasPaint, drawn into the preview at the current zoom.</summary>
    private void DrawOverlay(Surface destination, RectI roi)
    {
        float scale = (float)Math.Max(ViewScale, 1e-3);
        float sx = SpacingX, sy = SpacingY;
        float step = Math.Min(1f, 1f / scale);
        float half = Math.Max(0.5f / scale, 0.5f);
        var lines = new Coverage(roi);

        for (int i = 0; i <= _height; i++)
        {
            var c = new CosineInterpolator();
            for (int j = 0; j <= _width; j++) c.Add(j + _px[j, i], i + _py[j, i]);
            float x0 = Math.Max(roi.X - 2, _px[0, i] * sx), x1 = Math.Min(roi.Right + 2, (_width + _px[_width, i]) * sx);
            float? lastX = null, lastY = null;
            for (float x = x0; x < x1 + step; x += step)
            {
                float xx = Math.Min(x, x1);
                float yy = c.Interpolate(xx / sx) * sy + 0.5f;
                if (lastX is { } lx && lastY is { } ly) lines.Segment(lx + 0.5f, ly, xx + 0.5f, yy, half);
                lastX = xx;
                lastY = yy;
            }
        }
        for (int j = 0; j <= _width; j++)
        {
            var c = new CosineInterpolator();
            for (int i = 0; i <= _height; i++) c.Add(i + _py[j, i], j + _px[j, i]);
            float y0 = Math.Max(roi.Y - 2, _py[j, 0] * sy), y1 = Math.Min(roi.Bottom + 2, (_height + _py[j, _height]) * sy);
            float? lastX = null, lastY = null;
            for (float y = y0; y < y1 + step; y += step)
            {
                float yy = Math.Min(y, y1);
                float xx = c.Interpolate(yy / sy) * sx + 0.5f;
                if (lastX is { } lx && lastY is { } ly) lines.Segment(lx, ly + 0.5f, xx, yy + 0.5f, half);
                lastX = xx;
                lastY = yy;
            }
        }
        lines.Composite(destination, _gridColor);

        // Handles: black dots; the hovered or dragged one is a black ring with a white centre.
        float r = HandleRadius / scale, px = 1f / scale;
        var black = new Coverage(roi);
        var white = new Coverage(roi);
        var active = _tracking.X >= 0 ? _tracking : _hovering;
        for (int i = 0; i <= _height; i++)
        {
            for (int j = 0; j <= _width; j++)
            {
                var (hx, hy) = HandlePosition(j, i);
                if ((j, i) == active)
                {
                    black.Disc(hx, hy, r + px);
                    white.Disc(hx, hy, r - px);
                }
                else
                {
                    black.Disc(hx, hy, r);
                }
            }
        }
        black.Composite(destination, new ColorBgra(0, 0, 0, 255));
        white.Composite(destination, new ColorBgra(255, 255, 255, 255));
    }

    public void Dispose()
    {
    }

    /// <summary>Anti-aliased coverage over a rectangle, composited once with SourceOver.</summary>
    private sealed class Coverage
    {
        private readonly RectI _area;
        private readonly float[] _cover;

        public Coverage(RectI area)
        {
            _area = area;
            _cover = new float[area.Width * area.Height];
        }

        public void Segment(float ax, float ay, float bx, float by, float half)
        {
            var box = RectI.FromLtrb((int)Math.Floor(Math.Min(ax, bx) - half - 1), (int)Math.Floor(Math.Min(ay, by) - half - 1),
                (int)Math.Ceiling(Math.Max(ax, bx) + half + 1), (int)Math.Ceiling(Math.Max(ay, by) + half + 1)).Intersect(_area);
            if (box.IsEmpty) return;
            float dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
            for (int y = box.Y; y < box.Bottom; y++)
            {
                float cy = y + 0.5f;
                int row = (y - _area.Y) * _area.Width - _area.X;
                for (int x = box.X; x < box.Right; x++)
                {
                    float cx = x + 0.5f;
                    float t = len2 > 0 ? Math.Clamp(((cx - ax) * dx + (cy - ay) * dy) / len2, 0f, 1f) : 0f;
                    float qx = ax + t * dx - cx, qy = ay + t * dy - cy;
                    float c = Math.Clamp(half - MathF.Sqrt(qx * qx + qy * qy) + 0.5f, 0f, 1f);
                    if (c > _cover[row + x]) _cover[row + x] = c;
                }
            }
        }

        public void Disc(float cx0, float cy0, float radius)
        {
            if (radius <= 0) return;
            var box = RectI.FromLtrb((int)Math.Floor(cx0 - radius - 1), (int)Math.Floor(cy0 - radius - 1),
                (int)Math.Ceiling(cx0 + radius + 1), (int)Math.Ceiling(cy0 + radius + 1)).Intersect(_area);
            for (int y = box.Y; y < box.Bottom; y++)
            {
                float cy = y + 0.5f - cy0;
                int row = (y - _area.Y) * _area.Width - _area.X;
                for (int x = box.X; x < box.Right; x++)
                {
                    float cx = x + 0.5f - cx0;
                    float c = Math.Clamp(radius - MathF.Sqrt(cx * cx + cy * cy) + 0.5f, 0f, 1f);
                    if (c > _cover[row + x]) _cover[row + x] = c;
                }
            }
        }

        public void Composite(Surface destination, ColorBgra color)
        {
            for (int y = _area.Y; y < _area.Bottom; y++)
            {
                int row = (y - _area.Y) * _area.Width;
                int drow = y * destination.Width;
                for (int x = _area.X; x < _area.Right; x++)
                {
                    float c = _cover[row + x - _area.X];
                    if (c <= 0) continue;
                    var d = destination.Pixels[drow + x];
                    float a = c * color.A / 255f;
                    destination.Pixels[drow + x] = new ColorBgra(
                        (byte)(d.B + (color.B - d.B) * a + 0.5f),
                        (byte)(d.G + (color.G - d.G) * a + 0.5f),
                        (byte)(d.R + (color.R - d.R) * a + 0.5f),
                        (byte)Math.Max(d.A, (int)(255 * a + 0.5f)));
                }
            }
        }
    }
}
