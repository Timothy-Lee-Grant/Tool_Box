using ToolBox.Desktop.Friends.Launch;

namespace ToolBox.Desktop.Tests.Friends.Launch;

public sealed class FakeLaunchEnvironment : ILaunchEnvironment
{
    public Dictionary<string, string> Env { get; } = [];
    public HashSet<string> Files { get; } = [];
    public string AppBaseDirectory { get; set; } = "/Applications/ToolBox/";
    public string? ProcessPath { get; set; }
    public string RuntimeDirectory { get; set; } = "/nonexistent/shared/Microsoft.NETCore.App/10.0.0/";
    public bool IsMacOS { get; set; } = true;
    public bool IsWindows { get; set; }
    public string LaunchFolder { get; set; } = "/tmp/never";

    public string? GetEnv(string name) => Env.GetValueOrDefault(name);
    public bool FileExists(string path) => Files.Contains(path);
    public bool DirectoryExists(string path) => Files.Any(f => f.StartsWith(path.TrimEnd('/') + "/", StringComparison.Ordinal));
}

public sealed class FakeProcessRunner : IProcessRunner
{
    public List<(string File, string[] Args)> Calls { get; } = [];
    public int ExitCode { get; set; }
    public bool Throw { get; set; }
    /// <summary>Called with the script path while "open" runs, so a test can read the file before it is deleted.</summary>
    public Action<string>? OnRun { get; set; }

    public Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
    {
        Calls.Add((fileName, [.. arguments]));
        if (Throw) throw new System.ComponentModel.Win32Exception("no open");
        OnRun?.Invoke(arguments[^1]);
        return Task.FromResult(ExitCode);
    }
}
