using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ToolBox.Core.Health;
using ToolBox.Core.Toolsets;
using ToolBox.Paint.Live;

namespace ToolBox.Paint.Tests.Live;

public class PaintLiveViewerTests
{
    private sealed class Source(Dictionary<string, JsonElement>? values = null) : IToolsetSettingsSource
    {
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) => values ?? [];
    }

    private sealed class CaptureLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Text, Exception? Ex)> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> f)
        { lock (Lines) Lines.Add((level, f(state, ex), ex)); }
    }

    private sealed class Rig : IAsyncDisposable
    {
        public required PaintCanvas Canvas;
        public required PaintLiveViewer Viewer;
        public required ComponentStatusRegistry Status;
        public required CaptureLogger<PaintLiveViewer> Log;
        public int Port => Viewer.Port!.Value;
        public Uri Http(string path = "/") => new($"http://127.0.0.1:{Port}{path}");
        public ValueTask DisposeAsync() => new(Viewer.StopAsync());
    }

    private static async Task<Rig> StartAsync(string address = "127.0.0.1", string port = "0", Dictionary<string, JsonElement>? settings = null)
    {
        var limits = new PaintLimits(new Source(settings));
        var canvas = new PaintCanvas(limits);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { [PaintLiveViewer.PortKey] = port, [PaintLiveViewer.AddressKey] = address }).Build();
        var status = new ComponentStatusRegistry();
        var log = new CaptureLogger<PaintLiveViewer>();
        var viewer = new PaintLiveViewer(canvas, limits, config, status, log);
        await viewer.StartAsync();
        return new Rig { Canvas = canvas, Viewer = viewer, Status = status, Log = log };
    }

    private static async Task<ClientWebSocket> ConnectAsync(Rig rig, string? origin = null)
    {
        var ws = new ClientWebSocket();
        if (origin is not null) ws.Options.SetRequestHeader("Origin", origin);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await ws.ConnectAsync(new Uri($"ws://127.0.0.1:{rig.Port}/ws"), cts.Token);
        return ws;
    }

    private static async Task<JsonElement> ReceiveAsync(ClientWebSocket ws)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[1 << 20];
        var sb = new StringBuilder();
        WebSocketReceiveResult r;
        do
        {
            r = await ws.ReceiveAsync(buffer, cts.Token);
            sb.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
        } while (!r.EndOfMessage);
        return JsonDocument.Parse(sb.ToString()).RootElement.Clone();
    }

    private static string Type(JsonElement m) => m.GetProperty("type").GetString()!;

    private static void Dab(PaintCanvas c, double x = 10) => c.AddStroke(StrokeKind.Path, [new(x, 10)], "#FF0000");

    // ---- serving ----

    [Fact]
    public async Task Serves_the_page_with_a_strict_policy_and_the_scripts_it_needs()
    {
        await using var rig = await StartAsync();
        using var http = new HttpClient();
        var page = await http.GetAsync(rig.Http());
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("default-src 'self'", page.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("<canvas", await page.Content.ReadAsStringAsync());
        foreach (var path in new[] { "/app.js", "/draw.mjs", "/replay.mjs" })
        {
            var r = await http.GetAsync(rig.Http(path));
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Contains("javascript", r.Content.Headers.ContentType!.MediaType);
        }
        Assert.Equal("ok", rig.Status.Snapshot()[PaintLiveViewer.ComponentName]);
        Assert.Equal($"http://127.0.0.1:{rig.Port}/", rig.Viewer.Url);
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("/../PaintLiveViewer.cs")]
    [InlineData("/app.js/../../secret")]
    [InlineData("/index.html")]
    public async Task Unknown_paths_are_404_and_nothing_is_read_from_disk(string path)
    {
        await using var rig = await StartAsync();
        using var http = new HttpClient();
        var r = await http.GetAsync(rig.Http(path));
        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Only_GET_is_allowed()
    {
        await using var rig = await StartAsync();
        using var http = new HttpClient();
        var r = await http.PostAsync(rig.Http(), new StringContent("x"));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, r.StatusCode);
    }

    // ---- Origin and Host (security) ----

    [Fact]
    public async Task A_foreign_Origin_is_refused_on_the_WebSocket_and_the_page()
    {
        await using var rig = await StartAsync();
        await Assert.ThrowsAsync<WebSocketException>(() => ConnectAsync(rig, "http://evil.example"));
        await Assert.ThrowsAsync<WebSocketException>(() => ConnectAsync(rig, "http://127.0.0.1:1"));
        await Assert.ThrowsAsync<WebSocketException>(() => ConnectAsync(rig, "null"));

        using var http = new HttpClient();
        var req = new HttpRequestMessage(HttpMethod.Get, rig.Http());
        req.Headers.Add("Origin", "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(req)).StatusCode);
    }

    [Fact]
    public async Task The_pages_own_origin_and_a_client_without_an_Origin_are_accepted()
    {
        await using var rig = await StartAsync();
        using var own = await ConnectAsync(rig, $"http://localhost:{rig.Port}");
        Assert.Equal("reset", Type(await ReceiveAsync(own)));
        using var none = await ConnectAsync(rig);
        Assert.Equal("reset", Type(await ReceiveAsync(none)));
    }

    [Fact]
    public async Task A_wrong_Host_header_is_refused_even_on_a_wildcard_bind()
    {
        // 0.0.0.0 uses the "+" prefix, so HttpListener itself would answer any Host: only our check stops rebinding.
        await using var rig = await StartAsync(address: "0.0.0.0");
        using var http = new HttpClient();
        var bad = new HttpRequestMessage(HttpMethod.Get, rig.Http());
        bad.Headers.Host = "evil.example";
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(bad)).StatusCode);

        var wrongPort = new HttpRequestMessage(HttpMethod.Get, rig.Http());
        wrongPort.Headers.Host = "localhost:1";
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(wrongPort)).StatusCode);

        var good = new HttpRequestMessage(HttpMethod.Get, rig.Http());
        good.Headers.Host = $"localhost:{rig.Port}";
        Assert.Equal(HttpStatusCode.OK, (await http.SendAsync(good)).StatusCode);
    }

    [Fact]
    public async Task A_wrong_Host_header_never_gets_the_page_on_a_loopback_bind()
    {
        await using var rig = await StartAsync();
        using var http = new HttpClient();
        var bad = new HttpRequestMessage(HttpMethod.Get, rig.Http());
        bad.Headers.Host = "evil.example";
        var r = await http.SendAsync(bad);
        Assert.NotEqual(HttpStatusCode.OK, r.StatusCode);
    }

    [Theory]
    [InlineData("localhost:8096", true)]
    [InlineData("LOCALHOST:8096", true)]
    [InlineData("127.0.0.1:8096", true)]
    [InlineData("[::1]:8096", true)]
    [InlineData("localhost:8097", false)]
    [InlineData("localhost", false)]
    [InlineData("evil.example:8096", false)]
    [InlineData("127.0.0.1.evil.example:8096", false)]
    [InlineData("user@localhost:8096", false)]
    [InlineData("192.168.1.5:8096", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Host_rule(string? host, bool allowed) =>
        Assert.Equal(allowed, PaintLiveViewer.IsOwnAuthority(host, IPAddress.Loopback, 8096));

    [Theory]
    [InlineData("http://localhost:8096", true)]
    [InlineData("http://127.0.0.1:8096", true)]
    [InlineData("https://localhost:8096", false)]
    [InlineData("http://evil.example", false)]
    [InlineData("null", false)]
    [InlineData("http://localhost:8096/path", false)]
    public void Origin_rule(string origin, bool allowed) =>
        Assert.Equal(allowed, PaintLiveViewer.IsOwnOrigin(origin, IPAddress.Loopback, 8096));

    [Fact]
    public void No_Origin_header_is_allowed() => Assert.True(PaintLiveViewer.IsOwnOrigin(null, IPAddress.Loopback, 8096));

    [Fact]
    public void The_bound_lan_address_is_allowed_but_only_when_it_is_the_bound_one() =>
        Assert.True(PaintLiveViewer.IsOwnAuthority("10.0.0.5:8096", IPAddress.Parse("10.0.0.5"), 8096) &&
                    !PaintLiveViewer.IsOwnAuthority("10.0.0.6:8096", IPAddress.Parse("10.0.0.5"), 8096));

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    public void A_wildcard_bound_address_is_never_an_own_host(string wildcard)
    {
        var bound = IPAddress.Parse(wildcard);
        Assert.False(PaintLiveViewer.IsOwnAuthority("0.0.0.0:8096", bound, 8096));
        Assert.False(PaintLiveViewer.IsOwnAuthority("[::]:8096", bound, 8096));
        Assert.False(PaintLiveViewer.IsOwnOrigin("http://0.0.0.0:8096", bound, 8096));
        Assert.True(PaintLiveViewer.IsOwnAuthority("localhost:8096", bound, 8096));
        Assert.True(PaintLiveViewer.IsOwnAuthority("127.0.0.1:8096", bound, 8096));
    }

    // ---- protocol ----

    [Fact]
    public async Task A_joining_browser_gets_reset_then_strokes_and_a_new_stroke_arrives_as_a_delta()
    {
        await using var rig = await StartAsync();
        Dab(rig.Canvas, 10); Dab(rig.Canvas, 20);
        using var ws = await ConnectAsync(rig);

        var reset = await ReceiveAsync(ws);
        Assert.Equal("reset", Type(reset));
        Assert.Equal(1000, reset.GetProperty("width").GetInt32());
        Assert.Equal("#FFFFFF", reset.GetProperty("background").GetString());
        var first = await ReceiveAsync(ws);
        Assert.Equal("strokes", Type(first));
        Assert.Equal(0, first.GetProperty("fromIndex").GetInt32());
        Assert.Equal(2, first.GetProperty("strokes").GetArrayLength());
        Assert.Equal("path", first.GetProperty("strokes")[0].GetProperty("kind").GetString());

        Dab(rig.Canvas, 30);
        var delta = await ReceiveAsync(ws);
        Assert.Equal("strokes", Type(delta));
        Assert.Equal(2, delta.GetProperty("fromIndex").GetInt32());
        Assert.Equal(1, delta.GetProperty("strokes").GetArrayLength());
        Assert.Equal(rig.Canvas.Revision, delta.GetProperty("revision").GetInt64());
    }

    [Fact]
    public async Task An_empty_canvas_sends_only_a_reset()
    {
        await using var rig = await StartAsync();
        using var ws = await ConnectAsync(rig);
        Assert.Equal("reset", Type(await ReceiveAsync(ws)));
        Dab(rig.Canvas);
        Assert.Equal("strokes", Type(await ReceiveAsync(ws)));
    }

    [Fact]
    public async Task Undo_sends_a_reset_followed_by_the_surviving_strokes()
    {
        await using var rig = await StartAsync();
        Dab(rig.Canvas, 10); Dab(rig.Canvas, 20);
        using var ws = await ConnectAsync(rig);
        await ReceiveAsync(ws); await ReceiveAsync(ws);

        rig.Canvas.Undo(1);
        Assert.Equal("reset", Type(await ReceiveAsync(ws)));
        var rest = await ReceiveAsync(ws);
        Assert.Equal(0, rest.GetProperty("fromIndex").GetInt32());
        Assert.Equal(1, rest.GetProperty("strokes").GetArrayLength());
    }

    [Fact]
    public async Task New_canvas_sends_a_reset_with_the_new_background_and_no_strokes()
    {
        await using var rig = await StartAsync();
        Dab(rig.Canvas);
        using var ws = await ConnectAsync(rig);
        await ReceiveAsync(ws); await ReceiveAsync(ws);

        rig.Canvas.Reset("#112233");
        var reset = await ReceiveAsync(ws);
        Assert.Equal("reset", Type(reset));
        Assert.Equal("#112233", reset.GetProperty("background").GetString());
        // Nothing follows an empty canvas; the next stroke is a delta from 0.
        Dab(rig.Canvas);
        var next = await ReceiveAsync(ws);
        Assert.Equal(0, next.GetProperty("fromIndex").GetInt32());
    }

    [Fact]
    public async Task A_disk_load_after_the_viewer_started_reaches_a_late_joiner_as_a_full_snapshot()
    {
        await using var rig = await StartAsync();
        rig.Canvas.Restore(500, "#000000", [new Stroke(StrokeKind.Rect, "#00FF00", 1, 0, "round", [new(0, 0), new(5, 5)])]);
        using var ws = await ConnectAsync(rig);
        var reset = await ReceiveAsync(ws);
        Assert.Equal(500, reset.GetProperty("height").GetInt32());
        Assert.Equal(1, (await ReceiveAsync(ws)).GetProperty("strokes").GetArrayLength());
    }

    [Fact]
    public async Task A_late_joiner_ends_up_with_the_same_strokes_as_one_who_watched()
    {
        await using var rig = await StartAsync();
        using var early = await ConnectAsync(rig);
        await ReceiveAsync(early);
        for (int i = 0; i < 5; i++) { Dab(rig.Canvas, 10 + i); await ReceiveAsync(early); }
        using var late = await ConnectAsync(rig);
        Assert.Equal("reset", Type(await ReceiveAsync(late)));
        var all = await ReceiveAsync(late);
        Assert.Equal(5, all.GetProperty("strokes").GetArrayLength());
        Assert.Equal(rig.Canvas.Revision, all.GetProperty("revision").GetInt64());
    }

    [Fact]
    public async Task A_big_canvas_is_sent_in_chunks_of_at_most_1000_strokes()
    {
        var settings = new Dictionary<string, JsonElement> { ["maxStrokes"] = JsonDocument.Parse("5000").RootElement };
        await using var rig = await StartAsync(settings: settings);
        for (int i = 0; i < 2500; i++) Dab(rig.Canvas, i % 900);
        using var ws = await ConnectAsync(rig);
        await ReceiveAsync(ws);
        var sizes = new List<int>();
        while (sizes.Sum() < 2500) sizes.Add((await ReceiveAsync(ws)).GetProperty("strokes").GetArrayLength());
        Assert.Equal([1000, 1000, 500], sizes);
    }

    // ---- back-pressure and lifecycle ----

    [Fact]
    public async Task A_client_that_never_reads_cannot_slow_the_tool_calls_and_is_dropped()
    {
        var settings = new Dictionary<string, JsonElement> { ["maxPointsPerStroke"] = JsonDocument.Parse("2000").RootElement };
        await using var rig = await StartAsync(settings: settings);
        using var ws = await ConnectAsync(rig); // connected, but never calls Receive
        await Task.Delay(200);
        Assert.Equal(1, rig.Viewer.ClientCount);

        var points = Enumerable.Range(0, 2000).Select(i => new PaintPoint(i % 1000, (i * 7) % 1000)).ToArray();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 400; i++) rig.Canvas.AddStroke(StrokeKind.Path, points, "#0000FF", 1, 2);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"400 strokes took {sw.Elapsed}: Changed must not wait for the viewer");
        Assert.Equal(401L - 1, rig.Canvas.Revision);

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (rig.Viewer.ClientCount > 0 && DateTime.UtcNow < deadline) await Task.Delay(100);
        Assert.Equal(0, rig.Viewer.ClientCount);
    }

    [Fact]
    public async Task A_taken_port_degrades_visibly_with_one_clear_line_and_no_exception()
    {
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        int taken = ((IPEndPoint)blocker.LocalEndpoint).Port;

        await using var rig = await StartAsync(port: taken.ToString());
        Assert.Null(rig.Viewer.Port);
        Assert.Null(rig.Viewer.Url);
        Assert.Equal($"unavailable: port {taken} in use", rig.Status.Snapshot()[PaintLiveViewer.ComponentName]);
        var warnings = rig.Log.Lines.Where(l => l.Level == LogLevel.Warning).ToList();
        var line = Assert.Single(warnings);
        Assert.Contains(taken.ToString(), line.Text);
        Assert.Contains("already in use", line.Text);
        Assert.Contains("Paint tools still work", line.Text);
        Assert.Null(line.Ex);

        // The tools still work.
        Assert.True(rig.Canvas.AddStroke(StrokeKind.Path, [new(1, 1)], "#000000").Succeeded);
    }

    [Fact]
    public async Task The_viewerPort_setting_wins_over_the_port_table_and_a_taken_one_degrades()
    {
        using var blocker = new TcpListener(IPAddress.Loopback, 0);
        blocker.Start();
        int taken = ((IPEndPoint)blocker.LocalEndpoint).Port;
        var settings = new Dictionary<string, JsonElement> { ["viewerPort"] = JsonDocument.Parse(taken.ToString()).RootElement };
        // The table says port 0 (free); the setting says the taken one, and the setting wins.
        if (taken < 1024) return; // the setting's range is 1024+, so the OS gave a port we cannot express
        await using var rig = await StartAsync(port: "0", settings: settings);
        Assert.Null(rig.Viewer.Port);
        Assert.Contains($"port {taken}", rig.Status.Snapshot()[PaintLiveViewer.ComponentName]);
        Assert.Contains("viewerPort", rig.Log.Lines.Single(l => l.Level == LogLevel.Warning).Text);
    }

    [Fact]
    public async Task A_missing_address_degrades_instead_of_throwing()
    {
        await using var rig = await StartAsync(address: "not-an-ip");
        Assert.Null(rig.Viewer.Port);
        Assert.StartsWith("unavailable", rig.Status.Snapshot()[PaintLiveViewer.ComponentName]);
    }

    [Fact]
    public async Task Stop_releases_the_port_removes_the_status_keeps_the_canvas_and_start_works_again()
    {
        var rig = await StartAsync();
        Dab(rig.Canvas);
        int port = rig.Port;
        await rig.Viewer.StopAsync();
        Assert.Null(rig.Viewer.Port);
        Assert.False(rig.Status.Snapshot().ContainsKey(PaintLiveViewer.ComponentName));
        Assert.Single(rig.Canvas.Snapshot().Strokes);
        using (var probe = new TcpListener(IPAddress.Loopback, port)) probe.Start(); // free again

        await rig.Viewer.StartAsync();
        using var ws = await ConnectAsync(rig);
        Assert.Equal("reset", Type(await ReceiveAsync(ws)));
        Assert.Equal(1, (await ReceiveAsync(ws)).GetProperty("strokes").GetArrayLength());
        await rig.Viewer.StopAsync();
    }

    [Fact]
    public async Task Stop_and_a_double_Start_are_safe()
    {
        var limits = new PaintLimits(new Source());
        var viewer = new PaintLiveViewer(new PaintCanvas(limits), limits, new ConfigurationBuilder().Build(), new ComponentStatusRegistry(), new CaptureLogger<PaintLiveViewer>());
        await viewer.StopAsync();
        await viewer.StartAsync(); // not configured: degrades
        await viewer.StopAsync();
    }

    [Fact]
    public async Task canvas_info_names_the_viewer_only_while_it_is_up()
    {
        await using var rig = await StartAsync();
        var limits = new PaintLimits(new Source());
        var tools = new PaintTools(rig.Canvas, new PaintViewer(rig.Canvas, limits), rig.Viewer);
        Assert.Contains($"Live viewer: http://127.0.0.1:{rig.Port}/", tools.CanvasInfo());
        await rig.Viewer.StopAsync();
        Assert.DoesNotContain("Live viewer", tools.CanvasInfo());
    }
}

