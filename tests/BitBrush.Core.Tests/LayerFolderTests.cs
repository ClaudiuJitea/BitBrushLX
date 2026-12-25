using BitBrush.Core;
using Xunit;

namespace BitBrush.Core.Tests;

public class LayerFolderTests
{
    private static readonly ColorBgra Red = ColorBgra.FromArgb(255, 230, 20, 30);
    private static readonly ColorBgra Blue = ColorBgra.FromArgb(255, 20, 40, 220);

    private static Document Make(params string[] names)
    {
        var doc = new Document(8, 6);
        doc.Layers[0].Name = names[0];
        foreach (string name in names.Skip(1)) doc.AddLayer(new Layer(8, 6, name));
        return doc;
    }

    private static Layer Named(Document doc, string name) => doc.Layers.First(l => l.Name == name);

    /// <summary>The list as text, from bottom to top: "a F(b c) d".</summary>
    private static string Show(Document doc, LayerFolder? folder = null)
        => string.Join(' ', doc.ItemsIn(folder).Select(i => i is LayerFolder f ? $"{f.Name}({Show(doc, f)})" : i.Name));

    private static void AssertValid(Document doc)
    {
        foreach (var folder in doc.Folders)
        {
            var places = doc.Layers.Select((l, i) => (l, i)).Where(p => folder.Contains(p.l)).Select(p => p.i).ToList();
            Assert.True(places.Count > 0 && places[^1] - places[0] == places.Count - 1, $"\"{folder.Name}\" is in pieces: {string.Join(' ', places)}");
        }
        Assert.Contains(doc.ActiveLayer, doc.Layers);
        if (doc.ActiveFolder is { } active) Assert.True(active.Contains(doc.ActiveLayer));
    }

    // ---- Structure ----

    [Fact]
    public void Group_TakesThePlaceOfItsTopmostLayer_AndUngroupLeavesTheLayers()
    {
        using var doc = Make("a", "b", "c", "d", "e");
        var folder = doc.Group(new ILayerItem[] { Named(doc, "d"), Named(doc, "b") }, "F");
        Assert.Equal("a c F(b d) e", Show(doc));
        Assert.Same(folder, doc.ActiveItem);
        Assert.Equal("d", doc.ActiveLayer.Name); // a new layer would land above it, in the folder
        doc.Group(new ILayerItem[] { Named(doc, "b") }, "G");
        Assert.Equal("a c F(G(b) d) e", Show(doc));
        doc.Group(new ILayerItem[] { folder, Named(doc, "b"), Named(doc, "e") }, "H"); // b goes along with its folder
        Assert.Equal("a c H(F(G(b) d) e)", Show(doc));
        doc.Ungroup(folder);
        Assert.Equal("a c H(G(b) d e)", Show(doc));
        AssertValid(doc);
    }

    [Fact]
    public void AStepUpOrDown_GoesThroughOpenFolders_AndPastClosedOnes()
    {
        using var doc = Make("x", "a", "b", "c", "d");
        var folder = doc.Group(new ILayerItem[] { Named(doc, "b"), Named(doc, "c") }, "F");
        var item = Named(doc, "x");
        var seen = new List<string> { Show(doc) };
        while (doc.StepFrom(item, up: true) is { } step) { Assert.True(doc.MoveItems(new[] { item }, step.Slot, step.Folder)); seen.Add(Show(doc)); }
        Assert.Equal(new[] { "x a F(b c) d", "a x F(b c) d", "a F(x b c) d", "a F(b x c) d", "a F(b c x) d", "a F(b c) x d", "a F(b c) d x" }, seen);
        while (doc.StepFrom(item, up: false) is { } step)
        {
            seen.RemoveAt(seen.Count - 1);
            doc.MoveItems(new[] { item }, step.Slot, step.Folder);
            Assert.Equal(seen[^1], Show(doc));
        }
        Assert.Single(seen);

        folder.Expanded = false;
        doc.MoveItems(new[] { item }, 2, null);
        var over = doc.StepFrom(item, up: true)!.Value;
        doc.MoveItems(new[] { item }, over.Slot, over.Folder);
        Assert.Equal("a F(b c) x d", Show(doc));
        // A folder moves as a whole, and cannot go into itself.
        var down = doc.StepFrom(folder, up: false)!.Value;
        doc.MoveItems(new ILayerItem[] { folder }, down.Slot, down.Folder);
        Assert.Equal("F(b c) a x d", Show(doc));
        Assert.False(doc.MoveItems(new ILayerItem[] { folder }, 1, folder));
        Assert.Equal("F(b c) a x d", Show(doc));
    }

