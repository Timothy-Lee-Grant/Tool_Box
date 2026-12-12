using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ToolBox.Friends;

namespace ToolBox.Host.Tests.FriendsAdmin;

/// <summary>
/// #189 Step 4: conversations, paging, cancel and the SSE routes, against the real host with a scripted fake Ollama.
/// The model is driven one command at a time, so each assertion happens before the next token is released.
/// </summary>
[Collection(VoxelViewerCollection.Name)]
public sealed class FriendsAdminConversationTests : IAsyncDisposable
{
    private readonly FriendsAdminHarness _h = new();
    private readonly FakeOllama _ollama = new();

    public async ValueTask DisposeAsync()
    {
        _h.Dispose();
        await _ollama.DisposeAsync();
    }

    private static string Code(JsonNode n) => (string)n["code"]!;

    private async Task<(HttpStatusCode Status, JsonNode Body)> Call(HttpMethod m, string path, string? body = null)
    {
        using var r = await _h.Send(m, path, body);
        string text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!);
    }

    private async Task StartOn(int keepAliveMs = 0)
    {
        await _ollama.StartAsync();
        await _h.StartAsync(keepAliveMs > 0 ? new Dictionary<string, string?> { ["Friends:SseKeepAliveMs"] = keepAliveMs.ToString() } : null);
        await _h.TurnFriendsOnAsync(_ollama.Url);
    }

    private async Task<string> NewConversation(string character = "juniper")
    {
        var (status, body) = await Call(HttpMethod.Post, "/friends/conversations", "{\"characterId\":\"" + character + "\"}");
        Assert.Equal(HttpStatusCode.Created, status);
        return (string)body["conversation"]!["id"]!;
    }

    private Task<SseClient> Send(string id, string text = "hello") =>
        SseClient.PostAsync(_h.Http, $"{_h.AdminUrl}/api/v1/friends/conversations/{id}/messages", _h.Token, "{\"text\":\"" + text + "\"}");

    private Task<SseClient> Retry(string id) =>
        SseClient.PostAsync(_h.Http, $"{_h.AdminUrl}/api/v1/friends/conversations/{id}/retry", _h.Token, "");

    private async Task<JsonNode> Messages(string id) => (await Call(HttpMethod.Get, "/friends/conversations/" + id)).Body["messages"]!;

    // ---- create, get, patch, delete, greeting ----

    [Fact]
    public async Task Create_stores_the_greeting_as_the_first_assistant_message_with_macros_filled_in()
    {
        await StartOn();
        await Call(HttpMethod.Put, "/friends/user", """{"name":"Tim","about":""}""");
        await Call(HttpMethod.Put, "/friends/characters/greeter", """{"name":"Gus","greeting":"Hi {{user}}, I'm {{char}}."}""");

        var (status, body) = await Call(HttpMethod.Post, "/friends/conversations", """{"characterId":"greeter","title":"t"}""");
        Assert.Equal(HttpStatusCode.Created, status);
        var greeting = Assert.Single(body["messages"]!.AsArray());
        Assert.Equal("assistant", (string)greeting!["role"]!);
        Assert.Equal("Hi Tim, I'm Gus.", (string)greeting["text"]!);
        Assert.Equal("", (string)greeting["modelId"]!);
        Assert.Null(greeting["usage"]);
        Assert.Equal("t", (string)body["conversation"]!["title"]!);
    }

    [Fact]
    public async Task An_empty_greeting_stores_nothing_and_a_missing_default_profile_is_409_model_profile_missing()
    {
        await StartOn();
        await Call(HttpMethod.Put, "/friends/characters/quiet", """{"name":"Quiet"}""");
        var (_, body) = await Call(HttpMethod.Post, "/friends/conversations", """{"characterId":"quiet"}""");
        Assert.Empty(body["messages"]!.AsArray());

        await Call(HttpMethod.Delete, "/friends/models/llama-3b");
        var missing = await Call(HttpMethod.Post, "/friends/conversations", """{"characterId":"quiet"}""");
        Assert.Equal(HttpStatusCode.Conflict, missing.Status);
        Assert.Equal("model-profile-missing", Code(missing.Body));

        var nobody = await Call(HttpMethod.Post, "/friends/conversations", """{"characterId":"nobody"}""");
        Assert.Equal("unknown-character", Code(nobody.Body));
        Assert.Equal(HttpStatusCode.BadRequest, (await Call(HttpMethod.Post, "/friends/conversations", "[]")).Status);
    }

    [Fact]
    public async Task List_get_patch_delete_and_the_unknown_cases()
    {
        await StartOn();
        string id = await NewConversation();
        Assert.Equal(id, (string)(await Call(HttpMethod.Get, "/friends/conversations?characterId=juniper")).Body["items"]![0]!["header"]!["id"]!);
        Assert.Empty((await Call(HttpMethod.Get, "/friends/conversations?characterId=ferris")).Body["items"]!.AsArray());

        var patch = await Call(HttpMethod.Patch, "/friends/conversations/" + id, """{"title":"Renamed"}""");
        Assert.Equal("Renamed", (string)patch.Body["conversation"]!["title"]!);
        Assert.Equal(HttpStatusCode.BadRequest, (await Call(HttpMethod.Patch, "/friends/conversations/" + id, "{}")).Status);
        Assert.Equal("model-profile-missing", Code((await Call(HttpMethod.Patch, "/friends/conversations/" + id, """{"modelId":"nope"}""")).Body));

        Assert.Equal(HttpStatusCode.NotFound, (await Call(HttpMethod.Get, "/friends/conversations/nope")).Status);
        Assert.Equal("unknown-conversation", Code((await Call(HttpMethod.Patch, "/friends/conversations/nope", """{"title":"x"}""")).Body));
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Delete, "/friends/conversations/" + id)).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Call(HttpMethod.Delete, "/friends/conversations/" + id)).Status);
    }

    [Fact]
    public async Task Paging_returns_the_newest_page_then_older_ones_by_cursor()
    {
        await StartOn();
        string id = await NewConversation("ferris");   // ferris has a greeting too; count whatever is there
        var store = _h.App.Services.GetRequiredService<IConversationStore>();
        for (int i = 1; i <= 5; i++)
            await store.AppendAsync(id, new Message("", DateTimeOffset.UtcNow, Role.User, "m" + i, "", null, null));
        var all = (await Call(HttpMethod.Get, "/friends/conversations/" + id)).Body["messages"]!.AsArray();
        int total = all.Count;

        var first = await Call(HttpMethod.Get, "/friends/conversations/" + id + "?limit=2");
        Assert.Equal(new[] { "m4", "m5" }, first.Body["messages"]!.AsArray().Select(m => (string)m!["text"]!));
        Assert.True((bool)first.Body["hasMore"]!);
        Assert.NotNull(first.Body["conversation"]);
        Assert.NotNull(first.Body["warnings"]);

        string cursor = (string)first.Body["messages"]![0]!["id"]!;
        var older = await Call(HttpMethod.Get, "/friends/conversations/" + id + "?limit=2&before=" + cursor);
        Assert.Equal(new[] { "m2", "m3" }, older.Body["messages"]!.AsArray().Select(m => (string)m!["text"]!));
        Assert.Null(older.Body["conversation"]);

        var everything = await Call(HttpMethod.Get, "/friends/conversations/" + id + "?limit=200");
        Assert.Equal(total, everything.Body["messages"]!.AsArray().Count);
        Assert.False((bool)everything.Body["hasMore"]!);

        Assert.Equal("invalid-cursor", Code((await Call(HttpMethod.Get, "/friends/conversations/" + id + "?before=nope")).Body));
        Assert.Equal("invalid-limit", Code((await Call(HttpMethod.Get, "/friends/conversations/" + id + "?limit=0")).Body));
    }

    // ---- the stream ----

    [Fact]
    public async Task A_reply_streams_one_frame_per_token_and_each_is_readable_before_the_next_is_sent()
    {
        await StartOn();
        string id = await NewConversation();
        var script = _ollama.Next();
        using var sse = await Send(id);
        Assert.Equal(HttpStatusCode.OK, sse.Response.StatusCode);
        Assert.Equal("text/event-stream", sse.Response.Content.Headers.ContentType!.MediaType);

        Assert.Equal("thinking", (string)(await sse.ExpectAsync("state")).Data!["value"]!);
        script.Say("Hel");
        Assert.Equal("speaking", (string)(await sse.ExpectAsync("state")).Data!["value"]!);
        Assert.Equal("Hel", (string)(await sse.ExpectAsync("token")).Data!["text"]!);
        script.Say("lo");
        Assert.Equal("lo", (string)(await sse.ExpectAsync("token")).Data!["text"]!);
        script.Finish();

        var done = (await sse.ExpectAsync("done")).Data!;
        Assert.Equal("stop", (string)done["finish"]!);
        Assert.False((bool)done["interrupted"]!);
        Assert.NotNull(done["messageId"]);
        Assert.Equal("idle", (string)(await sse.ExpectAsync("state")).Data!["value"]!);
        Assert.Null(await sse.NextAsync());

        var saved = (await Messages(id)).AsArray();
        Assert.Equal("Hello", (string)saved[^1]!["text"]!);
    }

    [Fact]
    public async Task A_second_send_during_a_reply_is_409_busy_before_any_stream_byte()
    {
        await StartOn();
        string id = await NewConversation();
        var script = _ollama.Next();
        using var first = await Send(id);
        await first.ExpectAsync("state");

        using var second = await _h.Send(HttpMethod.Post, $"/friends/conversations/{id}/messages", """{"text":"again"}""");
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("application/problem+json", second.Content.Headers.ContentType!.MediaType);
        Assert.Equal("busy", Code(JsonNode.Parse(await second.Content.ReadAsStringAsync())!));
        Assert.Equal("busy", Code((await Call(HttpMethod.Patch, "/friends/conversations/" + id, """{"title":"x"}""")).Body));
        Assert.Equal("busy", Code((await Call(HttpMethod.Delete, "/friends/conversations/" + id)).Body));

        script.Finish();
        script.Say("unused");
        await first.RestAsync();
    }

    [Fact]
    public async Task Closing_the_connection_cancels_the_model_call_and_saves_the_partial_reply()
    {
        await StartOn();
        string id = await NewConversation();
        var script = _ollama.Next();
        var sse = await Send(id);
        await sse.ExpectAsync("state");
        script.Say("part");
        await sse.ExpectAsync("state");
        await sse.ExpectAsync("token");

        sse.Dispose();   // the browser tab closes
        Assert.True(await script.Ended.WaitAsync(TimeSpan.FromSeconds(20)), "the model call was not cancelled");

        await FriendsAdminHarness.Eventually(async () =>
        {
            var last = (await Messages(id)).AsArray()[^1]!;
            return (string)last["text"]! == "part" && (bool?)last["interrupted"] == true;
        });
    }

    [Fact]
    public async Task A_client_that_disconnects_right_after_the_request_is_accepted_does_not_leave_the_conversation_busy()
    {
        await StartOn();
        string id = await NewConversation();
        _ollama.Next();   // never says anything: the first call sits waiting
        var sse = await Send(id);
        Assert.Equal(HttpStatusCode.OK, sse.Response.StatusCode);
        sse.Dispose();    // gone before the first event was read

        await FriendsAdminHarness.Eventually(async () =>
        {
            using var again = await Send(id, "second");
            if (again.Response.StatusCode == HttpStatusCode.Conflict) return false;   // still releasing; try again
            Assert.Equal(HttpStatusCode.OK, again.Response.StatusCode);
            return true;
        });
    }

    [Fact]
    public async Task Cancel_after_tokens_saves_the_partial_and_the_stream_ends_with_done_interrupted()
    {
        await StartOn();
        string id = await NewConversation();
        var script = _ollama.Next();
        using var sse = await Send(id);
        await sse.ExpectAsync("state");
        script.Say("half");
        await sse.ExpectAsync("state");
        await sse.ExpectAsync("token");

        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, $"/friends/conversations/{id}/cancel")).Status);
        var done = (await sse.ExpectAsync("done")).Data!;
        Assert.True((bool)done["interrupted"]!);
        Assert.Equal("idle", (string)(await sse.ExpectAsync("state")).Data!["value"]!);
        Assert.Null(await sse.NextAsync());
        Assert.Equal("half", (string)(await Messages(id)).AsArray()[^1]!["text"]!);
    }

    [Fact]
    public async Task Cancel_before_any_token_ends_with_state_idle_and_no_done_and_no_error()
    {
        await StartOn();
        string id = await NewConversation();
        _ollama.Next();
        using var sse = await Send(id);
        await sse.ExpectAsync("state");   // thinking

        await Call(HttpMethod.Post, $"/friends/conversations/{id}/cancel");
        var rest = await sse.RestAsync();
        Assert.Equal("idle", (string)Assert.Single(rest).Data!["value"]!);
        Assert.DoesNotContain(rest, f => f.Event is "done" or "error");
        var last = (await Messages(id)).AsArray()[^1]!;
        Assert.Equal("user", (string)last["role"]!);   // only the user's message was saved
    }

    [Fact]
    public async Task Cancel_is_204_when_nothing_is_running_and_404_for_an_unknown_conversation()
    {
        await StartOn();
        string id = await NewConversation();
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, $"/friends/conversations/{id}/cancel")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Post, $"/friends/conversations/{id}/cancel")).Status);
        var unknown = await Call(HttpMethod.Post, "/friends/conversations/nope/cancel");
        Assert.Equal("unknown-conversation", Code(unknown.Body));
    }

    [Fact]
    public async Task An_error_after_tokens_is_marked_partial_and_nothing_but_the_user_message_is_saved()
    {
        await StartOn();
        string id = await NewConversation();
        int before = (await Messages(id)).AsArray().Count;
        var script = _ollama.Next();
        using var sse = await Send(id);
        await sse.ExpectAsync("state");
        script.Say("oops");
        await sse.ExpectAsync("state");
        await sse.ExpectAsync("token");
        script.Abort();

        var rest = await sse.RestAsync();
        var error = Assert.Single(rest, f => f.Event == "error").Data!;
        Assert.Equal("model-error", (string)error["code"]!);
        Assert.True((bool)error["partial"]!);
        Assert.DoesNotContain(rest, f => f.Event == "done");
        Assert.Equal("idle", (string)rest[^1].Data!["value"]!);

        var saved = (await Messages(id)).AsArray();
        Assert.Equal(before + 1, saved.Count);
        Assert.Equal("user", (string)saved[^1]!["role"]!);
    }

    [Fact]
    public async Task Retry_answers_the_unanswered_message_without_adding_a_second_copy()
    {
        await StartOn();
        string id = await NewConversation();
        var broken = _ollama.Next();
        using (var sse = await Send(id, "question"))
        {
            await sse.ExpectAsync("state");
            broken.Abort();
            var rest = await sse.RestAsync();
            var error = Assert.Single(rest, f => f.Event == "error").Data!;
            Assert.False((bool)error["partial"]!);
        }
        int count = (await Messages(id)).AsArray().Count;

        var good = _ollama.Next();
        good.Say("answer");
        good.Finish();
        using (var sse = await Retry(id))
        {
            var frames = await sse.RestAsync();
            Assert.Contains(frames, f => f.Event == "done");
        }
        var saved = (await Messages(id)).AsArray();
        Assert.Equal(count + 1, saved.Count);
        Assert.Equal("answer", (string)saved[^1]!["text"]!);

        var again = await Call(HttpMethod.Post, $"/friends/conversations/{id}/retry");
        Assert.Equal("nothing-to-regenerate", Code(again.Body));
    }

    [Fact]
    public async Task Keep_alive_comments_arrive_while_the_model_is_silent()
    {
        await StartOn(keepAliveMs: 30);
        string id = await NewConversation();
        var script = _ollama.Next();
        using var sse = await Send(id);
        await sse.ExpectAsync("state");
        await sse.ExpectAsync("comment");
        script.Say("x");
        script.Finish();
        Assert.Contains(await sse.RestAsync(), f => f.Event == "done");
    }

    [Fact]
    public async Task Message_body_rules_empty_oversized_malformed_and_unknown_conversation()
    {
        await StartOn();
        string id = await NewConversation();
        string path = $"/friends/conversations/{id}/messages";
        Assert.Equal("empty-message", Code((await Call(HttpMethod.Post, path, """{"text":"  "}""")).Body));
        Assert.Equal("invalid-body", Code((await Call(HttpMethod.Post, path, "{nope")).Body));
        Assert.Equal("invalid-body", Code((await Call(HttpMethod.Post, path, """{"text":5}""")).Body));
        var big = await Call(HttpMethod.Post, path, "{\"text\":\"" + new string('a', 64 * 1024) + "\"}");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, big.Status);
        Assert.Equal("unknown-conversation", Code((await Call(HttpMethod.Post, "/friends/conversations/nope/messages", """{"text":"hi"}""")).Body));
    }

    [Fact]
    public async Task With_the_toolset_off_an_oversized_message_gets_409_toolset_off()
    {
        await _h.StartAsync();
        var (status, body) = await Call(HttpMethod.Post, "/friends/conversations/abc/messages", "{\"text\":\"" + new string('a', 200_000) + "\"}");
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("toolset-off", Code(body));
    }
}
