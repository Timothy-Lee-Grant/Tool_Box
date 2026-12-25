using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ToolBox.E2E.Tests;

/// <summary>
/// A tiny stand-in for Ollama: <c>/api/tags</c> lists one model and <c>/api/chat</c> streams NDJSON, one line per token
/// and a final <c>done:true</c> line, the way the real one does. It records every chat request body so a test can say
/// what the host actually sent. A minimal Kestrel app on <c>127.0.0.1:0</c>, with the real address read after start
/// (HttpListener cannot bind port 0, and "find a free port then bind it" races on CI).
/// </summary>
public sealed class FakeOllamaStub : IAsyncDisposable
{
    public const string ModelTag = "llama3.2:3b";
    public static readonly string[] Tokens = ["Hello", " from", " the stub."];
    public static string ReplyText => string.Concat(Tokens);

    private readonly WebApplication _app;
    private readonly List<JsonDocument> _chatRequests = [];

    public string Url { get; private set; } = "";

    private FakeOllamaStub()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapGet("/api/tags", () => Results.Text("{\"models\":[{\"name\":\"" + ModelTag + "\"}]}", "application/json"));
        _app.MapPost("/api/chat", HandleChatAsync);
    }

    public static async Task<FakeOllamaStub> StartAsync()
    {
        var stub = new FakeOllamaStub();
        await stub._app.StartAsync();
        stub.Url = stub._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!
            .Addresses.First().TrimEnd('/');
        return stub;
    }

    /// <summary>The JSON body of each /api/chat request so far, oldest first.</summary>
    public IReadOnlyList<JsonDocument> ChatRequests
    {
        get { lock (_chatRequests) return _chatRequests.ToArray(); }
    }

    private async Task HandleChatAsync(HttpContext ctx)
    {
        JsonDocument body = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
        lock (_chatRequests) _chatRequests.Add(body);

        ctx.Response.ContentType = "application/x-ndjson";
        foreach (string token in Tokens)
        {
            await ctx.Response.WriteAsync("{\"model\":\"" + ModelTag + "\",\"created_at\":\"2024-01-01T00:00:00Z\",\"message\":{\"role\":\"assistant\",\"content\":"
                + JsonSerializer.Serialize(token) + "},\"done\":false}\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
        }
        await ctx.Response.WriteAsync("{\"model\":\"" + ModelTag + "\",\"created_at\":\"2024-01-01T00:00:00Z\",\"message\":{\"role\":\"assistant\",\"content\":\"\"},"
            + "\"done\":true,\"done_reason\":\"stop\",\"prompt_eval_count\":5,\"eval_count\":3}\n", ctx.RequestAborted);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
        foreach (JsonDocument d in ChatRequests) d.Dispose();
    }
}
