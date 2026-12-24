using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace ToolBox.Chat.Sse;

/// <summary>
/// Line-based server-sent-events reader. Reading by line (not by chunk) means a frame split across TCP reads is
/// reassembled; StreamReader's decoder handles a UTF-8 character split across reads. <c>: comments</c> (keep-alive) and
/// unknown event names are ignored, so new server events are harmless. A frame cut off by the end of the stream is dropped.
/// The sequence ends at end of stream: that, not any event, is the real terminator (the caller decides what it means).
/// </summary>
public static class SseReader
{
    public static async IAsyncEnumerable<ChatStreamEvent> ReadAsync(Stream stream, [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 1024, leaveOpen: true);
        string? name = null;
        StringBuilder? data = null;

        while (true)
        {
            string? line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null) yield break;

            if (line.Length == 0)
            {
                if (name is not null && data is not null && Parse(name, data.ToString()) is { } ev) yield return ev;
                name = null; data = null;
                continue;
            }
            if (line[0] == ':') continue;

            int colon = line.IndexOf(':');
            string field = colon < 0 ? line : line[..colon];
            string value = colon < 0 ? "" : line[(colon + 1)..];
            if (value.StartsWith(' ')) value = value[1..];

            if (field == "event") name = value;
            else if (field == "data")
            {
                if (data is null) data = new StringBuilder(); else data.Append('\n');
                data.Append(value);
            }
        }
    }

    /// <summary>Null for an event we don't know. Malformed JSON for a known event becomes a local bad-stream error.</summary>
    public static ChatStreamEvent? Parse(string name, string json)
    {
        if (name is not ("state" or "token" or "done" or "error")) return null;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement r = doc.RootElement;
            return name switch
            {
                "state" => new ChatStreamEvent.State(r.GetProperty("value").GetString() ?? ""),
                "token" => new ChatStreamEvent.Token(r.GetProperty("text").GetString() ?? ""),
                "done" => new ChatStreamEvent.Done(
                    r.GetProperty("messageId").GetString() ?? "",
                    r.TryGetProperty("finish", out var f) ? f.GetString() ?? "" : "",
                    r.TryGetProperty("interrupted", out var i) && i.ValueKind == JsonValueKind.True),
                _ => new ChatStreamEvent.Error(
                    r.GetProperty("code").GetString() ?? "",
                    r.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "",
                    r.TryGetProperty("partial", out var p) && p.ValueKind == JsonValueKind.True),
            };
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return new ChatStreamEvent.Error(ChatStreamEvent.BadStreamCode, $"The host sent a '{name}' event this client could not read.", false);
        }
    }
}
