using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using ToolBox.Core.Toolsets;

namespace ToolBox.Friends.Admin;

/// <summary>
/// Conversation routes under <c>/api/v1/friends/conversations</c> (ADR-037): CRUD, paging, cancel, and the two streaming
/// routes (<c>messages</c>, <c>retry</c>). Mapped into the Friends group, so the toolset gate has already run. As elsewhere,
/// no route declares a bound body: bodies are read in the handler with <see cref="BodyLimit"/>.
/// <para>
/// Rule for errors: everything knowable before the first byte (unknown conversation, empty message, busy) is an HTTP
/// problem; only failures after the model call begins travel inside the stream as <c>error</c> events.
/// </para>
/// </summary>
internal static class FriendsConversationEndpoints
{
    /// <summary>Configuration key for the keep-alive interval in milliseconds (tests set it small). Default 15000.</summary>
    public const string KeepAliveKey = "Friends:SseKeepAliveMs";
    public const int DefaultKeepAliveMs = 15_000;
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    private static IResult Json(int status, object value) => Results.Json(value, FriendsJson.Options, statusCode: status);

    private static IResult UnknownConversation() =>
        FriendsProblems.Create(404, "unknown-conversation", "There is no conversation with that id.");

    private static IResult Busy() =>
        FriendsProblems.Create(409, "busy", "That conversation is generating a reply. Wait for it to finish or cancel it.");

    public static void Map(RouteGroupBuilder group)
    {
        group.MapGet("/conversations", async (string? characterId, [FromServices] IConversationStore store, CancellationToken ct) =>
        {
            var listed = await store.ListAsync(ct);
            var items = listed.Items
                .Where(i => string.IsNullOrEmpty(characterId) || i.Header.CharacterId == characterId)
                .OrderByDescending(i => i.LastActivity).ToArray();
            return Json(200, new { items, warnings = listed.Warnings });
        });

        group.MapPost("/conversations", async (HttpRequest request, HttpResponse response,
            [FromServices] IConversationStore store, [FromServices] ICharacterStore characters, [FromServices] IModelProfileStore models,
            [FromServices] IUserProfileStore users, [FromServices] IToolsetSettingsSource settings, [FromServices] FriendsFiles files,
            CancellationToken ct) =>
        {
            var (node, problem) = await BodyLimit.ReadJsonAsync(request, BodyLimit.JsonBytes, ct);
            if (problem is not null) return problem;
            if (node is not JsonObject o || !TryString(o, "characterId", out string? characterId) || !FriendsIds.IsValid(characterId)
                || !TryString(o, "modelId", out string? modelId) || !TryString(o, "title", out string? title))
                return FriendsProblems.InvalidBody("expected {\"characterId\": \"...\", \"modelId\"?: \"...\", \"title\"?: \"...\"}");

            var character = (await characters.GetAsync(characterId!, ct)).Value;
            if (character is null)
                return FriendsProblems.Create(404, "unknown-character", "There is no character with that id.");

            modelId ??= character.DefaultModelId ?? FriendsSettings.From(settings.Get(FriendsSettings.ToolsetId)).DefaultModelId;
            if (!FriendsIds.IsValid(modelId)) return FriendsProblems.InvalidBody("modelId is not a valid id");
            // Only the profile's existence is checked here. Whether Ollama has the model is flagged by GET /models and
            // fails inside the stream at send time (model-not-pulled).
            if ((await models.GetAsync(modelId, ct)).Value is null)
                return FriendsProblems.Create(409, "model-profile-missing", $"The model profile '{modelId}' does not exist.");

            var header = await store.CreateAsync(character.Id, modelId, title ?? "", ct);
            var messages = new List<Message>();
            if (character.Greeting.Length > 0)
            {
                var user = (await users.GetAsync(ct)).Value;
                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["char"] = character.Name,
                    ["user"] = string.IsNullOrWhiteSpace(user?.Name) ? "User" : user!.Name,
                };
                // The model didn't write the greeting: ModelId "" and no usage.
                var saved = await store.AppendAsync(header.Id,
                    new Message("", files.Time.GetUtcNow(), Role.Assistant, PromptBuilder.Expand(character.Greeting, names), "", null, null), ct);
                if (saved is not null) messages.Add(saved);
            }
            response.Headers.Location = $"/api/v1/friends/conversations/{header.Id}";
            return Json(201, new { conversation = header, messages });
        });

