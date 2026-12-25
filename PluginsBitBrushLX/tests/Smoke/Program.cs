using BitBrush.Core;
using BitBrush.Imaging;
using BitBrush.Plugins;

string directory = args.Length > 0
    ? args[0]
    : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "dist"));

Console.WriteLine($"plugin directory : {directory}");
if (!Directory.Exists(directory))
{
    Console.Error.WriteLine("Plugin directory does not exist. Build the plugins first.");
    return 2;
}

var loader = new PluginLoader();
PluginLoadResult result = loader.LoadFromDirectories(new[] { directory });

Console.WriteLine($"plugins          : {result.Plugins.Count}");
Console.WriteLine($"errors           : {result.Errors.Count}");
foreach (PluginLoadError error in result.Errors)
{
    Console.Error.WriteLine($"  ERROR {Path.GetFileName(error.Path)}: {error.Message}");
}

var effects = new List<IEffect>();
var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
foreach (IBitBrushPlugin plugin in result.Plugins)
{
    if (plugin is not IEffectPlugin effectPlugin) continue;
    foreach (IEffect effect in effectPlugin.CreateEffects())
    {
        effects.Add(effect);
        if (!ids.Add(effect.Id)) Console.Error.WriteLine($"  DUPLICATE ID: {effect.Id}");
    }
}

Console.WriteLine($"effects          : {effects.Count}");

using Surface source = CreatePattern(64, 48);
int failures = 0;

foreach (IEffect effect in effects)
{
    EffectConfig defaults = new(effect.Properties);
    int changed = RenderAndCount(effect, source, defaults, "defaults", ref failures);

    foreach (EffectProperty property in effect.Properties)
    {
        foreach (object value in CandidateValues(property))
        {
            EffectConfig config = new(effect.Properties);
            config[property.Name] = value;
            RenderAndCount(effect, source, config, $"{property.Name}={Format(value)}", ref failures, verbose: false);
        }
    }

    Console.WriteLine($"  {effect.Id,-48} props={effect.Properties.Count,2} changed={changed,5}/{source.PixelCount}");
}

failures += CheckAlignment(effects);
failures += CheckSelectionAlignment(effects);
failures += CheckSemantics(effects);
failures += CheckBoltBait(effects);
failures += CheckDpy(effects);
failures += CheckText(effects);

if (result.Errors.Count > 0) failures += result.Errors.Count;
if (effects.Count == 0) failures++;

Console.WriteLine(failures == 0 ? "RESULT: PASS" : $"RESULT: FAIL ({failures})");
return failures == 0 ? 0 : 1;

static Surface CreatePattern(int width, int height)
{
    var surface = new Surface(width, height);
    for (int y = 0; y < height; y++)
    {
        for (int x = 0; x < width; x++)
        {
            byte alpha = (byte)(x > 12 && x < 50 && y > 8 && y < 40 ? 0 : 255);
            surface[x, y] = new ColorBgra((byte)(x * 4), (byte)(y * 5), (byte)((x + y) * 3), alpha);
        }
    }
    return surface;
}

static int RenderAndCount(IEffect effect, Surface source, EffectConfig config, string label, ref int failures, bool verbose = true)
{
    try
    {
        using Surface rendered = EffectRenderer.Render(effect, source, config);
        if (rendered.Width != source.Width || rendered.Height != source.Height)
        {
            Console.Error.WriteLine($"  SIZE MISMATCH {effect.Id} ({label})");
            failures++;
            return 0;
        }

        int changed = 0;
        for (int i = 0; i < rendered.PixelCount; i++)
        {
            if (rendered.Pixels[i] != source.Pixels[i]) changed++;
        }

        if (verbose) return changed;
        return changed;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"  RENDER FAILED {effect.Id} ({label}): {ex.GetType().Name}: {ex.Message}");
        failures++;
        return 0;
    }
}

static IEnumerable<object> CandidateValues(EffectProperty property)
{
    switch (property.Type)
    {
        case EffectPropertyType.Int:
        case EffectPropertyType.Enum:
            yield return (int)property.Min;
            yield return (int)property.Max;
            break;
        case EffectPropertyType.Double:
        case EffectPropertyType.Angle:
            yield return property.Min;
            yield return property.Max;
            break;
        case EffectPropertyType.Bool:
            yield return true;
            yield return false;
            break;
        case EffectPropertyType.Color:
            yield return ColorBgra.Transparent;
            yield return ColorBgra.Black;
            yield return ColorBgra.White;
            break;
        case EffectPropertyType.Point:
            yield return new PointD(0, 0);
            break;
        case EffectPropertyType.String:
            yield return string.Empty;
            break;
    }
}

