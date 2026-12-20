using System.Collections.Concurrent;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace ToolBox.Chat.Tests;

/// <summary>
/// A real Kestrel server on 127.0.0.1 that speaks just enough of the Friends admin routes. Streaming handlers can pause
/// between frames (hold a TaskCompletionSource) so tests prove tokens reach the client as they arrive.
/// </summary>
public sealed class FakeFriendsHost : IAsyncDisposable
{
    public const string Token = "secret-token";

    private WebApplication _app = null!;
    public Uri Url { get; private set; } = null!;
    public ConcurrentQueue<string> Requests { get; } = new();
    public int CancelCalls;
    public TaskCompletionSource CancelSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource<bool> SendAborted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Func<HttpContext, Task> Status = c => Json(c, 200, """{"llm":"ok"}""");
    public Func<HttpContext, Task> Send = c => Json(c, 500, "{}");
    public Func<HttpContext, Task> Cancel = c => { c.Response.StatusCode = 204; return Task.CompletedTask; };
    public Func<HttpContext, Task> GetConversation = c => Json(c, 200, Page());

    public static string Msg(string id, string role, string text, bool interrupted = false) =>
        $$"""{"id":"{{id}}","at":"2026-01-01T00:00:00Z","role":"{{role}}","text":"{{text}}","modelId":""{{(interrupted ? ",\"interrupted\":true" : "")}}}""";

    public static string Conv(string id = "c1") =>
        $$"""{"id":"{{id}}","characterId":"juniper","modelId":"m","title":"t","createdAt":"2026-01-01T00:00:00Z","updatedAt":"2026-01-01T00:00:00Z","summary":""}""";

    public static string Page(string[]? messages = null, bool hasMore = false) =>
        $$"""{"conversation":{{Conv()}},"messages":[{{string.Join(",", messages ?? [])}}],"hasMore":{{(hasMore ? "true" : "false")}},"warnings":[]}""";

    public static async Task Json(HttpContext c, int status, string json, string type = "application/json")
    {
        c.Response.StatusCode = status;
        c.Response.ContentType = type;
        await c.Response.WriteAsync(json);
    }

    public static Task Problem(HttpContext c, int status, string code) =>
        Json(c, status, $$"""{"title":"{{code}} title","status":{{status}},"code":"{{code}}"}""", "application/problem+json");

    public static async Task StartSse(HttpContext c)
    {
        c.Response.ContentType = "text/event-stream";
        await c.Response.Body.FlushAsync();
    }

    public static async Task Frame(HttpContext c, string name, string json)
    {
        await c.Response.WriteAsync($"event: {name}\ndata: {json}\n\n");
        await c.Response.Body.FlushAsync();
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _app = builder.Build();
        _app.Run(async c =>
        {
            Requests.Enqueue($"{c.Request.Method} {c.Request.Path}{c.Request.QueryString}");
            if (c.Request.Headers.Authorization != "Bearer " + Token) { c.Response.StatusCode = 401; return; }
            string path = c.Request.Path.Value!.Replace("/api/v1/friends/", "");
            string m = c.Request.Method;
            if (m == "GET" && path == "status") await Status(c);
            else if (m == "GET" && path == "characters") await Json(c, 200, """{"items":[{"id":"juniper","name":"Juniper","defaultModelId":"m"}],"warnings":[]}""");
            else if (m == "GET" && path == "models") await Json(c, 200, """{"profiles":[{"id":"m","provider":"ollama","model":"llama3","pulled":true}],"installed":[],"ollama":"ok","warnings":[]}""");
            else if (m == "GET" && path == "conversations") await Json(c, 200, """{"items":[],"warnings":[]}""");
            else if (m == "POST" && path == "conversations") await Json(c, 201, $$"""{"conversation":{{Conv()}},"messages":[{{Msg("g1", "assistant", "Hello there")}}]}""");
            else if (m == "GET" && path.StartsWith("conversations/")) await GetConversation(c);
            else if (m == "PATCH" && path.StartsWith("conversations/")) await Json(c, 200, $$"""{"conversation":{{Conv()}}}""");
            else if (m == "POST" && path.EndsWith("/cancel"))
            {
                Interlocked.Increment(ref CancelCalls);
                CancelSignal.TrySetResult();
                await Cancel(c);
            }
            else if (m == "POST" && path.EndsWith("/messages")) await Send(c);
            else c.Response.StatusCode = 404;
        });
        await _app.StartAsync();
        Url = new Uri(_app.Urls.First());
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>Scripted terminal: input lines are fed by the test, output is captured.</summary>
public sealed class FakeConsole : IChatConsole
{
    private const string Eof = "\0EOF";
    private readonly System.Collections.Concurrent.BlockingCollection<string> _input = new();
    private readonly StringBuilder _out = new();

    public bool IsInputRedirected { get; set; } = true;
    public bool UseColor => false;
    public event Action? Interrupt;

    public string Output { get { lock (_out) return _out.ToString(); } }

    public void Type(string line) => _input.Add(line);
    public void EndInput() => _input.Add(Eof);
    public void CtrlC() => Interrupt?.Invoke();

    public string? ReadLine()
    {
        string line = _input.Take(new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
        return line == Eof ? null : line;
    }

    public void Write(string text) { lock (_out) _out.Append(text); }

    public async Task WaitForAsync(string text)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (!Output.Contains(text))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"never saw '{text}' in:\n{Output}");
            await Task.Delay(10);
        }
    }
}
