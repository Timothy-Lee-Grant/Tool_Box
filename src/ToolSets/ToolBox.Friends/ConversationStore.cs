using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ToolBox.Friends;

/// <summary>A header plus the file's last-write time (last activity: it changes on every append, so listing needn't read messages).</summary>
public sealed record ConversationSummary(Conversation Header, DateTimeOffset LastActivity);

public sealed record ConversationData(Conversation Header, IReadOnlyList<Message> Messages);

public interface IConversationStore
{
    Task<Conversation> CreateAsync(string characterId, string modelId, string title, CancellationToken ct = default);
    /// <summary>Reads only the first line of each file. A file whose header won't parse is skipped and named in Warnings.</summary>
    Task<Listed<ConversationSummary>> ListAsync(CancellationToken ct = default);
    /// <summary>Header and messages. Unreadable lines are skipped and named in Warnings; an unreadable last line is a crash leftover and ignored.</summary>
    Task<Loaded<ConversationData>> GetAsync(string id, CancellationToken ct = default);
    /// <summary>Appends one line (the store assigns the message id). Null when the conversation does not exist.</summary>
    Task<Message?> AppendAsync(string id, Message message, CancellationToken ct = default);
    Task<bool> UpdateMessageAsync(string id, string messageId, string newText, CancellationToken ct = default);
    Task<bool> DeleteMessageAsync(string id, string messageId, CancellationToken ct = default);
    /// <summary>Changes the header's model profile (a validated id). False when the conversation does not exist.</summary>
    Task<bool> SetModelAsync(string id, string modelId, CancellationToken ct = default);
    /// <summary>Changes the header's title. False when the conversation does not exist.</summary>
    Task<bool> SetTitleAsync(string id, string title, CancellationToken ct = default);
    /// <summary>Real deletion: the file is removed.</summary>
    Task<bool> DeleteAsync(string id, CancellationToken ct = default);
}

/// <summary>
/// <c>conversations/&lt;id&gt;.jsonl</c>: line 1 is the header <c>{"t":"conversation","v":1,...}</c>, then one
/// <c>{"t":"message",...}</c> per line. An append is one write of one complete line plus flush, so a crash can only damage
/// the last line. Editing or deleting a message rewrites the whole file through a temp file and a move; nothing is "flagged".
/// A file that failed to parse is copied to <c>&lt;id&gt;.jsonl.bad-&lt;UTC&gt;</c> before any write changes it.
/// The header's updatedAt is refreshed on rewrites only, never on append.
/// </summary>
public sealed class ConversationStore(FriendsFiles files) : IConversationStore
{
    public const int FormatVersion = 1;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    private SemaphoreSlim LockFor(string id) => _locks.GetOrAdd(id, _ => new SemaphoreSlim(1, 1));
    private string PathOf(string id) => Path.Combine(files.ConversationsDir, id + ".jsonl");

    // ---- line format ----

    private static string ToLine(string kind, object record, bool withVersion)
    {
        var o = new JsonObject { ["t"] = kind };
        if (withVersion) o["v"] = FormatVersion;
        foreach (var (k, v) in JsonSerializer.SerializeToNode(record, FriendsJson.Options)!.AsObject().ToList())
            o[k] = v?.DeepClone();
        return o.ToJsonString();   // compact: newlines inside text are escaped, so one record is one line
    }

    private static Conversation? ParseHeader(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject o || o["t"]?.GetValue<string>() != "conversation") return null;
            var h = o.Deserialize<Conversation>(FriendsJson.Options);
            return h is not null && FriendsIds.IsValid(h.Id) && FriendsIds.IsValid(h.CharacterId) && FriendsIds.IsValid(h.ModelId)
                && h.Title is not null && h.Summary is not null ? h : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static Message? ParseMessage(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject o || o["t"]?.GetValue<string>() != "message") return null;
            var m = o.Deserialize<Message>(FriendsJson.Options);
            return m is not null && !string.IsNullOrEmpty(m.Id) && m.Text is not null && m.ModelId is not null ? m : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private sealed record Parsed(Conversation? Header, List<Message> Messages, List<string> Warnings, bool NeedsBackupBeforeRewrite);

