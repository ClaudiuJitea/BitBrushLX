using BitBrush.Imaging;

namespace BitBrush.App;

/// <summary>
/// Where every known effect sits in the Adjustments and Effects menus: grouped by what one wants to do, with the
/// extended "+" version of an effect right below the plain one. Effects not listed here (third-party plugins) keep
/// the category they declare.
/// </summary>
internal static class EffectMenuLayout
{
    /// <param name="Title">Submenu title; null puts the effects directly into the menu.</param>
    /// <param name="Ids">Effect ids in menu order; "-" is a separator.</param>
    public sealed record Group(string? Title, params string[] Ids);

    private const string Pack = "pluginsbitbrushlx.";

    /// <summary>Sections are divided by separators.</summary>
    public static readonly Group[][] Adjustments =
    {
        // Light
        new[] { new Group(null, "auto-level", "brightness-contrast", "exposure", "levels", "curves", "highlights-shadows") },
        // Color
        new[]
        {
            new Group(null, "hue-saturation", "vibrance", Pack + "boltbait.colorbalance", "temperature-tint", "channel-mixer"),
            new Group("Match and Map Colors", Pack + "colormatch", Pack + "coloraccent.accent", Pack + "gradientmapping"),
        },
        // Fewer colors
        new[]
        {
            new Group(null, "black-and-white", "sepia"),
            new Group("Monochrome", Pack + "monochromes.light", Pack + "monochromes.paint", Pack + "monochromes.recolor", Pack + "monochromes.cyanotype"),
            new Group("Duotone", Pack + "duotones.light", Pack + "duotones.ink", Pack + "duotones.recolor"),
        },
        new[]
        {
            new Group(null, "invert-colors", "posterize", "threshold", "red-eye"),
            new Group("Transparency", Pack + "boltbait.transparency", Pack + "maketransparent.makecolor", Pack + "dpy.blackandalpha", "invert-alpha"),
        },
        new[]
        {
            new Group("Extended Versions", Pack + "boltbait.combinedadjustments", "-", Pack + "curvesplus", Pack + "boltbait.huesatplus",
                Pack + "dpy.colorbalance", Pack + "boltbait.bandwplus"),
        },
    };

