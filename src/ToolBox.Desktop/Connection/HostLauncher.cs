using ToolBox.Core.Instance;
using System.Diagnostics;
using System.Globalization;

namespace ToolBox.Desktop.Connection;

/// <summary>What <see cref="HostLauncher.LaunchAsync"/> produced. Failures are values the UI renders (ADR-027 style).</summary>
public abstract record LaunchResult;

/// <summary>Our child came up and the host answers: <c>host.json</c> exists and the probe passed.</summary>
public sealed record LaunchStarted(HostRunning Host) : LaunchResult;

/// <summary>The child exited with code 4: another instance holds the lock. Not an error; the host is connected.</summary>
public sealed record LaunchAlreadyRunning(HostRunning Host) : LaunchResult;

/// <summary><paramref name="Reason"/> is one user-facing sentence; <paramref name="ResolvedPath"/> is what we tried to run (null: none found).</summary>
public sealed record LaunchFailed(string Reason, string? ResolvedPath) : LaunchResult;

/// <summary>The seam the home page uses to start the host. Tests fake it.</summary>
public interface IHostLauncher
{
    /// <summary>The host executable we would run, or null if none was found. Shown to the user before and after a start.</summary>
    string? ResolvedPath { get; }

    Task<LaunchResult> LaunchAsync(CancellationToken ct = default);
}

/// <summary>A started child, reduced to what the launcher needs. Disposing it must NOT stop the child.</summary>
public interface IStartedProcess : IDisposable
{
    bool HasExited { get; }
    int ExitCode { get; }
}

public interface IHostProcessStarter
{
    IStartedProcess Start(ProcessStartInfo startInfo);
}

/// <summary>The real starter: <see cref="Process.Start(ProcessStartInfo)"/>.</summary>
public sealed class SystemProcessStarter : IHostProcessStarter
{
    public IStartedProcess Start(ProcessStartInfo startInfo) =>
        new Wrapper(Process.Start(startInfo) ?? throw new InvalidOperationException("The operating system did not start a process."));

    private sealed class Wrapper(Process process) : IStartedProcess
    {
        public bool HasExited => process.HasExited;
        public int ExitCode => process.ExitCode;
        // Process.Dispose releases our handle only; it never kills the child.
        public void Dispose() => process.Dispose();
    }
}

/// <summary>What to run: <see cref="FileName"/> plus leading arguments (<c>dotnet</c> + the dll), and the path shown to the user.</summary>
public sealed record HostCommand(string FileName, IReadOnlyList<string> LeadingArguments, string DisplayPath);

/// <summary>Finds the host executable: <c>TOOLBOX_Host__Path</c> (dev) first, else next to the GUI.</summary>
public static class HostPathResolver
{
    public const string EnvVar = "TOOLBOX_Host__Path";
    public const string TerminalCommand = "dotnet run --project src/ToolBox.Host -- --mode background";

    public static HostCommand? Resolve(string? configuredPath, string baseDirectory, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            string p = configuredPath.Trim();
            return fileExists(p) ? ToCommand(p) : null; // A configured path that is missing is an error, never a silent fallback.
        }

        foreach (string name in new[] { "ToolBox.Host.exe", "ToolBox.Host", "ToolBox.Host.dll" })
        {
            string candidate = Path.Combine(baseDirectory, name);
            if (fileExists(candidate)) return ToCommand(candidate);
        }
        return null;
    }

    private static HostCommand ToCommand(string path) =>
        path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? new HostCommand("dotnet", [path], path)
            : new HostCommand(path, [], path);
}

