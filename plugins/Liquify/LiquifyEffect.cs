// Liquify — BitBrushLX interactive tool plugin
//
// Original: "Liquify.dll" v5.1 by Zach Walker (pyrochild) for Paint.NET,
// reverse-engineered with ilspycmd.
//
// This is a tool, not a filter. The original opens a dialog over the picture: a vertical palette picks
// Push, Twist left, Twist right, Bloat, Pucker, Reconstruct, Freeze or Thaw, and dragging on the canvas
// warps the picture under the brush. Holding the button still keeps the tool working, which is how a
// swirl or a bloom builds up. This port keeps that interaction instead of replaying a generated stroke.
//
// The engine is transcribed from the original's LiquifyRenderer and DisplacementMesh:
//
//   * a displacement mesh, one (dx, dy, mask) vector per document pixel;
//   * a round dab writes a square scratch buffer first, then copies only the disc back, so a dab can
//     never read its own half-written output;
//   * dabs are spaced radius/4 apart along the pointer segment, carrying the leftover spacing from one
//     pointer event into the next;
//   * the mesh is sampled bilinearly while stamping, and the picture is sampled bilinearly (zero outside
//     the picture, alpha-weighted, 16-bit fixed-point weights) when the mesh is finally applied.
//
// Original quirks kept deliberately
// ---------------------------------
//   * Freeze and Thaw only change the mask; the mask does not alter the final picture, it protects those
//     pixels from later dabs. That is why they are real tools here.
//   * In the original's stamp loop there is no case for Turbulence. The tool list contains it but pressing
//     it does nothing, so it is not offered rather than guessed at.
//   * A dab of Push with no pointer movement pushes by zero, so holding still under Push does not build up.
//     Twist, Bloat, Pucker and Reconstruct do build up under a still pointer; OnMouseHold is what makes it
//     happen. Both behaviours are preserved.
//
// Deviations from the original
// ----------------------------
//   * The original computes dab spacing as radius/4 with no floor. Sizes 2–7 give a radius of 1–3, so
//     spacing is zero and the stamp loop never advances. This port floors the spacing at one pixel.
//   * The original's mesh smoothing divides by width/height blindly, which fails for a one-pixel mesh.
//     This port returns a zero vector for such meshes.
//   * The original invalidates only the union of the first and last dab rectangles for each pointer event,
//     which can leave the middle of a fast stroke stale on screen. This port returns every dab it touched.
//   * The original's mesh undo replays stored patches in order, which cannot restore a region changed only
//     by the stroke being undone. This port keeps a baseline mesh and replays the surviving strokes, then
//     returns exactly the undone patch as the dirty rectangle.
//   * The original's .msh loader compares a byte[] to a string and therefore rejects every real file. This
//     port reads the documented "yfqLhseM" header and the same X/Y pairs.
//   * The original also stores the mask in the mesh, but not in the file; that is preserved.

using System.Runtime.InteropServices;
using System.Text;
using BitBrush.Core;
using BitBrush.Imaging;

namespace BitBrush.Plugins.Ports.Liquify;

/// <summary>
/// Linux port of the Paint.NET "Liquify" tool (original: a Paint.NET plugin by Zach Walker /
/// pyrochild). It registers an interactive effect: the host supplies the dialog, palette and canvas,
/// and this plugin supplies the warp engine.
/// </summary>
public sealed class LiquifyPlugin : IEffectPlugin
{
    public string Id => "ports.liquify";
    public string Name => "Liquify";
    public string Version => "2.0.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new LiquifyEffect() };
}

/// <summary>
/// The interactive effect description and its <see cref="IInteractiveEffectSession"/> factory.
/// </summary>
public sealed class LiquifyEffect : EffectBase, IInteractiveEffect
{
    // The original's exact preset ladder (30 values, 2..300), in its order.
    private static readonly int[] BrushSizes =
    {
        2, 3, 4, 5, 6, 7, 8, 9, 10, 11,
        12, 13, 14, 15, 20, 25, 30, 35, 40, 45,
        50, 60, 70, 80, 90, 100, 125, 150, 200, 300,
    };

    private static ToolEffectLayout? _layout;

    public LiquifyEffect()
    {
        Add(EffectProperty.Int("Size", "Brush size", 50, 2, 1500, "px"));
        Add(EffectProperty.Double("Pressure", "Pressure", 0.25, 0.01, 1.0, 0.01));
        Add(EffectProperty.Double("Density", "Density", 0.25, 0.0, 1.0, 0.01));
    }