    public static readonly Group[][] Effects =
    {
        // Improving a photo
        new[]
        {
            new Group("Blur", "gaussian-blur", Pack + "boltbait.gaussianblurplus", "motion-blur", "radial-blur", "zoom-blur", "bokeh-blur", "tilt-shift", "unfocus",
                "-", "surface-blur", Pack + "blurs.smart", "median-blur", "median",
                "-", "square-blur", Pack + "blurs.average", "fragment-blur", "sketch-blur"),
            new Group("Sharpen and Repair", "sharpen", Pack + "boltbait.sharpenclassic", Pack + "boltbait.landscape", "high-pass",
                "-", "reduce-noise", Pack + "boltbait.removedust", "soften-portrait"),
            new Group("Photo", "glow", Pack + "boltbait.dream", Pack + "film", "vignette", Pack + "boltbait.vignetteplus", Pack + "fadeedge.fade", "chromatic-aberration", Pack + "boltbait.photoadjustments",
                "-", "straighten", Pack + "boltbait.levelhorizon", Pack + "boltbait.seamcarving.horizontal", Pack + "boltbait.seamcarving.vertical"),
        },
        // Changing its look
        new[]
        {
            new Group("Artistic", "oil-painting", Pack + "boltbait.oilpaintingplus", Pack + "boltbait.pastel", "pencil-sketch", "ink-sketch", "pointillism", "linocut", "halftone",
                "-", "stained-glass", "mosaic", "crystalize"),
            new Group("Stylize", "edge-detect", Pack + "boltbait.edgedetectclassic", "outline", "emboss", "relief", "morphology", "frosted-glass", "add-noise",
                "-", Pack + "dpy.metallize", Pack + "boltbait.complementarycolors"),
            new Group("Pixelate and Dither", "pixelate", Pack + "pixelateplus", Pack + "gradientblocks",
                "-", "quantize", "ordered-dither", Pack + "boltbait.floydsteinberg", Pack + "dpy.multithreshold"),
            new Group("Distort", "rotate-zoom", Pack + "dpy.rotatezoom", Pack + "dpy.perspective",
                "-", "bulge", "twist", "spherize", "waves", "dents", "polar-inversion", "tile-reflection", Pack + "jitter", Pack + "stitch.distort"),
            new Group("Paint-On Tools", Pack + "liquify", Pack + "smudge", Pack + "gridwarp", Pack + "twist", Pack + "splatter"),
        },
        // Working on cut-out objects and selections
        new[]
        {
            new Group("Object", "drop-shadow", Pack + "boltbait.dropshadowplus", Pack + "dropshadow.drop", Pack + "boltbait.innershadowobject", Pack + "trail",
                "-", Pack + "outlineobject", Pack + "boltbait.outlineobject", Pack + "boltbait.bevelobject", Pack + "boltbait.featherobject", Pack + "dpy.aasassistant", Pack + "dpy.pxexpansion"),
            new Group("Selection Edge", Pack + "boltbait.outlineselection", Pack + "boltbait.bevelselection", Pack + "boltbait.innershadowselection",
                Pack + "boltbait.featherselection", Pack + "boltbait.blurselection"),
            new Group("Align and Flip", Pack + "objectalign.centerboth", Pack + "objectalign.centerhorizontal", Pack + "objectalign.centervertical",
                "-", Pack + "objectalign.left", Pack + "objectalign.right", Pack + "objectalign.top", Pack + "objectalign.bottom",
                "-", Pack + "boltbait.flip.horizontal", Pack + "boltbait.flip.vertical"),
            new Group("Mask and Alpha", Pack + "boltbait.applymask", Pack + "boltbait.pastealpha", Pack + "boltbait.alpha2gray", Pack + "boltbait.gray2alpha",
                "-", Pack + "dpy.alphato0", Pack + "dpy.alphato255"),
        },
        // Making something new
        new[]
        {
            new Group("Render", "clouds", "turbulence", Pack + "boltbait.burninate", "mandelbrot-fractal", "julia-fractal",
                "-", Pack + "boltbait.shapes", Pack + "boltbait.polygonstars", Pack + "bordersnshapes", Pack + "boltbait.dimensions",
                "-", Pack + "boltbait.chart", Pack + "boltbait.calendar"),
            new Group("Fill and Pattern", Pack + "gradient.fourcorner", Pack + "boltbait.hsvgradients", Pack + "gradientbars", Pack + "gradientgrid",
                "-", Pack + "boltbait.gridcheckerboard", Pack + "grid.gridlines", Pack + "randomshapefill",
                "-", Pack + "boltbait.fill.clipboard", Pack + "boltbait.fill.file"),
            new Group("Text", Pack + "dpy.textplus", Pack + "dpy.circletext", Pack + "dpy.spiraltext", Pack + "dpy.wavetext", Pack + "dpy.rotatetext", Pack + "dpy.speechbubble",
                "-", Pack + "boltbait.textfactory", Pack + "boltbait.mememaker"),
        },
        new[] { new Group(null, Pack + "randomeffect") },
    };

    /// <summary>Menu labels for effects whose own name does not tell them apart from another entry, or not what they do.</summary>
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        [Pack + "dropshadow.drop"] = "Drop Shadow (widened)",
        [Pack + "boltbait.outlineobject"] = "Outline Object (simple)",
        [Pack + "gradient.fourcorner"] = "Four-Corner Gradient",
        [Pack + "boltbait.hsvgradients"] = "Color Gradient",
        [Pack + "twist"] = "Twist Brush",
        [Pack + "boltbait.innershadowselection"] = "Inner Shadow of Selection",
        [Pack + "boltbait.fill.clipboard"] = "Fill From Clipboard",
        [Pack + "boltbait.fill.file"] = "Fill From File",
        [Pack + "objectalign.centerboth"] = "Center in Image",
        [Pack + "objectalign.left"] = "Align Left",
        [Pack + "objectalign.right"] = "Align Right",
        [Pack + "objectalign.top"] = "Align Top",
        [Pack + "objectalign.bottom"] = "Align Bottom",
        [Pack + "boltbait.alpha2gray"] = "Alpha to Gray",
        [Pack + "boltbait.gray2alpha"] = "Gray to Alpha",
        [Pack + "dpy.alphato0"] = "Make Fully Transparent",
        [Pack + "dpy.alphato255"] = "Make Fully Opaque",
        [Pack + "dpy.aasassistant"] = "Smooth Edges (AA's Assistant)",
        [Pack + "dpy.pxexpansion"] = "Expand Edges by 1 px",
    };

    /// <summary>The menu text: "..." only where a dialog follows.</summary>
    public static string Label(IEffect effect)
        => (Labels.TryGetValue(effect.Id, out var label) ? label : effect.Name) + (effect.Properties.Count > 0 ? "..." : "");
}