    [Fact]
    public void ANewLayer_JoinsTheFolderItIsPutIn()
    {
        using var doc = Make("a", "b", "c");
        var folder = doc.Group(new ILayerItem[] { Named(doc, "b") }, "F");
        doc.AddLayer(new Layer(8, 6, "n1"), doc.ActiveLayerIndex + 1);
        Assert.Equal("a F(b n1) c", Show(doc));
        doc.Group(new ILayerItem[] { Named(doc, "n1") }, "G");
        doc.ActiveFolder = folder; // its topmost layer is in G, the new one still goes to F itself
        doc.AddLayer(new Layer(8, 6, "n2"), doc.ActiveLayerIndex + 1);
        Assert.Equal("a F(b G(n1) n2) c", Show(doc));
        doc.AddLayer(new Layer(8, 6, "top"));
        doc.AddLayer(new Layer(8, 6, "bottom"), 0);
        Assert.Equal("bottom a F(b G(n1) n2) c top", Show(doc));
        doc.RemoveLayer(2);
        doc.RemoveLayer(2);
        Assert.Equal("bottom a F(n2) c top", Show(doc));
        doc.RemoveLayer(2);
        Assert.Empty(doc.Folders);
    }

    [Fact]
    public void DuplicatingAFolder_CopiesItWithTheFoldersInIt()
    {
        using var doc = Make("a", "b", "c");
        var inner = doc.Group(new ILayerItem[] { Named(doc, "b") }, "G");
        (inner.Opacity, inner.BlendMode) = (99, LayerBlendMode.Screen);
        var folder = doc.Group(new ILayerItem[] { inner, Named(doc, "c") }, "F");
        var copy = doc.DuplicateFolder(folder);
        Assert.Equal("a F(G(b) c) F copy(G(b) c)", Show(doc));
        Assert.Same(copy, doc.ActiveFolder);
        var innerCopy = (LayerFolder)doc.ItemsIn(copy)[0];
        Assert.NotSame(inner, innerCopy);
        Assert.Equal(((byte)99, (LayerBlendMode?)LayerBlendMode.Screen), (innerCopy.Opacity, innerCopy.BlendMode));
        using var snapshot = doc.Snapshot();
        Assert.Equal(Show(doc), Show(snapshot));
        Assert.Empty(snapshot.Folders.Intersect(doc.Folders));
        Assert.True(doc.RemoveItems(new[] { folder, copy }));
        Assert.Equal("a", Show(doc));
        Assert.False(doc.RemoveItems(new ILayerItem[] { doc.Layers[0] }));
    }

