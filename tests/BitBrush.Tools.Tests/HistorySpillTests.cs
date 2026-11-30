using BitBrush.Core;
using BitBrush.History;
using Xunit;

namespace BitBrush.Tools.Tests;

public sealed class HistorySpillTests
{
    [Fact]
    public void LargeSnapshot_SpillsToDiskAndUndoRestores()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bblx-history-" + Guid.NewGuid().ToString("N"));
        using var layer = new Layer(2000, 2000, "L", new ColorBgra(1, 2, 3, 255));
        using var history = new HistoryStack(8 * 1024 * 1024, dir);
        var before = layer.Surface.Clone();
        layer.Surface[1000, 1000] = new ColorBgra(9, 8, 7, 255);
        var command = new LayerSnapshotCommand("Change", layer, before);
        command.Commit();
        history.Push(command);
        Assert.True(command.IsSpilled);
        Assert.True(Directory.EnumerateFiles(dir).Any());
        command.Undo();
        Assert.Equal(new ColorBgra(1, 2, 3, 255), layer.Surface[1000, 1000]);
        command.Redo();
        Assert.Equal(new ColorBgra(9, 8, 7, 255), layer.Surface[1000, 1000]);
    }
}