    public override string Id => "port.liquify";

    public override string Name => "Liquify";

    public override string Category => "Tools";

    public override string Description =>
        "Port of pyrochild's Liquify tool: push, twist, bloat, pucker, reconstruct, freeze and thaw the " +
        "picture by dragging on it. Brush size, pressure and density are the original's three settings; " +
        "the palette and canvas behave like the original dialog.";

    public override bool IsAdjustment => false;

    public ToolEffectLayout Interaction => _layout ??= BuildLayout();

    public IInteractiveEffectSession CreateSession(Surface source) => new LiquifySession(source);

    /// <summary>
    /// Interactive tools have no meaningful single-shot render: the result is whatever the user painted.
    /// The host opens <see cref="Interaction"/> instead; a direct Render call copies the source so it is
    /// safe in headless or batch code.
    /// </summary>
    public override void Render(EffectRenderRequest request)
    {
        CopySource(request);
    }

    private static ToolEffectLayout BuildLayout() => new()
    {
        Title = "Liquify by pyrochild",
        Modes = new[]
        {
            new ToolEffectMode("push", "Push", IconId: "warp-push"),
            new ToolEffectMode("twistleft", "Twist left", IconId: "warp-twist-left"),
            new ToolEffectMode("twistright", "Twist right", IconId: "warp-twist-right"),
            new ToolEffectMode("bloat", "Bloat", IconId: "warp-bloat"),
            new ToolEffectMode("pucker", "Pucker", IconId: "warp-pucker"),
            new ToolEffectMode("reconstruct", "Reconstruct", IconId: "warp-reconstruct"),
            new ToolEffectMode("freeze", "Freeze", IconId: "warp-freeze"),
            new ToolEffectMode("thaw", "Thaw", IconId: "warp-thaw"),
        },
        Size = new ToolEffectSizeSetting("Size", "Size:", BrushSizes),
        Percentages = new[]
        {
            new ToolEffectPercentSetting("Pressure", "Pressure:", 0.01),
            new ToolEffectPercentSetting("Density", "Density:"),
        },
        SupportsStateFiles = true,
        StateFileExtension = "msh",
        StateFileDescription = "Liquify Mesh",
        StateFileDefaultName = "Liquify",
    };
}

/// <summary>
/// One editing session. Holds the full-resolution displacement mesh, the original's dab maths, the mesh
/// undo history and the .msh reader/writer.
/// </summary>
internal sealed class LiquifySession : IInteractiveEffectSession
{
    private enum LiquifyMode
    {
        Push,
        Bloat,
        Pucker,
        TwistLeft,
        TwistRight,
        Reconstruct,
        Freeze,
        Thaw,
    }

    private readonly Surface _source;
    private readonly int _width;
    private readonly int _height;
    private readonly DisplacementVector[] _mesh;

    // Applied patches, oldest first. A patch stores the mesh after that stroke inside its bounds.
    private readonly List<MeshPatch> _patches = new();
    private DisplacementVector[]? _baseline;
    private int _historyIndex;

    private LiquifyMode _mode = LiquifyMode.Push;
    private int _size = 50;
    private int _radius = 25;
    private float _pressure = 0.25f;
    private float _densitySetting = 0.25f;

    // A stroke freezes these at pointer-down, exactly as the original snapshots them in OnMouseDown.
    private int _strokeSize;
    private float _strokePressure;
    private float[] _strokeDensity = Array.Empty<float>();
    private DisplacementVector[]? _buffer;
    private bool _stroking;
    private bool _hasLast;
    private int _lastX;
    private int _lastY;
    private float _remainingSpace;
    private RectI _strokeBounds;

    public LiquifySession(Surface source)
    {
        _source = source;
        _width = source.Width;
        _height = source.Height;
        _mesh = new DisplacementVector[Math.Max(1, _width * _height)];
    }

    public string ModeId
    {
        get => ModeToId(_mode);
        set => _mode = IdToMode(value);
    }

    public bool CanUndo => _historyIndex > 0;

    public bool CanRedo => _historyIndex < _patches.Count;

    public void Configure(EffectConfig config)
    {
        _size = Math.Clamp(config.GetInt("Size"), 2, 1500);
        _pressure = (float)Math.Clamp(config.GetDouble("Pressure"), 0.01, 1.0);
        _densitySetting = (float)Math.Clamp(config.GetDouble("Density"), 0.0, 1.0);
    }

