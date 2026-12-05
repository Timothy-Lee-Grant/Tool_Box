// THROWAWAY spike tests (issue #163). Never merged.
using System.Diagnostics;
using System.Text;
using Xunit.Abstractions;

namespace ToolBox.Spike.RenderLib.Tests;

/// <summary>Skipped unless TOOLBOX_E2E=1 (the e2e job; Category=E2E).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SpikeE2EFactAttribute : FactAttribute
{
    public SpikeE2EFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("TOOLBOX_E2E") != "1") Skip = "E2E test: set TOOLBOX_E2E=1 to run.";
    }
}

/// <summary>
/// Skipped unless on Linux with TOOLBOX_SCREENSHOT_DIR set (the build-and-test job), so the Docker PNGs reach the
/// desktop-screenshots artifact: the e2e job uploads nothing and we may not edit workflows.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SpikeLinuxScreenshotFactAttribute : FactAttribute
{
    public SpikeLinuxScreenshotFactAttribute()
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TOOLBOX_SCREENSHOT_DIR")))
            Skip = "Needs Linux with TOOLBOX_SCREENSHOT_DIR set.";
    }
}

public sealed class DockerProofTests(ITestOutputHelper output)
{
    [Trait("Category", "E2E")]
    [SpikeE2EFact]
    public Task Runner_LoadsAndRenders_InAspNetImage_AsNonRoot() => Prove();

    [SpikeLinuxScreenshotFact]
    public Task Runner_InDocker_WritesArtifacts() => Prove();

    private async Task Prove()
    {
        string work = Path.Combine(Path.GetTempPath(), "spike-docker-" + Guid.NewGuid().ToString("N"));
        string ctx = Path.Combine(work, "ctx");
        string root = FindRepoRoot();
        CopyDir(Path.Combine(root, "tests", "ToolBox.Spike.RenderLib.Runner"), Path.Combine(ctx, "ToolBox.Spike.RenderLib.Runner"));
        File.Copy(Path.Combine(root, "Directory.Build.props"), Path.Combine(ctx, "Directory.Build.props"));
        File.Copy(Path.Combine(root, "tests", "ToolBox.Spike.RenderLib.Tests", "Docker", "Dockerfile"), Path.Combine(ctx, "Dockerfile"));
        const string image = "spike-renderlib:ci";
        string name = "spike-renderlib-" + Guid.NewGuid().ToString("N")[..8];
        string outHost = Path.Combine(work, "out");
        Directory.CreateDirectory(outHost);
        try
        {
            await Docker(TimeSpan.FromMinutes(10), "build", "-t", image, ctx);
            string log = await Docker(TimeSpan.FromMinutes(3), "run", "--name", name, image);
            output.WriteLine(log);
            Console.WriteLine(log);
            await Docker(TimeSpan.FromMinutes(1), "cp", $"{name}:/out/.", outHost);
            foreach (string f in Directory.GetFiles(outHost))
                File.Copy(f, Path.Combine(RenderLibProbeTests.OutDir(), Path.GetFileName(f)), overwrite: true);
            Assert.Contains("[skia] load:", log);
            Assert.True(File.Exists(Path.Combine(outHost, "docker-results.json")));
        }
        finally
        {
            try { await Docker(TimeSpan.FromMinutes(1), "rm", "-f", name); } catch { /* best effort */ }
        }
    }

    private static async Task<string> Docker(TimeSpan timeout, params string[] args)
    {
        var psi = new ProcessStartInfo("docker") { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("docker did not start");
        var sb = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var cts = new CancellationTokenSource(timeout);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { p.Kill(true); throw new TimeoutException($"docker {string.Join(' ', args)} timed out"); }
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException($"docker {string.Join(' ', args)} exited {p.ExitCode}:\n{sb}");
        return sb.ToString();
    }

    private static string FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "ToolBox.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    private static void CopyDir(string from, string to)
    {
        foreach (string f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(from, f);
            if (rel.StartsWith("bin" + Path.DirectorySeparatorChar) || rel.StartsWith("obj" + Path.DirectorySeparatorChar)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(to, rel))!);
            File.Copy(f, Path.Combine(to, rel));
        }
    }
}
