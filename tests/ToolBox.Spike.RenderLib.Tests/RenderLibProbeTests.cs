// THROWAWAY spike tests (issue #163). Never merged.
using Xunit.Abstractions;
using ToolBox.Spike.RenderLib;

namespace ToolBox.Spike.RenderLib.Tests;

public sealed class RenderLibProbeTests(ITestOutputHelper output)
{
    internal static string OutDir()
    {
        string? dir = Environment.GetEnvironmentVariable("TOOLBOX_SCREENSHOT_DIR");
        string d = string.IsNullOrEmpty(dir) ? Path.Combine(Path.GetTempPath(), "spike-renderlib") : dir;
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>Runs every probe in-process on this OS. Probe failures are findings, not test failures.</summary>
    [Fact]
    public void Probes_RunOnThisOs_AndWriteResults()
    {
        var results = SpikeRunner.RunAll(OutDir(), "spike-", line => { output.WriteLine(line); Console.WriteLine(line); });
        Assert.NotEmpty(results);
        Assert.True(File.Exists(Path.Combine(OutDir(), "spike-results.json")));
    }
}
