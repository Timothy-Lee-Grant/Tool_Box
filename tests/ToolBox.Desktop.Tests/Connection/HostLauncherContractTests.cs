using System.Diagnostics;
using ToolBox.Core.Admin;
using ToolBox.Core.Instance;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Tests.Connection;

/// <summary>
/// Layer 3: the real <see cref="HostLauncher"/> spawning the real built Host (S2-E). Linux runs it in the required
/// e2e job; Windows and macOS run it in the advisory cross-platform job, which is the real-spawn check on those OSes.
/// Every test stops what it started in a finally (graceful /shutdown, then a kill by pid that exists in TEST code only),
/// so a failing assertion never leaves a host holding the lock.
/// </summary>
[Trait("Category", "E2E")]
public sealed class HostLauncherContractTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [E2EFact]
    public async Task Cold_start_survives_the_launcher_and_shutdown_stops_it()
    {
        await using var env = new LauncherEnv();

        var result = await env.NewLauncher().LaunchAsync(Ct);

        var started = Assert.IsType<LaunchStarted>(result);
        Assert.True(File.Exists(env.HostJsonPath));
        // The launcher has returned and disposed its Process object; the child must still be alive and answering.
        Assert.True(await HostProbe.IsRunningAsync(started.Host.Info), "host died when the launcher let go of it");
        Assert.False(Process.GetProcessById(started.Host.Info.Pid).HasExited);

        // Graceful stop, as "Quit and stop host" does it.
        using var client = new AdminClient(started.Host.AdminUrl, new AdminTokenStore(env.TokenPath), timeout: TimeSpan.FromSeconds(15));
        Assert.IsType<AdminAccepted>(await client.ShutdownAsync(Ct));
        await env.WaitUntilGoneAsync(started.Host.Info);
        Assert.False(File.Exists(env.HostJsonPath));
        Assert.IsType<HostNotRunning>(await new HostLocator(env.Dir).LocateAsync());
    }

    [E2EFact]
    public async Task A_second_launch_gets_exit_4_and_connects_to_the_running_host()
    {
        await using var env = new LauncherEnv();
        var first = Assert.IsType<LaunchStarted>(await env.NewLauncher().LaunchAsync(Ct));

        var recorder = new RecordingStarter();
        var second = await env.NewLauncher(recorder).LaunchAsync(Ct);

        // Our new child loses the lock and exits 4 (the protocol). Whether the launcher reports that as AlreadyRunning
        // or sees the existing host.json first (Started) is a race; both mean "connected to the same host".
        HostRunning host = second switch
        {
            LaunchAlreadyRunning a => a.Host,
            LaunchStarted s => s.Host,
            _ => throw new Xunit.Sdk.XunitException("second launch should connect, got " + second),
        };
        Assert.Equal(first.Host.Info.Pid, host.Info.Pid);
        Assert.True(recorder.Child!.WaitForExit(30_000), "the losing child did not exit");
        Assert.Equal(HostLauncher.AlreadyRunningExitCode, recorder.Child.ExitCode);
    }

    [E2EFact]
    public async Task Two_simultaneous_launches_leave_one_host_and_both_end_up_connected()
    {
        await using var env = new LauncherEnv();

        LaunchResult[] results = await Task.WhenAll(env.NewLauncher().LaunchAsync(Ct), env.NewLauncher().LaunchAsync(Ct));

        // The host's single-instance lock picks the winner; the loser exits 4. Which launcher notices first is a race
        // (a loser may see the winner's host.json before it sees its own exit), so both Started and AlreadyRunning are fine.
        HostRunning[] hosts = results.Select(r => r switch
        {
            LaunchStarted s => s.Host,
            LaunchAlreadyRunning a => a.Host,
            LaunchFailed f => throw new Xunit.Sdk.XunitException("a racing launch failed: " + f.Reason),
            _ => throw new InvalidOperationException(),
        }).ToArray();
        Assert.Equal(hosts[0].Info.Pid, hosts[1].Info.Pid);
        Assert.Equal(hosts[0].AdminUrl, hosts[1].AdminUrl);
    }

    [E2EFact]
    public async Task A_host_that_cannot_start_fails_with_its_exit_code_not_a_timeout()
    {
        await using var env = new LauncherEnv();
        // Port 0 is replaced by a port that is already taken, so the host exits 3.
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        int taken = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;

        var failed = Assert.IsType<LaunchFailed>(await env.NewLauncher(("TOOLBOX_Ports__Mcp__Port", taken.ToString())).LaunchAsync(Ct));

        Assert.Contains("exit code 3", failed.Reason);
    }

    /// <summary>Starts for real but keeps the Process so a test can read the child's exit code after the launcher lets go.</summary>
    private sealed class RecordingStarter : IHostProcessStarter
    {
        public Process? Child { get; private set; }

        public IStartedProcess Start(ProcessStartInfo startInfo)
        {
            Child = Process.Start(startInfo) ?? throw new InvalidOperationException("no process");
            return new Handle(Child);
        }

        private sealed class Handle(Process p) : IStartedProcess
        {
            public bool HasExited => p.HasExited;
            public int ExitCode => p.ExitCode;
            public void Dispose() { } // the test owns the Process
        }
    }

    /// <summary>A temp instance dir, a launcher pointed at the built Host, and a cleanup that cannot leave a host behind.</summary>
    private sealed class LauncherEnv : IAsyncDisposable
    {
        public string Dir { get; } = Directory.CreateTempSubdirectory("toolbox-launch-").FullName;
        public string HostJsonPath => Path.Combine(Dir, "host.json");
        public string TokenPath => Path.Combine(Dir, "admin-token");

        public HostLauncher NewLauncher(params (string Key, string Value)[] overrides) => NewLauncher(null, overrides);

        public HostLauncher NewLauncher(IHostProcessStarter? starter, params (string Key, string Value)[] overrides)
        {
            var env = new Dictionary<string, string>
            {
                ["TOOLBOX_Desired__Path"] = Path.Combine(Dir, "desired-state.json"),
                ["TOOLBOX_Admin__TokenPath"] = TokenPath,
                ["TOOLBOX_Ports__Mcp__Port"] = "0",
                ["TOOLBOX_Ports__Admin__Port"] = "0",
                ["TOOLBOX_Ports__Viewer__Port"] = "0",
            };
            foreach (var (k, v) in overrides) env[k] = v;

            HostCommand command = HostPathResolver.Resolve(HostProcess.FindHostDll(), AppContext.BaseDirectory)!;
            return new HostLauncher(new HostLocator(Dir), starter ?? new SystemProcessStarter(), TimeProvider.System, command,
                instanceDir: Dir, extraEnvironment: env);
        }

        public async Task WaitUntilGoneAsync(HostInfo info)
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            while (File.Exists(HostJsonPath) || await HostProbe.IsRunningAsync(info, TimeSpan.FromSeconds(1)))
                await Task.Delay(200, limit.Token);
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                HostInfo? info = HostInfoFile.TryRead(Dir);
                if (info is not null && await HostProbe.IsRunningAsync(info))
                {
                    try
                    {
                        if (Uri.TryCreate(info.AdminUrl, UriKind.Absolute, out Uri? admin))
                        {
                            using var client = new AdminClient(admin, new AdminTokenStore(TokenPath), timeout: TimeSpan.FromSeconds(5));
                            await client.ShutdownAsync();
                        }
                        await WaitUntilGoneAsync(info);
                    }
                    catch (Exception) { /* fall through to the kill */ }
                }
                if (info is not null) KillIfAlive(info.Pid); // test-only fallback; the product never kills by pid
            }
            finally
            {
                try { Directory.Delete(Dir, recursive: true); } catch (Exception) { }
            }
        }

        private static void KillIfAlive(int pid)
        {
            try
            {
                using Process p = Process.GetProcessById(pid);
                if (!p.HasExited) { p.Kill(entireProcessTree: true); p.WaitForExit(10_000); }
            }
            catch (Exception) { /* already gone */ }
        }
    }
}