/// <summary>
/// Starts the background host as a detached child (ADR-029): <c>ToolBox.Host --mode background</c>, no shell, no
/// redirected pipes (a closed pipe could kill the host on a write, and the host must outlive the GUI), no job object.
/// It then polls <see cref="HostLocator"/> until <c>host.json</c> exists AND the probe passes. Failures are reported
/// from the exit code alone: 2 bad mode/transport, 3 port taken, 4 already running (connect, not an error).
/// </summary>
public sealed class HostLauncher : IHostLauncher
{
    public static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);
    public const int AlreadyRunningExitCode = 4;

    private readonly HostLocator _locator;
    private readonly IHostProcessStarter _starter;
    private readonly TimeProvider _time;
    private readonly HostCommand? _command;
    private readonly string? _instanceDir;
    private readonly IReadOnlyDictionary<string, string>? _extraEnvironment;

    /// <param name="instanceDir">Production leaves this null. When set it is passed to the child as TOOLBOX_Instance__Dir (tests).</param>
    /// <param name="extraEnvironment">Test-only extra variables for the child (ports, token path). Production leaves it null.</param>
    public HostLauncher(HostLocator locator, IHostProcessStarter starter, TimeProvider time, HostCommand? command,
        string? instanceDir = null, IReadOnlyDictionary<string, string>? extraEnvironment = null)
    {
        _locator = locator;
        _starter = starter;
        _time = time;
        _command = command;
        _instanceDir = instanceDir;
        _extraEnvironment = extraEnvironment;
    }

    /// <summary>The production launcher: real locator, real processes, path from <see cref="HostPathResolver"/>.</summary>
    public static HostLauncher CreateDefault() => new(
        new HostLocator(), new SystemProcessStarter(), TimeProvider.System,
        HostPathResolver.Resolve(Environment.GetEnvironmentVariable(HostPathResolver.EnvVar), AppContext.BaseDirectory));

    public string? ResolvedPath => _command?.DisplayPath;

    public async Task<LaunchResult> LaunchAsync(CancellationToken ct = default)
    {
        if (_command is null)
        {
            string configured = Environment.GetEnvironmentVariable(HostPathResolver.EnvVar) is { Length: > 0 } v
                ? $" {HostPathResolver.EnvVar} points at '{v}', which does not exist." : "";
            return new LaunchFailed(
                $"Couldn't find the Tool_Box host.{configured} Start it from a terminal: {HostPathResolver.TerminalCommand}", null);
        }

        ProcessStartInfo psi = BuildStartInfo(_command);
        IStartedProcess child;
        try
        {
            child = _starter.Start(psi);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new LaunchFailed($"Couldn't run {_command.DisplayPath}: {ex.Message}", _command.DisplayPath);
        }

        using (child)
        {
            DateTimeOffset deadline = _time.GetUtcNow() + StartTimeout;
            bool lockHeldByOther = false;
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (!lockHeldByOther && child.HasExited)
                {
                    int code = child.ExitCode;
                    if (code != AlreadyRunningExitCode)
                        return new LaunchFailed(DescribeExit(code, _command.DisplayPath), _command.DisplayPath);
                    // Another instance holds the lock; keep polling for its host.json in the same window.
                    lockHeldByOther = true;
                }

                if (await _locator.LocateAsync() is HostRunning running)
                    return lockHeldByOther ? new LaunchAlreadyRunning(running) : new LaunchStarted(running);

                if (_time.GetUtcNow() >= deadline)
                    return new LaunchFailed(lockHeldByOther
                        ? $"Another Tool_Box instance holds the lock, but it did not answer within {StartTimeout.TotalSeconds:0} s."
                        : $"Tool_Box ({_command.DisplayPath}) did not become ready within {StartTimeout.TotalSeconds:0} s.", _command.DisplayPath);

                await Task.Delay(PollInterval, _time, ct);
            }
        }
    }

    private ProcessStartInfo BuildStartInfo(HostCommand command)
    {
        var psi = new ProcessStartInfo(command.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            // Deliberately NO redirection: no pipe for us to leave open when the GUI exits.
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            RedirectStandardInput = false,
        };
        foreach (string a in command.LeadingArguments) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("--mode");
        psi.ArgumentList.Add("background");

        if (_extraEnvironment is not null)
            foreach (var (k, v) in _extraEnvironment) psi.Environment[k] = v;
        if (_instanceDir is not null)
            psi.Environment["TOOLBOX_Instance__Dir"] = _instanceDir;
        return psi;
    }

    private static string DescribeExit(int code, string path) => code switch
    {
        2 => $"Tool_Box ({path}) refused to start: bad mode or transport (exit code 2).",
        3 => $"Tool_Box ({path}) could not start: a port is already taken (exit code 3).",
        _ => string.Create(CultureInfo.InvariantCulture, $"Tool_Box ({path}) exited with code {code} before it was ready."),
    };
}