    [Fact]
    public void MergeDown_StaysWithinAFolder()
    {
        using var doc = Make("a", "b", "c", "d");
        doc.Group(new ILayerItem[] { Named(doc, "b"), Named(doc, "c") }, "F");
        doc.ActiveLayerIndex = 1;
        Assert.Contains("lowest layer of its folder", doc.MergeDownProblem());
        Assert.Throws<InvalidOperationException>(doc.MergeDown);
        doc.ActiveLayerIndex = 3;
        Assert.Contains("Below is a folder", doc.MergeDownProblem());
        doc.ActiveLayerIndex = 2;
        doc.MergeDown();
        Assert.Equal("a F(b) d", Show(doc));
        doc.ActiveLayerIndex = 0;
        Assert.NotNull(doc.MergeDownProblem());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Folders_StayInOnePiece_WhateverIsMoved(int seed)
    {
        var random = new Random(seed);
        using var doc = Make("a", "b", "c", "d", "e", "f");
        for (int step = 0; step < 1500; step++)
        {
            var all = doc.Layers.Cast<ILayerItem>().Concat(doc.Folders).ToList();
            ILayerItem Any() => all[random.Next(all.Count)];
            int count = doc.LayerCount;
            int expected = count;
            switch (random.Next(12))
            {
                case 0: doc.Group(new[] { Any(), Any(), Any() }, "F" + step); break;
                case 1 when doc.Folders.Count > 0: doc.Ungroup(doc.Folders[random.Next(doc.Folders.Count)]); break;
                case 2 or 3 or 4:
                    var item = Any();
                    if (doc.StepFrom(item, random.Next(2) == 0) is { } to) Assert.True(doc.MoveItems(new[] { item }, to.Slot, to.Folder));
                    break;
                case 5: doc.MoveLayer(random.Next(count), random.Next(count)); break;
                case 6 when count < 12:
                    doc.ActiveItem = Any();
                    doc.AddLayer(new Layer(8, 6, "n" + step), doc.ActiveLayerIndex + 1);
                    expected++;
                    break;
                case 7 when count < 12: doc.AddLayer(new Layer(8, 6, "m" + step), random.Next(count + 1)); expected++; break;
                case 8 when count > 4: doc.RemoveLayer(random.Next(count)); expected--; break;
                case 9 when doc.Folders.Count > 0 && count < 12:
                    var folder = doc.Folders[random.Next(doc.Folders.Count)];
                    expected += doc.RangeOf(folder).Count;
                    doc.DuplicateFolder(folder);
                    break;
                case 10 when doc.Folders.Count > 0 && count > 6:
                    var merge = doc.Folders[random.Next(doc.Folders.Count)];
                    expected -= doc.RangeOf(merge).Count - 1;
                    doc.MergeFolder(merge);
                    break;
                default:
                    foreach (var f in doc.Folders) f.Expanded = random.Next(3) != 0;
                    doc.ActiveItem = Any();
                    break;
            }
            Assert.Equal(expected, doc.LayerCount);
            AssertValid(doc);
        }
    }

    // ---- Picture ----

    /// <summary>What the compositor should do, written as plainly as possible: whole pictures, one pixel at a time.</summary>
    private static ColorBgra[] Reference(Document doc, LayerFolder? folder, ColorBgra[] backdrop)
    {
        var result = (ColorBgra[])backdrop.Clone();
        var items = doc.ItemsIn(folder);
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var clipped = new List<Layer>();
            while (i + 1 < items.Count && items[i + 1] is Layer { Clipped: true } next) { if (next.Visible) clipped.Add(next); i++; } // hidden ones change nothing
            if (!item.Visible) continue;
            if (item is LayerFolder { BlendMode: null } through && clipped.Count == 0)
            {
                var inside = Reference(doc, through, result);
                for (int p = 0; p < result.Length; p++)
                {
                    double a = result[p].A * (255.0 - through.Opacity), b = inside[p].A * (double)through.Opacity;
                    if (inside[p] == result[p] || through.Opacity == 0) continue;
                    if (through.Opacity == 255) { result[p] = inside[p]; continue; }
                    byte Mix(byte x, byte y) => a + b < 128 ? (byte)0 : (byte)Math.Floor((x * a + y * b) / (a + b) + 0.5);
                    result[p] = new ColorBgra(Mix(result[p].B, inside[p].B), Mix(result[p].G, inside[p].G), Mix(result[p].R, inside[p].R), (byte)Math.Floor((a + b) / 255 + 0.5));
                }
                continue;
            }
            var own = item is Layer layer ? layer.Bake(withOpacity: false).Pixels : Reference(doc, (LayerFolder)item, new ColorBgra[result.Length]);
            foreach (var over in clipped)
            {
                var top = over.Bake(withOpacity: false).Pixels;
                for (int p = 0; p < own.Length; p++)
                    if (own[p].A != 0) own[p] = BlendOps.Blend(own[p].WithAlpha(255), top[p], over.BlendMode, over.Opacity).WithAlpha(own[p].A);
            }
            var mode = item is Layer l ? l.BlendMode : ((LayerFolder)item).BlendMode ?? LayerBlendMode.Normal;
            for (int p = 0; p < result.Length; p++) result[p] = BlendOps.Blend(result[p], own[p], mode, item.Opacity);
        }
        return result;
    }

