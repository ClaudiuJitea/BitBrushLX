using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.IO;
using Xunit;

namespace BitBrush.Imaging.Tests;

/// <summary>
/// Golden-image regression for every effect/adjustment. Golden PNGs are derived from the specified
/// formulas and committed under Golden/; tolerance is ±1 per channel (docs/FEATURES.md quality bar).
/// </summary>
public sealed class GoldenTests
{
    private static Surface MakeSource(int w = 24, int h = 18)
    {
        var surface = new Surface(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                surface[x, y] = new ColorBgra((byte)(x * 11 % 255), (byte)(y * 13 % 255), (byte)((x + y) * 7 % 255), (byte)(200 + ((x + y) % 56)));
        return surface;
    }

    private static string GoldenDirectory
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null)
            {
                var candidate = Path.Combine(dir.FullName, "tests", "BitBrush.Imaging.Tests", "Golden");
                if (Directory.Exists(candidate)) return candidate;
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Golden directory not found.");
        }
    }

    [Theory]
    [MemberData(nameof(EffectIds))]
    public void Effect_MatchesGoldenPng(string id)
    {
        var effect = EffectRegistry.Find(id)!;
        using var source = MakeSource();
        using var rendered = EffectRenderer.Render(effect, source, EffectRegistry.CreateConfig(effect));
        string path = Path.Combine(GoldenDirectory, id + ".png");
        Surface golden;
        using (var stream = File.OpenRead(path)) Assert.True(PngCodec.TryRead(stream, out golden));
        using var _ = golden;
        if (Environment.GetEnvironmentVariable("BITBRUSH_UPDATE_GOLDEN") == "1" && !Matches(golden, rendered))
        {
            // Deliberate algorithm changes regenerate only the references that really changed; review the new
            // PNGs before committing them.
            using var output = File.Create(path);
            PngCodec.Write(output, rendered);
            return;
        }
        Assert.Equal(golden.Width, rendered.Width);
        Assert.Equal(golden.Height, rendered.Height);
        for (int y = 0; y < golden.Height; y++)
        {
            for (int x = 0; x < golden.Width; x++)
            {
                var a = golden[x, y];
                var b = rendered[x, y];
                Assert.InRange(Math.Abs(a.B - b.B), 0, 1);
                Assert.InRange(Math.Abs(a.G - b.G), 0, 1);
                Assert.InRange(Math.Abs(a.R - b.R), 0, 1);
                Assert.InRange(Math.Abs(a.A - b.A), 0, 1);
            }
        }
    }

    private static bool Matches(Surface a, Surface b)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;
        for (int i = 0; i < a.Pixels.Length; i++)
        {
            var p = a.Pixels[i]; var q = b.Pixels[i];
            if (Math.Abs(p.B - q.B) > 1 || Math.Abs(p.G - q.G) > 1 || Math.Abs(p.R - q.R) > 1 || Math.Abs(p.A - q.A) > 1) return false;
        }
        return true;
    }

    public static IEnumerable<object[]> EffectIds() => EffectRegistry.All.Select(e => new object[] { e.Id });
}
