namespace ToolBox.Chat;

/// <summary>The terminal, behind a seam so a whole session can be driven in tests without one.</summary>
public interface IChatConsole
{
    bool IsInputRedirected { get; }
    /// <summary>True only when stdout is a terminal and NO_COLOR is unset.</summary>
    bool UseColor { get; }
    /// <summary>Blocks for one line; null at end of input (Ctrl-D).</summary>
    string? ReadLine();
    void Write(string text);
    /// <summary>Raised on Ctrl-C, on another thread. The process never dies by default.</summary>
    event Action? Interrupt;
}

public static class ConsoleExtensions
{
    public static void WriteLine(this IChatConsole c, string text = "") => c.Write(text + "\n");

    private static string Wrap(IChatConsole c, string code, string s) => c.UseColor ? $"\u001b[{code}m{s}\u001b[0m" : s;
    public static string Dim(this IChatConsole c, string s) => Wrap(c, "2", s);
    public static string Red(this IChatConsole c, string s) => Wrap(c, "31", s);
    public static string Yellow(this IChatConsole c, string s) => Wrap(c, "33", s);
    public static string Cyan(this IChatConsole c, string s) => Wrap(c, "36", s);
}

public sealed class SystemConsole : IChatConsole
{
    public bool IsInputRedirected { get; } = Console.IsInputRedirected;
    public bool UseColor { get; } = !Console.IsOutputRedirected && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NO_COLOR"));

    public event Action? Interrupt;

    public SystemConsole()
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; Interrupt?.Invoke(); };
    }

    public string? ReadLine() => Console.ReadLine();
    public void Write(string text) => Console.Out.Write(text);
}
