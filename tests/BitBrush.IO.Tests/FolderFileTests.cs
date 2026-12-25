using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using BitBrush.Core;
using Xunit;

namespace BitBrush.IO.Tests;

public sealed class FolderFileTests
{
    private static Document Make()
    {
        var doc = new Document(8, 6);
        foreach (string name in new[] { "a", "b", "c" }) doc.AddLayer(new Layer(8, 6, name, ColorBgra.FromArgb(120, 200, 30, 60)));
        var inner = doc.Group(new ILayerItem[] { doc.Layers[1] }, "Inner");
        doc.Group(new ILayerItem[] { inner, doc.Layers[2] }, "Outer");
        return doc;
    }

    private static MemoryStream Save(Document doc)
    {
        var stream = new MemoryStream();
        new BblxFileType().Write(stream, doc, new SaveOptions());
        stream.Position = 0;
        return stream;
    }

    private static JsonNode Description(MemoryStream file)
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        using var entry = zip.GetEntry("document.json")!.Open();
        var node = JsonNode.Parse(entry)!;
        file.Position = 0;
        return node;
    }

    private static Document Load(MemoryStream file) => new BblxFileType().Read(file).Document;

    [Fact]
    public void Folders_AndClippedLayers_SurviveSaving()
    {
        using var doc = Make();
        var (outer, inner) = (doc.Folders[0], doc.Folders[1]);
        (inner.Opacity, inner.BlendMode, inner.Expanded) = (90, LayerBlendMode.Multiply, false);
        outer.Visible = false;
        doc.Layers[2].Clipped = true;
        doc.ActiveFolder = inner;
        using var back = Load(Save(doc));
        Assert.Equal(new[] { "Outer", "Inner" }, back.Folders.Select(f => f.Name));
        var (o, i) = (back.Folders[0], back.Folders[1]);
        Assert.Equal(((byte)90, (LayerBlendMode?)LayerBlendMode.Multiply, false, true), (i.Opacity, i.BlendMode, i.Expanded, i.Visible));
        Assert.Equal(((byte)255, (LayerBlendMode?)null, true, false), (o.Opacity, o.BlendMode, o.Expanded, o.Visible));
        Assert.Same(o, i.Folder);
        Assert.Equal(new[] { null, i, o, null }, back.Layers.Select(l => l.Folder));
        Assert.Equal(new[] { false, false, true, false }, back.Layers.Select(l => l.Clipped));
        Assert.Same(i, back.ActiveFolder);
        using var before = doc.Flatten();
        using var after = back.Flatten();
        Assert.Equal(before.Pixels, after.Pixels);
    }

    /// <summary>Older versions ignore folders, which is fine as long as the picture is the same without them.</summary>
    [Fact]
    public void OnlyAFolderThatChangesThePicture_NeedsTheNewVersion()
    {
        int Version(Action<Document> change)
        {
            using var doc = Make();
            change(doc);
            return (int)Description(Save(doc))["Version"]!;
        }
        Assert.Equal(1, Version(_ => { }));
        Assert.Equal(2, Version(d => d.Folders[1].Opacity = 254));
        Assert.Equal(2, Version(d => d.Folders[0].Visible = false));
        Assert.Equal(2, Version(d => d.Folders[0].BlendMode = LayerBlendMode.Normal));
        Assert.Equal(2, Version(d => d.Layers[1].Clipped = true));
    }

    /// <summary>A damaged or hand-made file must not lead to folders in themselves or in pieces.</summary>
    [Theory]
    [InlineData("""[{"Name":"x","Folder":0},{"Name":"y","Folder":5},{"Name":"z","Folder":-3}]""", new[] { 0, 1, 2, 7 })]
    [InlineData("""[{"Name":"x","Folder":1},{"Name":"y","Folder":0}]""", new[] { 1, 0, 1, 0 })]
    [InlineData("""[{"Name":"x"},{"Name":"y","Folder":0,"BlendMode":"Nonsense","Opacity":999}]""", new[] { 1, 0, 1, -1 })]
    public void WrongFolders_AreRepaired(string folders, int[] layers)
    {
        using var doc = Make();
        var file = Save(doc);
        var description = Description(file);
        description["Folders"] = JsonNode.Parse(folders);
        for (int i = 0; i < layers.Length; i++) description["Layers"]![i]!["Folder"] = layers[i];
        using (var zip = new ZipArchive(file, ZipArchiveMode.Update, leaveOpen: true))
        {
            zip.GetEntry("document.json")!.Delete();
            using var entry = zip.CreateEntry("document.json").Open();
            JsonSerializer.Serialize(entry, description);
        }
        file.Position = 0;
        using var back = Load(file);
        Assert.Equal(4, back.LayerCount);
        Assert.Equal(back.LayerCount, back.ItemsIn(null).Sum(i => back.RangeOf(i).Count));
        foreach (var folder in back.Folders)
        {
            Assert.False(folder.Contains(folder));
            Assert.Equal(back.Layers.Count(folder.Contains), back.RangeOf(folder).Count);
        }
    }
}