static string Format(object value) => value is ColorBgra c ? c.ToString() : Convert.ToString(value) ?? "null";

static ColorBgra[] ReferenceAverageBlur(Surface source, int radius)
{
    byte[] circle = ReferenceCircle(radius);
    int count = 0;
    foreach (byte b in circle) count += b;
    count = count * 4 + 1;

    var result = new ColorBgra[source.PixelCount];
    for (int y = 0; y < source.Height; y++)
    {
        for (int x = 0; x < source.Width; x++)
        {
            double b = 0, g = 0, r = 0, a = 0;
            for (int dy = -radius; dy <= radius; dy++)
            {
                int sy = Math.Clamp(y + dy, 0, source.Height - 1);
                ColorBgra center = source[x, sy];
                b += center.B; g += center.G; r += center.R; a += center.A;
                int halfWidth = circle[Math.Abs(dy)];
                for (int step = 1; step <= halfWidth; step++)
                {
                    ColorBgra left = source[Math.Max(x - step, 0), sy];
                    ColorBgra right = source[Math.Min(x + step, source.Width - 1), sy];
                    b += left.B + right.B;
                    g += left.G + right.G;
                    r += left.R + right.R;
                    a += left.A + right.A;
                }
            }
            result[y * source.Width + x] = new ColorBgra(
                (byte)Math.Clamp(Math.Round(b / count), 0, 255),
                (byte)Math.Clamp(Math.Round(g / count), 0, 255),
                (byte)Math.Clamp(Math.Round(r / count), 0, 255),
                (byte)Math.Clamp(Math.Round(a / count), 0, 255));
        }
    }
    return result;
}

static byte[] ReferenceCircle(int radius)
{
    var result = new byte[radius + 1];
    result[0] = (byte)radius;
    if (radius <= 1) return result;
    int x = 0, y = radius, decision = (5 - radius * 4) / 4;
    do
    {
        x++;
        if (decision >= 0) { y--; decision -= 2 * y; }
        decision += 2 * x + 1;
        result[x] = (byte)y;
        result[y] = (byte)x;
    }
    while (x < y);
    return result;
}

static int CheckAlignment(List<IEffect> effects)
{
    int failures = 0;
    using var surface = new Surface(32, 24);
    for (int y = 7; y < 13; y++)
    {
        for (int x = 5; x < 15; x++)
        {
            surface[x, y] = new ColorBgra(10, 20, 30, 255);
        }
    }

    var expectations = new (string Id, int MinX, int MinY, int MaxX, int MaxY)[]
    {
        ("pluginsbitbrushlx.objectalign.top", 5, 0, 15, 6),
        ("pluginsbitbrushlx.objectalign.bottom", 5, 18, 15, 24),
        ("pluginsbitbrushlx.objectalign.left", 0, 7, 10, 13),
        ("pluginsbitbrushlx.objectalign.right", 22, 7, 32, 13),
        ("pluginsbitbrushlx.objectalign.centerhorizontal", 11, 7, 21, 13),
        ("pluginsbitbrushlx.objectalign.centervertical", 5, 9, 15, 15),
        ("pluginsbitbrushlx.objectalign.centerboth", 11, 9, 21, 15),
    };

    foreach (var expectation in expectations)
    {
        IEffect? effect = effects.FirstOrDefault(e => e.Id == expectation.Id);
        if (effect is null)
        {
            Console.Error.WriteLine($"  MISSING ALIGN EFFECT {expectation.Id}");
            failures++;
            continue;
        }

        using Surface rendered = EffectRenderer.Render(effect, surface, new EffectConfig(effect.Properties));
        RectI? bounds = AlphaBounds(rendered);
        if (bounds is not { } box ||
            box.X != expectation.MinX || box.Y != expectation.MinY ||
            box.Right != expectation.MaxX || box.Bottom != expectation.MaxY)
        {
            Console.Error.WriteLine($"  ALIGN FAILED {effect.Id}: got {bounds}, expected ({expectation.MinX},{expectation.MinY})-({expectation.MaxX},{expectation.MaxY})");
            failures++;
        }
    }

    Console.WriteLine(failures == 0 ? "alignment        : PASS" : "alignment        : FAIL");
    return failures;
}

