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
        // Noise does not compress, so this edit really needs the space.
        new Random(1).NextBytes(System.Runtime.InteropServices.MemoryMarshal.AsBytes(layer.Surface.Pixels.AsSpan()));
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

    [Fact]
    public void SmallEditOnLargeLayer_KeepsOnlyWhatChanged()
    {
        using var layer = new Layer(4000, 3000, "L", ColorBgra.White);
        var before = layer.Surface.Clone();
        for (int y = 100; y < 140; y++)
            for (int x = 200; x < 260; x++) layer.Surface[x, y] = ColorBgra.Black;
        var command = new LayerSnapshotCommand("Dab", layer, before);
        command.Commit();
        Assert.Equal(new RectI(200, 100, 60, 40), command.ChangedRect);
        Assert.True(command.EstimatedBytes < 20_000, $"{command.EstimatedBytes} bytes");
        command.Undo();
        Assert.All(new[] { (200, 100), (259, 139), (230, 120) }, p => Assert.Equal(ColorBgra.White, layer.Surface[p.Item1, p.Item2]));
        command.Redo();
        Assert.Equal(ColorBgra.Black, layer.Surface[259, 139]);
        Assert.Equal(ColorBgra.White, layer.Surface[260, 139]);
    }

    [Fact]
    public void SavedState_IsRecognisedAcrossUndoRedoAndBranches()
    {
        using var history = new HistoryStack();
        void Push(bool image = true) => history.Push(new DelegateHistoryCommand("s", () => { }, () => { }, changesImage: image));
        Assert.True(history.IsAtSavedState);
        Push(image: false);
        Assert.True(history.IsAtSavedState);
        Push();
        Assert.False(history.IsAtSavedState);
        history.MarkSaved();
        history.Undo();
        Assert.False(history.IsAtSavedState);
        history.Redo();
        Assert.True(history.IsAtSavedState);
        history.Undo();
        Push();
        // The saved state was on the branch that this step replaced.
        history.Undo();
        Assert.False(history.IsAtSavedState);
    }
}
