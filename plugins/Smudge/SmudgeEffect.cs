// Smudge — BitBrushLX port of pyrochild's "Smudge" tool for Paint.NET (reverse-engineered with ilspycmd).
//
// Smudge is an interactive tool: dragging with the left button picks up paint under the brush and smears it
// along the stroke. The port is a host-driven interactive effect; this file is SmudgeRenderer plus the
// original's brush handling.
//
// Brushes are PNG images in a "Smudge Brushes" folder (here ~/.local/share/BitBrushLX/Smudge Brushes). As in
// the original, the folder is created with three default brushes the first time — "Soft Brush"
// (RoundBrush 500 px, centre 1, edge 0), "Hard Brush" (250 px, centre 1, edge 1) and "Paintbrush" (the
// original's embedded image) — and any PNG put there becomes a brush. A brush is scaled so its longer side
// equals Size (supersampling when shrinking, bicubic when enlarging) and its alpha becomes the strength mask.
//
//   * Mouse down: load the brush buffer (B, G, R, A floats) from the picture under the brush; mask =
//     brush alpha · Pressure^0.25 / 255; spacing = max(w, h) + q − max(w, h)·q, q = Smoothness.
//   * Mouse move (left button): dabs every "spacing" pixels from the last point (carrying the remainder over,
//     even between strokes, as the original does), each moved by r.Next(−j, j) on both axes when
//     j = (int)(Jitter · Size) > 0. Per pixel: a zero-alpha buffer pixel takes the picture's colour, a
//     zero-alpha picture pixel takes the buffer's colour, then buffer = buffer·mask + pixel·(1 − mask) and the
//     pixel = buffer + 0.5, channel by channel.
//
// Settings and defaults are the original's: Size 30, Pressure 0.25, Jitter 0, Smoothness 1.

using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.IO;
using BitBrush.Plugins;
using BitBrush.Plugins.Ports.Common;

namespace BitBrush.Plugins.Ports.Smudge;

public sealed class SmudgePlugin : IEffectPlugin
{
    public string Id => "ports.smudge";
    public string Name => "Smudge";
    public string Version => "2.0.0";
    public string Author => "pyrochild (ported to BitBrushLX)";

    public IEnumerable<IEffect> CreateEffects() => new IEffect[] { new SmudgeEffect() };
}

/// <summary>Interactive smudge brush.</summary>
public sealed class SmudgeEffect : EffectBase, IInteractiveEffect
{
    internal const string SoftBrush = "Soft Brush";

    private static readonly int[] BrushSizes =
    {
        2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 20, 25, 30, 35, 40, 45,
        50, 60, 70, 80, 90, 100, 125, 150, 200, 300,
    };

    public SmudgeEffect()
    {
        Add(EffectProperty.Int("Width", "Size", 30, 1, 1000, "px"));
        Add(EffectProperty.Double("Strength", "Pressure", 0.25, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("Jitter", "Jitter", 0.0, 0.0, 1.0, 0.01));
        Add(EffectProperty.Double("Quality", "Smoothness", 1.0, 0.0, 1.0, 0.01));
    }

    public override string Id => "port.smudge";
    public override string Name => "Smudge";
    public override string Category => "Tools";
    public override string Description =>
        "Drag on the picture to smear it with a brush. Brushes are the PNG images in the \"Smudge Brushes\" folder.";

    internal static string BrushesPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BitBrushLX", "Smudge Brushes");

    /// <summary>The brushes, with "Soft Brush" first (the original's default selection) and the rest by name.</summary>
    public ToolEffectLayout Interaction
    {
        get
        {
            BrushStore.CreateDefaultBrushes();
            var names = BrushStore.BrushNames();
            var modes = names.Select(n => new ToolEffectMode(n, n, IconId: n == SoftBrush || n == "Hard Brush" ? "brush-soft" : "brush-image")).ToArray();
            return new ToolEffectLayout
            {
                Title = "Smudge by pyrochild",
                Modes = modes,
                Size = new ToolEffectSizeSetting("Width", "Size:", BrushSizes),
                Percentages = new[]
                {
                    new ToolEffectPercentSetting("Strength", "Pressure:"),
                    new ToolEffectPercentSetting("Jitter", "Jitter:"),
                    new ToolEffectPercentSetting("Quality", "Smoothness:"),
                },
                Hint = "Drag on the picture to smudge it. Pick a brush on the left; add PNG brushes to the \"Smudge Brushes\" folder. [ and ] change the size.",
            };
        }
    }

    public IInteractiveEffectSession CreateSession(Surface source) => new SmudgeSession(source);

    public override void Render(EffectRenderRequest request) => CopySource(request);
}

/// <summary>PngBrushCollection / PngBrush: brush files, defaults and scaling.</summary>
internal static class BrushStore
{
    public static void CreateDefaultBrushes()
    {
        try
        {
            Directory.CreateDirectory(SmudgeEffect.BrushesPath);
            Save("Soft Brush", () => RoundBrushSurface(500, 1f, 0f, 0f));
            Save("Hard Brush", () => RoundBrushSurface(250, 1f, 1f, 0f));
            Save("Paintbrush", () =>
            {
                using var stream = typeof(BrushStore).Assembly.GetManifestResourceStream("Paintbrush.png");
                if (stream is null) return null;
                string temp = Path.Combine(Path.GetTempPath(), "bitbrush-paintbrush-" + Environment.ProcessId + ".png");
                using (var file = File.Create(temp)) stream.CopyTo(file);
                try { return Flatten(temp); }
                finally { File.Delete(temp); }
            });
        }
        catch
        {
            // As in the original, a folder that cannot be written just leaves the built-in Soft Brush.
        }
    }