        group.MapGet("/conversations/{id}", async (string id, string? before, int? limit, [FromServices] IConversationStore store, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id)) return UnknownConversation();
            if (limit is < 1) return FriendsProblems.Create(400, "invalid-limit", "limit must be 1 or more.");
            int take = Math.Min(limit ?? DefaultPageSize, MaxPageSize);
            var loaded = await store.GetAsync(id, ct);
            if (loaded.Value is not { } data) return UnknownConversation();

            // Newest `take` messages strictly before the cursor (or the newest overall), in chronological order.
            var all = data.Messages;
            int end = all.Count;
            if (!string.IsNullOrEmpty(before))
            {
                int at = -1;
                for (int i = 0; i < all.Count; i++) if (all[i].Id == before) { at = i; break; }
                if (at < 0) return FriendsProblems.Create(400, "invalid-cursor", "No message in this conversation has that id.");
                end = at;
            }
            int start = Math.Max(0, end - take);
            var page = all.Skip(start).Take(end - start).ToArray();
            // The header and warnings describe the whole file, so they come only with the first (newest) page.
            return string.IsNullOrEmpty(before)
                ? Json(200, new { conversation = data.Header, messages = page, hasMore = start > 0, warnings = loaded.Warnings })
                : Json(200, new { messages = page, hasMore = start > 0 });
        });

        group.MapMethods("/conversations/{id}", ["PATCH"], async (string id, HttpRequest request, [FromServices] ChatEngine engine,
            [FromServices] IConversationStore store, [FromServices] IModelProfileStore models, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id)) return UnknownConversation();
            var (node, problem) = await BodyLimit.ReadJsonAsync(request, BodyLimit.JsonBytes, ct);
            if (problem is not null) return problem;
            if (node is not JsonObject o || !TryString(o, "title", out string? title) || !TryString(o, "modelId", out string? modelId)
                || (title is null && modelId is null))
                return FriendsProblems.InvalidBody("expected {\"title\"?: \"...\", \"modelId\"?: \"...\"} with at least one of them");
            if (modelId is not null && !FriendsIds.IsValid(modelId)) return FriendsProblems.InvalidBody("modelId is not a valid id");

            if ((await store.GetAsync(id, ct)).Value is null) return UnknownConversation();
            // A model change in the middle of a reply is a race, and a title rewrite would race the append: refuse while generating.
            if (engine.IsRunning(id)) return Busy();
            if (modelId is not null)
            {
                if ((await models.GetAsync(modelId, ct)).Value is null)
                    return FriendsProblems.Create(409, "model-profile-missing", $"The model profile '{modelId}' does not exist.");
                if (!await store.SetModelAsync(id, modelId, ct)) return UnknownConversation();
            }
            if (title is not null && !await store.SetTitleAsync(id, title, ct)) return UnknownConversation();
            var header = (await store.GetAsync(id, ct)).Value?.Header;
            return header is null ? UnknownConversation() : Json(200, new { conversation = header });
        });

        group.MapDelete("/conversations/{id}", async (string id, [FromServices] ChatEngine engine, [FromServices] IConversationStore store, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id)) return UnknownConversation();
            if (engine.IsRunning(id)) return Busy();
            return await store.DeleteAsync(id, ct) ? Results.NoContent() : UnknownConversation();
        });

        // Idempotent: 204 whether or not a reply was running. The stream's own request sees the cancel as the events
        // documented in ADR-037 (partial saved as interrupted, or just idle when no token had arrived).
        group.MapPost("/conversations/{id}/cancel", async (string id, [FromServices] ChatEngine engine, [FromServices] IConversationStore store, CancellationToken ct) =>
        {
            if (!FriendsIds.IsValid(id) || (await store.GetAsync(id, ct)).Value is null) return UnknownConversation();
            engine.Cancel(id);
            return Results.NoContent();
        });

        group.MapPost("/conversations/{id}/messages", async (string id, HttpContext http, [FromServices] ChatEngine engine,
            [FromServices] IConversationStore store, [FromServices] IConfiguration config) =>
        {
            if (!FriendsIds.IsValid(id)) return UnknownConversation();
            var (node, problem) = await BodyLimit.ReadJsonAsync(http.Request, BodyLimit.MessageBytes, http.RequestAborted);
            if (problem is not null) return problem;
            if (node is not JsonObject o || o["text"] is not JsonValue tv || !tv.TryGetValue(out string? text))
                return FriendsProblems.InvalidBody("expected {\"text\": \"...\"}");
            if (string.IsNullOrWhiteSpace(text))
                return FriendsProblems.Create(400, "empty-message", "Write something to send.");
            if ((await store.GetAsync(id, http.RequestAborted)).Value is null) return UnknownConversation();

            IAsyncEnumerable<ChatEvent> events;
            try { events = engine.SendAsync(id, text, http.RequestAborted); }
            catch (ConversationBusyException) { return Busy(); }
            return await StreamAsync(http, events, KeepAlive(config));
        });

        group.MapPost("/conversations/{id}/retry", async (string id, HttpContext http, [FromServices] ChatEngine engine,
            [FromServices] IConversationStore store, [FromServices] IConfiguration config) =>
        {
            if (!FriendsIds.IsValid(id)) return UnknownConversation();
            var loaded = (await store.GetAsync(id, http.RequestAborted)).Value;
            if (loaded is null) return UnknownConversation();
            if (loaded.Messages.Count == 0 || loaded.Messages[^1].Role != Role.User)
                return FriendsProblems.Create(409, "nothing-to-regenerate", "There is no unanswered message to retry.");

            IAsyncEnumerable<ChatEvent> events;
            try { events = engine.RegenerateAsync(id, http.RequestAborted); }
            catch (ConversationBusyException) { return Busy(); }
            return await StreamAsync(http, events, KeepAlive(config));
        });
    }

    private static TimeSpan KeepAlive(IConfiguration config) =>
        TimeSpan.FromMilliseconds(int.TryParse(config[KeepAliveKey], out int ms) && ms > 0 ? ms : DefaultKeepAliveMs);

    /// <summary>A missing key is fine (null); a present key must be a string. False means the body is malformed.</summary>
    private static bool TryString(JsonObject o, string key, out string? value)
    {
        value = null;
        if (!o.TryGetPropertyValue(key, out var n) || n is null) return true;
        return n is JsonValue v && v.TryGetValue(out value);
    }

    /// <summary>
    /// Writes the engine's events as SSE frames. The engine's lock is held until its stream is disposed, so the enumerator
    /// is taken immediately (nothing that can throw sits between accepting the send and the <c>try</c>) and always disposed
    /// in the <c>finally</c>: a client that vanishes before the first event, or at any later point, cannot leave the
    /// conversation busy. A closed connection cancels <c>RequestAborted</c>, which the engine treats as cancel.
    /// </summary>
    private static async Task<IResult> StreamAsync(HttpContext http, IAsyncEnumerable<ChatEvent> events, TimeSpan keepAlive)
    {
        var ct = http.RequestAborted;
        var e = events.GetAsyncEnumerator(ct);
        Task<bool>? pending = null;
        bool tokensSent = false;
        try
        {
            await SseWriter.StartAsync(http.Response, ct);
            while (true)
            {
                pending = e.MoveNextAsync().AsTask();
                while (!pending.IsCompleted)
                {
                    using var tick = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var wait = Task.Delay(keepAlive, tick.Token);
                    await Task.WhenAny(pending, wait);
                    tick.Cancel();
                    if (!pending.IsCompleted) await SseWriter.WriteAsync(http.Response, ": keep-alive\n\n", ct);
                }
                if (!await pending) break;
                pending = null;
                var current = e.Current;
                string frame = SseWriter.Frame(current, tokensSent);
                if (current is ChatEvent.Token) tokensSent = true;
                if (frame.Length > 0) await SseWriter.WriteAsync(http.Response, frame, ct);
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or IOException or ObjectDisposedException || ct.IsCancellationRequested)
        {
            // The client went away (or the host is stopping). The engine has already been told through RequestAborted.
        }
        finally
        {
            // A MoveNext still in flight must finish before the enumerator is disposed; RequestAborted is cancelled on
            // disconnect, so it ends quickly. Anything it throws is irrelevant now.
            if (pending is { IsCompleted: false }) { try { await pending; } catch (Exception) { } }
            await e.DisposeAsync();
        }
        return Results.Empty;
    }
}
