namespace BitBrush.Core;

/// <summary>
/// Layer blend modes.
/// </summary>
public enum LayerBlendMode
{
    Normal = 0,
    Multiply = 1,
    Additive = 2,
    ColorBurn = 3,
    ColorDodge = 4,
    Reflect = 5,
    Glow = 6,
    Overlay = 7,
    Difference = 8,
    Negation = 9,
    Lighten = 10,
    Darken = 11,
    Screen = 12,
    Xor = 13,
}

/// <summary>
/// Content composition mode.
/// </summary>
public enum ContentBlendMode
{
    Normal = 0,
    Multiply = 1,
    Additive = 2,
    ColorBurn = 3,
    ColorDodge = 4,
    Reflect = 5,
    Glow = 6,
    Overlay = 7,
    Difference = 8,
    Negation = 9,
    Lighten = 10,
    Darken = 11,
    Screen = 12,
    Xor = 13,
    Overwrite = 0x01000000,
}

public enum SelectionCombineMode
{
    Replace = 0,
    Union = 1,
    Exclude = 2,
    Intersect = 3,
    Xor = 4,
}

public enum ResamplingAlgorithm
{
    NearestNeighbor = 0,
    LinearLowQuality = 1,
    Bilinear = 1,
    Cubic = 2,
    Bicubic = 2,
    SuperSampling = 3,
    AdaptiveBestQuality = 3,
    Fant = 4,
    Linear = 5,
    AdaptiveFast = 6,
    AdaptiveBestPerformance = 6,
    Lanczos3 = 7,
    CubicSmooth = 8,
    AdaptiveHighQuality = 9,
}

public enum SelectionRenderingQuality
{
    Aliased = 1,
    HighQualityAntialiased = 4,
}

public enum MeasurementUnit
{
    Pixel = 1,
    Inch = 2,
    Centimeter = 3,
}

public enum FloodMode
{
    Local = 0,
    Global = 1,
}

public enum PixelSampleMode
{
    PointSample = 1,
    Average3x3 = 3,
    Average5x5 = 5,
    Average11x11 = 11,
    Average31x31 = 31,
    Average51x51 = 51,
}

public enum SelectionDrawMode
{
    Normal = 0,
    FixedRatio = 1,
    FixedSize = 2,
}

public enum ShapeDrawType
{
    Outline = 1,
    Interior = 2,
    Both = 3,
}

public enum ToolGammaMode
{
    Linear = 0,
    Companded = 1,
}

public enum BrushFillType
{
    Solid = 0,
    Hatch = 1,
    None = 2,
}

public enum GradientType
{
    LinearClamped = 0,
    LinearReflected = 1,
    LinearDiamond = 2,
    Radial = 3,
    Conical = 4,
    Spiral = 5,
    SpiralCounterClockwise = 6,
}

public enum GradientRepeatType
{
    NoRepeat = 0,
    RepeatWrapped = 1,
    RepeatReflected = 2,
}

public enum MoveToolInterpolationMode
{
    NearestNeighbor = 10000,
    NearestNeighborLinear = 10001,
    Linear = 10002,
    MultisampleLinear = 10003,
    Anisotropic = 10004,
    HighQualityCubic = 10005,
}

public enum RecolorToolSamplingMode
{
    Once = 0,
    SecondaryColor = 1,
}

public enum ToleranceAlphaMode
{
    Premultiplied = 1,
    Straight = 2,
}

public enum TextRenderingMode
{
    Smooth = 0,
    Sharp = 1,
    Classic = 2,
}

public static class BlendModeNames
{
    public static string DisplayName(this LayerBlendMode mode) => mode switch
    {
        LayerBlendMode.Normal => "Normal",
        LayerBlendMode.Multiply => "Multiply",
        LayerBlendMode.Additive => "Additive",
        LayerBlendMode.ColorBurn => "Color Burn",
        LayerBlendMode.ColorDodge => "Color Dodge",
        LayerBlendMode.Reflect => "Reflect",
        LayerBlendMode.Glow => "Glow",
        LayerBlendMode.Overlay => "Overlay",
        LayerBlendMode.Difference => "Difference",
        LayerBlendMode.Negation => "Negation",
        LayerBlendMode.Lighten => "Lighten",
        LayerBlendMode.Darken => "Darken",
        LayerBlendMode.Screen => "Screen",
        LayerBlendMode.Xor => "Xor",
        _ => mode.ToString(),
    };
}
