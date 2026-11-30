using System;
using System.IO;

namespace BitBrush.IO;

/// <summary>
/// Writes a file so the destination is only ever replaced by a complete file.
/// The bytes go to a temporary file in the same folder, are flushed to disk, and the
/// temporary file is then renamed over the destination. A crash, a full disk or an
/// encoder failure therefore leaves the previous file exactly as it was, instead of
/// truncating it first and filling it in afterwards.
/// <para>
/// The rename replaces the destination's inode, so the saved file gets the temporary
/// file's permissions (0644 minus the umask) and a fresh modification time. That is
/// recorded in docs/design/decisions.md.
/// </para>
/// </summary>
public static class AtomicFile
{
    /// <summary>
    /// Replaces <paramref name="path"/> with whatever <paramref name="writeBody"/> writes.
    /// On any failure the temporary file is removed and the exception is rethrown, so the
    /// original file is untouched and the caller's existing error handling still applies.
    /// </summary>
    /// <param name="path">Destination file. Its folder must already exist.</param>
    /// <param name="writeBody">Writes the new content to the given stream.</param>
    public static void Write(string path, Action<Stream> writeBody)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(writeBody);

        // A sibling of the destination, so the rename below never crosses a filesystem.
        string tempPath = path + ".tmp-" + Guid.NewGuid().ToString("N");

        try
        {
            using (var stream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None))
            {
                writeBody(stream);
                stream.Flush(flushToDisk: true);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Leaving a temporary file behind must never hide the real failure.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