/// <summary>
/// Object Align with an active selection, rendered exactly as BitBrushLX does it (ROI = selection bounds,
/// then blended through the selection mask). Object A inside the selection must move to the selection edges;
/// object B outside the selection must not move or be copied in.
/// </summary>
static int CheckSelectionAlignment(List<IEffect> effects)
{
    int failures = 0;
    const int W = 20, H = 10;
    var red = new ColorBgra(0, 0, 255, 255);
    var blue = new ColorBgra(255, 0, 0, 255);
    using var surface = new Surface(W, H);
    for (int y = 3; y < 5; y++) for (int x = 3; x < 6; x++) surface[x, y] = red;    // A: (3,3) 3x2, inside
    for (int y = 1; y < 3; y++) for (int x = 15; x < 18; x++) surface[x, y] = blue; // B: (15,1) 3x2, outside
    var selection = new RectI(2, 2, 10, 7);
    var mask = SelectionMask.FromRectangle(W, H, selection, SelectionRenderingQuality.Aliased);

    var expectations = new (string Id, int MinX, int MinY, int MaxX, int MaxY)[]
    {
        ("pluginsbitbrushlx.objectalign.top", 3, 2, 6, 4),
        ("pluginsbitbrushlx.objectalign.bottom", 3, 7, 6, 9),
        ("pluginsbitbrushlx.objectalign.left", 2, 3, 5, 5),
        ("pluginsbitbrushlx.objectalign.right", 9, 3, 12, 5),
        ("pluginsbitbrushlx.objectalign.centerhorizontal", 5, 3, 8, 5),
        ("pluginsbitbrushlx.objectalign.centervertical", 3, 4, 6, 6),
        ("pluginsbitbrushlx.objectalign.centerboth", 5, 4, 8, 6),
    };

    foreach (var expectation in expectations)
    {
        IEffect? effect = effects.FirstOrDefault(e => e.Id == expectation.Id);
        if (effect is null)
        {
            Console.Error.WriteLine($"  MISSING ALIGN EFFECT {expectation.Id}");
            failures++;
            continue;
        }

        using Surface layer = surface.Clone();
        using (Surface rendered = EffectRenderer.Render(effect, surface, new EffectConfig(effect.Properties), mask.GetBounds()))
        {
            EffectRenderer.ApplyMasked(layer, rendered, mask);
        }

        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, redCount = 0;
        bool bIntact = true;
        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                ColorBgra c = layer[x, y];
                if (c == red)
                {
                    redCount++;
                    minX = Math.Min(minX, x); minY = Math.Min(minY, y);
                    maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
                }
                bool isB = x >= 15 && x < 18 && y >= 1 && y < 3;
                if ((c == blue) != isB) bIntact = false;
            }
        }

        if (redCount != 6 || minX != expectation.MinX || minY != expectation.MinY ||
            maxX + 1 != expectation.MaxX || maxY + 1 != expectation.MaxY || !bIntact)
        {
            Console.Error.WriteLine($"  SELECTION ALIGN FAILED {effect.Id}: object ({minX},{minY})-({maxX + 1},{maxY + 1}) x{redCount}, " +
                $"expected ({expectation.MinX},{expectation.MinY})-({expectation.MaxX},{expectation.MaxY}); outside object intact={bIntact}");
            failures++;
        }
    }

    Console.WriteLine(failures == 0 ? "selection align  : PASS" : "selection align  : FAIL");
    return failures;
}

