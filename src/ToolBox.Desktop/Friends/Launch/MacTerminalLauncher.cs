using System.Security.Cryptography;
using System.Text;

namespace ToolBox.Desktop.Friends.Launch;

/// <summary>What happened: a window was asked for, or the UI must show the command (with <see cref="Reason"/>).</summary>
public sealed record LaunchResult(bool Launched, string? Reason)
{
    public static LaunchResult Ok { get; } = new(true, null);
    public static LaunchResult ShowCommand(string reason) => new(false, reason);
}

/// <summary>The seam the page uses to open a chat window, so page tests never start a process.</summary>
public interface IChatLauncher
{
    Task<LaunchResult> LaunchAsync(ChatTool tool, string? characterId, string? modelId, CancellationToken ct = default);
}

/// <summary>
/// Opens Terminal.app on a chat (ADR-039). No shell parses user data: the script is built only from ids that passed
/// <see cref="FriendsIds.IsValid"/> and absolute paths, each POSIX single-quoted; <c>open</c> is started with an argument list.
/// The script is a 0700 file with a random name in a 0700 per-user folder, and its first line deletes it (the GUI deleting it
/// afterwards would race, because <c>open</c> returns before Terminal has read the file). On any other OS nothing is started.
/// </summary>
public sealed class MacTerminalLauncher(ILaunchEnvironment env, IProcessRunner runner) : IChatLauncher
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    public static string BuildScript(ChatCommand command)
    {
        var sb = new StringBuilder();
        sb.Append("#!/bin/bash\n");
        sb.Append("rm -- \"$0\"\n");
        sb.Append("exec ").Append(command.Render(ShellKind.Posix).Replace("\r", "")).Append('\n');
        return sb.ToString();
    }

    public async Task<LaunchResult> LaunchAsync(ChatTool tool, string? characterId, string? modelId, CancellationToken ct = default)
    {
        if (!env.IsMacOS) return LaunchResult.ShowCommand("Opening a window is only supported on macOS.");
        if (!tool.Resolved) return LaunchResult.ShowCommand(tool.Note ?? "toolbox-chat wasn't found.");

        ChatCommand command;
        try { command = ChatCommand.Build(tool, characterId, modelId); }
        catch (ArgumentException) { return LaunchResult.ShowCommand("The character or model is not valid."); }

        if (OperatingSystem.IsWindows()) return LaunchResult.ShowCommand("Opening a window is only supported on macOS."); // also tells the analyzer UnixCreateMode is safe below
        string? folder = LaunchFolder.Prepare(env.LaunchFolder);
        if (folder is null) return LaunchResult.ShowCommand("The launch folder is not private to this user, so no window was opened.");

        string file = Path.Combine(folder, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant() + ".command");
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = OwnerOnly };
            await using (var stream = new FileStream(file, options))
                await stream.WriteAsync(Encoding.UTF8.GetBytes(BuildScript(command)), ct);

            int exit = await runner.RunAsync("open", ["-a", "Terminal", file], ct);
            if (exit == 0) return LaunchResult.Ok;
            TryDelete(file);
            return LaunchResult.ShowCommand("Terminal could not be opened.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            TryDelete(file);
            return LaunchResult.ShowCommand("Terminal could not be opened.");
        }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