    public RectI PointerDown(int x, int y)
    {
        _strokeSize = _size;
        _radius = _strokeSize / 2;
        if (_radius < 1) return RectI.Empty;

        _strokePressure = _pressure;
        _strokeDensity = new float[_radius];
        float exponent = 2f - 2f * _densitySetting;
        for (int i = 0; i < _strokeDensity.Length; i++)
        {
            _strokeDensity[i] = (float)Math.Pow(1f - i / (float)_radius, exponent);
        }

        if (_buffer is null || _buffer.Length != _strokeSize * _strokeSize)
        {
            _buffer = new DisplacementVector[_strokeSize * _strokeSize];
        }

        _stroking = true;
        _remainingSpace = 0f;
        if (!_hasLast)
        {
            // The original's lastmouse starts at (0,0) and is only updated by pointer-move events, so a
            // click before any move would stamp a line from the corner. The host always sends the hover
            // move first; this guard covers the rare synthetic case.
            _lastX = x;
            _lastY = y;
            _hasLast = true;
        }

        RectI dirty = ApplyDabs(_lastX, _lastY, x, y);
        _lastX = x;
        _lastY = y;
        _strokeBounds = dirty;
        return dirty;
    }

    public RectI PointerMove(int x, int y)
    {
        RectI dirty = RectI.Empty;
        if (_stroking)
        {
            dirty = ApplyDabs(_lastX, _lastY, x, y);
            _strokeBounds = _strokeBounds.Union(dirty);
        }
        _lastX = x;
        _lastY = y;
        _hasLast = true;
        return dirty;
    }

    public RectI PointerHold()
    {
        if (!_stroking) return RectI.Empty;
        if (_mode != LiquifyMode.Push) _remainingSpace = 0f;
        RectI dirty = ApplyDabs(_lastX, _lastY, _lastX, _lastY);
        _strokeBounds = _strokeBounds.Union(dirty);
        return dirty;
    }

    public void PointerUp()
    {
        if (!_stroking) return;
        _stroking = false;
        _buffer = null;
        if (_strokeBounds.IsEmpty) return;

        if (_historyIndex < _patches.Count)
        {
            _patches.RemoveRange(_historyIndex, _patches.Count - _historyIndex);
        }
        _patches.Add(new MeshPatch(_strokeBounds, CopyPatch(_mesh, _width, _strokeBounds)));
        _historyIndex++;
    }

    public RectI Undo()
    {
        if (_historyIndex <= 0) return RectI.Empty;
        _historyIndex--;
        RectI dirty = _patches[_historyIndex].Bounds;
        RebuildTo(_historyIndex);
        return dirty;
    }

    public RectI Redo()
    {
        if (_historyIndex >= _patches.Count) return RectI.Empty;
        MeshPatch patch = _patches[_historyIndex];
        ApplyPatch(patch, _mesh, _width);
        _historyIndex++;
        return patch.Bounds;
    }

    public void Render(Surface destination, RectI roi, bool showFrozenTint)
    {
        roi = roi.Intersect(destination.Bounds).Intersect(RectI.Bounds(_width, _height));
        if (roi.IsEmpty) return;
        int rows = roi.Height;
        if (roi.Area < 64 * 1024 || rows < 4)
        {
            RenderRows(destination, roi, showFrozenTint);
        }
        else
        {
            Parallel.For(roi.Y, roi.Bottom, y =>
            {
                RenderRow(destination, y, roi.X, roi.Right, showFrozenTint);
            });
        }
    }

    public byte[] SaveState() => MeshFile.Write(_mesh, _width, _height);

    public RectI LoadState(ReadOnlySpan<byte> state)
    {
        MeshFile.Read(state, out int fileWidth, out int fileHeight, out DisplacementVector[] values);
        DisplacementVector[] resized = fileWidth == _width && fileHeight == _height
            ? values
            : ResizeMesh(values, fileWidth, fileHeight, _width, _height);
        Array.Copy(resized, _mesh, _mesh.Length);
        _baseline = (DisplacementVector[])_mesh.Clone();
        _patches.Clear();
        _historyIndex = 0;
        _stroking = false;
        _buffer = null;
        _strokeBounds = RectI.Empty;
        return RectI.Bounds(_width, _height);
    }

