using System;
using System.IO;
using BitBrush.Core;
using BitBrush.IO;
using Xunit;

namespace BitBrush.IO.Tests;

public sealed class AtomicSaveTests
{
    private static string NewTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "BitBrushLX-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static Document MakeDocument()
    {
        var doc = new Document(8, 6, "Test");
        doc.Layers[0].ReplaceSurface(new Surface(8, 6, new ColorBgra(10, 20, 30, 255)));
        return doc;
    }

    [Fact]
    public void Write_CreatesTheFileAndLeavesNoTemporarySibling()
    {
        string dir = NewTempDirectory();
        try
        {
            string path = Path.Combine(dir, "image.bin");
            AtomicFile.Write(path, stream =>
            {
                byte[] bytes = { 1, 2, 3, 4, 5 };
                stream.Write(bytes, 0, bytes.Length);
            });

            Assert.True(File.Exists(path));
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Write_WhenTheWriterThrows_LeavesTheOriginalFileUntouched()
    {
        string dir = NewTempDirectory();
        try
        {
            string path = Path.Combine(dir, "image.bin");
            byte[] original = { 9, 9, 9, 9, 9, 9, 9, 9 };
            File.WriteAllBytes(path, original);

            Assert.Throws<InvalidOperationException>(() =>
                AtomicFile.Write(path, stream =>
                {
                    stream.Write(new byte[] { 1, 2, 3 }, 0, 3);
                    throw new InvalidOperationException("encoder failed");
                }));

            Assert.Equal(original, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Write_ReplacesAnExistingFileWithoutLeavingOldBytesBehind()
    {
        string dir = NewTempDirectory();
        try
        {
            string path = Path.Combine(dir, "image.bin");
            File.WriteAllBytes(path, new byte[] { 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF });

            AtomicFile.Write(path, stream =>
            {
                byte[] bytes = { 7, 8 };
                stream.Write(bytes, 0, bytes.Length);
            });

            Assert.Equal(new byte[] { 7, 8 }, File.ReadAllBytes(path));
            Assert.Single(Directory.GetFiles(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Write_ThroughARealCodec_RoundTripsThroughDisk()
    {
        string dir = NewTempDirectory();
        try
        {
            using var doc = MakeDocument();
            string path = Path.Combine(dir, "roundtrip.png");

            AtomicFile.Write(path, stream => new PngFileType().Write(stream, doc, new SaveOptions()));

            Assert.True(File.Exists(path));
            Assert.Single(Directory.GetFiles(dir));

            using var read = File.OpenRead(path);
            using var loaded = new PngFileType().Read(read).Document;
            Assert.Equal(doc.Width, loaded.Width);
            Assert.Equal(doc.Height, loaded.Height);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
