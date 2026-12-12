using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ToolBox.Host.Tests.FriendsAdmin;

/// <summary>
/// A scripted stand-in for Ollama on a free loopback port. <c>/api/tags</c> lists one model; each <c>/api/chat</c> request
/// takes the next <see cref="ChatScript"/> in the queue (or answers "ok" at once when the queue is empty) and does exactly
/// what the test tells it, one command at a time, so a test can release the next token only after the client has seen the
/// previous one. No wall-clock timing.
/// </summary>
public sealed class FakeOllama : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly Queue<ChatScript> _scripts = new();
    public string Url { get; private set; } = "";
    public int ChatRequests;

    public FakeOllama()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        _app = builder.Build();
        _app.MapGet("/api/tags", () => Results.Text("""{"models":[{"name":"llama3.2:3b"}]}""", "application/json"));
        _app.MapPost("/api/chat", HandleChat);
    }

    public async Task StartAsync()
    {
        await _app.StartAsync();
        Url = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First().TrimEnd('/');
    }

    public ChatScript Next()
    {
        var s = new ChatScript();
        lock (_scripts) _scripts.Enqueue(s);
        return s;
    }

    private async Task HandleChat(HttpContext ctx)
    {
        Interlocked.Increment(ref ChatRequests);
        ChatScript? script;
        lock (_scripts) script = _scripts.Count > 0 ? _scripts.Dequeue() : null;
        if (script is null) { script = new ChatScript(); script.Say("ok"); script.Finish(); }

        ctx.Response.ContentType = "application/x-ndjson";
        await ctx.Response.Body.FlushAsync();
        try
        {
            await foreach (string cmd in script.Commands.Reader.ReadAllAsync(ctx.RequestAborted))
            {
                if (cmd == "abort") { ctx.Abort(); return; }
                string line = cmd == "finish"
                    ? """{"model":"m","created_at":"2024-01-01T00:00:00Z","message":{"role":"assistant","content":""},"done":true,"done_reason":"stop","prompt_eval_count":5,"eval_count":2}"""
                    : "{\"model\":\"m\",\"created_at\":\"2024-01-01T00:00:00Z\",\"message\":{\"role\":\"assistant\",\"content\":"
                        + JsonSerializer.Serialize(cmd["say:".Length..]) + "},\"done\":false}";
                await ctx.Response.WriteAsync(line + "\n");
                await ctx.Response.Body.FlushAsync();
                if (cmd == "finish") return;
            }
        }
        catch (OperationCanceledException) { }
        finally { script.MarkEnded(ctx.RequestAborted.IsCancellationRequested); }
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>What one /api/chat request should do, command by command.</summary>
public sealed class ChatScript
{
    internal Channel<string> Commands { get; } = Channel.CreateUnbounded<string>();
    private readonly TaskCompletionSource<bool> _ended = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>The next token line.</summary>
    public void Say(string text) => Commands.Writer.TryWrite("say:" + text);
    /// <summary>The final line (done, stop reason, token counts).</summary>
    public void Finish() => Commands.Writer.TryWrite("finish");
    /// <summary>Drops the connection mid-stream (a model failure as the engine sees it).</summary>
    public void Abort() => Commands.Writer.TryWrite("abort");

    internal void MarkEnded(bool abortedByClient) => _ended.TrySetResult(abortedByClient);
    /// <summary>Completes with true once the request ended because the caller (the engine) went away.</summary>
    public Task<bool> Ended => _ended.Task;
}
