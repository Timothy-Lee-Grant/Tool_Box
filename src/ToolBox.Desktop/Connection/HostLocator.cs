using ToolBox.Core.Instance;

namespace ToolBox.Desktop.Connection;

/// <summary>
/// Finds the background host (ADR-024): read <c>host.json</c> (a hint), validate its URLs as loopback, then verify
/// with <see cref="HostProbe"/>. A stale file means "not running". Ports are never hard-coded.
/// <para>
/// The directory is a constructor argument. Production uses <see cref="InstanceLock.DefaultDirectory"/>; the Host's
/// <c>Instance:Dir</c> override lives in an internal Host type Desktop may not reference (ADR-026), so a host started
/// with a non-default directory is not found until a GUI setting exists.
/// </para>
/// </summary>
public sealed class HostLocator
{
    private readonly string _directory;
    private readonly Func<HostInfo, Task<bool>> _probe;

    public HostLocator(string? directory = null, Func<HostInfo, Task<bool>>? probe = null)
    {
        _directory = directory ?? InstanceLock.DefaultDirectory();
        _probe = probe ?? (info => HostProbe.IsRunningAsync(info));
    }

    public async Task<HostState> LocateAsync()
    {
        HostInfo? info = HostInfoFile.TryRead(_directory);
        if (info is null)
            return new HostNotRunning($"No {HostInfoFile.FileName} in {_directory}.");

        // Validate BEFORE any request: a tampered file must not make us connect (or send a token) anywhere else.
        if (!LoopbackUrl.TryParse(info.McpUrl, out Uri? mcp) || !LoopbackUrl.TryParse(info.AdminUrl, out Uri? admin))
            return new HostNotRunning($"{HostInfoFile.FileName} lists a URL that is not a loopback address; ignored.");

        if (!await _probe(info))
            return new HostNotRunning($"{HostInfoFile.FileName} exists but the host did not answer /health (stale file or still starting).");

        return new HostRunning(info, mcp, admin);
    }
}