public class PaintWireTests
{
    private static Stroke S(double x, int points = 2) =>
        new(StrokeKind.Path, "#000000", 1, 4, "round", [.. Enumerable.Range(0, points).Select(_ => new PaintPoint(x, x))]);

    private static PaintSnapshot Snap(string bg, params Stroke[] s) => new(1000, 1000, bg, s, 1);

    [Fact]
    public void Appending_is_a_delta_and_everything_else_needs_a_reset()
    {
        var a = S(1); var b = S(2); var c = S(3);
        Assert.True(PaintWire.IsAppendOnly(Snap("#FFFFFF", a, b), Snap("#FFFFFF", a, b, c)));
        Assert.True(PaintWire.IsAppendOnly(Snap("#FFFFFF", a), Snap("#FFFFFF", a)));
        Assert.False(PaintWire.IsAppendOnly(Snap("#FFFFFF", a, b), Snap("#FFFFFF", a)));          // undo
        Assert.False(PaintWire.IsAppendOnly(Snap("#FFFFFF", a, b), Snap("#FFFFFF", a, c)));       // undo then draw: same count, different stroke
        Assert.False(PaintWire.IsAppendOnly(Snap("#FFFFFF", a), Snap("#000000", a)));              // new background
        Assert.False(PaintWire.IsAppendOnly(Snap("#FFFFFF", a), new PaintSnapshot(1000, 500, "#FFFFFF", [a], 2))); // new height
    }