    private static Document RandomDocument(Random random, int width, int height)
    {
        var doc = new Document(width, height);
        void Fill(Surface surface)
        {
            for (int i = 0; i < surface.Pixels.Length; i++)
            {
                byte a = random.Next(4) switch { 0 => 0, 1 => 255, _ => (byte)random.Next(256) };
                surface.Pixels[i] = ColorBgra.FromArgb(a, (byte)random.Next(256), (byte)random.Next(256), (byte)random.Next(256));
            }
        }
        int count = random.Next(2, 9);
        for (int i = 0; i < count; i++)
        {
            if (i > 0) doc.AddLayer(new Layer(width, height, "l" + i));
            var layer = doc.Layers[i];
            Fill(layer.Surface);
            (layer.Visible, layer.Opacity, layer.BlendMode, layer.Clipped) =
                (random.Next(6) != 0, random.Next(2) == 0 ? (byte)255 : (byte)random.Next(256), (LayerBlendMode)random.Next(14), random.Next(4) == 0);
            if (random.Next(4) == 0) Fill((layer.Mask = new Layer(width, height, "Mask")).Surface);
        }
        for (int i = random.Next(5); i > 0; i--)
        {
            var all = doc.Layers.Cast<ILayerItem>().Concat(doc.Folders).ToList();
            var folder = doc.Group(new[] { all[random.Next(all.Count)], all[random.Next(all.Count)] }, "F" + i);
            (folder.Visible, folder.Opacity, folder.BlendMode) =
                (random.Next(6) != 0, random.Next(2) == 0 ? (byte)255 : (byte)random.Next(256), random.Next(2) == 0 ? null : (LayerBlendMode)random.Next(14));
        }
        return doc;
    }

    [Fact]
    public void ThePicture_MatchesAPlainReference_ForAnyMixOfFoldersMasksAndClipping()
    {
        var random = new Random(7);
        for (int round = 0; round < 250; round++)
        {
            using var doc = RandomDocument(random, 19, 7);
            var expected = Reference(doc, null, new ColorBgra[19 * 7]);
            using var flat = doc.Flatten();
            for (int i = 0; i < expected.Length; i++)
                Assert.True(expected[i] == flat.Pixels[i] || (expected[i].A == 0 && flat.Pixels[i].A == 0), $"round {round}, pixel {i}, {Show(doc)}: {expected[i]} became {flat.Pixels[i]}");

            // The same for a part of the picture and for single pixels.
            using var part = new Surface(19, 7, Red);
            var region = new RectI(random.Next(10), random.Next(4), random.Next(1, 9), random.Next(1, 3));
            Compositor.Composite(doc, part, region);
            var plan = LayerPlan.Of(doc);
            for (int y = 0; y < 7; y++)
                for (int x = 0; x < 19; x++)
                {
                    bool within = x >= region.X && x < region.Right && y >= region.Y && y < region.Bottom;
                    Assert.Equal(within ? flat[x, y] : Red, part[x, y]);
                    Assert.Equal(flat[x, y], Compositor.PixelAt(plan, x, y, 19));
                }
        }
    }

    [Fact]
    public void ALargePicture_IsDrawnInBands_WithoutSeams()
    {
        using var doc = RandomDocument(new Random(3), 401, 203);
        using var flat = doc.Flatten();
        using var serial = new Surface(401, 203);
        Compositor.Composite(doc, serial);
        Assert.Equal(serial.Pixels, flat.Pixels);
    }