    private static void Save(string name, Func<Surface?> make)
    {
        string path = Path.Combine(SmudgeEffect.BrushesPath, name + ".png");
        if (File.Exists(path)) return;
        using var surface = make();
        if (surface is null) return;
        using var document = new Document(surface.Width, surface.Height, name);
        document.ReplaceLayers(new[] { new Layer(surface.Clone(), name) });
        ImageIO.Save(document, path);
    }

    public static IReadOnlyList<string> BrushNames()
    {
        var names = new List<string>();
        try
        {
            if (Directory.Exists(SmudgeEffect.BrushesPath))
            {
                names.AddRange(Directory.GetFiles(SmudgeEffect.BrushesPath, "*.png", SearchOption.TopDirectoryOnly)
                    .Select(Path.GetFileNameWithoutExtension).OfType<string>()
                    .Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase));
            }
        }
        catch
        {
        }
        names.Remove(SmudgeEffect.SoftBrush);
        names.Insert(0, SmudgeEffect.SoftBrush);
        return names;
    }

    private static Surface Flatten(string path)
    {
        var loaded = ImageIO.Load(path);
        using var document = loaded.Document;
        return document.Flatten();
    }

    /// <summary>PngBrush.GetSurface(): the file, or RoundBrush.CreateSurface(500, 1, 0, 0) when it cannot be read.</summary>
    public static Surface Native(string name)
    {
        try
        {
            string path = Path.Combine(SmudgeEffect.BrushesPath, name + ".png");
            if (File.Exists(path)) return Flatten(path);
        }
        catch
        {
        }
        return RoundBrushSurface(500, 1f, 0f, 0f);
    }

    /// <summary>PngBrush.ScaleToFit(source, maxSide).</summary>
    public static Surface ScaleToFit(Surface source, int maxSide)
    {
        int w, h;
        if (source.Width <= source.Height) { w = Math.Max(maxSide * source.Width / source.Height, 1); h = maxSide; }
        else { w = maxSide; h = Math.Max(maxSide * source.Height / source.Width, 1); }
        var algorithm = w <= source.Width && h <= source.Height ? ResamplingAlgorithm.SuperSampling : ResamplingAlgorithm.Bicubic;
        return Resampler.Resample(source, w, h, algorithm);
    }

    /// <summary>RoundBrush.CreateSurface: transparent black with alpha = 255 · mask + 0.5.</summary>
    public static Surface RoundBrushSurface(int diameter, float center, float edge, float hole)
    {
        float[] mask = PaintToolSession.RoundBrush(diameter, center, edge, hole);
        var surface = new Surface(diameter, diameter);
        for (int i = 0; i < mask.Length; i++) surface.Pixels[i] = new ColorBgra(0, 0, 0, (byte)(255f * mask[i] + 0.5f));
        return surface;
    }
}

internal sealed class SmudgeSession : PaintToolSession
{
    private readonly Dictionary<string, Surface> _natives = new();
    private readonly Random _random = new();

    private int _size = 30;
    private float _strength = 0.25f, _jitter, _quality = 1f;

    private int _brushWidth, _brushHeight;
    private float _spacing;
    private float[] _brush = Array.Empty<float>();
    private float[] _mask = Array.Empty<float>();
    private int _lastX, _lastY;
    private float _remainingSpace;

    public SmudgeSession(Surface source) : base(source) => ModeId = SmudgeEffect.SoftBrush;

    public override void Configure(EffectConfig config)
    {
        _size = Math.Max(1, config.GetInt("Width"));
        _strength = (float)config.GetDouble("Strength");
        _jitter = (float)config.GetDouble("Jitter");
        _quality = (float)config.GetDouble("Quality");
    }

