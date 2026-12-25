namespace ToolBox.Friends.Tests;

public sealed class ConversationInterruptedTests
{
    private static string PathOf(TempStorage t, string id) => Path.Combine(t.Friends, "conversations", id + ".jsonl");

    private static Message Bot(string text, bool interrupted) =>
        new("", DateTimeOffset.UnixEpoch, Role.Assistant, text, "llama-3b", null, null, interrupted);

    [Fact]
    public async Task Interrupted_round_trips_and_is_omitted_from_the_file_when_false()
    {
        using var t = new TempStorage();
        var store = new ConversationStore(t.Files());
        var c = await store.CreateAsync("juniper", "llama-3b", "t");
        await store.AppendAsync(c.Id, Bot("whole", false));
        await store.AppendAsync(c.Id, Bot("part", true));

        var back = (await store.GetAsync(c.Id)).Value!.Messages;

        Assert.Equal([false, true], back.Select(m => m.Interrupted));
        string[] lines = File.ReadAllLines(PathOf(t, c.Id));
        Assert.DoesNotContain("interrupted", lines[1]);
        Assert.Contains("\"interrupted\":true", lines[2]);
    }

    [Fact]
    public async Task A_file_written_before_the_field_existed_loads_as_not_interrupted()
    {
        using var t = new TempStorage();
        var store = new ConversationStore(t.Files());
        var c = await store.CreateAsync("juniper", "llama-3b", "t");
        File.AppendAllText(PathOf(t, c.Id),
            "{\"t\":\"message\",\"id\":\"m1\",\"at\":\"2026-01-01T00:00:00+00:00\",\"role\":\"assistant\",\"text\":\"old\",\"modelId\":\"llama-3b\"}\n");

        var m = Assert.Single((await store.GetAsync(c.Id)).Value!.Messages);

        Assert.False(m.Interrupted);
    }

    [Fact]
    public async Task SetModel_changes_the_header_keeps_messages_and_refreshes_updatedAt()
    {
        using var t = new TempStorage();
        var clock = new FakeTime(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var store = new ConversationStore(t.Files(clock));
        var c = await store.CreateAsync("juniper", "llama-3b", "t");
        await store.AppendAsync(c.Id, Bot("hello", false));
        clock.Now = clock.Now.AddHours(1);

        Assert.True(await store.SetModelAsync(c.Id, "qwen-4b"));

        var back = (await store.GetAsync(c.Id)).Value!;
        Assert.Equal("qwen-4b", back.Header.ModelId);
        Assert.Equal(clock.Now, back.Header.UpdatedAt);
        Assert.Equal(["hello"], back.Messages.Select(m => m.Text));
    }

    [Fact]
    public async Task SetModel_rejects_a_bad_id_and_reports_a_missing_conversation()
    {
        using var t = new TempStorage();
        var store = new ConversationStore(t.Files());
        var c = await store.CreateAsync("juniper", "llama-3b", "t");

        await Assert.ThrowsAnyAsync<ArgumentException>(() => store.SetModelAsync(c.Id, "../evil"));
        Assert.False(await store.SetModelAsync("20260101000000-abcdef", "qwen-4b"));
    }

    [Fact]
    public async Task SetModel_on_a_damaged_file_keeps_a_backup_first()
    {
        using var t = new TempStorage();
        var store = new ConversationStore(t.Files());
        var c = await store.CreateAsync("juniper", "llama-3b", "t");
        File.AppendAllText(PathOf(t, c.Id), "{{{ garbage\n");

        Assert.True(await store.SetModelAsync(c.Id, "qwen-4b"));

        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(PathOf(t, c.Id))!, "*.jsonl.bad-*"));
    }

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
