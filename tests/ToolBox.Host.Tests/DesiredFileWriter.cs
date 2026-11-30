namespace ToolBox.Host.Tests;

/// <summary>
/// Writes the desired-state file the way production does: temp file in the same directory, then rename over the
/// target. A running host's watcher/Load then never sees a half-written file, and on Windows the write can't
/// collide with a concurrent read.
/// </summary>
internal static class DesiredFileWriter
{
    public static void WriteAtomic(string path, string text)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var tmp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(tmp, text);
        // Same bounded retry as DesiredStateStore.Save: on Windows, renaming over a file that the host's watcher
        // is reading can fail with IOException or UnauthorizedAccessException for a few milliseconds.
        try
        {
            ToolBox.Core.Desired.DesiredStateStore.MoveWithRetry(
                tmp, path, (from, to) => File.Move(from, to, overwrite: true), Thread.Sleep);
        }
        catch
        {
            try { File.Delete(tmp); } catch (Exception) { /* best effort */ }
            throw;
        }
    }
}
