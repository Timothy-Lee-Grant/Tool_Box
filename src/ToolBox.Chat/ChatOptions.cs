namespace ToolBox.Chat;

/// <summary>Parsed command line. Pure: no I/O, so it is tested without a terminal.</summary>
public sealed record ChatOptions(string? Character, string? Model, string? Conversation, bool Help)
{
    public const string Usage =
        "Usage: toolbox-chat [--character <id>] [--model <id>] [--conversation <id>]\n" +
        "  With no arguments, pick a conversation or a character from a list.\n" +
        "  --conversation <id>  resume it (with --model, switch its model first). Cannot be combined with --character.\n" +
        "  Slash commands while chatting: /new /model <id> /character <id> /history /retry /quit /help\n" +
        "  Exit codes: 0 normal, 1 unexpected error, 2 Tool_Box not running or unreachable, 3 AI Friends is off, 4 invalid arguments.";

    /// <summary>Same rule the server applies to ids (FriendsIds): 1 to 64 of a-z, 0-9, '-'. Copied because Chat cannot reference the toolset.</summary>
    public static bool IsValidId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        foreach (char c in id)
            if (!(c is >= 'a' and <= 'z' || c is >= '0' and <= '9' || c == '-')) return false;
        return true;
    }

    public static bool TryParse(IReadOnlyList<string> args, out ChatOptions options, out string? error)
    {
        string? character = null, model = null, conversation = null;
        bool help = false;
        options = new ChatOptions(null, null, null, false);
        error = null;

        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg is "--help" or "-h" or "-?") { help = true; continue; }
            if (!arg.StartsWith("--", StringComparison.Ordinal)) { error = $"Unexpected argument '{arg}'."; return false; }

            string name = arg, value;
            int eq = arg.IndexOf('=');
            if (eq >= 0) { name = arg[..eq]; value = arg[(eq + 1)..]; }
            else if (i + 1 < args.Count && !args[i + 1].StartsWith("--", StringComparison.Ordinal)) value = args[++i];
            else value = "";

            ref string? slot = ref character;
            switch (name)
            {
                case "--character": slot = ref character; break;
                case "--model": slot = ref model; break;
                case "--conversation": slot = ref conversation; break;
                default: error = $"Unknown option '{name}'."; return false;
            }
            if (value.Length == 0) { error = $"{name} needs a value."; return false; }
            if (slot is not null) { error = $"{name} was given more than once."; return false; }
            if (!IsValidId(value)) { error = $"'{value}' is not a valid id for {name} (1 to 64 characters: a-z, 0-9, '-')."; return false; }
            slot = value;
        }

        if (conversation is not null && character is not null)
        {
            error = "--conversation and --character cannot be combined: a conversation belongs to one character. Use --conversation alone (optionally with --model).";
            return false;
        }
        options = new ChatOptions(character, model, conversation, help);
        return true;
    }
}
