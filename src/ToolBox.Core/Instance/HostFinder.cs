namespace ToolBox.Core.Instance;

/// <summary>
/// Finds the background host (ADR-024): read <c>host.json</c> (a hint), validate its URLs as loopback, then verify
/// with <see cref="HostProbe"/>. A stale file means "not running". Ports are never hard-coded.
/// <para>
/// Shared by every client (Desktop, Chat) so the ADR-027 rule - never send the admin token to an unvalidated URL -
/// has exactly one implementation. The directory is a required argument: each client decides where to look
/// (Desktop: <see cref="InstanceLock.DefaultDirectory"/> only; Chat: also the <c>TOOLBOX_Instance__Dir</c> override).
/// </para>
/// </summary>
public sealed class HostFinder
{
    private readonly string _directory;
    private readonly Func<HostInfo, Task<bool>> _probe;

    public HostFinder(string directory, Func<HostInfo, Task<bool>>? probe = null)
    {
        _directory = directory;
        _probe = probe ?? (info => HostProbe.IsRunningAsync(info));
    }

    public async Task<HostState> LocateAsync()
    {
        HostInfo? info = HostInfoFile.TryRead(_directory);
        if (info is null)
            return new HostNotRunning(HostNotRunningReason.NoFile, $"No {HostInfoFile.FileName} in {_directory}.");

        // Validate BEFORE any request: a tampered file must not make us connect (or send a token) anywhere else.
        if (!LoopbackUrl.TryParse(info.McpUrl, out Uri? mcp) || !LoopbackUrl.TryParse(info.AdminUrl, out Uri? admin))
            return new HostNotRunning(HostNotRunningReason.NotLoopback, $"{HostInfoFile.FileName} lists a URL that is not a loopback address; ignored.");

        if (!await _probe(info))
            return new HostNotRunning(HostNotRunningReason.NoAnswer, $"{HostInfoFile.FileName} exists but the host did not answer /health (stale file or still starting).");

        return new HostRunning(info, mcp, admin);
    }
}
