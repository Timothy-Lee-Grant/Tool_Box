using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace ToolBox.E2E.Tests;

/// <summary>Plain HTTP against a running host's admin API (bearer token). No Tool_Box types: JSON in, JSON out.</summary>
public sealed class FriendsAdminClient(HostProcess host, string token) : IDisposable
{
    private readonly HttpClient _http = new();

    public string Api => $"{host.AdminUrl.TrimEnd('/')}/api/v1";

    public HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
    {
        var req = new HttpRequestMessage(method, Api + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null) req.Content = JsonContent.Create(body);
        return req;
    }

    public async Task<(HttpStatusCode Status, JsonNode? Body)> SendAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        using var req = Request(method, path, body);
        using var resp = await _http.SendAsync(req, ct);
        string text = await resp.Content.ReadAsStringAsync(ct);
        return (resp.StatusCode, text.Length == 0 ? null : JsonNode.Parse(text));
    }

    /// <summary>Points AI Friends at the stub, turns it on, then polls (bounded, no fixed sleep) until Ollama answers.</summary>
    public async Task EnableFriendsAsync(string ollamaUrl, CancellationToken ct)
    {
        var (s1, b1) = await SendAsync(HttpMethod.Put, "/toolsets/friends/settings", new { ollamaUrl }, ct);
        Assert.True(s1 is HttpStatusCode.OK or HttpStatusCode.Accepted, $"PUT settings returned {(int)s1}: {b1}");
        var (s2, b2) = await SendAsync(HttpMethod.Put, "/toolsets/friends/enabled", new { enabled = true }, ct);
        Assert.True(s2 is HttpStatusCode.OK or HttpStatusCode.Accepted, $"PUT enabled returned {(int)s2}: {b2}");
        await WaitForLlmOkAsync(ct);
    }

    public async Task WaitForLlmOkAsync(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        string last = "(no answer)";
        try
        {
            while (true)
            {
                var (status, body) = await SendAsync(HttpMethod.Get, "/friends/status", null, limit.Token);
                last = $"{(int)status} {body}";
                if (status == HttpStatusCode.OK && (string?)body?["llm"] == "ok") return;
                await Task.Delay(200, limit.Token);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"friends.llm did not become ok in 30s; last /friends/status: {last}");
        }
    }

    /// <summary>Sends a message and reads the SSE reply to its end: (event name, raw data) per frame.</summary>
    public async Task<List<(string Event, JsonNode Data)>> SendMessageAsync(string conversationId, string text, CancellationToken ct)
    {
        using var req = Request(HttpMethod.Post, $"/friends/conversations/{conversationId}/messages", new { text });
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.Equal("text/event-stream", resp.Content.Headers.ContentType?.MediaType);

        var frames = new List<(string, JsonNode)>();
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct));
        string? name = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("event: ", StringComparison.Ordinal)) name = line[7..];
            else if (line.StartsWith("data: ", StringComparison.Ordinal) && name is not null)
            {
                frames.Add((name, JsonNode.Parse(line[6..])!));
                name = null;
            }
        }
        return frames;
    }

    public void Dispose() => _http.Dispose();
}
