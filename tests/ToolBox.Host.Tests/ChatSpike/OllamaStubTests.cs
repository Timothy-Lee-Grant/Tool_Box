using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OllamaSharp;
using OllamaSharp.Models;
using ChatRequest = OllamaSharp.Models.Chat.ChatRequest;
using ThinkValue = OllamaSharp.Models.Chat.ThinkValue;

namespace ToolBox.Host.Tests.ChatSpike;

/// <summary>
/// F-A spike (#185), test A2: the real OllamaSharp <see cref="OllamaApiClient"/>, used only through
/// <see cref="IChatClient"/>, against a stub that speaks Ollama's NDJSON <c>/api/chat</c> stream. Proves what
/// reaches the wire (<c>num_ctx</c>, <c>keep_alive</c>, <c>think</c> only when set) and that cancelling drops
/// the connection. No wall-clock thresholds: the stub releases each line only when the test says so.
/// </summary>
public sealed class OllamaStubTests : IAsyncLifetime
{
    private static readonly TimeSpan Overall = TimeSpan.FromSeconds(30);

    private WebApplication _stub = null!;
    private readonly TaskCompletionSource<string> _requestBody = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _aborted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource[] _release =
        Enumerable.Range(0, 3).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        _stub = builder.Build();
        _stub.MapPost("/api/chat", async (HttpContext ctx) =>
        {
            using var reader = new StreamReader(ctx.Request.Body, Encoding.UTF8);
            _requestBody.TrySetResult(await reader.ReadToEndAsync());
            ctx.RequestAborted.Register(() => _aborted.TrySetResult());
            ctx.Response.ContentType = "application/x-ndjson";
            string[] tokens = ["Hel", "lo ", "there"];
            try
            {
                for (int i = 0; i < tokens.Length; i++)
                {
                    await _release[i].Task.WaitAsync(ctx.RequestAborted);
                    bool last = i == tokens.Length - 1;
                    string line = JsonSerializer.Serialize(new
                    {
                        model = "stub", created_at = "2026-01-01T00:00:00Z",
                        message = new { role = "assistant", content = tokens[i] },
                        done = last, done_reason = last ? "stop" : null,
                    });
                    await ctx.Response.WriteAsync(line + "\n", ctx.RequestAborted);
                    await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
                }
            }
            catch (OperationCanceledException) { }
        });
        await _stub.StartAsync();
    }

    public async Task DisposeAsync()
    {
        await _stub.StopAsync();
        await _stub.DisposeAsync();
    }

    private IChatClient Client() => new OllamaApiClient(new Uri(_stub.Urls.First()), "llama3.2:3b");

    [Fact]
    public async Task Reply_streams_as_several_updates_and_the_options_reach_the_wire()
    {
        foreach (var r in _release) r.SetResult();
        var options = new ChatOptions
        {
            RawRepresentationFactory = _ => new ChatRequest
            {
                KeepAlive = "10m",
                Options = new RequestOptions { NumCtx = 4096 },
            },
        };

        using var cts = new CancellationTokenSource(Overall);
        var received = new List<string>();
        await foreach (var update in Client().GetStreamingResponseAsync([new(ChatRole.User, "hi")], options, cts.Token))
            if (update.Text.Length > 0) received.Add(update.Text);

        Assert.Equal(["Hel", "lo ", "there"], received);

        using JsonDocument body = JsonDocument.Parse(await _requestBody.Task);
        JsonElement root = body.RootElement;
        Assert.True(root.GetProperty("stream").GetBoolean());
        Assert.Equal("10m", root.GetProperty("keep_alive").GetString());
        Assert.Equal(4096, root.GetProperty("options").GetProperty("num_ctx").GetInt32());
        // Design finding for ADR-035: with Think unset the field is not sent, so a non-thinking model
        // (llama3.2, gemma3) can never be asked to think.
        Assert.False(root.TryGetProperty("think", out _));
    }

    [Fact]
    public async Task Think_is_sent_only_when_set()
    {
        foreach (var r in _release) r.SetResult();
        var options = new ChatOptions
        {
            RawRepresentationFactory = _ => new ChatRequest { Think = (ThinkValue)false },
        };

        using var cts = new CancellationTokenSource(Overall);
        await foreach (var _ in Client().GetStreamingResponseAsync([new(ChatRole.User, "hi")], options, cts.Token)) { }

        using JsonDocument body = JsonDocument.Parse(await _requestBody.Task);
        Assert.False(body.RootElement.GetProperty("think").GetBoolean());
    }

    [Fact]
    public async Task Cancelling_after_the_first_update_drops_the_connection()
    {
        _release[0].SetResult(); // lines 2 and 3 are never released
        using var cts = new CancellationTokenSource(Overall);
        using var consumer = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);

        var received = new List<string>();
        try
        {
            await foreach (var update in Client().GetStreamingResponseAsync([new(Microsoft.Extensions.AI.ChatRole.User, "hi")], null, consumer.Token))
            {
                if (update.Text.Length == 0) continue;
                received.Add(update.Text);
                consumer.Cancel();
            }
        }
        catch (OperationCanceledException) { } // OllamaSharp may end the stream quietly or throw; both are a stop

        await _aborted.Task.WaitAsync(Overall); // the stub saw the client disconnect
        Assert.Equal(["Hel"], received);
    }
}
