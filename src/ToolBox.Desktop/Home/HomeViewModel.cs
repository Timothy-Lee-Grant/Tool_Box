using System.Collections.ObjectModel;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Home;

public enum BannerKind { Connecting, Connected, NotRunning, TokenUnavailable, Unauthorized, Unreachable }

/// <summary>
/// The home page: a connection banner and one row per toolset, fed by polling <c>GET /status</c> (ADR-028).
/// It owns no UI timer: time comes from a <see cref="TimeProvider"/> and UI-thread marshalling from a callback, so
/// layer-1 tests drive both. Polls never overlap (a tick that finds one in flight is skipped), run only while
/// <see cref="SetVisible"/> says the window is shown, and toggles are never optimistic.
/// </summary>
public sealed class HomeViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan PendingTimeout = TimeSpan.FromSeconds(10);

    private readonly IHostConnection _connection;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly object _gate = new();

    private ITimer? _timer;
    private CancellationTokenSource _cts = new();
    private int _inFlight;
    private volatile bool _pollAgain;
    private bool _visible;
    private bool _disposed;

    private BannerKind _banner = BannerKind.Connecting;
    private string _bannerText = "Connecting…";
    private string? _bannerDetail;

    /// <param name="post">Runs an action on the UI thread. Tests pass <c>a => a()</c>.</param>
    public HomeViewModel(IHostConnection connection, TimeProvider time, Action<Action> post)
    {
        _connection = connection;
        _time = time;
        _post = post;
    }

    public ObservableCollection<ToolsetRowViewModel> Rows { get; } = [];

    public BannerKind Banner { get => _banner; private set { if (Set(ref _banner, value)) Raise(nameof(IsConnected)); } }
    public string BannerText { get => _bannerText; private set => Set(ref _bannerText, value); }
    /// <summary>Why, for a tooltip. Never contains token contents.</summary>
    public string? BannerDetail { get => _bannerDetail; private set => Set(ref _bannerDetail, value); }
    public bool IsConnected => Banner == BannerKind.Connected;
    public bool IsPolling { get { lock (_gate) return _timer is not null; } }

    /// <summary>Visible = not minimised and not hidden. Showing polls at once, then every 2 s; hiding stops everything.</summary>
    public void SetVisible(bool visible)
    {
        lock (_gate)
        {
            if (_disposed || _visible == visible) return;
            _visible = visible;
            if (visible)
            {
                if (_cts.IsCancellationRequested) _cts = new CancellationTokenSource();
                _timer = _time.CreateTimer(_ => _ = PollAsync(), null, PollInterval, PollInterval);
            }
            else
            {
                _timer?.Dispose();
                _timer = null;
                _cts.Cancel();
            }
        }
        if (visible) _ = PollAsync(queueIfBusy: true);
    }

    /// <summary>One poll, unless one is already running (then it is skipped, or queued once if asked).</summary>
    public async Task PollAsync(bool queueIfBusy = false)
    {
        if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0)
        {
            if (queueIfBusy) _pollAgain = true;
            return;
        }
        try
        {
            do
            {
                _pollAgain = false;
                await PollOnceAsync();
            } while (_pollAgain && CanPoll);
        }
        finally
        {
            Interlocked.Exchange(ref _inFlight, 0);
        }
    }

    private bool CanPoll { get { lock (_gate) return _visible && !_disposed; } }

    private async Task PollOnceAsync()
    {
        CancellationToken ct;
        lock (_gate) ct = _cts.Token;
        HostConnectionResult conn;
        AdminResult? status = null;
        try
        {
            conn = await _connection.ConnectAsync(ct);
            if (conn is HostConnected c) status = await c.Client.GetStatusAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            conn = new HostUnavailable(ex.Message);
            status = null;
            _post(() => ApplyPoll(conn, null, ct, failure: new AdminUnreachable(ex.Message)));
            return;
        }
        _post(() => ApplyPoll(conn, status, ct, failure: null));
    }

    private void ApplyPoll(HostConnectionResult conn, AdminResult? status, CancellationToken ct, AdminResult? failure)
    {
        if (ct.IsCancellationRequested || _disposed) return;
        DateTimeOffset now = _time.GetUtcNow();

        if (status is AdminOk<StatusDto> ok)
        {
            SetBanner(BannerKind.Connected, "Connected", null);
            SyncRows(ok.Value, now);
            return;
        }

        switch (conn, status ?? failure)
        {
            case (HostUnavailable u, _):
                SetBanner(BannerKind.NotRunning, "Tool_Box is not running", u.Reason);
                break;
            case (_, AdminTokenUnavailable t):
                SetBanner(BannerKind.TokenUnavailable, "Can't read the admin token", t.Message);
                break;
            case (_, AdminUnauthorized):
                SetBanner(BannerKind.Unauthorized, "The host refused the admin token", "Rotate the token or restart the host.");
                break;
            case (_, AdminUnreachable r):
                SetBanner(BannerKind.Unreachable, "Can't reach Tool_Box", r.Reason);
                break;
            case (_, AdminProblem p):
                SetBanner(BannerKind.Unreachable, "Tool_Box answered with an error", $"HTTP {p.Problem.Status} {p.Problem.Title}");
                break;
            default:
                SetBanner(BannerKind.Unreachable, "Can't reach Tool_Box", null);
                break;
        }
        MarkStale(now);
    }

    private void SetBanner(BannerKind kind, string text, string? detail)
    {
        Banner = kind;
        BannerText = text;
        BannerDetail = detail;
    }

    private void MarkStale(DateTimeOffset now)
    {
        foreach (ToolsetRowViewModel row in Rows)
        {
            row.ExpirePending(now);
            row.IsStale = true;
        }
    }

    private void SyncRows(StatusDto status, DateTimeOffset now)
    {
        var wanted = status.Toolsets.Values
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToList();

        var ids = wanted.Select(t => t.Id).ToHashSet();
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!ids.Contains(Rows[i].Id)) Rows.RemoveAt(i);

        for (int i = 0; i < wanted.Count; i++)
        {
            AdminToolsetDto dto = wanted[i];
            int at = IndexOf(dto.Id);
            if (at < 0)
            {
                Rows.Insert(i, new ToolsetRowViewModel(dto.Id, OnToggle));
            }
            else if (at != i)
            {
                Rows.Move(at, i);
            }
            ToolsetRowViewModel row = Rows[i];
            row.Update(dto, now);
            row.IsStale = false;
        }
    }

    private int IndexOf(string id)
    {
        for (int i = 0; i < Rows.Count; i++)
            if (Rows[i].Id == id) return i;
        return -1;
    }

    private void OnToggle(ToolsetRowViewModel row) => _ = ToggleAsync(row);

    /// <summary>
    /// Send the intent. The row goes pending (switch disabled, starting/stopping) and stays so until a poll shows the
    /// host reached the requested state, or 10 s pass. A 409 or any failure is no pending state: the next poll re-syncs.
    /// </summary>
    public async Task ToggleAsync(ToolsetRowViewModel row)
    {
        if (!row.CanToggle) return;
        bool target = !row.IsOn;
        row.BeginPending(target, _time.GetUtcNow());

        CancellationToken ct;
        lock (_gate) ct = _cts.Token;
        AdminResult result;
        HostConnectionResult conn;
        try
        {
            conn = await _connection.ConnectAsync(ct);
            if (conn is not HostConnected c)
            {
                row.ClearPending();
                SetBanner(BannerKind.NotRunning, "Tool_Box is not running", ((HostUnavailable)conn).Reason);
                MarkStale(_time.GetUtcNow());
                return;
            }
            result = await c.Client.SetEnabledAsync(row.Id, target, ct);
        }
        catch (OperationCanceledException)
        {
            row.ClearPending();
            return;
        }
        catch (Exception ex)
        {
            row.ClearPending();
            SetBanner(BannerKind.Unreachable, "Can't reach Tool_Box", ex.Message);
            MarkStale(_time.GetUtcNow());
            return;
        }

        switch (result)
        {
            case AdminAccepted:
                await PollAsync(queueIfBusy: true);
                break;
            case AdminConflict:
                row.ClearPending();
                await PollAsync(queueIfBusy: true);
                break;
            default:
                row.ClearPending();
                ApplyPoll(conn, result, ct, failure: null);
                break;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
            _cts.Cancel();
        }
    }
}
