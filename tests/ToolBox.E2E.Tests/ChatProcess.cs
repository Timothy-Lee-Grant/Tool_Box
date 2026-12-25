using System.Collections;
using System.Diagnostics;

namespace ToolBox.E2E.Tests;

/// <summary>
/// Runs the built <c>toolbox-chat.dll</c> as a child process with piped stdin, the way a script would, and reports its exit
/// code and output. Black box like <see cref="HostProcess"/>: the instance dir and token path come only from the same two
/// environment variables a user would set, and no Chat type is reachable from this project.
/// </summary>
public static class ChatProcess
{
    public sealed record Result(int ExitCode, string Output);

    public static async Task<Result> RunAsync(string instanceDir, string stdin, TimeSpan timeout, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add(FindChatDll());
        foreach (string a in args) psi.ArgumentList.Add(a);

        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
        {
            string key = (string)e.Key;
            if (key.StartsWith("TOOLBOX_", StringComparison.OrdinalIgnoreCase)) psi.Environment.Remove(key);
        }
        psi.Environment["TOOLBOX_Instance__Dir"] = instanceDir;
        psi.Environment["TOOLBOX_Admin__TokenPath"] = Path.Combine(instanceDir, "admin-token");

        using Process p = Process.Start(psi) ?? throw new InvalidOperationException("could not start toolbox-chat");
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            Task<string> stdout = p.StandardOutput.ReadToEndAsync(cts.Token);
            Task<string> stderr = p.StandardError.ReadToEndAsync(cts.Token);
            await p.StandardInput.WriteAsync(stdin);
            p.StandardInput.Close();
            await p.WaitForExitAsync(cts.Token);
            return new Result(p.ExitCode, await stdout + await stderr);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw new TimeoutException($"toolbox-chat did not exit within {timeout.TotalSeconds:0}s");
        }
    }

    /// <summary>The built toolbox-chat, found beside this test's own build configuration (Debug/Release).</summary>
    public static string FindChatDll()
    {
        string config = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).Parent!.Name;
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (!File.Exists(Path.Combine(d.FullName, "ToolBox.slnx"))) continue;
            string candidate = Path.Combine(d.FullName, "src", "ToolBox.Chat", "bin", config, "net10.0", "toolbox-chat.dll");
            if (File.Exists(candidate)) return candidate;
            throw new FileNotFoundException($"toolbox-chat not built for configuration '{config}': {candidate}");
        }
        throw new FileNotFoundException("Could not find the repo root (ToolBox.slnx) above " + AppContext.BaseDirectory);
    }
}