    public void Dispose()
    {
        _stroking = false;
        _patches.Clear();
        _buffer = null;
    }

    // ---- dab loop, transcribed from LiquifyRenderer.OnMouseMove / OnMouseHold ----

    private RectI ApplyDabs(int fromX, int fromY, int toX, int toY)
    {
        if (!_stroking || _buffer is null || _strokeSize <= 0 || _radius <= 0) return RectI.Empty;

        // The original works entirely in float (PointF / Utility.Distance / Utility.Lerp). Keeping
        // float here is what keeps dab centres and truncation identical to the original.
        float deltaX = toX - fromX;
        float deltaY = toY - fromY;
        float distance = (float)Math.Sqrt(deltaX * deltaX + deltaY * deltaY);
        if (distance == 0f) distance = 1f;

        float directionX = deltaX / distance;
        float directionY = deltaY / distance;

        // Deviation: the original uses radius/4 with no floor and hangs for sizes 2–7.
        int spacing = Math.Max(1, _radius / 4);
        RectI dirty = RectI.Empty;
        float along = _remainingSpace;

        for (; along < distance; along += spacing)
        {
            float fraction = along / distance;
            float centreX = fromX + deltaX * fraction;
            float centreY = fromY + deltaY * fraction;

            // (int) truncates toward zero, matching (int)(pointF.X - (float)radius) in the original.
            int dabLeft = (int)(centreX - _radius);
            int dabTop = (int)(centreY - _radius);
            var dabRect = new RectI(dabLeft, dabTop, _strokeSize, _strokeSize);
            RectI area = dabRect.Intersect(RectI.Bounds(_width, _height));
            if (area.IsEmpty) continue;
            dirty = dirty.Union(area);

            // First pass: read the mesh, write the square scratch buffer.
            for (int i = area.Y; i < area.Bottom; i++)
            {
                int dy = i - dabTop - _radius;
                int meshRow = i * _width;
                int bufferRow = (i - dabTop) * _strokeSize;

                for (int j = area.X; j < area.Right; j++)
                {
                    int dx = j - dabLeft - _radius;
                    int distanceSquared = (dx * dx + dy * dy) / _radius;
                    if (distanceSquared >= _radius) continue;

                    int meshIndex = meshRow + j;
                    int bufferIndex = bufferRow + (j - dabLeft);

                    float mask = _mesh[meshIndex].Mask / 255f;
                    float amount = _strokeDensity[distanceSquared] * _strokePressure * (1f - mask);
                    float offsetX = 0f;
                    float offsetY = 0f;
                    DisplacementVector vector = _mesh[meshIndex];

                    switch (_mode)
                    {
                        case LiquifyMode.Push:
                            offsetX = -amount * spacing * directionX;
                            offsetY = -amount * spacing * directionY;
                            vector = SampleMesh(j + offsetX, i + offsetY);
                            break;
                        case LiquifyMode.TwistLeft:
                            offsetX = -amount * dy;
                            offsetY = amount * dx;
                            vector = SampleMesh(j + offsetX, i + offsetY);
                            break;
                        case LiquifyMode.TwistRight:
                            offsetX = amount * dy;
                            offsetY = -amount * dx;
                            vector = SampleMesh(j + offsetX, i + offsetY);
                            break;
                        case LiquifyMode.Bloat:
                            offsetX = -amount * dx;
                            offsetY = -amount * dy;
                            vector = SampleMesh(j + offsetX, i + offsetY);
                            break;
                        case LiquifyMode.Pucker:
                            offsetX = amount * dx;
                            offsetY = amount * dy;
                            vector = SampleMesh(j + offsetX, i + offsetY);
                            break;
                        case LiquifyMode.Reconstruct:
                            vector.X *= 1f - amount;
                            vector.Y *= 1f - amount;
                            break;
                        case LiquifyMode.Freeze:
                            mask = Math.Min(mask + _strokeDensity[distanceSquared] * _strokePressure, 1f);
                            break;
                        case LiquifyMode.Thaw:
                            mask = Math.Max(mask - _strokeDensity[distanceSquared] * _strokePressure, 0f);
                            break;
                    }

                    // The original adds the offset after every case; for Reconstruct and the mask tools
                    // the offset is zero.
                    vector.X += offsetX;
                    vector.Y += offsetY;
                    vector.Mask = (byte)(mask * 255f);
                    _buffer[bufferIndex] = vector;
                }
            }

            // Second pass: copy only the disc back into the mesh.
            for (int i = area.Y; i < area.Bottom; i++)
            {
                int dy = i - dabTop - _radius;
                int meshRow = i * _width;
                int bufferRow = (i - dabTop) * _strokeSize;
                for (int j = area.X; j < area.Right; j++)
                {
                    int dx = j - dabLeft - _radius;
                    if ((dx * dx + dy * dy) / _radius < _radius)
                    {
                        _mesh[meshRow + j] = _buffer[bufferRow + (j - dabLeft)];
                    }
                }
            }
        }

        _remainingSpace = along - distance;
        return dirty;
    }

