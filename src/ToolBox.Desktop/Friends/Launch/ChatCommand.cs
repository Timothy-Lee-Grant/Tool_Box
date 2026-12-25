using System.Text;

namespace ToolBox.Desktop.Friends.Launch;

public enum ShellKind { Posix, PowerShell }

/// <summary>
/// The full <c>toolbox-chat</c> command as an argument LIST, plus how to show it for a shell. Ids are validated here, at
/// build time, so a stale or hand-edited value can never reach a command line. Quoting is used only for DISPLAY text
/// (what the user pastes) and for the macOS script's body; the process itself is started from the list (no shell parses user data).
/// </summary>
public sealed class ChatCommand
{
    public IReadOnlyList<string> Argv { get; }

    private ChatCommand(IReadOnlyList<string> argv) => Argv = argv;

    /// <exception cref="ArgumentException">An id fails <see cref="FriendsIds.IsValid"/>, or a path has a NUL character.</exception>
    public static ChatCommand Build(ChatTool tool, string? characterId, string? modelId)
    {
        if (!FriendsIds.IsValid(characterId)) throw new ArgumentException("The character id is not valid.", nameof(characterId));
        if (!FriendsIds.IsValid(modelId)) throw new ArgumentException("The model id is not valid.", nameof(modelId));
        foreach (string a in tool.Argv)
            if (a.Contains('\0')) throw new ArgumentException("A path contains a NUL character.", nameof(tool));
        return new ChatCommand([.. tool.Argv, "--character", characterId!, "--model", modelId!]);
    }

    public static ShellKind ShellFor(ILaunchEnvironment env) => env.IsWindows ? ShellKind.PowerShell : ShellKind.Posix;

    public string Render(ShellKind shell)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < Argv.Count; i++)
        {
            if (i > 0) sb.Append(' ');
            string quoted = Quote(Argv[i], shell);
            // PowerShell runs a quoted first word as a string unless the call operator is used.
            if (i == 0 && shell == ShellKind.PowerShell && quoted != Argv[i]) sb.Append("& ");
            sb.Append(quoted);
        }
        return sb.ToString();
    }

    /// <summary>Bare if every character is plainly safe in that shell; otherwise single-quoted.</summary>
    public static string Quote(string s, ShellKind shell)
    {
        if (s.Length > 0 && s.All(IsSafe)) return s;
        var sb = new StringBuilder("'");
        foreach (char c in s)
        {
            if (shell == ShellKind.Posix) sb.Append(c == '\'' ? "'\\''" : c.ToString());
            else
            {
                // PowerShell treats the typographic single quotes as quotes too; every one is doubled.
                bool isQuote = c is '\'' or '‘' or '’' or '‚' or '‛';
                sb.Append(c);
                if (isQuote) sb.Append(c);
            }
        }
        return sb.Append('\'').ToString();

        static bool IsSafe(char c) =>
            c is >= 'a' and <= 'z' || c is >= 'A' and <= 'Z' || c is >= '0' and <= '9' || c is '-' or '_' or '.' or '/' or ':' or '+' or '=';
    }
}
