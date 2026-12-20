using ToolBox.Chat;
using ToolBox.Chat.Sse;
using ToolBox.Core.Admin;

namespace ToolBox.Host.Tests.FriendsAdmin;

/// <summary>
/// #190 contract test: ToolBox.Chat has its own copies of the Friends wire shapes (it may not reference the toolset), so this
/// runs Chat's real <see cref="FriendsApi"/> and SSE reader against the real host (scripted fake Ollama) to catch drift.
/// </summary>
[Collection(VoxelViewerCollection.Name)]
public sealed class ChatClientContractTests : IAsyncDisposable
{
    private readonly FriendsAdminHarness _h = new();
    private readonly FakeOllama _ollama = new();

    public async ValueTask DisposeAsync()
    {
        _h.Dispose();
        await _ollama.DisposeAsync();
    }

    [Fact]
    public async Task Chat_dtos_and_event_reader_parse_every_answer_the_real_host_gives()
    {
        await _ollama.StartAsync();
        await _h.StartAsync();
        await _h.TurnFriendsOnAsync(_ollama.Url);
        using var api = new FriendsApi(new Uri(_h.AdminUrl), new AdminTokenStore(Path.Combine(_h.Dir, "admin-token")));

        Assert.Equal("ok", await api.GetLlmStatusAsync() ?? "ok");   // a fresh host may not have probed yet; the shape is what matters
        var characters = await api.ListCharactersAsync();
        Assert.Contains(characters, c => c.Id == "juniper" && c.Name.Length > 0);
        var models = await api.ListModelsAsync();
        Assert.NotEmpty(models.Profiles);
        Assert.All(models.Profiles, p => Assert.True(p.Id.Length > 0 && p.Model.Length > 0));

        var created = await api.CreateConversationAsync("juniper", null);
        Assert.Equal("juniper", created.Conversation.CharacterId);
        Assert.Equal(MessageDto.RoleAssistant, Assert.Single(created.Messages).Role);
        var listed = await api.ListConversationsAsync();
        Assert.Contains(listed, i => i.Header.Id == created.Conversation.Id);

        var script = _ollama.Next();
        using var response = await api.OpenSendAsync(created.Conversation.Id, "hello", CancellationToken.None);
        await using var stream = await response.Content.ReadAsStreamAsync();
        var events = new List<ChatStreamEvent>();
        var reading = Task.Run(async () => { await foreach (var e in SseReader.ReadAsync(stream)) events.Add(e); });
        script.Say("Hi ");
        script.Say("there");
        script.Finish();
        await reading.WaitAsync(TimeSpan.FromSeconds(20));

        Assert.Contains(events, e => e is ChatStreamEvent.State { Value: "thinking" });
        Assert.Equal("Hi there", string.Concat(events.OfType<ChatStreamEvent.Token>().Select(t => t.Text)));
        var done = Assert.Single(events.OfType<ChatStreamEvent.Done>());
        Assert.Equal("stop", done.Finish);
        Assert.False(done.Interrupted);
        Assert.Contains(events, e => e is ChatStreamEvent.State { Value: "idle" });
        Assert.DoesNotContain(events, e => e is ChatStreamEvent.Error);

        var page = await api.GetConversationAsync(created.Conversation.Id, null, 20);
        Assert.Equal(created.Conversation.Id, page.Conversation!.Id);
        Assert.Equal("Hi there", page.Messages[^1].Text);
        Assert.Equal(done.MessageId, page.Messages[^1].Id);

        await api.SetModelAsync(created.Conversation.Id, models.Profiles[0].Id);
        await api.CancelAsync(created.Conversation.Id);   // idempotent 204 when nothing runs
        var ex = await Assert.ThrowsAsync<ApiException>(() => api.GetConversationAsync("nope", null, 20));
        Assert.Equal("unknown-conversation", ex.Code);
    }
}
