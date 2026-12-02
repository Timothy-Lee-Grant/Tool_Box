using ToolBox.Core.Instance;

namespace ToolBox.Desktop.Connection;

/// <summary>Where the background host stands, as far as the locator can verify. No Avalonia types here.</summary>
public abstract record HostState;

/// <summary>No <c>host.json</c>, a stale one (the probe failed), or one whose URLs failed the loopback check.</summary>
public sealed record HostNotRunning(string Reason) : HostState;

/// <summary>Verified: the MCP port answered <c>/health</c> and both URLs are loopback. The admin token is a separate matter.</summary>
public sealed record HostRunning(HostInfo Info, Uri McpUrl, Uri AdminUrl) : HostState;
