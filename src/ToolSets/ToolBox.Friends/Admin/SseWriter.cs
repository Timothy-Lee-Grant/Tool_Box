using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;

namespace ToolBox.Friends.Admin;

/// <summary>
/// Server-sent events for a chat reply (ADR-037). One <see cref="ChatEvent"/> is one frame: <c>event: name</c>, then
/// <c>data: one-line JSON</c>, then a blank line. Names and data mirror the event types; the engine's error codes pass
/// through unchanged. An <c>error</c> frame carries <c>partial: true</c> when tokens were already sent: that text was shown
/// but NOT saved, and the client must discard or mark it.
/// </summary>
public static class SseWriter
{
    public static string Frame(ChatEvent e, bool tokensSent) => e switch
    {
        ChatEvent.State s => Frame("state", new { value = s.Value }),
        ChatEvent.Token t => Frame("token", new { text = t.Text }),
        ChatEvent.Done d => Frame("done", new
        {
            messageId = d.MessageId,
            usage = d.Usage,
            finish = d.Finish.ToString().ToLowerInvariant(),
            interrupted = d.Interrupted,
        }),
        ChatEvent.Error x => Frame("error", new { code = x.Code, message = x.Message, partial = tokensSent }),
        _ => "",   // reserved events (emotion, memory, audio, viseme) are not emitted in F1
    };

    private static string Frame(string name, object data) =>
        $"event: {name}\ndata: {JsonSerializer.Serialize(data, FriendsJson.Options)}\n\n";

    /// <summary>Headers for an event stream; call once, before the first frame.</summary>
    public static async Task StartAsync(HttpResponse response, CancellationToken ct)
    {
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = "text/event-stream";
        response.Headers.CacheControl = "no-cache";
        response.Headers["X-Accel-Buffering"] = "no";
        await response.Body.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task WriteAsync(HttpResponse response, string text, CancellationToken ct)
    {
        await response.Body.WriteAsync(Encoding.UTF8.GetBytes(text), ct).ConfigureAwait(false);
        await response.Body.FlushAsync(ct).ConfigureAwait(false);
    }
}
