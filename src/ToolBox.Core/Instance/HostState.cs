namespace ToolBox.Core.Instance;

/// <summary>Where the background host stands, as far as the locator can verify. No Avalonia types here.</summary>
public abstract record HostState;

/// <summary>No <c>host.json</c>, a stale one (the probe failed), or one whose URLs failed the loopback check.</summary>
public sealed record HostNotRunning(HostNotRunningReason Kind, string Reason) : HostState;

/// <summary>Why the host is not running. Callers switch on this, never on the wording of the message.</summary>
public enum HostNotRunningReason
{
    /// <summary>No <c>host.json</c> in the instance folder.</summary>
    NoFile,
    /// <summary>The file lists a URL that is not loopback (possible tampering).</summary>
    NotLoopback,
    /// <summary>The file exists but the host did not answer <c>/health</c>.</summary>
    NoAnswer,
}

/// <summary>Verified: the MCP port answered <c>/health</c> and both URLs are loopback. The admin token is a separate matter.</summary>
public sealed record HostRunning(HostInfo Info, Uri McpUrl, Uri AdminUrl) : HostState;
