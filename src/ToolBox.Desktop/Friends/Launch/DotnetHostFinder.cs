namespace ToolBox.Desktop.Friends.Launch;

/// <summary>
/// Finds the absolute path of the <c>dotnet</c> host, never relying on PATH (a GUI started from Finder has none of the
/// user's shell setup). Order (#191): the running process if it IS the muxer; <c>DOTNET_ROOT</c>; the root derived from the
/// running runtime. Each candidate is used only if the file exists. All three fail → null, and the caller shows the command instead.
/// </summary>
public static class DotnetHostFinder
{
    public static string? Find(ILaunchEnvironment env)
    {
        string exe = env.IsWindows ? "dotnet.exe" : "dotnet";

        string? self = env.ProcessPath;
        if (!string.IsNullOrEmpty(self) && Path.IsPathRooted(self)
            && string.Equals(Path.GetFileNameWithoutExtension(self), "dotnet", StringComparison.OrdinalIgnoreCase)
            && env.FileExists(self))
            return self;

        string? root = env.GetEnv("DOTNET_ROOT");
        if (!string.IsNullOrEmpty(root) && Path.IsPathRooted(root))
        {
            string candidate = Path.Combine(root, exe);
            if (env.FileExists(candidate)) return candidate;
        }

        // <root>/shared/Microsoft.NETCore.App/<version>/ : three levels up is <root>.
        string runtime = env.RuntimeDirectory.TrimEnd('/', '\\');
        string? up = runtime;
        for (int i = 0; i < 3 && up is not null; i++) up = Path.GetDirectoryName(up);
        if (!string.IsNullOrEmpty(up))
        {
            string candidate = Path.Combine(up, exe);
            if (env.FileExists(candidate)) return candidate;
        }
        return null;
    }
}