    /// <summary>Bilinear read of one mesh vector, matching DisplacementMesh.GetBilinearSample.</summary>
    private DisplacementVector SampleMesh(float x, float y)
    {
        int width = _width;
        int height = _height;
        if (width < 2 || height < 2) return DisplacementVector.Zero;

        int x0;
        if (x >= width - 1)
        {
            x = width - 1;
            x0 = width - 2;
        }
        else
        {
            if (x < 0f) x = 0f;
            x0 = (int)x;
        }

        int y0;
        if (y >= height - 1)
        {
            y = height - 1;
            y0 = height - 2;
        }
        else
        {
            if (y < 0f) y = 0f;
            y0 = (int)y;
        }

        float fractionX = x - x0;
        float fractionY = y - y0;
        int rowTop = y0 * width;
        int rowBottom = rowTop + width;

        DisplacementVector top = DisplacementVector.Lerp(_mesh[rowTop + x0], _mesh[rowTop + x0 + 1], fractionX);
        DisplacementVector bottom = DisplacementVector.Lerp(_mesh[rowBottom + x0], _mesh[rowBottom + x0 + 1], fractionX);
        return DisplacementVector.Lerp(top, bottom, fractionY);
    }

    // ---- render ----

    private void RenderRows(Surface destination, RectI roi, bool showFrozenTint)
    {
        for (int y = roi.Y; y < roi.Bottom; y++)
        {
            RenderRow(destination, y, roi.X, roi.Right, showFrozenTint);
        }
    }

    private void RenderRow(Surface destination, int y, int left, int right, bool showFrozenTint)
    {
        int row = y * _width;
        var sourcePixels = _source.Pixels;
        var destinationPixels = destination.Pixels;
        for (int x = left; x < right; x++)
        {
            DisplacementVector vector = _mesh[row + x];
            ColorBgra color = SamplePicture(sourcePixels, x + vector.X, y + vector.Y);
            if (showFrozenTint && vector.Mask > 0)
            {
                color = TintFrozen(color, vector.Mask);
            }
            destinationPixels[row + x] = color;
        }
    }

    /// <summary>
    /// Paint.NET's SurfaceBgraExtensions.GetBilinearSample, reproduced: nothing outside the picture,
    /// 16-bit fixed-point weights, and colours weighted by alpha (straight-alpha result). This matches the
    /// original's edges and transparent pixels; the earlier port's clamped sampler did not.
    /// </summary>
    private ColorBgra SamplePicture(ColorBgra[] pixels, float x, float y)
    {
        if (!float.IsFinite(x) || !float.IsFinite(y)) return ColorBgra.Transparent;

        int width = _width;
        int height = _height;
        if (!(x > -1f && y > -1f && x < width && y < height)) return ColorBgra.Transparent;

        int x0 = (int)MathF.Floor(x);
        uint fx = (uint)(256f * (x - x0));
        uint ifx = 256 - fx;
        int y0 = (int)MathF.Floor(y);
        uint fy = (uint)(256f * (y - y0));
        uint ify = 256 - fy;

        uint w1 = ifx * ify;
        uint w2 = fx * ify;
        uint w3 = ifx * fy;
        uint w4 = fx * fy;

        int x1 = x0 + 1;
        int y1 = y0 + 1;
        var c1 = w1 != 0 && x0 >= 0 && y0 >= 0 ? pixels[y0 * width + x0] : ColorBgra.Transparent;
        var c2 = w2 != 0 && x1 < width && y0 >= 0 ? pixels[y0 * width + x1] : ColorBgra.Transparent;
        var c3 = w3 != 0 && x0 >= 0 && y1 < height ? pixels[y1 * width + x0] : ColorBgra.Transparent;
        var c4 = w4 != 0 && x1 < width && y1 < height ? pixels[y1 * width + x1] : ColorBgra.Transparent;

        return BlendColors4W16IP(c1, w1, c2, w2, c3, w3, c4, w4);
    }

