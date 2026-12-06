using System.Collections.ObjectModel;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Home;

public enum BannerKind { Connecting, Connected, Starting, NotRunning, TokenUnavailable, Unauthorized, Unreachable }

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
    private readonly IHostLauncher? _launcher;
    private readonly CancellationTokenSource _launchCts = new();
    private volatile bool _starting;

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
    /// <param name="launcher">Starts the host (S2-E). Null disables the Start button.</param>
    public HomeViewModel(IHostConnection connection, TimeProvider time, Action<Action> post, IHostLauncher? launcher = null)
    {
        _connection = connection;
        _time = time;
        _post = post;
        _launcher = launcher;
        StartCommand = new RelayCommand(() => _ = StartAsync(), () => CanStart);
        OpenRagCommand = new RelayCommand(() => RagOpenRequested?.Invoke(), () => true);
    }

    /// <summary>A row was clicked. The window's view model turns this into navigation.</summary>
    public event Action<ToolsetRowViewModel>? RowOpenRequested;
    /// <summary>The fixed "RAG (coming soon)" entry was clicked. It is not a toolset row and has no toggle.</summary>
    public event Action? RagOpenRequested;
    public RelayCommand OpenRagCommand { get; }

    public ObservableCollection<ToolsetRowViewModel> Rows { get; } = [];

    public BannerKind Banner { get => _banner; private set { if (Set(ref _banner, value)) { Raise(nameof(IsConnected)); RaiseStartState(); } } }
    public string BannerText { get => _bannerText; private set => Set(ref _bannerText, value); }
    /// <summary>Why, for a tooltip. Never contains token contents.</summary>
    public string? BannerDetail { get => _bannerDetail; private set => Set(ref _bannerDetail, value); }
    public bool IsConnected => Banner == BannerKind.Connected;
    /// <summary>Start the host. Disabled while a start is in flight, so one GUI cannot double-spawn.</summary>
    public RelayCommand StartCommand { get; }

    public bool IsStarting => _starting;
    public bool CanStart => _launcher is not null && !_starting && Banner is not BannerKind.Connected;
    public bool ShowStart => _launcher is not null && Banner is not BannerKind.Connected;

    /// <summary>Why the last start failed, plus the terminal fallback. Empty when there is nothing to say.</summary>
    public string StartDetail { get => _startDetail; private set { if (Set(ref _startDetail, value)) Raise(nameof(HasStartDetail)); } }
    public bool HasStartDetail => _startDetail.Length > 0;
    private string _startDetail = "";

    private void RaiseStartState()
    {
        Raise(nameof(IsStarting));
        Raise(nameof(CanStart));
        Raise(nameof(ShowStart));
        StartCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// Spawn the host and wait for it (30 s). Exit 4 ("already running") counts as success. The home page's own poll
    /// then shows the connected state; no extra polling is added (ADR-028).
    /// </summary>
    public async Task StartAsync()
    {
        if (_launcher is null || _disposed) return;
        lock (_gate)
        {
            if (_starting || Banner is BannerKind.Connected) return;
            _starting = true;
        }
        StartDetail = "";
        SetBanner(BannerKind.Starting, "Starting Tool_Box…", _launcher.ResolvedPath);
        if (_launcher.ResolvedPath is { } path) StartDetail = $"Running {path}";
        RaiseStartState();

        LaunchResult result;
        try
        {
            result = await _launcher.LaunchAsync(_launchCts.Token);
        }
        catch (OperationCanceledException)
        {
            _starting = false;
            return; // GUI closing: the child, if any, keeps running.
        }
        catch (Exception ex)
        {
            result = new LaunchFailed($"Couldn't start Tool_Box: {ex.Message}", _launcher.ResolvedPath);
        }

        _starting = false;
        switch (result)
        {
            case LaunchStarted or LaunchAlreadyRunning:
                StartDetail = "";
                SetBanner(BannerKind.Connecting, "Connecting…", null);
                RaiseStartState();
                await PollAsync(queueIfBusy: true);
                break;
            case LaunchFailed f:
                SetBanner(BannerKind.NotRunning, "Tool_Box is not running", f.ResolvedPath);
                StartDetail = f.Reason;
                RaiseStartState();
                break;
        }
    }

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
            _post(() => ApplyPollSafely(conn, null, ct, new AdminUnreachable(ex.Message)));
            return;
        }
        _post(() => ApplyPollSafely(conn, status, ct, null));
    }

    /// <summary>An exception while applying a poll must not kill the app: show a banner and keep polling.</summary>
    private void ApplyPollSafely(HostConnectionResult conn, AdminResult? status, CancellationToken ct, AdminResult? failure)
    {
        try
        {
            ApplyPoll(conn, status, ct, failure);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            SetBanner(BannerKind.Unreachable, "Tool_Box answered in a way this app couldn't handle", ex.GetType().Name + ": " + ex.Message);
            MarkStale(_time.GetUtcNow());
        }
    }

    private void ApplyPoll(HostConnectionResult conn, AdminResult? status, CancellationToken ct, AdminResult? failure)
    {
        if (ct.IsCancellationRequested || _disposed) return;
        DateTimeOffset now = _time.GetUtcNow();

        if (status is AdminOk<StatusDto> ok)
        {
            if (!SyncRows(ok.Value, now))
            {
                SetBanner(BannerKind.Unreachable, "Tool_Box answered in a format this app doesn't understand",
                    $"Likely a version mismatch (host {HostVersionText(ok.Value.Version)}). Restart the host from this app's version.");
                MarkStale(now);
                return;
            }
            SetBanner(BannerKind.Connected, "Connected", null);
            if (!_starting) StartDetail = "";
            return;
        }

        // While our own start is in flight the host is expected to be absent: keep "Starting…".
        if (_starting && conn is HostUnavailable) return;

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
            case (_, AdminProblem { Problem.Code: ProblemInfo.UnreadableCode } p):
                SetBanner(BannerKind.Unreachable, "Tool_Box answered in a format this app doesn't understand",
                    $"Likely a version mismatch (host {HostVersionText(p.Problem.HostVersion)}). Restart the host from this app's version.");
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

    private static string HostVersionText(string? v) => string.IsNullOrWhiteSpace(v) ? "version unknown" : "version " + v;

    /// <summary>
    /// Brings <see cref="Rows"/> in line with the host. Never throws on missing or duplicate ids: such toolsets are
    /// skipped and the method returns false so the caller can say the host is speaking a different dialect.
    /// </summary>
    private bool SyncRows(StatusDto status, DateTimeOffset now)
    {
        var all = (status.Toolsets ?? []).Values.Where(t => t is not null).ToList();
        var wanted = all
            .Where(t => !string.IsNullOrEmpty(t.Id))
            .GroupBy(t => t.Id, StringComparer.Ordinal)
            .Select(g => g.First())
            .OrderBy(t => t.Name ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.Id, StringComparer.Ordinal)
            .ToList();
        bool clean = wanted.Count == all.Count;

        var ids = wanted.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (!ids.Contains(Rows[i].Id)) Rows.RemoveAt(i);

        for (int i = 0; i < wanted.Count; i++)
        {
            AdminToolsetDto dto = wanted[i];
            int at = IndexOf(dto.Id);
            if (at < 0)
            {
                Rows.Insert(i, new ToolsetRowViewModel(dto.Id, OnToggle) { OnOpen = r => RowOpenRequested?.Invoke(r) });
            }
            else if (at != i)
            {
                Rows.Move(at, i);
            }
            ToolsetRowViewModel row = Rows[i];
            row.Update(dto, now);
            row.IsStale = false;
        }
        return clean;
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
            _launchCts.Cancel();
            _timer?.Dispose();
            _timer = null;
            _cts.Cancel();
        }
    }
}
