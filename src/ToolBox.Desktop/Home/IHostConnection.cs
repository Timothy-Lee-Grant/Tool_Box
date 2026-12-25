using ToolBox.Core.Instance;
using ToolBox.Core.Admin;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Home;

/// <summary>The outcome of "find the host and get a client for it".</summary>
public abstract record HostConnectionResult;

/// <summary>The host answered; use <see cref="Client"/> for admin calls.</summary>
public sealed record HostConnected(IAdminClient Client) : HostConnectionResult;

/// <summary>Not running (no/stale/tampered <c>host.json</c>). <see cref="Reason"/> is for a tooltip.</summary>
public sealed record HostUnavailable(string Reason) : HostConnectionResult;

/// <summary>
/// The seam between the home page and the connection layer: "locate the host now". Called on every poll tick (a host
/// that starts later is picked up without restarting the GUI). Tests fake it; the real one is <see cref="HostConnection"/>.
/// </summary>
public interface IHostConnection
{
    Task<HostConnectionResult> ConnectAsync(CancellationToken ct = default);
}

/// <summary>
/// Real implementation: <see cref="HostLocator"/> on every call, one <see cref="AdminClient"/> reused while the admin
/// URL stays the same. A client replaced after a host restart is not disposed immediately, because a call may still be
/// using it; it is collected with its handler.
/// </summary>
public sealed class HostConnection : IHostConnection, IDisposable
{
    private readonly HostLocator _locator;
    private readonly AdminTokenStore _tokens;
    private readonly object _gate = new();
    private Uri? _url;
    private AdminClient? _client;

    public HostConnection(HostLocator? locator = null, AdminTokenStore? tokens = null)
    {
        _locator = locator ?? new HostLocator();
        _tokens = tokens ?? new AdminTokenStore();
    }

    public async Task<HostConnectionResult> ConnectAsync(CancellationToken ct = default)
    {
        HostState state = await _locator.LocateAsync();
        ct.ThrowIfCancellationRequested();
        if (state is not HostRunning running)
            return new HostUnavailable(((HostNotRunning)state).Reason);

        lock (_gate)
        {
            if (_client is null || _url != running.AdminUrl)
            {
                _client = new AdminClient(running.AdminUrl, _tokens);
                _url = running.AdminUrl;
            }
            return new HostConnected(_client);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _client?.Dispose();
            _client = null;
        }
    }
}
