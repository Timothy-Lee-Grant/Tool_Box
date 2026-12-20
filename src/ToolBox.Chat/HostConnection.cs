using ToolBox.Core.Admin;
using ToolBox.Core.Instance;

namespace ToolBox.Chat;

/// <summary>
/// Finds the running host and its admin token. The "read host.json, refuse non-loopback URLs, probe" logic is Core's
/// <see cref="HostFinder"/> (one implementation of the ADR-027 rule); this class only decides WHERE to look:
/// the <c>TOOLBOX_Instance__Dir</c> and <c>TOOLBOX_Admin__TokenPath</c> environment variables (the same keys the Host
/// binds as <c>Instance:Dir</c> and <c>Admin:TokenPath</c>), else the defaults.
/// </summary>
public sealed record HostConnection(Uri AdminUrl, AdminTokenStore Tokens)
{
    public const string InstanceDirVariable = "TOOLBOX_Instance__Dir";
    public const string TokenPathVariable = "TOOLBOX_Admin__TokenPath";

    public static async Task<HostConnection> ConnectAsync(Func<string, string?> getEnv, Func<HostInfo, Task<bool>>? probe = null)
    {
        string dir = NonEmpty(getEnv(InstanceDirVariable)) ?? InstanceLock.DefaultDirectory();
        string tokenPath = NonEmpty(getEnv(TokenPathVariable)) ?? AdminTokenStore.DefaultPath();

        HostState state = await new HostFinder(dir, probe).LocateAsync();
        if (state is HostNotRunning not)
        {
            // Both are exit 2, but only the tamper case says why the token will not be sent.
            throw new ChatExitException(ExitCodes.HostUnreachable, not.Reason.Contains("loopback", StringComparison.Ordinal)
                ? "host.json lists an address that isn't on this computer, so toolbox-chat won't send your admin token there."
                : "Tool_Box isn't running. Start it from the Tool_Box app (or `dotnet run --project src/ToolBox.Host -- --mode background`), then run toolbox-chat again.");
        }

        var tokens = new AdminTokenStore(tokenPath);
        // Only the PATH is ever mentioned, never the contents.
        if (tokens.Read() is null)
            throw new ChatExitException(ExitCodes.HostUnreachable, $"Couldn't read the admin token at {tokenPath}. Start Tool_Box once so it creates it.");
        return new HostConnection(((HostRunning)state).AdminUrl, tokens);
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