    private static ColorBgra BlendColors4W16IP(
        ColorBgra c1, uint w1, ColorBgra c2, uint w2, ColorBgra c3, uint w3, ColorBgra c4, uint w4)
    {
        uint alphaWeight = (uint)(c1.A * w1 + c2.A * w2 + c3.A * w3 + c4.A * w4);
        uint alpha = (alphaWeight + 32768) >> 16;
        if (alpha == 0) return ColorBgra.Transparent;

        uint b = (uint)(((long)c1.A * c1.B * w1 + (long)c2.A * c2.B * w2
                       + (long)c3.A * c3.B * w3 + (long)c4.A * c4.B * w4) / alphaWeight);
        uint g = (uint)(((long)c1.A * c1.G * w1 + (long)c2.A * c2.G * w2
                       + (long)c3.A * c3.G * w3 + (long)c4.A * c4.G * w4) / alphaWeight);
        uint r = (uint)(((long)c1.A * c1.R * w1 + (long)c2.A * c2.R * w2
                       + (long)c3.A * c3.R * w3 + (long)c4.A * c4.R * w4) / alphaWeight);
        return new ColorBgra((byte)b, (byte)g, (byte)r, (byte)alpha);
    }

    /// <summary>
    /// The original tints frozen pixels with red at half the mask value (DisplacementMesh.Render with
    /// ColorBgra.Red). It is a preview overlay only; the applied image renders without it.
    /// </summary>
    private static ColorBgra TintFrozen(ColorBgra color, byte mask)
    {
        int amount = mask / 2;
        if (amount <= 0) return color;
        int inverse = 255 - amount;
        byte b = (byte)(color.B * inverse / 255);
        byte g = (byte)(color.G * inverse / 255);
        byte r = (byte)((255 * amount + color.R * inverse) / 255);
        int a = amount + color.A * inverse / 255;
        return new ColorBgra(b, g, r, (byte)Math.Min(255, a));
    }

    // ---- history ----

    private void RebuildTo(int count)
    {
        Array.Clear(_mesh);
        if (_baseline is not null) Array.Copy(_baseline, _mesh, _mesh.Length);
        for (int i = 0; i < count; i++) ApplyPatch(_patches[i], _mesh, _width);
    }

