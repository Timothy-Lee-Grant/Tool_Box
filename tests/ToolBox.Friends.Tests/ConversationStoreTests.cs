using System.Text;

namespace ToolBox.Friends.Tests;

public sealed class ConversationStoreTests
{
    private static Message User(string text) => new("", DateTimeOffset.UnixEpoch, Role.User, text, "", null, null);
    private static Message Bot(string text) => new("", DateTimeOffset.UnixEpoch, Role.Assistant, text, "llama-3b", null, new Usage(10, 5, 100));

    private static string PathOf(TempStorage t, string id) => Path.Combine(t.Friends, "conversations", id + ".jsonl");

    private static async Task<(ConversationStore Store, string Id)> Started(TempStorage t, params string[] texts)
    {
        var store = new ConversationStore(t.Files());
        var c = await store.CreateAsync("juniper", "llama-3b", "Rainy Tuesday");
        foreach (string x in texts) await store.AppendAsync(c.Id, User(x));
        return (store, c.Id);
    }

    [Fact]
    public async Task A_conversation_survives_a_restart_of_the_store()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "one", "two");
        await store.AppendAsync(id, Bot("three"));

        var back = (await new ConversationStore(t.Files()).GetAsync(id)).Value!;

        Assert.Equal("Rainy Tuesday", back.Header.Title);
        Assert.Equal(["one", "two", "three"], back.Messages.Select(m => m.Text));
        Assert.Equal("llama-3b", back.Messages[2].ModelId);
        Assert.Equal(Role.Assistant, back.Messages[2].Role);
        Assert.Equal(new Usage(10, 5, 100), back.Messages[2].Usage);
        Assert.Equal(3, back.Messages.Select(m => m.Id).Distinct().Count());
    }

    [Fact]
    public async Task The_file_has_a_header_line_then_one_line_per_message()
    {
        using var t = new TempStorage();
        var (_, id) = await Started(t, "a", "b");
        string[] lines = File.ReadAllLines(PathOf(t, id));
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("{\"t\":\"conversation\",\"v\":1,", lines[0]);
        Assert.StartsWith("{\"t\":\"message\",", lines[1]);
    }

    [Fact]
    public async Task Delete_removes_the_file()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "secret words");
        Assert.True(await store.DeleteAsync(id));
        Assert.False(File.Exists(PathOf(t, id)));
        Assert.Null((await store.GetAsync(id)).Value);
        Assert.False(await store.DeleteAsync(id));
    }

    [Fact]
    public async Task Deleting_one_message_leaves_a_valid_file_without_its_text()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "keep me", "forget-this-sentence", "keep me too");
        string target = (await store.GetAsync(id)).Value!.Messages[1].Id;

        Assert.True(await store.DeleteMessageAsync(id, target));

        Assert.DoesNotContain("forget-this-sentence", File.ReadAllText(PathOf(t, id)));
        var back = await store.GetAsync(id);
        Assert.Empty(back.Warnings);
        Assert.Equal(["keep me", "keep me too"], back.Value!.Messages.Select(m => m.Text));
        Assert.False(await store.DeleteMessageAsync(id, target));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(PathOf(t, id))!, "*.tmp"));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(PathOf(t, id))!, "*.bad-*"));
    }

    [Fact]
    public async Task Editing_a_message_changes_only_that_message_and_refreshes_the_header()
    {
        using var t = new TempStorage();
        var clock = new FakeTime(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var store = new ConversationStore(t.Files(clock));
        var c = await store.CreateAsync("juniper", "llama-3b", "T");
        await store.AppendAsync(c.Id, User("first"));
        await store.AppendAsync(c.Id, User("old text"));
        var msgs = (await store.GetAsync(c.Id)).Value!.Messages;

        clock.Now = DateTimeOffset.Parse("2026-02-02T00:00:00Z");
        Assert.True(await store.UpdateMessageAsync(c.Id, msgs[1].Id, "new text"));

        var back = (await store.GetAsync(c.Id)).Value!;
        Assert.Equal(["first", "new text"], back.Messages.Select(m => m.Text));
        Assert.Equal(clock.Now, back.Header.UpdatedAt);
        Assert.Equal(DateTimeOffset.Parse("2026-01-01T00:00:00Z"), back.Header.CreatedAt);
        Assert.DoesNotContain("old text", File.ReadAllText(PathOf(t, c.Id)));
    }

    [Fact]
    public async Task Append_does_not_rewrite_the_header()
    {
        using var t = new TempStorage();
        var clock = new FakeTime(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var store = new ConversationStore(t.Files(clock));
        var c = await store.CreateAsync("juniper", "llama-3b", "T");
        string headerBefore = File.ReadLines(PathOf(t, c.Id)).First();
        clock.Now = clock.Now.AddDays(3);
        await store.AppendAsync(c.Id, User("hi"));
        Assert.Equal(headerBefore, File.ReadLines(PathOf(t, c.Id)).First());
    }

    [Fact]
    public async Task A_truncated_last_line_loses_only_that_line_and_the_next_append_is_clean()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "one", "two", "three");
        string path = PathOf(t, id);
        byte[] bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..^15]);   // chop the last line mid-way, no final newline

        var read = await store.GetAsync(id);
        Assert.Equal(["one", "two"], read.Value!.Messages.Select(m => m.Text));
        Assert.Single(read.Warnings);

        await store.AppendAsync(id, User("four"));

        var after = await store.GetAsync(id);
        Assert.Equal(["one", "two", "four"], after.Value!.Messages.Select(m => m.Text));
        Assert.Empty(after.Warnings);
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.jsonl.bad-*"));   // the damaged original is kept
    }

    [Fact]
    public async Task A_last_line_cut_exactly_before_its_newline_is_also_dropped()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "one", "two");
        string path = PathOf(t, id);
        byte[] bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..^1]);   // full JSON, "\n" missing: not known to be complete

        Assert.Equal(["one"], (await store.GetAsync(id)).Value!.Messages.Select(m => m.Text));
    }

    [Fact]
    public async Task A_corrupt_middle_line_is_skipped_and_reported_and_a_rewrite_keeps_the_original_in_a_bad_copy()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "one", "two", "three");
        string path = PathOf(t, id);
        var lines = File.ReadAllLines(path).ToList();
        lines[2] = "{this line is damaged";
        File.WriteAllLines(path, lines);
        byte[] original = File.ReadAllBytes(path);

        var read = await store.GetAsync(id);
        Assert.Equal(["one", "three"], read.Value!.Messages.Select(m => m.Text));
        Assert.Contains("line 3", Assert.Single(read.Warnings));
        Assert.Equal(original, File.ReadAllBytes(path));   // reading changed nothing
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.bad-*"));

        Assert.True(await store.UpdateMessageAsync(id, read.Value.Messages[0].Id, "ONE"));

        string backup = Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!, id + ".jsonl.bad-*"));
        Assert.Equal(original, File.ReadAllBytes(backup));
        var after = await store.GetAsync(id);
        Assert.Empty(after.Warnings);
        Assert.Equal(["ONE", "three"], after.Value!.Messages.Select(m => m.Text));
    }

    [Fact]
    public async Task A_corrupt_header_is_skipped_by_list_and_get_and_changes_nothing()
    {
        using var t = new TempStorage();
        var (store, good) = await Started(t, "x");
        var (_, bad) = await Started(t, "y");
        File.WriteAllText(PathOf(t, bad), "not a header\n{\"t\":\"message\"}\n");
        var before = t.Snapshot();

        var list = await store.ListAsync();
        Assert.Equal([good], list.Items.Select(i => i.Header.Id));
        Assert.Single(list.Warnings);
        var got = await store.GetAsync(bad);
        Assert.Null(got.Value);
        Assert.NotEmpty(got.Warnings);
        Assert.Equal(before, t.Snapshot());

        await Assert.ThrowsAsync<InvalidDataException>(() => store.DeleteMessageAsync(bad, "m1"));
        Assert.True(await store.DeleteAsync(bad));   // the way out: real deletion
    }

    [Fact]
    public async Task Listing_reads_only_the_first_line()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "a", "b");
        string path = PathOf(t, id);
        string header = File.ReadLines(path).First();
        File.WriteAllText(path, header + "\n\u0000\u0001 garbage garbage\n{{{{\n");

        var list = await store.ListAsync();

        Assert.Equal(id, Assert.Single(list.Items).Header.Id);
        Assert.Empty(list.Warnings);
    }

    [Fact]
    public async Task Last_activity_is_the_files_last_write_time_and_the_list_is_newest_first()
    {
        using var t = new TempStorage();
        var (store, older) = await Started(t, "a");
        var (_, newer) = await Started(t, "b");
        File.SetLastWriteTimeUtc(PathOf(t, older), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetLastWriteTimeUtc(PathOf(t, newer), new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));

        var list = await store.ListAsync();

        Assert.Equal([newer, older], list.Items.Select(i => i.Header.Id));
        Assert.Equal(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero), list.Items[0].LastActivity);
    }

    [Fact]
    public async Task Newlines_quotes_and_non_ascii_stay_one_line_and_round_trip()
    {
        using var t = new TempStorage();
        string text = "line one\nline \"two\"\r\n\ttabbed — naïve café 日本語 🙂 \\ done";
        var (store, id) = await Started(t, text);

        Assert.Equal(2, File.ReadAllLines(PathOf(t, id)).Length);
        Assert.Equal(text, (await store.GetAsync(id)).Value!.Messages.Single().Text);
    }

    [Fact]
    public async Task Hundreds_of_concurrent_appends_all_land_as_valid_lines()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t);
        await Task.WhenAll(Enumerable.Range(0, 300).Select(i => store.AppendAsync(id, User("msg " + i))));

        var read = await store.GetAsync(id);
        Assert.Empty(read.Warnings);
        Assert.Equal(300, read.Value!.Messages.Count);
        Assert.Equal(300, read.Value.Messages.Select(m => m.Text).Distinct().Count());
    }

    [Fact]
    public async Task Concurrent_appends_and_rewrites_do_not_lose_or_garble_lines()
    {
        using var t = new TempStorage();
        var (store, id) = await Started(t, "first");
        string first = (await store.GetAsync(id)).Value!.Messages[0].Id;
        var tasks = Enumerable.Range(0, 50).Select(i => store.AppendAsync(id, User("a" + i)))
            .Concat(Enumerable.Range(0, 20).Select(i => store.UpdateMessageAsync(id, first, "edit " + i).ContinueWith(_ => (Message?)null)));
        await Task.WhenAll(tasks);

        var read = await store.GetAsync(id);
        Assert.Empty(read.Warnings);
        Assert.Equal(51, read.Value!.Messages.Count);
    }

    [Fact]
    public async Task Appending_to_a_missing_conversation_returns_null_and_creates_nothing()
    {
        using var t = new TempStorage();
        Assert.Null(await new ConversationStore(t.Files()).AppendAsync("nope", User("x")));
        Assert.False(Directory.Exists(t.Friends));
    }

    private sealed class FakeTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