    /// <summary>Whole-file parse. A last line without its "\n" is a crash leftover: ignored. Bad middle lines are skipped.</summary>
    private static Parsed Parse(string id, string text)
    {
        var warnings = new List<string>();
        var messages = new List<Message>();
        bool damaged = false;

        var lines = text.Split('\n').ToList();
        bool unterminated = lines[^1].Length > 0;
        string partial = lines[^1];
        lines.RemoveAt(lines.Count - 1);   // the piece after the last '\n' ("" when the file ends properly)

        var header = lines.Count > 0 ? ParseHeader(lines[0]) : null;
        if (header is not null && header.Id != id) { warnings.Add($"conversations/{id}.jsonl: the header id does not match the file name"); header = null; }
        if (header is null)
        {
            warnings.Add($"conversations/{id}.jsonl: the header line is unreadable");
            return new(null, messages, warnings, true);
        }

        for (int i = 1; i < lines.Count; i++)
        {
            if (lines[i].Length == 0) continue;
            var m = ParseMessage(lines[i]);
            if (m is null) { warnings.Add($"conversations/{id}.jsonl: line {i + 1} is unreadable, skipped"); damaged = true; }
            else messages.Add(m);
        }
        if (unterminated && partial.Length > 0)
        {
            warnings.Add($"conversations/{id}.jsonl: the last line is incomplete (a crash while saving?), ignored");
            damaged = true;
        }
        return new(header, messages, warnings, damaged);
    }