    [Fact]
    public void PuttingNeighborsInAFolder_DoesNotChangeThePicture()
    {
        var random = new Random(11);
        for (int round = 0; round < 60; round++)
        {
            using var doc = RandomDocument(random, 9, 5);
            foreach (var layer in doc.Layers) layer.Clipped = false;
            using var before = doc.Flatten();
            var items = doc.ItemsIn(null);
            int first = random.Next(items.Count);
            var folder = doc.Group(items.Skip(first).Take(random.Next(1, items.Count - first + 1)), "New");
            using (var grouped = doc.Flatten()) Assert.Equal(before.Pixels, grouped.Pixels);
            doc.Ungroup(folder);
            using (var again = doc.Flatten()) Assert.Equal(before.Pixels, again.Pixels);
        }
    }

    [Fact]
    public void AFolder_FadesAndHidesItsLayersTogether()
    {
        using var doc = Make("back", "red", "blue");
        Named(doc, "red").Surface.Fill(new RectI(0, 0, 4, 6), Red);
        Named(doc, "blue").Surface.Fill(new RectI(2, 0, 4, 6), Blue);
        var folder = doc.Group(new ILayerItem[] { Named(doc, "red"), Named(doc, "blue") }, "F");
        folder.Opacity = 128;
        foreach (LayerBlendMode? mode in new LayerBlendMode?[] { null, LayerBlendMode.Normal })
        {
            folder.BlendMode = mode;
            using var flat = doc.Flatten();
            // Where they overlap, red must not shine through the half transparent blue.
            Assert.InRange(flat[3, 1].R, 136, 139);
            Assert.InRange(flat[3, 1].B, 236, 239);
            Assert.Equal(flat[5, 1], flat[3, 1]);
            Assert.Equal(255, flat[3, 1].A);
        }
        using var merged = doc.Flatten();
        folder.Visible = false;
        Assert.False(Named(doc, "red").IsShown);
        using (var hidden = doc.Flatten()) Assert.All(hidden.Pixels, c => Assert.Equal(ColorBgra.White, c));
        folder.Visible = true;
        doc.MergeFolder(folder);
        Assert.Equal("back F", Show(doc));
        using (var after = doc.Flatten()) Assert.Equal(merged.Pixels, after.Pixels);
    }

    [Fact]
    public void AClippedLayer_ShowsOnlyOnTheOneBelow()
    {
        using var doc = Make("back", "base", "paint", "more");
        Named(doc, "base").Surface.Fill(new RectI(1, 1, 3, 3), Blue);
        foreach (string name in new[] { "paint", "more" }) Named(doc, name).Clipped = true;
        Named(doc, "paint").Surface.Fill(Named(doc, "paint").Surface.Bounds, Red);
        using (var flat = doc.Flatten()) Assert.Equal((Red, ColorBgra.White), (flat[2, 2], flat[6, 2]));
        Named(doc, "base").Visible = false;
        using (var flat = doc.Flatten()) Assert.Equal(ColorBgra.White, flat[2, 2]);
        Named(doc, "base").Visible = true;

        // A layer added in between belongs to the group too, or it would become what the others are clipped to.
        doc.ActiveItem = Named(doc, "base");
        doc.AddLayer(new Layer(8, 6, "new"), doc.ActiveLayerIndex + 1);
        Assert.True(Named(doc, "new").Clipped);
        using (var flat = doc.Flatten()) Assert.Equal((Red, ColorBgra.White), (flat[2, 2], flat[6, 2]));

        // Merged into its base it covers no more than before.
        doc.ActiveItem = Named(doc, "new");
        doc.MergeDown();
        doc.ActiveItem = Named(doc, "paint");
        doc.MergeDown();
        using (var flat = doc.Flatten()) Assert.Equal((Red, ColorBgra.White), (flat[2, 2], flat[6, 2]));
        Assert.Equal(0, Named(doc, "base").Surface[6, 2].A);
        doc.ActiveItem = Named(doc, "more");
        Assert.Null(doc.MergeDownProblem());
        doc.AddLayer(new Layer(8, 6, "free"));
        Assert.Contains("clipped", doc.MergeDownProblem());
    }
}