    private Surface BrushSurface(int size)
    {
        string name = string.IsNullOrEmpty(ModeId) ? SmudgeEffect.SoftBrush : ModeId;
        if (!_natives.TryGetValue(name, out var native)) _natives[name] = native = BrushStore.Native(name);
        return BrushStore.ScaleToFit(native, size);
    }

    /// <summary>SmudgeRenderer.OnMouseDown.</summary>
    protected override RectI OnDown(int x, int y, bool alternate)
    {
        _lastX = x;
        _lastY = y;
        using var surface = BrushSurface(_size);
        _brushWidth = surface.Width;
        _brushHeight = surface.Height;
        float max = Math.Max(_brushWidth, _brushHeight);
        _spacing = max + _quality - max * _quality;
        int n = _brushWidth * _brushHeight;
        _brush = new float[n * 4];
        _mask = new float[n];
        float scale = (float)(Math.Pow(_strength, 0.25) / 255.0);
        for (int i = 0; i < n; i++) _mask[i] = surface.Pixels[i].A * scale;

        int left = x - _brushWidth / 2, top = y - _brushHeight / 2;
        var px = Working.Pixels;
        int k = 0;
        for (int j = 0; j < _brushHeight; j++)
        {
            int row = Math.Clamp(top + j, 0, Height - 1) * Width;
            for (int i = 0; i < _brushWidth; i++, k += 4)
            {
                var c = px[row + Math.Clamp(left + i, 0, Width - 1)];
                _brush[k] = c.B;
                _brush[k + 1] = c.G;
                _brush[k + 2] = c.R;
                _brush[k + 3] = c.A;
            }
        }
        return RectI.Empty;
    }

    /// <summary>SmudgeRenderer.OnMouseMove with the left button down.</summary>
    protected override RectI OnMove(int x, int y)
    {
        int jitter = (int)(_jitter * _size);
        float dx0 = _lastX - x, dy0 = _lastY - y;
        float distance = (float)Math.Sqrt(dx0 * dx0 + dy0 * dy0);
        var px = Working.Pixels;
        RectI dirty = RectI.Empty;
        float along;
        for (along = _remainingSpace; along < distance; along += _spacing)
        {
            float t = along / distance;
            float cx = _lastX + t * (x - _lastX);
            float cy = _lastY + t * (y - _lastY);
            if (jitter > 0)
            {
                cx += _random.Next(-jitter, jitter);
                cy += _random.Next(-jitter, jitter);
            }
            int left = (int)cx - _brushWidth / 2, top = (int)cy - _brushHeight / 2;
            int k = 0, m = 0;
            for (int i = top; i < top + _brushHeight; i++)
            {
                int row = Math.Clamp(i, 0, Height - 1) * Width;
                for (int j = left; j < left + _brushWidth; j++, k += 4, m++)
                {
                    int index = row + Math.Clamp(j, 0, Width - 1);
                    ColorBgra p = px[index];
                    int pb = p.B, pg = p.G, pr = p.R, pa = p.A;
                    float mask = _mask[m];
                    float inv = 1f - mask;
                    if (_brush[k + 3] == 0f)
                    {
                        _brush[k] = pb;
                        _brush[k + 1] = pg;
                        _brush[k + 2] = pr;
                    }
                    else if (pa == 0)
                    {
                        pb = (byte)_brush[k];
                        pg = (byte)_brush[k + 1];
                        pr = (byte)_brush[k + 2];
                    }
                    _brush[k] = _brush[k] * mask + pb * inv;
                    pb = (byte)(_brush[k] + 0.5f);
                    _brush[k + 1] = _brush[k + 1] * mask + pg * inv;
                    pg = (byte)(_brush[k + 1] + 0.5f);
                    _brush[k + 2] = _brush[k + 2] * mask + pr * inv;
                    pr = (byte)(_brush[k + 2] + 0.5f);
                    _brush[k + 3] = _brush[k + 3] * mask + pa * inv;
                    pa = (byte)(_brush[k + 3] + 0.5f);
                    px[index] = new ColorBgra((byte)pb, (byte)pg, (byte)pr, (byte)pa);
                }
            }
            int x0 = Math.Clamp(left, 0, Width - 1), x1 = Math.Clamp(left + _brushWidth - 1, 0, Width - 1);
            int y0 = Math.Clamp(top, 0, Height - 1), y1 = Math.Clamp(top + _brushHeight - 1, 0, Height - 1);
            dirty = dirty.Union(RectI.FromLtrb(x0, y0, x1 + 1, y1 + 1));
        }
        _remainingSpace = along - distance;
        _lastX = x;
        _lastY = y;
        return dirty;
    }

    public override void Dispose()
    {
        foreach (var surface in _natives.Values) surface.Dispose();
        _natives.Clear();
        base.Dispose();
    }
}
