using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ToolBox.Desktop.Friends.Launch;

/// <summary>Everything the launcher code reads from the machine, so each branch can be tested with a fake.</summary>
public interface ILaunchEnvironment
{
    string? GetEnv(string name);
    bool FileExists(string path);
    bool DirectoryExists(string path);
    /// <summary>Directory of the running GUI (<c>AppContext.BaseDirectory</c>).</summary>
    string AppBaseDirectory { get; }
    string? ProcessPath { get; }
    /// <summary><c>RuntimeEnvironment.GetRuntimeDirectory()</c>: <c>&lt;root&gt;/shared/Microsoft.NETCore.App/&lt;version&gt;/</c>.</summary>
    string RuntimeDirectory { get; }
    bool IsMacOS { get; }
    bool IsWindows { get; }
    /// <summary>The per-user folder that holds launch scripts (<c>LocalApplicationData/ToolBox/launch</c>).</summary>
    string LaunchFolder { get; }
}

public sealed class SystemLaunchEnvironment : ILaunchEnvironment
{
    public string? GetEnv(string name) => Environment.GetEnvironmentVariable(name);
    public bool FileExists(string path) => File.Exists(path);
    public bool DirectoryExists(string path) => Directory.Exists(path);
    public string AppBaseDirectory => AppContext.BaseDirectory;
    public string? ProcessPath => Environment.ProcessPath;
    public string RuntimeDirectory => RuntimeEnvironment.GetRuntimeDirectory();
    public bool IsMacOS => OperatingSystem.IsMacOS();
    public bool IsWindows => OperatingSystem.IsWindows();
    public string LaunchFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolBox", "launch");
}

/// <summary>Runs one program with an argument LIST (never a command string) and reports its exit code.</summary>
public interface IProcessRunner
{
    /// <summary>Throws if the program can't be started. Waits for exit (up to a timeout) because <c>open</c> returns at once.</summary>
    Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default);
}

public sealed class SystemProcessRunner : IProcessRunner
{
    public async Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo(fileName) { UseShellExecute = false };
        foreach (string a in arguments) psi.ArgumentList.Add(a); // no shell parses these
        using Process p = Process.Start(psi) ?? throw new InvalidOperationException("The process did not start.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await p.WaitForExitAsync(timeout.Token);
        return p.ExitCode;
    }
}
