using Microsoft.Extensions.AI;
using OllamaSharp;
using OllamaSharp.Models;
using ToolBox.Core.Toolsets;
using ChatRequest = OllamaSharp.Models.Chat.ChatRequest;
using ThinkValue = OllamaSharp.Models.Chat.ThinkValue;

namespace ToolBox.Friends;

/// <summary>
/// THE adapter: the only file in ToolBox.Friends that may mention the Ollama client library (an architecture test scans for
/// it). It maps a <see cref="ModelProfile"/> to request options and builds the client, so the engine sees only
/// <see cref="IChatClient"/> and the profile. <c>num_ctx</c> and <c>keep_alive</c> have no slot in the neutral
/// <see cref="ChatOptions"/>, so they travel in the vendor request returned by <c>RawRepresentationFactory</c> (ADR-035).
/// </summary>
public sealed class OllamaChatClientFactory(IToolsetSettingsSource settings, HttpMessageHandler? handler = null) : IChatClientFactory
{
    // One pooled handler for the process; HttpClient wrappers are cheap, sockets are not.
    private static readonly HttpMessageHandler Shared = new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) };

    public IChatClient Create(ModelProfile profile)
    {
        var s = FriendsSettings.From(settings.Get(FriendsSettings.ToolsetId));
        // Timeout covers connecting and waiting for the first byte (streaming reads headers first); a long reply is not cut.
        var http = new HttpClient(handler ?? Shared, disposeHandler: false)
        {
            BaseAddress = new Uri(s.OllamaUrl.TrimEnd('/') + "/"),
            Timeout = TimeSpan.FromSeconds(s.RequestTimeoutSeconds),
        };
        return new OllamaApiClient(http, profile.Model);
    }

    public ChatOptions OptionsFor(ModelProfile profile) => ToChatOptions(profile);

    public static ChatOptions ToChatOptions(ModelProfile profile) => new()
    {
        RawRepresentationFactory = _ =>
        {
            var o = profile.Options;
            return new ChatRequest
            {
                KeepAlive = profile.KeepAlive,
                // Think stays unset (not sent) unless the profile says so: llama3.2 and gemma3 can answer 400 to "think".
                Think = profile.Think is { } t ? (ThinkValue?)(ThinkValue)t : null,
                Options = new RequestOptions
                {
                    NumCtx = o.NumCtx,
                    Temperature = o.Temperature is { } temp ? (float)temp : null,
                    TopP = o.TopP is { } topP ? (float)topP : null,
                    RepeatPenalty = o.RepeatPenalty is { } rp ? (float)rp : null,
                    Seed = o.Seed,
                },
            };
        },
    };

    public bool IsModelNotInstalled(Exception error)
    {
        for (var e = error; e is not null; e = e.InnerException)
        {
            if (e is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }) return true;
            if (e.Message.Contains("not found", StringComparison.OrdinalIgnoreCase)
                && e.Message.Contains("model", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
