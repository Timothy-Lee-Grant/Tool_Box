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
        File.Move(tmp, path, overwrite: true);
    }
}
