using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Time.Testing;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Tests.Home;

namespace ToolBox.Desktop.Tests;

/// <summary>Layer 1/2: the Quit menu's logic. Closing never stops the host; stopping goes through /shutdown only.</summary>
public class MainWindowQuitTests
{
    private readonly FakeHostConnection _conn = new();
    private readonly FakeTimeProvider _time = new();
    private readonly MainWindowViewModel _vm;

    public MainWindowQuitTests()
    {
        var home = new HomeViewModel(_conn, _time, a => a());
        _vm = new MainWindowViewModel(home, _conn, _time);
    }

    [AvaloniaFact]
    public void Closing_the_window_never_calls_shutdown()
    {
        var window = new MainWindow { DataContext = _vm };
        window.Show();
        window.Close();

        Assert.Equal(0, _conn.Client.ShutdownCalls);
    }

    [Fact]
    public async Task Stop_posts_shutdown_then_waits_for_the_host_to_go_away()
    {
        _conn.Client.OnShutdown = () => _conn.Result = new HostUnavailable("gone");

        Assert.Equal(StopOutcome.Stopped, await _vm.StopHostAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, _conn.Client.ShutdownCalls);
        Assert.False(_vm.HasQuitError);
    }

    [Fact]
    public async Task A_host_that_keeps_answering_keeps_the_window_open_with_a_message()
    {
        Task<StopOutcome> stop = _vm.StopHostAsync(TestContext.Current.CancellationToken);
        for (int i = 0; !stop.IsCompleted && i < 1000; i++)
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
            _time.Advance(TimeSpan.FromMilliseconds(200));
        }

        Assert.Equal(StopOutcome.Failed, await stop);
        Assert.Contains("still answering", _vm.QuitError);
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task A_failed_shutdown_keeps_the_window_open_and_says_why(AdminResult result, string expected)
    {
        _conn.Client.ShutdownResult = result;

        Assert.Equal(StopOutcome.Failed, await _vm.StopHostAsync(TestContext.Current.CancellationToken));

        Assert.Contains(expected, _vm.QuitError);
        Assert.True(_vm.HasQuitError);
    }

    public static TheoryData<AdminResult, string> Failures => new()
    {
        { new AdminTokenUnavailable("/t/token"), "/t/token" },
        { new AdminUnauthorized(), "refused" },
        { new AdminUnreachable("refused"), "Can't reach" },
        { new AdminProblem(new ProblemInfo(500, "Boom", null)), "HTTP 500" },
    };

    [Fact]
    public async Task Nothing_running_means_nothing_to_stop_and_quit_proceeds()
    {
        _conn.Result = new HostUnavailable("none");
        Assert.Equal(StopOutcome.NothingRunning, await _vm.StopHostAsync(TestContext.Current.CancellationToken));
        Assert.Equal(0, _conn.Client.ShutdownCalls);
    }

    [Fact]
    public void The_confirmation_says_it_stops_any_host()
    {
        Assert.Contains("even if this window did not start it", MainWindowViewModel.StopConfirmText);
    }
}
