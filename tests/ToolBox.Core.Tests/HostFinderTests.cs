using ToolBox.Core.Instance;

namespace ToolBox.Core.Tests;

public sealed class HostFinderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-core-locator-").FullName;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private static HostInfo Info(string mcp = "http://127.0.0.1:5000/mcp", string admin = "http://127.0.0.1:5001") =>
        new(1234, DateTimeOffset.UtcNow, "1.0.0", mcp, admin);

    private HostFinder Locator(Func<HostInfo, Task<bool>> probe) => new(_dir, probe);

    [Fact]
    public async Task No_host_json_is_NotRunning_and_never_probes()
    {
        int probes = 0;
        var state = await Locator(_ => { probes++; return Task.FromResult(true); }).LocateAsync();

        Assert.IsType<HostNotRunning>(state);
        Assert.Equal(0, probes);
    }

    [Fact]
    public async Task A_live_host_is_Running_with_validated_urls()
    {
        HostInfoFile.Write(_dir, Info());

        var running = Assert.IsType<HostRunning>(await Locator(_ => Task.FromResult(true)).LocateAsync());

        Assert.Equal(5001, running.AdminUrl.Port);
        Assert.Equal(5000, running.McpUrl.Port);
    }

    [Fact]
    public async Task A_stale_file_whose_probe_fails_is_NotRunning()
    {
        HostInfoFile.Write(_dir, Info());

        Assert.IsType<HostNotRunning>(await Locator(_ => Task.FromResult(false)).LocateAsync());
    }

    [Fact]
    public async Task A_corrupt_file_is_NotRunning()
    {
        File.WriteAllText(HostInfoFile.PathIn(_dir), "{ not json");

        Assert.IsType<HostNotRunning>(await Locator(_ => Task.FromResult(true)).LocateAsync());
    }

    [Theory]
    [InlineData("http://evil.example:5000/mcp", "http://127.0.0.1:5001")]
    [InlineData("http://127.0.0.1:5000/mcp", "http://10.0.0.7:5001")]
    [InlineData("http://127.0.0.1:5000/mcp", "http://localhost:5001")]
    public async Task A_non_loopback_url_is_rejected_before_any_request(string mcp, string admin)
    {
        HostInfoFile.Write(_dir, Info(mcp, admin));
        int probes = 0;

        var state = await Locator(_ => { probes++; return Task.FromResult(true); }).LocateAsync();

        Assert.IsType<HostNotRunning>(state);
        Assert.Equal(0, probes); // the probe is the only thing that could send a request
    }

    [Fact]
    public async Task Each_way_of_not_running_has_its_own_typed_reason()
    {
        var none = Assert.IsType<HostNotRunning>(await Locator(_ => Task.FromResult(true)).LocateAsync());
        Assert.Equal(HostNotRunningReason.NoFile, none.Kind);
        Assert.StartsWith("No host.json in", none.Reason);

        HostInfoFile.Write(_dir, Info());
        var stale = Assert.IsType<HostNotRunning>(await Locator(_ => Task.FromResult(false)).LocateAsync());
        Assert.Equal(HostNotRunningReason.NoAnswer, stale.Kind);

        HostInfoFile.Write(_dir, Info("http://evil.example:5000/mcp", "http://127.0.0.1:5001"));
        var tampered = Assert.IsType<HostNotRunning>(await Locator(_ => Task.FromResult(true)).LocateAsync());
        Assert.Equal(HostNotRunningReason.NotLoopback, tampered.Kind);
        Assert.Equal("host.json lists a URL that is not a loopback address; ignored.", tampered.Reason);
    }
}