    // FileShare.ReadWrite: a reader must not fail because an append is in flight. On Windows a plain File.ReadAllText
    // (share = Read) collides with the writer's open handle and throws a sharing violation (a 500 from the routes).
    // A reader that catches a half-written last line is fine: Parse already ignores an incomplete tail.
    private string ReadAll(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs, FriendsFiles.Utf8);
        return reader.ReadToEnd();
    }

    // ---- operations ----

    public async Task<Conversation> CreateAsync(string characterId, string modelId, string title, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(characterId, "character id");
        FriendsFiles.RequireValidId(modelId, "model profile id");
        var now = files.Time.GetUtcNow();
        string id;
        do
        {
            id = now.UtcDateTime.ToString("yyyyMMddHHmmss") + "-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(3)).ToLowerInvariant();
        } while (File.Exists(PathOf(id)));

        var header = new Conversation(id, characterId, modelId, title ?? "", now, now, "");
        var gate = LockFor(id);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!files.WriteNewOnly(PathOf(id), ToLine("conversation", header, withVersion: true) + "\n"))
                throw new IOException("conversation id collision"); // 24 bits of randomness per second; practically never
        }
        finally { gate.Release(); }
        return header;
    }

    public Task<Listed<ConversationSummary>> ListAsync(CancellationToken ct = default)
    {
        var items = new List<ConversationSummary>();
        var warnings = new List<string>();
        if (Directory.Exists(files.ConversationsDir))
        {
            foreach (string path in Directory.EnumerateFiles(files.ConversationsDir, "*.jsonl"))
            {
                ct.ThrowIfCancellationRequested();
                string file = Path.GetFileName(path);
                string? id = FriendsFiles.IdOf(path, ".jsonl");
                if (id is null) { warnings.Add($"conversations/{file}: the file name is not a valid id, skipped"); continue; }
                string? first;
                try
                {
                    using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    using var reader = new StreamReader(fs, FriendsFiles.Utf8);
                    first = reader.ReadLine();   // the header only; messages are never read while listing
                }
                catch (IOException) { warnings.Add($"conversations/{file}: could not be opened, skipped"); continue; }
                var header = first is null ? null : ParseHeader(first);
                if (header is null || header.Id != id) { warnings.Add($"conversations/{file}: the header line is unreadable, skipped"); continue; }
                items.Add(new(header, new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero)));
            }
        }
        items.Sort((a, b) => b.LastActivity.CompareTo(a.LastActivity));
        return Task.FromResult(new Listed<ConversationSummary>(items, warnings));
    }

    public Task<Loaded<ConversationData>> GetAsync(string id, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "conversation id");
        string path = PathOf(id);
        if (!File.Exists(path)) return Task.FromResult(new Loaded<ConversationData>(null, []));
        var parsed = Parse(id, ReadAll(path));
        var data = parsed.Header is null ? null : new ConversationData(parsed.Header, parsed.Messages);
        return Task.FromResult(new Loaded<ConversationData>(data, parsed.Warnings));
    }

    public async Task<Message?> AppendAsync(string id, Message message, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "conversation id");
        ArgumentNullException.ThrowIfNull(message);
        var stored = message with { Id = NewMessageId(), Text = message.Text ?? "", ModelId = message.ModelId ?? "" };
        string path = PathOf(id);

        var gate = LockFor(id);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(path)) return null;
            RepairTail(path);
            byte[] bytes = FriendsFiles.Utf8.GetBytes(ToLine("message", stored, withVersion: false) + "\n");
            using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
            fs.Write(bytes, 0, bytes.Length);   // one write, one complete line
            fs.Flush(flushToDisk: true);
            return stored;
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// If a crash left a last line without its "\n", appending would glue the new line onto it. Keep a .bad-&lt;UTC&gt;
    /// copy, then cut the file back to the last complete line.
    /// </summary>
    private void RepairTail(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        if (fs.Length == 0) return;
        fs.Seek(-1, SeekOrigin.End);
        if (fs.ReadByte() == '\n') return;

        long cut = fs.Length;
        while (cut > 0)
        {
            fs.Seek(cut - 1, SeekOrigin.Begin);
            if (fs.ReadByte() == '\n') break;
            cut--;
        }
        fs.Dispose();
        files.Backup(path);
        using var w = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);
        w.SetLength(cut);
        w.Flush(flushToDisk: true);
    }

    public Task<bool> UpdateMessageAsync(string id, string messageId, string newText, CancellationToken ct = default) =>
        RewriteAsync(id, messages =>
        {
            int i = messages.FindIndex(m => m.Id == messageId);
            if (i < 0) return false;
            messages[i] = messages[i] with { Text = newText ?? "" };
            return true;
        }, ct);

    public Task<bool> DeleteMessageAsync(string id, string messageId, CancellationToken ct = default) =>
        RewriteAsync(id, messages => messages.RemoveAll(m => m.Id == messageId) > 0, ct);

    public Task<bool> SetModelAsync(string id, string modelId, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(modelId, "model profile id");
        return RewriteAsync(id, _ => true, ct, header => header with { ModelId = modelId });
    }

    public Task<bool> SetTitleAsync(string id, string title, CancellationToken ct = default) =>
        RewriteAsync(id, _ => true, ct, header => header with { Title = title ?? "" });

    private async Task<bool> RewriteAsync(string id, Func<List<Message>, bool> change, CancellationToken ct,
        Func<Conversation, Conversation>? changeHeader = null)
    {
        FriendsFiles.RequireValidId(id, "conversation id");
        string path = PathOf(id);
        var gate = LockFor(id);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(path)) return false;
            var parsed = Parse(id, ReadAll(path));
            if (parsed.Header is null) throw new InvalidDataException($"conversation {id} has an unreadable header and cannot be rewritten; delete it or fix the file by hand");
            if (!change(parsed.Messages)) return false;

            if (parsed.NeedsBackupBeforeRewrite) files.Backup(path);   // the rewrite drops the unreadable lines for good
            var header = (changeHeader?.Invoke(parsed.Header) ?? parsed.Header) with { UpdatedAt = files.Time.GetUtcNow() };
            var sb = new StringBuilder(ToLine("conversation", header, withVersion: true)).Append('\n');
            foreach (var m in parsed.Messages) sb.Append(ToLine("message", m, withVersion: false)).Append('\n');
            files.WriteTextAtomic(path, sb.ToString());
            return true;
        }
        finally { gate.Release(); }
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        FriendsFiles.RequireValidId(id, "conversation id");
        var gate = LockFor(id);
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            string path = PathOf(id);
            if (!File.Exists(path)) return false;
            File.Delete(path);
            return true;
        }
        finally { gate.Release(); }
    }

    private static string NewMessageId() => "m" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
}
