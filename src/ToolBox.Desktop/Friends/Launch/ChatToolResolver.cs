namespace ToolBox.Desktop.Friends.Launch;

/// <summary>
/// How to run <c>toolbox-chat</c>: an argument list (program first), whether it can really be launched, and a note for the UI.
/// </summary>
public sealed record ChatTool(IReadOnlyList<string> Argv, bool Resolved, string? Note);

/// <summary>
/// Finds <c>toolbox-chat</c> the way ADR-029 finds the host, plus a dev-checkout step (ADR-039). Order:
/// 1. <c>TOOLBOX_Chat__Path</c> (a set-but-missing path is reported, not skipped: a wrong override should be visible);
/// 2. <c>toolbox-chat</c> / <c>toolbox-chat.exe</c> / <c>toolbox-chat.dll</c> next to the GUI;
/// 3. a checkout: walk up from the GUI's folder to <c>ToolBox.slnx</c> (used only if <c>src/ToolBox.Chat/ToolBox.Chat.csproj</c> is there too)
///    and run <c>dotnet run --project &lt;abs&gt;/src/ToolBox.Chat --</c>;
/// 4. nothing: the documented command, not launchable, with a note.
/// A <c>.dll</c> or a checkout needs the dotnet host (<see cref="DotnetHostFinder"/>); if it can't be found the result is not launchable.
/// </summary>
public static class ChatToolResolver
{
    public const string EnvVar = "TOOLBOX_Chat__Path";

    public static ChatTool Resolve(ILaunchEnvironment env)
    {
        string? over = env.GetEnv(EnvVar);
        if (!string.IsNullOrWhiteSpace(over))
        {
            if (Path.IsPathRooted(over) && env.FileExists(over)) return ForFile(env, over);
            return NotFound($"{EnvVar} is set but does not point to an existing file, so toolbox-chat wasn't found.");
        }

        string exeName = env.IsWindows ? "toolbox-chat.exe" : "toolbox-chat";
        foreach (string name in new[] { exeName, "toolbox-chat.dll" })
        {
            string candidate = Path.Combine(env.AppBaseDirectory, name);
            if (env.FileExists(candidate)) return ForFile(env, candidate);
        }

        string? dir = env.AppBaseDirectory.TrimEnd('/', '\\');
        while (!string.IsNullOrEmpty(dir))
        {
            if (env.FileExists(Path.Combine(dir, "ToolBox.slnx"))
                && env.FileExists(Path.Combine(dir, "src", "ToolBox.Chat", "ToolBox.Chat.csproj")))
            {
                string project = Path.Combine(dir, "src", "ToolBox.Chat");
                return WithDotnet(env, ["run", "--project", project, "--"], "the Tool_Box checkout");
            }
            dir = Path.GetDirectoryName(dir);
        }

        return NotFound("toolbox-chat wasn't found next to the app or in a Tool_Box checkout.");
    }

    private static ChatTool ForFile(ILaunchEnvironment env, string path) =>
        path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? WithDotnet(env, [path], "toolbox-chat.dll")
            : new ChatTool([path], true, null);

    private static ChatTool WithDotnet(ILaunchEnvironment env, string[] rest, string what)
    {
        string? host = DotnetHostFinder.Find(env);
        if (host is not null) return new ChatTool([host, .. rest], true, null);
        return new ChatTool(["dotnet", .. rest], false, $"Found {what}, but not the dotnet host it needs, so the app can't open a window itself.");
    }

    private static ChatTool NotFound(string note) =>
        new(["dotnet", "run", "--project", "src/ToolBox.Chat", "--"], false,
            note + " Run this from the Tool_Box repository root.");
}
