using BitBrush.Core;

namespace BitBrush.Imaging;

/// <summary>
/// Shipped effect catalogue. Categories are the Effects submenus (Artistic, Blurs, Color, Distort,
/// Noise, Object, Photo, Render, Stylize) plus Adjustments. Every effect name has exactly one entry here.
/// </summary>
public static class EffectRegistry
{
    private static readonly List<IEffect> _effects = new();
    private static readonly Dictionary<string, IEffect> _byId = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> _builtIn;

    static EffectRegistry()
    {
        Register(new InvertColorsEffect());
        Register(new InvertAlphaEffect());
        Register(new BlackAndWhiteEffect());
        Register(new SepiaEffect());
        Register(new ExposureEffect());
        Register(new BrightnessContrastEffect());
        Register(new HueSaturationEffect());
        Register(new PosterizeEffect());
        Register(new AutoLevelEffect());
        Register(new LevelsEffect());
        Register(new CurvesEffect());
        Register(new TemperatureAndTintEffect());
        Register(new HighlightsAndShadowsEffect());
        Register(new RedEyeRemoveEffect());
        Register(new GaussianBlurEffect());
        Register(new BokehBlurEffect());
        Register(new MotionBlurEffect());
        Register(new RadialBlurEffect());
        Register(new ZoomBlurEffect());
        Register(new UnfocusEffect());
        Register(new SquareBlurEffect());
        Register(new FragmentBlurEffect());
        Register(new MedianBlurEffect());
        Register(new MedianEffect());
        Register(new SketchBlurEffect());
        Register(new SurfaceBlurEffect());
        Register(new ReduceNoiseEffect());
        Register(new AddNoiseEffect());
        Register(new CloudsEffect());
        Register(new TurbulenceEffect());
        Register(new JuliaFractalEffect());
        Register(new MandelbrotFractalEffect());
        Register(new BulgeEffect());
        Register(new DentsEffect());
        Register(new TwistEffect());
        Register(new SpherizeEffect());
        Register(new PolarInversionEffect());
        Register(new TileReflectionEffect());
        Register(new WavesEffect());
        Register(new RotateZoomEffect());
        Register(new StraightenEffect());
        Register(new GlowEffect());
        Register(new DropShadowEffect());
        Register(new VignetteEffect());
        Register(new OutlineEffect());
        Register(new EdgeDetectEffect());
        Register(new EmbossEffect());
        Register(new ReliefEffect());
        Register(new SharpenEffect());
        Register(new MorphologyEffect());
        Register(new PixelateEffect());
        Register(new MosaicEffect());
        Register(new CrystalizeEffect());
        Register(new StainedGlassEffect());
        Register(new PointillismEffect());
        Register(new OilPaintingEffect());
        Register(new HalftoneEffect());
        Register(new OrderedDitherEffect());
        Register(new QuantizeEffect());
        Register(new InkSketchEffect());
        Register(new PencilSketchEffect());
        Register(new LinocutEffect());
        Register(new FrostedGlassEffect());
        Register(new SoftenPortraitEffect());
        Register(new VibranceEffect());
        Register(new ThresholdEffect());
        Register(new ChannelMixerEffect());
        Register(new HighPassEffect());
        Register(new ChromaticAberrationEffect());
        Register(new TiltShiftEffect());
        _builtIn = _byId.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<IEffect> All => _effects;
    public static IEnumerable<IEffect> Adjustments => _effects.Where(e => e.IsAdjustment);
    public static IEnumerable<IEffect> Effects => _effects.Where(e => !e.IsAdjustment);

    public static IEnumerable<string> Categories => _effects.Select(e => e.Category).Distinct().OrderBy(c => c, StringComparer.Ordinal);

    public static void Register(IEffect effect)
    {
        if (_byId.ContainsKey(effect.Id)) throw new InvalidOperationException($"Duplicate effect id: {effect.Id}");
        _effects.Add(effect);
        _byId[effect.Id] = effect;
    }

    /// <summary>Stop offering a plugin's effect. The built-in ones stay.</summary>
    public static bool Unregister(string id)
    {
        if (_builtIn.Contains(id) || !_byId.Remove(id, out var effect)) return false;
        return _effects.Remove(effect);
    }

    public static IEffect? Find(string id) => _byId.TryGetValue(id, out var effect) ? effect : null;

    public static IEffect? FindByName(string name) => _effects.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));

    public static EffectConfig CreateConfig(IEffect effect) => new(effect.Properties);
}

/// <summary>
/// Effect execution: allocates a destination surface, renders the requested region and supports cancellation
/// and progress. Callers blend the result through the selection mask.
/// </summary>
public static class EffectRenderer
{
    public static Surface Render(IEffect effect, Surface source, EffectConfig config, RectI? roi = null,
        CancellationToken cancellationToken = default, IProgress<double>? progress = null, EffectContext? context = null)
    {
        var destination = new Surface(source.Width, source.Height);
        var request = new EffectRenderRequest
        {
            Source = source,
            Destination = destination,
            Config = config,
            Roi = (roi ?? source.Bounds).Intersect(source.Bounds),
            CancellationToken = cancellationToken,
            Progress = progress,
            Context = context ?? EffectContext.Empty,
        };
        effect.Render(request);
        return destination;
    }

    /// <summary>
    /// The mask an effect's result is clipped to: the selection, or none for an effect that draws outside it
    /// (<see cref="IDrawsOutsideSelection"/>). Its bounds are also the region to render.
    /// </summary>
    public static SelectionMask? ClipFor(IEffect effect, SelectionMask? selection)
        => effect is IDrawsOutsideSelection || selection is null || selection.IsEmpty ? null : selection;

    /// <summary>Blend the effect result through a selection mask into a layer surface.</summary>
    public static void ApplyMasked(Surface target, Surface rendered, SelectionMask? mask)
    {
        if (mask is null || mask.IsEmpty)
        {
            target.CopyFrom(rendered);
            return;
        }
        var bounds = mask.GetBounds().Intersect(target.Bounds);
        for (int y = bounds.Y; y < bounds.Bottom; y++)
        {
            for (int x = bounds.X; x < bounds.Right; x++)
            {
                byte cov = mask[x, y];
                if (cov == 0) continue;
                if (cov == 255) { target[x, y] = rendered[x, y]; continue; }
                var c = rendered[x, y];
                target[x, y] = BlendOps.BlendWithCoverage(target[x, y], c, LayerBlendMode.Normal, 255, cov);
            }
        }
    }
}
