namespace ToolBox.Chat;

/// <summary>Pinned exit codes (ADR in #190). The GUI launcher (F-G) relies on them; documented in the README.</summary>
public static class ExitCodes
{
    public const int Ok = 0;
    public const int Unexpected = 1;
    /// <summary>Tool_Box not running or unreachable, including a host.json that fails the loopback check and an unreadable admin token.</summary>
    public const int HostUnreachable = 2;
    public const int FriendsOff = 3;
    public const int InvalidArguments = 4;
}

/// <summary>Stops the program with a plain message (printed to stderr) and a pinned exit code.</summary>
public sealed class ChatExitException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
