using System.Net;
using System.Text;

namespace ToolBox.Desktop.Tests.Connection;

/// <summary>Layer 2: a scripted HttpMessageHandler that records what the client sent, with no network.</summary>
public sealed class StubHandler(Func<int, HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public sealed record Seen(HttpMethod Method, Uri Uri, string? Authorization, bool HasOrigin, string? Body);

    public List<Seen> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Requests.Add(new Seen(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
            request.Headers.Contains("Origin"), body));
        return await respond(Requests.Count - 1, request, ct);
    }

    public static HttpResponseMessage Json(HttpStatusCode status, string json, string mediaType = "application/json") =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, mediaType) };

    public static StubHandler Always(HttpStatusCode status, string? json = null, string mediaType = "application/json") =>
        new((_, _, _) => Task.FromResult(json is null ? new HttpResponseMessage(status) : Json(status, json, mediaType)));
}
