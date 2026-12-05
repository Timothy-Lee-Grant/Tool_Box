using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Time.Testing;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Tests.Home;
using ToolBox.Desktop.Tray;

namespace ToolBox.Desktop.Tests.Tray;

/// <summary>Layer 2 (headless): close-to-tray and the tray menu's actions. The icon itself is a manual check.</summary>
public class CloseToTrayTests
{
    private readonly FakeHostConnection _conn = new();
    private readonly FakeTimeProvider _time = new();
    private readonly MainWindowViewModel _vm;
    private readonly MainWindow _window;

    public CloseToTrayTests()
    {
        var home = new HomeViewModel(_conn, _time, a => a());
        _vm = new MainWindowViewModel(home, _conn, _time);
        _window = new MainWindow { DataContext = _vm, CloseToTray = true };
    }

    [AvaloniaFact]
    public void Clicking_X_hides_the_window_and_polling_stops()
    {
        _window.Show();
        Assert.True(_vm.Home.IsPolling);

        _window.Close(); // reason WindowClosing = the user's X

        Assert.False(_window.IsVisible);
        Assert.False(_vm.Home.IsPolling);
        int calls = _conn.ConnectCalls;
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(calls, _conn.ConnectCalls);
    }

    [AvaloniaFact]
    public void Open_shows_the_hidden_window_again_and_polling_resumes()
    {
        _window.Show();
        _window.Close();
        Assert.False(_vm.Home.IsPolling);

        new TrayController(_window).Open();

        Assert.True(_window.IsVisible);
        Assert.True(_vm.Home.IsPolling);
    }

    [AvaloniaFact]
    public void Open_restores_a_minimised_window()
    {
        _window.Show();
        _window.WindowState = WindowState.Minimized;

        new TrayController(_window).Open();

        Assert.Equal(WindowState.Normal, _window.WindowState);
    }

    [AvaloniaFact]
    public void Quit_really_closes_and_disposes_home()
    {
        _window.Show();

        new TrayController(_window).Quit();

        Assert.False(_window.IsVisible);
        Assert.False(_vm.Home.IsPolling);
        // Disposed: showing again must not restart polling.
        _vm.Home.SetVisible(true);
        Assert.False(_vm.Home.IsPolling);
    }

    [AvaloniaFact]
    public void The_File_menu_quit_also_really_quits_instead_of_hiding()
    {
        _window.Show();

        _window.Quit();

        Assert.False(_window.IsVisible);
        Assert.Equal(0, _conn.Client.ShutdownCalls); // leave the host running
    }

    [AvaloniaFact]
    public void Without_a_tray_X_closes_the_window_as_before()
    {
        _window.CloseToTray = false;
        _window.Show();

        _window.Close();

        Assert.False(_window.IsVisible);
        _vm.Home.SetVisible(true);
        Assert.False(_vm.Home.IsPolling); // disposed => the app is exiting
    }

    [AvaloniaFact]
    public async Task Stop_host_shows_the_window_confirms_and_stops_but_keeps_the_gui()
    {
        _conn.Client.OnShutdown = () => _conn.Result = new HostUnavailable("gone");
        _window.Show();
        _window.Close();
        bool windowVisibleDuringConfirm = false;
        var tray = new TrayController(_window, w => { windowVisibleDuringConfirm = w.IsVisible; return Task.FromResult(true); });

        await tray.StopHostAsync();

        Assert.True(windowVisibleDuringConfirm);
        Assert.Equal(1, _conn.Client.ShutdownCalls);
        Assert.True(_window.IsVisible); // the GUI is still there
    }

    [AvaloniaFact]
    public async Task Stop_host_cancelled_at_the_confirmation_does_nothing()
    {
        var tray = new TrayController(_window, _ => Task.FromResult(false));

        await tray.StopHostAsync();

        Assert.Equal(0, _conn.Client.ShutdownCalls);
    }

    [AvaloniaFact]
    public async Task Stop_host_with_no_host_reports_nothing_running()
    {
        _conn.Result = new HostUnavailable("none");
        var tray = new TrayController(_window, _ => Task.FromResult(true));

        await tray.StopHostAsync();

        Assert.Equal(TrayController.NothingRunningText, _vm.QuitError);
        Assert.Equal(0, _conn.Client.ShutdownCalls);
    }

    [AvaloniaFact]
    public async Task A_second_launch_signal_shows_a_hidden_window()
    {
        string dir = Path.Combine(Path.GetTempPath(), "toolbox-si-" + Guid.NewGuid().ToString("N"));
        string name = "ToolBoxTest." + Guid.NewGuid().ToString("N")[..8];
        using var first = SingleInstance.TryClaim(name, dir);
        Assert.NotNull(first);
        _window.Show();
        _window.Close();
        first!.SetActivatedHandler(() => Avalonia.Threading.Dispatcher.UIThread.Post(_window.ShowFromTray));

        Assert.True(await SingleInstance.SignalAsync(name, TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));
        for (int i = 0; i < 100 && !_window.IsVisible; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        Assert.True(_window.IsVisible);
        try { Directory.Delete(dir, true); } catch (IOException) { }
    }
}
