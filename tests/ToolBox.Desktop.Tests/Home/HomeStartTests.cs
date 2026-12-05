using Microsoft.Extensions.Time.Testing;
using ToolBox.Core.Instance;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Tests.Home;

/// <summary>Layer 1: the Start button's behaviour with a fake launcher. No Avalonia, no process.</summary>
public class HomeStartTests
{
    private readonly FakeHostConnection _conn = new() ;
    private readonly FakeTimeProvider _time = new();
    private readonly FakeLauncher _launcher = new();
    private readonly HomeViewModel _vm;

    public HomeStartTests()
    {
        _conn.Result = new HostUnavailable("no host.json");
        _vm = new HomeViewModel(_conn, _time, a => a(), _launcher);
    }

    private static HostRunning Running() => new(
        new HostInfo(1, DateTimeOffset.UtcNow, "1", "http://127.0.0.1:1/mcp", "http://127.0.0.1:2"),
        new Uri("http://127.0.0.1:1/mcp"), new Uri("http://127.0.0.1:2"));

    [Fact]
    public async Task Start_is_offered_when_not_running_and_hidden_when_connected()
    {
        await _vm.PollAsync();
        Assert.True(_vm.ShowStart);
        Assert.True(_vm.CanStart);

        _conn.Result = new HostConnected(_conn.Client);
        await _vm.PollAsync();
        Assert.False(_vm.ShowStart);
        Assert.False(_vm.CanStart);
    }

    [Fact]
    public void Without_a_launcher_there_is_no_Start()
    {
        var vm = new HomeViewModel(_conn, _time, a => a());
        Assert.False(vm.ShowStart);
        Assert.False(vm.CanStart);
    }

    [Fact]
    public async Task While_a_start_is_in_flight_it_is_disabled_shows_the_path_and_polls_do_not_overwrite_it()
    {
        _launcher.Gate = new TaskCompletionSource<LaunchResult>();
        Task start = _vm.StartAsync();

        Assert.True(_vm.IsStarting);
        Assert.False(_vm.CanStart);
        Assert.False(_vm.StartCommand.CanExecute(null));
        Assert.Equal(BannerKind.Starting, _vm.Banner);
        Assert.Contains("/opt/tb/ToolBox.Host", _vm.StartDetail);

        await _vm.PollAsync(); // host still absent
        Assert.Equal(BannerKind.Starting, _vm.Banner);

        await _vm.StartAsync(); // double click
        Assert.Equal(1, _launcher.Calls);

        _launcher.Gate.SetResult(new LaunchFailed("nope", "/opt/tb/ToolBox.Host"));
        await start;
        Assert.False(_vm.IsStarting);
        Assert.True(_vm.CanStart);
    }

    [Fact]
    public async Task A_failure_shows_the_reason_and_stays_not_running()
    {
        _launcher.Result = new LaunchFailed($"Couldn't find the host. Start it from a terminal: {HostPathResolver.TerminalCommand}", null);
        await _vm.StartAsync();

        Assert.Equal(BannerKind.NotRunning, _vm.Banner);
        Assert.Contains(HostPathResolver.TerminalCommand, _vm.StartDetail);
        Assert.True(_vm.HasStartDetail);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Started_and_AlreadyRunning_both_connect_and_poll_once(bool already)
    {
        _launcher.Result = already ? new LaunchAlreadyRunning(Running()) : new LaunchStarted(Running());
        _conn.Result = new HostConnected(_conn.Client);
        _conn.Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("a", "Alpha", "on"));

        await _vm.StartAsync();

        Assert.Equal(BannerKind.Connected, _vm.Banner);
        Assert.False(_vm.HasStartDetail);
        Assert.Single(_vm.Rows);
    }

    [Fact]
    public async Task Dispose_cancels_a_waiting_start_without_error()
    {
        _launcher.Gate = new TaskCompletionSource<LaunchResult>();
        Task start = _vm.StartAsync();
        _vm.Dispose();
        _launcher.Gate.SetException(new OperationCanceledException());
        await start;
        Assert.False(_vm.IsStarting);
    }

    private sealed class FakeLauncher : IHostLauncher
    {
        public string? ResolvedPath => "/opt/tb/ToolBox.Host";
        public LaunchResult Result { get; set; } = new LaunchFailed("unset", null);
        public TaskCompletionSource<LaunchResult>? Gate { get; set; }
        public int Calls;

        public Task<LaunchResult> LaunchAsync(CancellationToken ct = default)
        {
            Calls++;
            return Gate?.Task ?? Task.FromResult(Result);
        }
    }
}
