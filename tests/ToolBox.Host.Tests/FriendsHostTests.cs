using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using ToolBox.Core.Toolsets;

namespace ToolBox.Host.Tests;

/// <summary>
/// #186, through the real host: AI Friends is in the catalog but opt-in, toggles at runtime, validates its settings
/// on the real PUT, and reports Ollama being down as degraded (never failed).
/// </summary>
[Collection(VoxelViewerCollection.Name)]
public sealed class FriendsHostTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-friends-host-").FullName;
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
        var request = new HttpRequestMessage(HttpMethod.Get, _adminUrl + "/api/v1/toolsets/friends");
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

    private async Task<JsonNode> GetAsync(string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, _adminUrl + "/api/v1" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
        return JsonNode.Parse(await (await _http.SendAsync(request)).Content.ReadAsStringAsync())!;
    }

    [Fact]
    public async Task Friends_is_in_the_catalog_listed_and_off_by_default()
    {
        Assert.Contains("friends", ToolBoxCatalog.Create().Entries.Select(e => e.Id));
        Assert.DoesNotContain("friends", ToolBoxCatalog.DefaultEnabled);

        await StartAsync();
        var list = await GetAsync("/toolsets");
        var friends = list["toolsets"]!["friends"]!;
        Assert.Equal("AI Friends", (string)friends["name"]!);
        Assert.Equal("off", (string)friends["actual"]!);
    }

    [Fact]
    public async Task A_lan_url_without_allowRemoteOllama_is_rejected_by_the_real_PUT_with_a_readable_detail()
    {
        await StartAsync();
        var response = await PutAsync("/toolsets/friends/settings", """{"ollamaUrl":"http://192.168.1.20:11434"}""");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("invalid-settings", (string)body["code"]!);
        Assert.Contains("allowRemoteOllama", (string)body["detail"]!);
        Assert.False(File.Exists(DesiredPath));

        Assert.Equal(HttpStatusCode.Accepted,
            (await PutAsync("/toolsets/friends/settings", """{"ollamaUrl":"http://host.docker.internal:11434"}""")).StatusCode);
    }

    [Fact]
    public async Task Enabling_with_no_Ollama_turns_on_and_reports_degraded_with_a_plain_status()
    {
        await StartAsync();
        // Port 1 is never an Ollama: connection refused.
        await PutAsync("/toolsets/friends/settings", """{"ollamaUrl":"http://127.0.0.1:1"}""");
        Assert.Equal(HttpStatusCode.Accepted, (await PutAsync("/toolsets/friends/enabled", """{"enabled":true}""")).StatusCode);
        await Eventually(async () => (string)(await GetAsync("/toolsets/friends"))["actual"]! == "on");

        var status = await GetAsync("/status");
        string llm = (string)status["components"]!["friends.llm"]!;
        Assert.StartsWith("unavailable:", llm);
        Assert.DoesNotContain("127.0.0.1", llm);
        Assert.Equal("degraded", (string)status["status"]!);
        Assert.Equal("on", (string)status["toolsets"]!["friends"]!["actual"]!);

        // /health on the MCP port reports the same, still HTTP 200.
        string mcpUrl = _app!.Urls.First().TrimEnd('/');
        var health = await _http.GetAsync(mcpUrl + "/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        var healthBody = JsonNode.Parse(await health.Content.ReadAsStringAsync())!;
        Assert.Equal("degraded", (string)healthBody["status"]!);
        Assert.Equal(llm, (string)healthBody["components"]!["friends.llm"]!);

        await PutAsync("/toolsets/friends/enabled", """{"enabled":false}""");
        await Eventually(async () => (string)(await GetAsync("/toolsets/friends"))["actual"]! == "off");
        Assert.Null((await GetAsync("/status"))["components"]!["friends.llm"]);
    }
}
