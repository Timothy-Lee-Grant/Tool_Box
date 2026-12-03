using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using ToolBox.Core.Instance;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Tests.Connection;

/// <summary>Layer 1: the launcher with a fake process starter, a fake clock and a fake probe.</summary>
public sealed class HostLauncherTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-launcher-").FullName;
    private readonly FakeTimeProvider _time = new();
    private readonly FakeStarter _starter = new();
    private bool _probeOk;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static readonly HostCommand Exe = new("/opt/tb/ToolBox.Host", [], "/opt/tb/ToolBox.Host");

    private HostLauncher Launcher(HostCommand? cmd = null, string? instanceDir = null) =>
        new(new HostLocator(_dir, _ => Task.FromResult(_probeOk)), _starter, _time, cmd ?? Exe, instanceDir);

    private void WriteHostJson() =>
        HostInfoFile.Write(_dir, new HostInfo(1, DateTimeOffset.UtcNow, "1.0", "http://127.0.0.1:5000/mcp", "http://127.0.0.1:5001"));

    /// <summary>Runs the launcher while stepping the fake clock in poll-sized steps, with an optional per-step hook.</summary>
    private async Task<LaunchResult> RunAsync(HostLauncher launcher, Action<int>? onStep = null)
    {
        Task<LaunchResult> task = launcher.LaunchAsync(TestContext.Current.CancellationToken);
        for (int i = 0; !task.IsCompleted; i++)
        {
            await Task.Delay(1, TestContext.Current.CancellationToken);
            onStep?.Invoke(i);
            _time.Advance(HostLauncher.PollInterval);
            Assert.True(i < 1000, "launcher never completed");
        }
        return await task;
    }

    [Fact]
    public async Task Cold_start_succeeds_once_host_json_exists_and_the_probe_passes()
    {
        var result = await RunAsync(Launcher(), step =>
        {
            if (step == 3) WriteHostJson();
            if (step == 4) _probeOk = true;
        });

        var started = Assert.IsType<LaunchStarted>(result);
        Assert.Equal(5001, started.Host.AdminUrl.Port);
        Assert.True(_starter.Child.Disposed);
        Assert.False(_starter.Child.Killed);
    }

    [Fact]
    public async Task Host_json_without_a_passing_probe_is_not_ready()
    {
        WriteHostJson();
        var result = await RunAsync(Launcher());
        var failed = Assert.IsType<LaunchFailed>(result);
        Assert.Contains("30 s", failed.Reason);
    }

    [Fact]
    public async Task Timeout_after_30_seconds_names_the_resolved_path()
    {
        DateTimeOffset t0 = _time.GetUtcNow();
        var result = await RunAsync(Launcher());

        var failed = Assert.IsType<LaunchFailed>(result);
        Assert.Contains("/opt/tb/ToolBox.Host", failed.Reason);
        Assert.Equal("/opt/tb/ToolBox.Host", failed.ResolvedPath);
        Assert.True(_time.GetUtcNow() - t0 >= HostLauncher.StartTimeout);
    }

    [Theory]
    [InlineData(2, "bad mode or transport")]
    [InlineData(3, "port is already taken")]
    [InlineData(1, "exited with code 1")]
    [InlineData(0, "exited with code 0")]
    public async Task A_child_that_exits_mid_wait_fails_at_once_with_its_code(int code, string expected)
    {
        DateTimeOffset t0 = _time.GetUtcNow();
        var result = await RunAsync(Launcher(), step => { if (step == 2) _starter.Child.Exit(code); });

        var failed = Assert.IsType<LaunchFailed>(result);
        Assert.Contains(expected, failed.Reason);
        Assert.Contains("/opt/tb/ToolBox.Host", failed.Reason);
        Assert.True(_time.GetUtcNow() - t0 < TimeSpan.FromSeconds(5), "must not wait for the timeout");
    }

    [Fact]
    public async Task Exit_4_is_not_an_error_it_connects_to_the_running_host()
    {
        _starter.Child.Exit(4);
        WriteHostJson();
        _probeOk = true;

        var result = await RunAsync(Launcher());

        Assert.IsType<LaunchAlreadyRunning>(result);
    }

    [Fact]
    public async Task Exit_4_with_host_json_not_ready_keeps_polling_inside_the_same_window()
    {
        _starter.Child.Exit(4);
        var result = await RunAsync(Launcher(), step =>
        {
            if (step == 20) { WriteHostJson(); _probeOk = true; }
        });

        Assert.IsType<LaunchAlreadyRunning>(result);
    }

    [Fact]
    public async Task Exit_4_and_the_other_instance_never_answering_times_out()
    {
        _starter.Child.Exit(4);
        var failed = Assert.IsType<LaunchFailed>(await RunAsync(Launcher()));
        Assert.Contains("holds the lock", failed.Reason);
    }

    [Fact]
    public async Task No_command_fails_with_the_terminal_hint_and_never_starts_a_process()
    {
        var result = await new HostLauncher(new HostLocator(_dir, _ => Task.FromResult(false)), _starter, _time, null)
            .LaunchAsync(TestContext.Current.CancellationToken);

        var failed = Assert.IsType<LaunchFailed>(result);
        Assert.Contains(HostPathResolver.TerminalCommand, failed.Reason);
        Assert.Null(failed.ResolvedPath);
        Assert.Null(_starter.LastStartInfo);
    }

    [Fact]
    public async Task A_starter_that_throws_is_a_failure_naming_the_path()
    {
        _starter.Throw = new InvalidOperationException("no such file");
        var failed = Assert.IsType<LaunchFailed>(await Launcher().LaunchAsync(TestContext.Current.CancellationToken));
        Assert.Contains("no such file", failed.Reason);
        Assert.Contains("/opt/tb/ToolBox.Host", failed.Reason);
    }

    [Fact]
    public async Task Start_info_is_detached_no_redirects_no_shell_and_uses_ArgumentList()
    {
        _starter.Child.Exit(4);
        WriteHostJson(); _probeOk = true;
        await RunAsync(Launcher());

        ProcessStartInfo psi = _starter.LastStartInfo!;
        Assert.False(psi.RedirectStandardOutput);
        Assert.False(psi.RedirectStandardError);
        Assert.False(psi.RedirectStandardInput);
        Assert.False(psi.UseShellExecute);
        Assert.True(psi.CreateNoWindow);
        Assert.Equal("/opt/tb/ToolBox.Host", psi.FileName);
        Assert.Equal(["--mode", "background"], psi.ArgumentList);
    }

    [Fact]
    public async Task A_dll_runs_through_dotnet()
    {
        _starter.Child.Exit(4);
        WriteHostJson(); _probeOk = true;
        await RunAsync(Launcher(HostPathResolver.Resolve("/x/ToolBox.Host.dll", "/gui", _ => true)));

        Assert.Equal("dotnet", _starter.LastStartInfo!.FileName);
        Assert.Equal(["/x/ToolBox.Host.dll", "--mode", "background"], _starter.LastStartInfo.ArgumentList);
    }

    [Fact]
    public async Task Instance_dir_reaches_the_child_only_when_given()
    {
        _starter.Child.Exit(4);
        WriteHostJson(); _probeOk = true;
        await RunAsync(Launcher());
        Assert.False(_starter.LastStartInfo!.Environment.ContainsKey("TOOLBOX_Instance__Dir") &&
                     _starter.LastStartInfo.Environment["TOOLBOX_Instance__Dir"] == "/some/dir");

        await RunAsync(Launcher(instanceDir: "/some/dir"));
        Assert.Equal("/some/dir", _starter.LastStartInfo!.Environment["TOOLBOX_Instance__Dir"]);
    }

    [Fact]
    public async Task Cancellation_stops_waiting_but_never_kills_the_child()
    {
        using var cts = new CancellationTokenSource();
        Task<LaunchResult> task = Launcher().LaunchAsync(cts.Token);
        await cts.CancelAsync();
        _time.Advance(HostLauncher.PollInterval);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.False(_starter.Child.Killed);
    }

    // --- path resolution -------------------------------------------------------------------------------------

    [Fact]
    public void Env_path_wins_and_an_exe_runs_directly()
    {
        var cmd = HostPathResolver.Resolve("/dev/ToolBox.Host.exe", "/gui", p => p is "/dev/ToolBox.Host.exe" or "/gui/ToolBox.Host");
        Assert.Equal("/dev/ToolBox.Host.exe", cmd!.FileName);
        Assert.Empty(cmd.LeadingArguments);
    }

    [Fact]
    public void A_configured_path_that_does_not_exist_is_not_found_with_no_fallback()
    {
        Assert.Null(HostPathResolver.Resolve("/missing/ToolBox.Host", "/gui", p => p == Path.Combine("/gui", "ToolBox.Host")));
    }

    [Fact]
    public void Without_config_it_looks_next_to_the_gui_exe_first_then_dll()
    {
        string exe = Path.Combine("/gui", "ToolBox.Host");
        string dll = Path.Combine("/gui", "ToolBox.Host.dll");
        Assert.Equal(exe, HostPathResolver.Resolve(null, "/gui", p => p == exe || p == dll)!.DisplayPath);
        var viaDll = HostPathResolver.Resolve("", "/gui", p => p == dll)!;
        Assert.Equal("dotnet", viaDll.FileName);
        Assert.Equal([dll], viaDll.LeadingArguments);
        Assert.Null(HostPathResolver.Resolve(null, "/gui", _ => false));
    }

    // --- fakes -----------------------------------------------------------------------------------------------

    private sealed class FakeStarter : IHostProcessStarter
    {
        public FakeProcess Child { get; } = new();
        public ProcessStartInfo? LastStartInfo { get; private set; }
        public Exception? Throw { get; set; }

        public IStartedProcess Start(ProcessStartInfo startInfo)
        {
            if (Throw is not null) throw Throw;
            LastStartInfo = startInfo;
            return Child;
        }
    }

    private sealed class FakeProcess : IStartedProcess
    {
        public bool HasExited { get; private set; }
        public int ExitCode { get; private set; }
        public bool Disposed { get; private set; }
        public bool Killed => false; // the interface has no Kill, so the launcher cannot kill by construction

        public void Exit(int code) { ExitCode = code; HasExited = true; }
        public void Dispose() => Disposed = true;
    }
}
