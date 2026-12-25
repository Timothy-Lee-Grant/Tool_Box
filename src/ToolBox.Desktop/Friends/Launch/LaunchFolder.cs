namespace ToolBox.Desktop.Friends.Launch;

/// <summary>
/// The one per-user folder that holds launch scripts. Created owner-only (0700); an existing folder is re-checked every time:
/// wider permissions are tightened, and if that fails (or the folder is a symlink) the folder is refused. Unix only.
/// </summary>
public static class LaunchFolder
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    /// <summary>The folder path if it is usable, else null (the caller then shows the command instead).</summary>
    public static string? Prepare(string path)
    {
        if (OperatingSystem.IsWindows()) return null;
        try
        {
            string? parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent); // the parents may use the default mode
            if (!Directory.Exists(path)) Directory.CreateDirectory(path, OwnerOnly);

            var info = new DirectoryInfo(path);
            if (info.LinkTarget is not null) return null; // a symlink could point anywhere
            if (File.GetUnixFileMode(path) != OwnerOnly)
            {
                File.SetUnixFileMode(path, OwnerOnly);
                if (File.GetUnixFileMode(path) != OwnerOnly) return null;
            }
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            return null;
        }
    }
}