    [Fact]
    public void Chunks_never_exceed_1000_strokes_or_about_50000_points_and_never_split_a_stroke()
    {
        var many = Enumerable.Range(0, 2500).Select(i => S(i % 100)).ToArray();
        Assert.Equal([(0, 1000), (1000, 2000), (2000, 2500)], PaintWire.Chunks(many, 0));

        var long1 = Enumerable.Range(0, 5).Select(i => S(i, 20_000)).ToArray();
        Assert.Equal([(0, 2), (2, 4), (4, 5)], PaintWire.Chunks(long1, 0));
        Assert.Equal([(3, 5)], PaintWire.Chunks(long1, 3));
        Assert.Empty(PaintWire.Chunks(long1, 5));
    }

    [Fact]
    public void A_stroke_is_written_with_lowercase_kind_point_pairs_and_no_null_fields()
    {
        var json = PaintWire.Strokes([new Stroke(StrokeKind.Gradient, "#FF0000", 0.5, 0, "round", [new(0, 0), new(10, 0)], "#0000FF", "linear")], 0, 1, 7);
        using var doc = JsonDocument.Parse(json);
        var s = doc.RootElement.GetProperty("strokes")[0];
        Assert.Equal("gradient", s.GetProperty("kind").GetString());
        Assert.Equal(10, s.GetProperty("points")[1][0].GetDouble());
        Assert.Equal("linear", s.GetProperty("shape").GetString());
        var plain = JsonDocument.Parse(PaintWire.Strokes([S(1)], 0, 1, 1)).RootElement.GetProperty("strokes")[0];
        Assert.False(plain.TryGetProperty("color2", out _));
    }
}
