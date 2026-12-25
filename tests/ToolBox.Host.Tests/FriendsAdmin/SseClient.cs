using System.Text.Json.Nodes;

namespace ToolBox.Host.Tests.FriendsAdmin;

/// <summary>One parsed server-sent-events frame. <see cref="Event"/> is "comment" for a <c>: ...</c> line.</summary>
public sealed record SseFrame(string Event, JsonNode? Data);

/// <summary>Reads an event stream frame by frame, so a test can look at each one before letting the server continue.</summary>
public sealed class SseClient(HttpResponseMessage response, StreamReader reader) : IDisposable
{
    public HttpResponseMessage Response => response;

    public static async Task<SseClient> PostAsync(HttpClient http, string url, string token, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new("Bearer", token);
        var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        return new SseClient(response, new StreamReader(await response.Content.ReadAsStreamAsync()));
    }

    /// <summary>The next frame, or null at the end of the stream.</summary>
    public async Task<SseFrame?> NextAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        string? name = null, data = null;
        while (true)
        {
            string? line = await reader.ReadLineAsync(timeout.Token);
            if (line is null) return null;
            if (line.StartsWith(':')) return new SseFrame("comment", null);
            if (line.Length == 0) { if (name is not null) return new SseFrame(name, data is null ? null : JsonNode.Parse(data)); continue; }
            if (line.StartsWith("event: ")) name = line["event: ".Length..];
            else if (line.StartsWith("data: ")) data = line["data: ".Length..];
        }
    }

    public async Task<SseFrame> ExpectAsync(string eventName)
    {
        var f = await NextAsync();
        Assert.NotNull(f);
        Assert.Equal(eventName, f!.Event);
        return f;
    }

    /// <summary>All remaining frames up to the end of the stream.</summary>
    public async Task<List<SseFrame>> RestAsync()
    {
        var all = new List<SseFrame>();
        while (await NextAsync() is { } f) all.Add(f);
        return all;
    }

    public void Dispose() { reader.Dispose(); response.Dispose(); }
}
