using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ToolBox.Core.Admin;
using ToolBox.Core.Instance;

namespace ToolBox.Desktop.Connection;

/// <summary>
/// Typed client for the admin API (<c>/api/v1</c>). Security rules, all deliberate:
/// <list type="bullet">
/// <item>Only ever talks to one loopback URL (<see cref="LoopbackUrl"/>); redirects are not followed.</item>
/// <item>The token is read from the file on every request (no cache), so a rotation is picked up and the 401 retry is cheap.
/// It is sent as a Bearer header and never logged or put in a message. No <c>Origin</c> header is sent.</item>
/// <item>One 401 → re-read the token and retry once; a second 401 is <see cref="AdminUnauthorized"/>.</item>
/// <item>Caller cancellation throws <see cref="OperationCanceledException"/>; only an HttpClient timeout or a transport
/// failure becomes <see cref="AdminUnreachable"/>.</item>
/// </list>
/// One <see cref="HttpClient"/> lives as long as this client, with a short timeout instead of the 100 s default.
/// </summary>
public sealed class AdminClient : IAdminClient, IDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly AdminTokenStore _tokens;

    /// <param name="adminUrl">From <see cref="HostRunning.AdminUrl"/>; must pass <see cref="LoopbackUrl"/>.</param>
    /// <param name="handler">For tests (a stub). Production passes null and gets a handler that does not follow redirects.</param>
    public AdminClient(Uri adminUrl, AdminTokenStore tokens, TimeSpan? timeout = null, HttpMessageHandler? handler = null)
    {
        if (!LoopbackUrl.TryParse(adminUrl.ToString(), out Uri? checkedUrl))
            throw new ArgumentException("The admin URL must be a loopback http URL with an explicit port.", nameof(adminUrl));
        _tokens = tokens;
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(checkedUrl.GetLeftPart(UriPartial.Authority) + "/api/v1/"),
            Timeout = timeout ?? DefaultTimeout,
        };
    }

    public void Dispose() => _http.Dispose();

    public Task<AdminResult> GetStatusAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "status", null, HttpStatusCode.OK, ParseAsync<StatusDto>, ct);

    public Task<AdminResult> GetToolsetsAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Get, "toolsets", null, HttpStatusCode.OK, ParseAsync<ToolsetsDto>, ct);

    public Task<AdminResult> SetEnabledAsync(string toolsetId, bool enabled, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, $"toolsets/{Uri.EscapeDataString(toolsetId)}/enabled", new { enabled },
            HttpStatusCode.Accepted, null, ct);

    public Task<AdminResult> SetSettingsAsync(string toolsetId, IReadOnlyDictionary<string, JsonElement> settings, CancellationToken ct = default) =>
        SendAsync(HttpMethod.Put, $"toolsets/{Uri.EscapeDataString(toolsetId)}/settings", settings,
            HttpStatusCode.Accepted, null, ct);

    public Task<AdminResult> SetSettingsRawAsync(string toolsetId, string json, CancellationToken ct = default)
    {
        JsonElement body;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            body = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Nothing is sent. The message never includes the text (settings may hold paths, ADR-020).
            return Task.FromResult<AdminResult>(new AdminProblem(new ProblemInfo(0, "The settings are not valid JSON.", null)));
        }
        return SendAsync(HttpMethod.Put, $"toolsets/{Uri.EscapeDataString(toolsetId)}/settings", body,
            HttpStatusCode.Accepted, null, ct);
    }

    public Task<AdminResult> ShutdownAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "shutdown", null, HttpStatusCode.Accepted, null, ct);

    public Task<AdminResult> RotateTokenAsync(CancellationToken ct = default) =>
        SendAsync(HttpMethod.Post, "token/rotate", null, HttpStatusCode.NoContent, null, ct);

    public Task<AdminResult> SendJsonAsync(HttpMethod method, string relativePath, JsonElement? body, CancellationToken ct = default)
    {
        // Checked before anything else: a refused path never reaches the token read or the network.
        if (!FriendsPath.IsAllowed(relativePath) || method != HttpMethod.Get && method != HttpMethod.Post
            && method != HttpMethod.Put && method != HttpMethod.Delete)
            return Task.FromResult<AdminResult>(new AdminProblem(new ProblemInfo(0, "That request is not an AI Friends call.", null)));
        return SendAsync(method, relativePath, body, null, async (response, token) =>
            new AdminJson((int)response.StatusCode, await response.Content.ReadAsStringAsync(token)), ct);
    }

    private async Task<AdminResult> SendAsync(HttpMethod method, string path, object? body, HttpStatusCode? expected,
        Func<HttpResponseMessage, CancellationToken, Task<AdminResult>>? onSuccess, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            string? token = _tokens.Read();
            if (token is null) return new AdminTokenUnavailable(_tokens.Path);

            using var request = new HttpRequestMessage(method, path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (body is not null) request.Content = JsonContent.Create(body, options: Json);

            try
            {
                using HttpResponseMessage response = await _http.SendAsync(request, ct);

                if (response.StatusCode == HttpStatusCode.Unauthorized)
                {
                    if (attempt == 0) continue; // re-read the token (it may have been rotated) and try once more
                    return new AdminUnauthorized();
                }

                if (expected is null ? response.IsSuccessStatusCode : response.StatusCode == expected)
                {
                    return onSuccess is null
                        ? (expected == HttpStatusCode.NoContent ? new AdminNoContent() : new AdminAccepted())
                        : await onSuccess(response, ct);
                }

                ProblemInfo problem = await ReadProblemAsync(response, ct);
                return response.StatusCode == HttpStatusCode.Conflict ? new AdminConflict(problem) : new AdminProblem(problem);
            }
            catch (HttpRequestException ex)
            {
                return new AdminUnreachable(ex.GetType().Name); // not ex.Message: keep URLs and headers out of reasons
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                return new AdminUnreachable("The request timed out.");
            }
        }
    }

    private static async Task<AdminResult> ParseAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        string text = await response.Content.ReadAsStringAsync(ct);
        try
        {
            T? value = JsonSerializer.Deserialize<T>(text, Json);
            if (value is not null) return new AdminOk<T>(value);
        }
        catch (JsonException) { /* falls through to Problem */ }
        return new AdminProblem(new ProblemInfo((int)response.StatusCode, "The host sent a response the GUI could not read.",
            ProblemInfo.UnreadableCode, null, TryReadVersion(text)));
    }

    /// <summary>Best effort: the host's "version" from a /status body that otherwise failed to parse.</summary>
    private static string? TryReadVersion(string text)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("version", out JsonElement v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    private static async Task<ProblemInfo> ReadProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        string? title = null, code = null, detail = null;
        try
        {
            string text = await response.Content.ReadAsStringAsync(ct);
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                title = Str(doc.RootElement, "title");
                code = Str(doc.RootElement, "code");
                detail = Str(doc.RootElement, "detail");
            }
        }
        catch (JsonException) { /* unparseable: status alone */ }
        return new ProblemInfo((int)response.StatusCode, title, code, detail);

        static string? Str(JsonElement obj, string name) =>
            obj.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    }
}