static RectI? AlphaBounds(Surface surface)
{
    int minX = surface.Width, minY = surface.Height, maxX = -1, maxY = -1;
    for (int y = 0; y < surface.Height; y++)
    {
        for (int x = 0; x < surface.Width; x++)
        {
            if (surface[x, y].A == 0) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
    }
    return maxX < minX ? null : new RectI(minX, minY, maxX - minX + 1, maxY - minY + 1);
}

static int CheckSemantics(List<IEffect> effects)
{
    int failures = 0;
    var sourceColor = new ColorBgra(1, 2, 3, 255);

    // Gridlines: spacing 2 draws black lines on even coordinates and copies everything else.
    if (Find(effects, "pluginsbitbrushlx.grid.gridlines") is { } grid)
    {
        using var source = new Surface(8, 8, sourceColor);
        var config = new EffectConfig(grid.Properties);
        config["HorizontalSpacing"] = 2;
        config["VerticalSpacing"] = 2;
        config["Color"] = ColorBgra.Black;
        using Surface rendered = EffectRenderer.Render(grid, source, config);
        Expect(rendered[0, 0] == ColorBgra.Black, "grid line pixel", ref failures);
        Expect(rendered[1, 1] == sourceColor, "grid non-line pixel", ref failures);
        Expect(rendered[4, 6] == ColorBgra.Black, "grid line spacing", ref failures);
    }

    // Gradient: the top-left corner is exactly the top-left colour.
    if (Find(effects, "pluginsbitbrushlx.gradient.fourcorner") is { } gradient)
    {
        using var source = new Surface(16, 16, sourceColor);
        var config = new EffectConfig(gradient.Properties);
        config["TopLeft"] = new ColorBgra(0, 0, 255, 255);
        config["TopRight"] = new ColorBgra(0, 255, 0, 255);
        config["BottomLeft"] = new ColorBgra(255, 0, 0, 255);
        config["BottomRight"] = new ColorBgra(0, 255, 255, 255);
        config["Dithering"] = false;
        using Surface rendered = EffectRenderer.Render(gradient, source, config);
        Expect(rendered[0, 0] == new ColorBgra(0, 0, 255, 255), "gradient top-left corner", ref failures);
        Expect(rendered[15, 0].R > 0 || rendered[15, 0].G > 0, "gradient top-right corner", ref failures);
        Expect(rendered[0, 15].B > 0 || rendered[0, 15].G > 0, "gradient bottom-left corner", ref failures);
    }

    // Make Color Transparent: power 0 removes exactly the chosen background colour.
    if (Find(effects, "pluginsbitbrushlx.maketransparent.makecolor") is { } makeTransparent)
    {
        using var source = new Surface(4, 1);
        source[0, 0] = ColorBgra.White;
        source[1, 0] = new ColorBgra(0, 0, 255, 255);
        source[2, 0] = ColorBgra.Transparent;
        source[3, 0] = ColorBgra.Black;
        var config = new EffectConfig(makeTransparent.Properties);
        config["Color"] = ColorBgra.White;
        config["Power"] = 0.0;
        using Surface rendered = EffectRenderer.Render(makeTransparent, source, config);
        Expect(rendered[0, 0].A == 0, "make transparent background", ref failures);
        Expect(rendered[1, 0] == source[1, 0], "make transparent keeps red", ref failures);
        Expect(rendered[3, 0] == source[3, 0], "make transparent keeps black", ref failures);
    }

    // Grayscale on Colored Paper (white paper): luminance is replicated into all channels.
    if (Find(effects, "pluginsbitbrushlx.monochromes.light") is { } light)
    {
        using var source = new Surface(1, 1, new ColorBgra(0, 0, 255, 255));
        var config = new EffectConfig(light.Properties);
        config["Color"] = ColorBgra.White;
        using Surface rendered = EffectRenderer.Render(light, source, config);
        int expected = (int)Math.Round(0.299 * 255);
        Expect(Math.Abs(rendered[0, 0].B - expected) <= 1 && rendered[0, 0].R == rendered[0, 0].B, "monochrome light luminance", ref failures);
        Expect(rendered[0, 0].A == 255, "monochrome light keeps alpha", ref failures);
    }

    // Color Accent: the accent hue survives, other hues become neutral grey.
    if (Find(effects, "pluginsbitbrushlx.coloraccent.accent") is { } accent)
    {
        using var source = new Surface(2, 1);
        source[0, 0] = new ColorBgra(0, 0, 255, 255);
        source[1, 0] = new ColorBgra(0, 255, 0, 255);
        var config = new EffectConfig(accent.Properties);
        config["Color"] = new ColorBgra(0, 0, 255, 255);
        config["Tolerance"] = 1.0;
        using Surface rendered = EffectRenderer.Render(accent, source, config);
        Expect(rendered[0, 0].R > rendered[0, 0].G, "accent keeps red hue", ref failures);
        Expect(rendered[1, 0].R == rendered[1, 0].G && rendered[1, 0].G == rendered[1, 0].B, "accent greys green", ref failures);
    }

    // Fade Edge: centre untouched, corner alpha scaled by (1/(width+1))^power.
    if (Find(effects, "pluginsbitbrushlx.fadeedge.fade") is { } fade)
    {
        using var source = new Surface(16, 16, new ColorBgra(10, 20, 30, 255));
        var config = new EffectConfig(fade.Properties);
        config["Shape"] = 0;
        config["Width"] = 4;
        config["Power"] = 1.0;
        using Surface rendered = EffectRenderer.Render(fade, source, config);
        Expect(rendered[8, 8] == source[8, 8], "fade edge centre", ref failures);
        Expect(rendered[0, 0].A == 51, "fade edge corner alpha", ref failures);
        Expect(rendered[0, 0].B == 10 && rendered[0, 0].R == 30, "fade edge keeps colour", ref failures);
    }

    // Average Blur: a uniform surface is unchanged.
    if (Find(effects, "pluginsbitbrushlx.blurs.average") is { } average)
    {
        var uniform = new ColorBgra(10, 20, 30, 200);
        using var source = new Surface(12, 12, uniform);
        var config = new EffectConfig(average.Properties);
        config["Radius"] = 4;
        using Surface rendered = EffectRenderer.Render(average, source, config);
        Expect(rendered[6, 6] == uniform, "average blur uniform", ref failures);
    }

    // Average Blur: compare against a literal transcription of Transforms.AverageBlur,
    // including its duplicated samples at the image border.
    if (Find(effects, "pluginsbitbrushlx.blurs.average") is { } averageReference)
    {
        using var source = new Surface(6, 5);
        for (int y = 0; y < source.Height; y++)
        {
            for (int x = 0; x < source.Width; x++)
            {
                source[x, y] = new ColorBgra((byte)(x * 37 + y * 11), (byte)(x * 13 + y * 51), (byte)(x * 29 + y * 7), (byte)(200 + ((x + y) % 50)));
            }
        }

        const int radius = 2;
        var config = new EffectConfig(averageReference.Properties);
        config["Radius"] = radius;
        using Surface rendered = EffectRenderer.Render(averageReference, source, config);
        ColorBgra[] expected = ReferenceAverageBlur(source, radius);
        bool ok = true;
        for (int i = 0; i < rendered.PixelCount; i++)
        {
            ColorBgra a = rendered.Pixels[i];
            ColorBgra b = expected[i];
            if (Math.Abs(a.B - b.B) > 1 || Math.Abs(a.G - b.G) > 1 || Math.Abs(a.R - b.R) > 1 || Math.Abs(a.A - b.A) > 1)
            {
                ok = false;
                break;
            }
        }
        Expect(ok, "average blur matches original border weighting", ref failures);
    }

    // Drop Shadow: with blur and widening disabled, the opaque source pixel becomes the shadow.
    if (Find(effects, "pluginsbitbrushlx.dropshadow.drop") is { } shadow)
    {
        using var source = new Surface(5, 5);
        source[2, 2] = new ColorBgra(255, 255, 255, 255);
        var config = new EffectConfig(shadow.Properties);
        config["Offset"] = new PointD(0, 0);
        config["WideningRadius"] = 0;
        config["BlurRadius"] = 0;
        config["ShadowColor"] = ColorBgra.Black;
        config["KeepOriginal"] = false;
        using Surface rendered = EffectRenderer.Render(shadow, source, config);
        Expect(rendered[2, 2] == ColorBgra.Black, "drop shadow solid pixel", ref failures);
        Expect(rendered[0, 0].A == 0, "drop shadow transparent outside", ref failures);
    }

    Console.WriteLine(failures == 0 ? "semantics        : PASS" : "semantics        : FAIL");
    return failures;
}

static int CheckBoltBait(List<IEffect> effects)
{
    int failures = 0;
    const string prefix = "pluginsbitbrushlx.boltbait.";
    int count = effects.Count(e => e.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    Expect(count == 48, $"BoltBait pack exposes 48 effects (found {count})", ref failures);

    // Shapes: every embedded BoltBait shape is listed, and a filled shape covers the centre and leaves the corners alone.
    if (Find(effects, prefix + "shapes") is { } shapes)
    {
        var shapeProperty = shapes.Properties.FirstOrDefault(p => p.Name == "Shape");
        int shapeCount = shapeProperty?.Choices?.Length ?? 0;
        Expect(shapeCount == 61, $"BoltBait shapes lists 61 shapes (found {shapeCount})", ref failures);
        for (int s = 0; s < shapeCount; s++)
        {
            using var source = new Surface(64, 64);
            var config = new EffectConfig(shapes.Properties);
            config["Shape"] = s;
            config["DrawMode"] = 0;
            config["OutlineColor"] = ColorBgra.Black;
            using Surface rendered = EffectRenderer.Render(shapes, source, config);
            int drawn = 0;
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) if (rendered[x, y].A > 0) drawn++;
            Expect(drawn > 0, $"BoltBait shape {s} draws an outline", ref failures);
        }
        var cube = shapeProperty?.Choices is { } choices ? Array.IndexOf(choices, "Cube") : -1;
        if (cube >= 0)
        {
            using var source = new Surface(40, 40);
            var config = new EffectConfig(shapes.Properties);
            config["Shape"] = cube;
            config["DrawMode"] = 1;
            config["FillColor"] = ColorBgra.Black;
            using Surface rendered = EffectRenderer.Render(shapes, source, config);
            Expect(rendered[20, 20] == ColorBgra.Black && rendered[0, 0].A == 0, "BoltBait filled cube", ref failures);
        }
    }

    // Flip Horizontal mirrors strictly inside the selection bounds, like the original.
    if (Find(effects, prefix + "flip.horizontal") is { } flip)
    {
        using var source = new Surface(4, 1);
        source[0, 0] = new ColorBgra(1, 1, 1, 255);
        source[1, 0] = new ColorBgra(2, 2, 2, 255);
        source[2, 0] = new ColorBgra(3, 3, 3, 255);
        source[3, 0] = new ColorBgra(4, 4, 4, 255);
        using Surface rendered = EffectRenderer.Render(flip, source, new EffectConfig(flip.Properties), new RectI(1, 0, 2, 1));
        Expect(rendered[1, 0] == source[2, 0] && rendered[2, 0] == source[1, 0], "BoltBait flip horizontal inside ROI", ref failures);
    }

    // Alpha to gray maps the alpha byte to a neutral gray.
    if (Find(effects, prefix + "alpha2gray") is { } alpha2gray)
    {
        using var source = new Surface(1, 1, new ColorBgra(10, 20, 30, 77));
        using Surface rendered = EffectRenderer.Render(alpha2gray, source, new EffectConfig(alpha2gray.Properties));
        Expect(rendered[0, 0] == new ColorBgra(77, 77, 77, 255), "BoltBait alpha to gray", ref failures);
    }

    // Gray to alpha maps white to transparent and black to opaque in the default mode.
    if (Find(effects, prefix + "gray2alpha") is { } gray2alpha)
    {
        using var source = new Surface(2, 1);
        source[0, 0] = ColorBgra.White;
        source[1, 0] = ColorBgra.Black;
        using Surface rendered = EffectRenderer.Render(gray2alpha, source, new EffectConfig(gray2alpha.Properties));
        Expect(rendered[0, 0].A == 0 && rendered[1, 0].A == 255, "BoltBait gray to alpha", ref failures);
    }

    // The grid style paints its lines and leaves the cell interior as the line colour only outside.
    if (Find(effects, prefix + "gridcheckerboard") is { } grid)
    {
        using var source = new Surface(8, 8, new ColorBgra(9, 9, 9, 255));
        var config = new EffectConfig(grid.Properties);
        config["Style"] = 0;
        config["Size"] = 4;
        config["LineWidth"] = 1;
        config["LineColor"] = ColorBgra.Black;
        config["SecondColorSource"] = 1;
        config["SecondColor"] = ColorBgra.White;
        using Surface rendered = EffectRenderer.Render(grid, source, config);
        Expect(rendered[0, 0] == ColorBgra.Black && rendered[1, 1] == ColorBgra.White, "BoltBait grid pattern", ref failures);
    }

    // Gaussian Blur+ on a uniform surface stays uniform.
    if (Find(effects, prefix + "gaussianblurplus") is { } blur)
    {
        var uniform = new ColorBgra(20, 30, 40, 255);
        using var source = new Surface(12, 12, uniform);
        var config = new EffectConfig(blur.Properties);
        config["Radius"] = 4;
        using Surface rendered = EffectRenderer.Render(blur, source, config);
        Expect(rendered[6, 6] == uniform, "BoltBait gaussian blur uniform", ref failures);
    }

    return failures;
}

static IEffect? Find(List<IEffect> effects, string id) => effects.FirstOrDefault(e => e.Id == id);

static void Expect(bool condition, string message, ref int failures)
{
    if (condition) return;
    Console.Error.WriteLine($"  SEMANTIC FAILED: {message}");
    failures++;
}

/// <summary>The effects that write on the picture: their text must fit, and wrap or shrink where it does not.</summary>
static int CheckText(List<IEffect> effects)
{
    int failures = 0;
    using var white = new Surface(400, 300, ColorBgra.White);
    Surface Run(string id, Action<EffectConfig> set)
    {
        var effect = Find(effects, "pluginsbitbrushlx.boltbait." + id)!;
        var config = new EffectConfig(effect.Properties);
        set(config);
        return EffectRenderer.Render(effect, white, config);
    }
    int Marked(Surface s, RectI area)
    {
        int n = 0;
        for (int y = area.Y; y < area.Bottom; y++)
            for (int x = area.X; x < area.Right; x++)
                if (s[x, y] != ColorBgra.White) n++;
        return n;
    }

    // Every chart keeps a clear margin, and the names below the bars are really there.
    for (int type = 0; type < 4; type++)
    {
        using var chart = Run("chart", c => { c["Type"] = type; c["FontSize"] = 16; c["Data"] = "Alpha:12; A label that is much too long for its bar:7; Gamma:0; Delta:3.5"; });
        int edge = Marked(chart, new RectI(0, 0, 400, 3)) + Marked(chart, new RectI(0, 297, 400, 3)) + Marked(chart, new RectI(0, 0, 3, 300)) + Marked(chart, new RectI(397, 0, 3, 300));
        Expect(edge == 0, $"chart type {type} stays inside the picture ({edge} pixels at the edge)", ref failures);
        if (type == 0) Expect(Marked(chart, new RectI(40, 270, 80, 25)) > 20, "bar chart names its bars", ref failures);
    }
    foreach (string data in new[] { "", "nonsense", "A:0; B:0", "A:NaN", "One:5" })
        for (int type = 0; type < 4; type++)
            using (Run("chart", c => { c["Type"] = type; c["Data"] = data; })) { }

    // Meme text wraps and shrinks; one word wider than the picture shrinks too.
    foreach (string text in new[] { "a rather long sentence that cannot possibly fit on one single line of this small picture", "Donaudampfschifffahrtsgesellschaft" })
    {
        using var meme = Run("mememaker", c => { c["TopText"] = text; c["BottomText"] = text; c["TopSize"] = 90; c["BottomSize"] = 90; c["Shadow"] = false; });
        Expect(Marked(meme, new RectI(0, 0, 3, 300)) + Marked(meme, new RectI(397, 0, 3, 300)) == 0, "meme text keeps to the picture", ref failures);
        Expect(Marked(meme, new RectI(0, 0, 400, 150)) > 500 && Marked(meme, new RectI(0, 150, 400, 150)) > 500, "meme draws both texts", ref failures);
    }

    // Letters are smooth now: a black text has gray edges.
    using (var fun = Run("textfactory", c => { c["Text"] = "Sög"; c["FontSize"] = 80; c["D3DDepth"] = 0; c["ShadowLength"] = 0; c["OutlineSize"] = 0; c["FillColor"] = ColorBgra.Black; c["MaintainBackground"] = true; }))
        Expect(fun.Pixels.Any(p => p.R is > 60 and < 200), "Text Fun Factory draws smooth letters", ref failures);
    return failures;
}

static int CheckDpy(List<IEffect> effects)
{
    int failures = 0;
    const string P = "pluginsbitbrushlx.dpy.";
    var dpy = effects.Where(e => e.Id.StartsWith(P, StringComparison.Ordinal)).ToList();
    Expect(dpy.Count == 16, $"dpy pack has 16 effects (found {dpy.Count})", ref failures);
    if (dpy.Count == 0) return failures;

    using var opaque = new Surface(80, 60);
    for (int y = 0; y < 60; y++)
        for (int x = 0; x < 80; x++)
            opaque[x, y] = new ColorBgra((byte)(x * 3), (byte)(y * 4), (byte)(x + y), 255);

    Surface Run(string id, Surface source, Action<EffectConfig>? set = null, RectI? roi = null)
    {
        var effect = Find(effects, P + id)!;
        var config = new EffectConfig(effect.Properties);
        set?.Invoke(config);
        return EffectRenderer.Render(effect, source, config, roi);
    }
    static bool Same(Surface a, Surface b) => a.Pixels.AsSpan().SequenceEqual(b.Pixels.AsSpan());

    // Alpha to 0 keeps the colour; Alpha to 255 brings the picture back exactly.
    using (var cleared = Run("alphato0", opaque))
    using (var restored = Run("alphato255", cleared))
    {
        Expect(cleared.Pixels.All(p => p.A == 0), "Alpha to 0 clears alpha", ref failures);
        Expect(Same(restored, opaque), "Alpha to 255 restores the colour kept by Alpha to 0", ref failures);
    }

    // 1px Expansion grows a square by one pixel on every side and leaves opaque pixels alone.
    using (var dot = new Surface(20, 20))
    {
        for (int y = 8; y < 12; y++) for (int x = 8; x < 12; x++) dot[x, y] = new ColorBgra(10, 20, 30, 255);
        using var grown = Run("pxexpansion", dot);
        Expect(AlphaBounds(grown) == new RectI(7, 7, 6, 6), $"1px Expansion grows 4x4 to 6x6 (got {AlphaBounds(grown)})", ref failures);
        Expect(grown[8, 8] == dot[8, 8] && grown[7, 10] == dot[8, 10], "1px Expansion keeps opaque pixels and copies edge colours", ref failures);
        using var full = Run("pxexpansion", opaque);
        Expect(Same(full, opaque), "1px Expansion leaves a fully opaque image unchanged", ref failures);
    }

    // Neutral settings change nothing.
    using (var balanced = Run("colorbalance", opaque)) Expect(Same(balanced, opaque), "Color Balance+ at zero is identity", ref failures);
    using (var turned = Run("rotatezoom", opaque, c => c["Resampling"] = 2)) Expect(Same(turned, opaque), "Rotate / Zoom+ at 0° and 1x is identity", ref failures);
    using (var bicubic = Run("rotatezoom", opaque))
    {
        int maxDiff = 0;
        for (int i = 0; i < opaque.PixelCount; i++)
            maxDiff = Math.Max(maxDiff, Math.Abs(bicubic.Pixels[i].R - opaque.Pixels[i].R) + Math.Abs(bicubic.Pixels[i].G - opaque.Pixels[i].G));
        Expect(maxDiff <= 2, $"Rotate / Zoom+ bicubic at 0° and 1x is (near) identity (max diff {maxDiff})", ref failures);
    }

    // Linked perspective equals the same ratio typed twice.
    using (var linked = Run("perspective", opaque, c => { c["Ratio1"] = 0.5; c["Ratio2"] = 3.0; c["Linked"] = true; }))
    using (var typed = Run("perspective", opaque, c => { c["Ratio1"] = 0.5; c["Ratio2"] = 0.5; }))
        Expect(Same(linked, typed), "Perspective: linked ratio 2 follows ratio 1", ref failures);

    // Resampling never darkens edges with the colour of transparent pixels.
    using (var island = new Surface(40, 40))
    {
        for (int y = 0; y < 40; y++) for (int x = 0; x < 40; x++)
            island[x, y] = x >= 10 && x < 30 && y >= 10 && y < 30 ? new ColorBgra(255, 255, 255, 255) : new ColorBgra(0, 0, 0, 0);
        using var rotated = Run("rotatezoom", island, c => c["Angle"] = 30.0);
        Expect(rotated.Pixels.Where(p => p.A > 0).All(p => p.R > 250 && p.G > 250 && p.B > 250),
            "Rotate / Zoom+ keeps white edges white over transparency", ref failures);
    }

    // Every text effect draws its default text, and inside a selection it stays inside it.
    using (var blank = new Surface(400, 300))
    {
        foreach (var effect in dpy.Where(e => e.Category == "Text"))
        {
            var config = new EffectConfig(effect.Properties);
            if (config.TryGet("Radius", out _)) config["Radius"] = 80;
            if (config.TryGet("Color", out _)) config["Color"] = ColorBgra.Black;
            if (config.TryGet("BorderColor", out _)) config["BorderColor"] = ColorBgra.Black;
            using var drawn = EffectRenderer.Render(effect, blank, config);
            int ink = drawn.Pixels.Count(p => p.A > 0);
            Expect(ink > 200, $"{effect.Name} draws its default text ({ink} px)", ref failures);

            var roi = new RectI(200, 150, 200, 150);
            using var boxed = EffectRenderer.Render(effect, blank, config, roi);
            var inkBounds = AlphaBounds(boxed);
            Expect(inkBounds is { } b && b.X >= roi.X && b.Y >= roi.Y, $"{effect.Name} places its text in the selection (ink {inkBounds})", ref failures);
        }
    }
    return failures;
}
