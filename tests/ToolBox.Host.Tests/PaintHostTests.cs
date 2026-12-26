using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using ToolBox.Core.Toolsets;
using ToolBox.Paint;

namespace ToolBox.Host.Tests;

/// <summary>
/// #165 step 2, through the real host: Paint is in the catalog but opt-in, toggles at runtime, keeps its
/// painting across off/on, validates its settings on the real PUT, and sees a settings change on its next read.
/// </summary>
[Collection(VoxelViewerCollection.Name)]
public sealed class PaintHostTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-paint-host-").FullName;
    private readonly HttpClient _http = new();
    private WebApplication? _app;
    private string _adminUrl = string.Empty;
    private string _token = string.Empty;

    private string DesiredPath => Path.Combine(_dir, "desired-state.json");

    public void Dispose()
    {
        _http.Dispose();
        if (_app is not null)
        {
            _app.StopAsync().GetAwaiter().GetResult();
            _app.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private async Task StartAsync()
    {
        var settings = new Dictionary<string, string?>
        {
            ["Desired:Path"] = DesiredPath,
            ["Ports:Viewer:Port"] = "0",
            ["Ports:Admin:Port"] = "0",
            ["Admin:TokenPath"] = Path.Combine(_dir, "admin-token"),
        };
        _app = ToolBoxHttpApp.Build([], overrideUrl: "http://127.0.0.1:0", settings: settings);
        await _app.StartAsync();
        _adminUrl = _app.Urls.Last().TrimEnd('/');
        _token = File.ReadAllText(Path.Combine(_dir, "admin-token")).Trim();
    }

    private async Task<HttpResponseMessage> PutAsync(string path, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, _adminUrl + "/api/v1" + path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return await _http.SendAsync(request);
    }

    private async Task<JsonNode> GetStatusAsync()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, _adminUrl + "/api/v1/toolsets/paint");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return JsonNode.Parse(await (await _http.SendAsync(request)).Content.ReadAsStringAsync())!;
    }

    private async Task Eventually(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("condition not met in time");
            await Task.Delay(50);
        }
    }

    private bool IsOn => _app!.Services.GetRequiredService<ToolsetGate>().IsOn("paint");

    [Fact]
    public async Task Paint_is_listed_with_its_display_metadata_but_is_off_by_default()
    {
        await StartAsync();
        var view = await GetStatusAsync();

        Assert.Equal("paint", (string)view["id"]!);
        Assert.Equal("Paint", (string)view["name"]!);
        Assert.False(string.IsNullOrWhiteSpace((string)view["description"]!));
        Assert.Equal("off", (string)view["actual"]!);
        Assert.False(IsOn);
    }

    private static void AddStrokes(PaintCanvas canvas, int n)
    {
        for (int i = 0; i < n; i++)
            Assert.True(canvas.AddStroke(StrokeKind.Rect, [new(0, 0), new(10, 10)], "#000000").Succeeded);
    }

    [Fact]
    public async Task Paint_toggles_at_runtime_and_the_painting_survives_off_and_on()
    {
        await StartAsync();
        var holder = _app!.Services.GetRequiredService<PaintCanvas>();

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync("/toolsets/paint/enabled", """{"enabled":true}""")).StatusCode);
        await Eventually(async () => (string)(await GetStatusAsync())["actual"]! == "on");
        Assert.True(IsOn);
        AddStrokes(holder, 2);

        await PutAsync("/toolsets/paint/enabled", """{"enabled":false}""");
        await Eventually(async () => (string)(await GetStatusAsync())["actual"]! == "off");
        Assert.False(IsOn);

        await PutAsync("/toolsets/paint/enabled", """{"enabled":true}""");
        await Eventually(async () => (string)(await GetStatusAsync())["actual"]! == "on");

        Assert.Same(holder, _app.Services.GetRequiredService<PaintCanvas>());
        Assert.Equal(2, holder.Snapshot().Strokes.Count);
    }

    [Fact]
    public async Task The_painting_is_saved_under_the_overridden_desired_state_directory()
    {
        await StartAsync();
        var canvas = _app!.Services.GetRequiredService<PaintCanvas>();
        await PutAsync("/toolsets/paint/enabled", """{"enabled":true}""");
        await Eventually(async () => (string)(await GetStatusAsync())["actual"]! == "on");
        AddStrokes(canvas, 3);

        // Switching off runs the lifecycle's StopAsync, which flushes the pending save at once.
        await PutAsync("/toolsets/paint/enabled", """{"enabled":false}""");
        await Eventually(async () => (string)(await GetStatusAsync())["actual"]! == "off");

        string file = Path.Combine(_dir, "paint", "canvas.json");
        Assert.True(File.Exists(file));
        var doc = JsonNode.Parse(File.ReadAllText(file))!;
        Assert.Equal(1, (int)doc["version"]!);
        Assert.Equal(3, doc["strokes"]!.AsArray().Count);
    }

    [Fact]
    public async Task An_invalid_paint_setting_is_rejected_by_the_real_PUT_with_a_readable_detail_and_writes_nothing()
    {
        await StartAsync();
        var response = await PutAsync("/toolsets/paint/settings", """{"maxStrokes":0,"viewerPrt":9000}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("invalid-settings", (string)body["code"]!);
        var detail = (string)body["detail"]!;
        Assert.Contains("maxStrokes", detail);
        Assert.Contains("viewerPrt", detail);
        Assert.False(File.Exists(DesiredPath));
    }

    [Fact]
    public async Task A_viewerPort_equal_to_the_MCP_port_is_rejected_by_the_real_PUT_naming_the_clash()
    {
        await StartAsync();
        var response = await PutAsync("/toolsets/paint/settings", """{"viewerPort":8080}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string text = await response.Content.ReadAsStringAsync();
        Assert.Contains("viewerPort", text);
        Assert.Contains("MCP", text);
    }

    [Fact]
    public async Task A_free_viewerPort_is_accepted_by_the_real_PUT()
    {
        await StartAsync();
        var response = await PutAsync("/toolsets/paint/settings", """{"viewerPort":47123}""");

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task A_valid_settings_change_reaches_the_running_toolset_on_its_next_read_without_trimming()
    {
        await StartAsync();
        var holder = _app!.Services.GetRequiredService<PaintCanvas>();
        var limits = _app.Services.GetRequiredService<PaintLimits>();
        AddStrokes(holder, 50);
        Assert.Equal(PaintSettings.Strokes.Default, limits.Current.MaxStrokes);

        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync("/toolsets/paint/settings", """{"maxStrokes":10}""")).StatusCode);

        await Eventually(() => Task.FromResult(limits.Current.MaxStrokes == 10));
        Assert.False(limits.CanAddStroke(50));
        Assert.Equal(50, holder.Snapshot().Strokes.Count);
    }
}
