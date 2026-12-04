using BitBrush.Core;
using BitBrush.Imaging;
using Xunit;

namespace BitBrush.Imaging.Tests;

/// <summary>Levels and Curves after their Paint.NET-style rework: per-channel levels and point-based curves.</summary>
public sealed class LevelsCurvesTests
{
    private static IEffect Effect(string id) => EffectRegistry.All.First(e => e.Id == id);

    private static Surface Ramp()
    {
        var s = new Surface(256, 1);
        for (int i = 0; i < 256; i++) s[i, 0] = new ColorBgra((byte)i, (byte)(255 - i), (byte)i, 255);
        return s;
    }

    [Fact]
    public void Levels_AtDefaults_LeavesEveryLevelUnchanged()
    {
        using var src = Ramp();
        var effect = Effect("levels");
        using var dst = EffectRenderer.Render(effect, src, EffectRegistry.CreateConfig(effect));
        Assert.Equal(src.Pixels, dst.Pixels);
    }

    [Fact]
    public void Levels_ChangesOnlyTheChannelWhosePointsMoved()
    {
        using var src = Ramp();
        var effect = Effect("levels");
        var config = EffectRegistry.CreateConfig(effect);
        // Red input white at 128: red doubles (and clips); green and blue keep their values.
        config["InputWhite"] = LevelsEffect.WithChannel(ColorBgra.White, 0, 128);
        using var dst = EffectRenderer.Render(effect, src, config);
        Assert.Equal(128, dst[64, 0].R);
        Assert.Equal(255, dst[200, 0].R);
        for (int i = 0; i < 256; i++)
        {
            Assert.Equal(src[i, 0].G, dst[i, 0].G);
            Assert.Equal(src[i, 0].B, dst[i, 0].B);
        }
    }

    [Fact]
    public void Levels_GammaAboveOneBrightensMidtones()
    {
        Assert.True(LevelsEffect.Apply(128, 0, 255, 2.0, 0, 255) > 128);
        Assert.True(LevelsEffect.Apply(128, 0, 255, 0.5, 0, 255) < 128);
        Assert.Equal(0, LevelsEffect.Apply(0, 0, 255, 2.0, 0, 255));
        Assert.Equal(255, LevelsEffect.Apply(255, 0, 255, 2.0, 0, 255));
    }

    [Fact]
    public void Curves_RgbMode_MapsEachChannelThroughItsOwnCurve()
    {
        using var src = Ramp();
        var effect = Effect("curves");
        var config = EffectRegistry.CreateConfig(effect);
        var invert = new[] { new CurvePoint(0, 255), new CurvePoint(255, 0) };
        config["Curves"] = new EffectCurveSet(CurvesEffect.ModeRgb, CurveMath.Spline, 0, 0,
            new[] { invert, EffectCurveSet.Identity(), EffectCurveSet.Identity() });
        using var dst = EffectRenderer.Render(effect, src, config);
        for (int i = 0; i < 256; i++)
        {
            Assert.Equal(255 - src[i, 0].R, dst[i, 0].R);
            Assert.Equal(src[i, 0].G, dst[i, 0].G);
            Assert.Equal(src[i, 0].B, dst[i, 0].B);
        }
    }

    [Fact]
    public void Curves_LuminosityMode_ShiftsGreyLevelsByTheCurve()
    {
        var src = new Surface(1, 1, new ColorBgra(100, 100, 100, 255));
        var effect = Effect("curves");
        var config = EffectRegistry.CreateConfig(effect);
        config["Curves"] = new EffectCurveSet(CurvesEffect.ModeLuminosity, CurveMath.Spline, 0, 0,
            new[] { new[] { new CurvePoint(0, 0), new CurvePoint(100, 150), new CurvePoint(255, 255) } });
        using var dst = EffectRenderer.Render(effect, src, config);
        Assert.InRange(dst[0, 0].R, 148, 152);
        Assert.Equal(dst[0, 0].R, dst[0, 0].G);
        Assert.Equal(dst[0, 0].R, dst[0, 0].B);
    }
}
