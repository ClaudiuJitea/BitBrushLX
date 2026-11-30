using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Running;
using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Tools;

namespace BitBrush.Bench;

public static class Program
{
    public static void Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--golden")
        {
            GenerateGoldens(args.Length > 1 ? args[1] : "tests/BitBrush.Imaging.Tests/Golden");
            return;
        }
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }

    private static void GenerateGoldens(string directory)
    {
        Directory.CreateDirectory(directory);
        var source = new Surface(24, 18);
        for (int y = 0; y < 18; y++)
            for (int x = 0; x < 24; x++)
                source[x, y] = new ColorBgra((byte)(x * 11 % 255), (byte)(y * 13 % 255), (byte)((x + y) * 7 % 255), (byte)(200 + ((x + y) % 56)));
        foreach (var effect in EffectRegistry.All)
        {
            using var rendered = EffectRenderer.Render(effect, source, EffectRegistry.CreateConfig(effect));
            using var stream = File.Create(Path.Combine(directory, effect.Id + ".png"));
            BitBrush.IO.PngCodec.Write(stream, rendered);
        }
        Console.WriteLine($"Wrote {EffectRegistry.All.Count} golden PNGs to {directory}");
    }
}

[MemoryDiagnoser]
public class CompositorBench
{
    private Document _document = null!;
    private Surface _target = null!;
    private readonly RectI _roi = new(0, 0, 1920, 1080);

    [GlobalSetup]
    public void Setup()
    {
        _document = new Document(1920, 1080);
        for (int i = 0; i < 9; i++)
        {
            var layer = new Layer(1920, 1080, $"Layer {i}", new ColorBgra((byte)(30 * i), 60, 90, 128))
            {
                BlendMode = (LayerBlendMode)(i % 14),
            };
            _document.AddLayer(layer);
        }
        _target = new Surface(1920, 1080);
    }

    [Benchmark]
    public void CompositeTenLayers() => Compositor.Composite(_document, _target, _roi);
}

[MemoryDiagnoser]
public class BrushBench
{
    private Surface _surface = null!;

    [GlobalSetup]
    public void Setup() => _surface = new Surface(4000, 3000, ColorBgra.White);

    [Benchmark]
    public void Stroke1000Dabs() => BrushEngine.Stroke(_surface, 0, 0, 1000, 1000, 32, 80, true, ColorBgra.Black, LayerBlendMode.Normal, 255, null);
}

[MemoryDiagnoser]
public class BlurBench
{
    private Surface _source = null!;
    private Surface _destination = null!;

    [GlobalSetup]
    public void Setup()
    {
        _source = new Surface(1920, 1080);
        var rng = new Random(1);
        for (int i = 0; i < _source.Pixels.Length; i++)
        {
            _source.Pixels[i] = new ColorBgra((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), 255);
        }
        _destination = new Surface(1920, 1080);
    }

    [Benchmark]
    public void GaussianRadius20() => EffectMath.GaussianBlur(_source, _destination, 20);
}

[MemoryDiagnoser]
public class SelectionBench
{
    private Surface _source = null!;

    [GlobalSetup]
    public void Setup() => _source = new Surface(1920, 1080, new ColorBgra(20, 40, 60, 255));

    [Benchmark]
    public void MagicWandLocal() => SelectionMask.FromFlood(_source, 100, 100, 50, FloodMode.Local);
}