    private static void ApplyPatch(MeshPatch patch, DisplacementVector[] mesh, int width)
    {
        RectI rect = patch.Bounds;
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            Array.Copy(patch.Values, (y - rect.Y) * rect.Width, mesh, y * width + rect.X, rect.Width);
        }
    }

    private static DisplacementVector[] CopyPatch(DisplacementVector[] mesh, int width, RectI bounds)
    {
        var values = new DisplacementVector[bounds.Width * bounds.Height];
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            Array.Copy(mesh, y * width + bounds.X, values, (y - bounds.Y) * bounds.Width, bounds.Width);
        }
        return values;
    }

    // ---- .msh file, matching DisplacementMesh.Save / Load ----

    private static DisplacementVector[] ResizeMesh(
        DisplacementVector[] source, int sourceWidth, int sourceHeight, int width, int height)
    {
        var result = new DisplacementVector[width * height];
        float scaleX = (float)sourceWidth / width;
        float scaleY = (float)sourceHeight / height;
        for (int y = 0; y < height; y++)
        {
            float sourceY = y * scaleY;
            for (int x = 0; x < width; x++)
            {
                DisplacementVector sample = SampleMesh(source, sourceWidth, sourceHeight, x * scaleX, sourceY);
                result[y * width + x] = new DisplacementVector(sample.X / scaleX, sample.Y / scaleY);
            }
        }
        return result;
    }

    private static DisplacementVector SampleMesh(
        DisplacementVector[] mesh, int width, int height, float x, float y)
    {
        if (width < 2 || height < 2) return DisplacementVector.Zero;

        int x0;
        if (x >= width - 1)
        {
            x = width - 1;
            x0 = width - 2;
        }
        else
        {
            if (x < 0f) x = 0f;
            x0 = (int)x;
        }

        int y0;
        if (y >= height - 1)
        {
            y = height - 1;
            y0 = height - 2;
        }
        else
        {
            if (y < 0f) y = 0f;
            y0 = (int)y;
        }

        float fractionX = x - x0;
        float fractionY = y - y0;
        int rowTop = y0 * width;
        int rowBottom = rowTop + width;
        DisplacementVector top = DisplacementVector.Lerp(mesh[rowTop + x0], mesh[rowTop + x0 + 1], fractionX);
        DisplacementVector bottom = DisplacementVector.Lerp(mesh[rowBottom + x0], mesh[rowBottom + x0 + 1], fractionX);
        return DisplacementVector.Lerp(top, bottom, fractionY);
    }

    private static class MeshFile
    {
        private static readonly byte[] HeaderTail = { 0, 0, 0, 2, 121, 102, 113, 76, 104, 115, 101, 77, 2, 0, 0, 0 };

        public static byte[] Write(DisplacementVector[] mesh, int width, int height)
        {
            using var memory = new MemoryStream();
            using var writer = new BinaryWriter(memory, Encoding.UTF8, leaveOpen: true);
            writer.Write(HeaderTail);
            writer.Write(width);
            writer.Write(height);
            for (int i = 0; i < mesh.Length; i++)
            {
                writer.Write(mesh[i].X);
                writer.Write(mesh[i].Y);
            }
            writer.Write(0L);
            writer.Flush();
            return memory.ToArray();
        }

        public static void Read(ReadOnlySpan<byte> state, out int width, out int height, out DisplacementVector[] mesh)
        {
            if (state.Length < 24) throw new InvalidDataException("Not a valid mesh file - file too small.");

            using var memory = new MemoryStream(state.ToArray());
            using var reader = new BinaryReader(memory, Encoding.UTF8, leaveOpen: true);
            reader.ReadBytes(4);
            byte[] signature = reader.ReadBytes(8);
            if (Encoding.ASCII.GetString(signature) != "yfqLhseM")
            {
                throw new InvalidDataException("Not a valid mesh file - invalid header.");
            }
            reader.ReadBytes(4);
            width = reader.ReadInt32();
            height = reader.ReadInt32();
            if (width <= 0 || height <= 0 || width > 32768 || height > 32768)
            {
                throw new InvalidDataException("Not a valid mesh file - bad dimensions.");
            }

            long available = (state.Length - memory.Position) / 8 - 1;
            long count = Math.Clamp(available, 0, (long)width * height);
            mesh = new DisplacementVector[width * height];
            for (long i = 0; i < count; i++)
            {
                mesh[i] = new DisplacementVector(reader.ReadSingle(), reader.ReadSingle());
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplacementVector
    {
        public float X;
        public float Y;
        public byte Mask;

        public DisplacementVector(float x, float y)
        {
            X = x;
            Y = y;
            Mask = 0;
        }

        public static DisplacementVector Zero => default;

        public static DisplacementVector Lerp(DisplacementVector from, DisplacementVector to, float factor)
        {
            float inverse = 1f - factor;
            return new DisplacementVector(
                from.X * inverse + to.X * factor,
                from.Y * inverse + to.Y * factor);
        }
    }

    private sealed class MeshPatch
    {
        public MeshPatch(RectI bounds, DisplacementVector[] values)
        {
            Bounds = bounds;
            Values = values;
        }

        public RectI Bounds { get; }
        public DisplacementVector[] Values { get; }
    }

    private static string ModeToId(LiquifyMode mode) => mode switch
    {
        LiquifyMode.Push => "push",
        LiquifyMode.Bloat => "bloat",
        LiquifyMode.Pucker => "pucker",
        LiquifyMode.TwistLeft => "twistleft",
        LiquifyMode.TwistRight => "twistright",
        LiquifyMode.Reconstruct => "reconstruct",
        LiquifyMode.Freeze => "freeze",
        LiquifyMode.Thaw => "thaw",
        _ => "push",
    };

    private static LiquifyMode IdToMode(string id) => id switch
    {
        "bloat" => LiquifyMode.Bloat,
        "pucker" => LiquifyMode.Pucker,
        "twistleft" => LiquifyMode.TwistLeft,
        "twistright" => LiquifyMode.TwistRight,
        "reconstruct" => LiquifyMode.Reconstruct,
        "freeze" => LiquifyMode.Freeze,
        "thaw" => LiquifyMode.Thaw,
        _ => LiquifyMode.Push,
    };
}
