using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;

namespace ToolBox.Host.Tests.FriendsAdmin;

/// <summary>
/// The real host (production composition, real Kestrel) for the Friends admin route tests, with Ollama pointed at a
/// port nobody listens on. Each later step's tests reuse it.
/// </summary>
public sealed class FriendsAdminHarness : IDisposable
{
    public string Dir { get; } = Directory.CreateTempSubdirectory("toolbox-friends-admin-").FullName;
    public HttpClient Http { get; } = new();
    public WebApplication App { get; private set; } = null!;
    public string AdminUrl { get; private set; } = "";
    public string Token { get; private set; } = "";

    public string FriendsFolder => Path.Combine(Dir, "friends");

    public async Task StartAsync(IReadOnlyDictionary<string, string?>? extra = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Desired:Path"] = Path.Combine(Dir, "desired-state.json"),
            ["Ports:Viewer:Port"] = "0",
            ["Ports:Admin:Port"] = "0",
            ["Admin:TokenPath"] = Path.Combine(Dir, "admin-token"),
        };
        if (extra is not null) foreach (var (k, v) in extra) settings[k] = v;
        App = ToolBoxHttpApp.Build([], overrideUrl: "http://127.0.0.1:0", settings: settings);
        await App.StartAsync();
        AdminUrl = App.Urls.Last().TrimEnd('/');
        Token = File.ReadAllText(Path.Combine(Dir, "admin-token")).Trim();
    }

    public async Task TurnFriendsOnAsync(string ollamaUrl = "http://127.0.0.1:1")
    {
        await Send(HttpMethod.Put, "/toolsets/friends/settings", "{\"ollamaUrl\":\"" + ollamaUrl + "\"}");
        await Send(HttpMethod.Put, "/toolsets/friends/enabled", """{"enabled":true}""");
        await Eventually(async () => (string)(await Json(HttpMethod.Get, "/toolsets/friends"))["actual"]! == "on");
    }

    public async Task TurnFriendsOffAsync()
    {
        await Send(HttpMethod.Put, "/toolsets/friends/enabled", """{"enabled":false}""");
        await Eventually(async () => (string)(await Json(HttpMethod.Get, "/toolsets/friends"))["actual"]! == "off");
    }

    public Task<HttpResponseMessage> Send(HttpMethod method, string path, string? body = null, string? token = "default")
    {
        var request = new HttpRequestMessage(method, AdminUrl + "/api/v1" + path);
        string? t = token == "default" ? Token : token;
        if (t is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", t);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return Http.SendAsync(request);
    }

    public async Task<JsonNode> Json(HttpMethod method, string path, string? body = null)
    {
        using var response = await Send(method, path, body);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    public static async Task Eventually(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("condition not met in time");
            await Task.Delay(50);
        }
    }

    public void Dispose()
    {
        Http.Dispose();
        if (App is not null)
        {
            App.StopAsync().GetAwaiter().GetResult();
            App.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
        try { Directory.Delete(Dir, recursive: true); } catch (IOException) { }
    }
}
