using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ToolBox.Core.Admin;

namespace ToolBox.Chat;

/// <summary>A non-2xx answer, reduced to the stable <c>code</c> from problem+json (or a synthetic one for 401/403/421).</summary>
public sealed class ApiException(int status, string code, string title) : Exception($"{code}: {title}")
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string Title { get; } = title;
}

/// <summary>
/// Typed wrapper over <c>/api/v1/friends</c>. The token is sent as a Bearer header, re-read once from the file on a 401
/// (it may have been rotated) and never logged or put in a message. Streaming routes return the open response.
/// </summary>
public sealed class FriendsApi : IDisposable
{
    public const string Unauthorized = "unauthorized";
    public const string UnexpectedResponse = "unexpected-response";
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly AdminTokenStore _tokens;
    private string? _token;

    public FriendsApi(Uri adminUrl, AdminTokenStore tokens, HttpMessageHandler? handler = null)
    {
        _tokens = tokens;
        _token = tokens.Read();
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = Timeout.InfiniteTimeSpan;   // streams run as long as the model does; plain calls get RequestTimeout below
        _http.BaseAddress = new Uri(adminUrl.GetLeftPart(UriPartial.Authority) + "/api/v1/friends/");
    }

    public void Dispose() => _http.Dispose();

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? json, bool stream, CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(stream ? Timeout.InfiniteTimeSpan : RequestTimeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        for (int attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, path);
            if (_token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            var response = await _http.SendAsync(request, stream ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead, linked.Token)
                .ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                response.Dispose();
                _token = _tokens.Read();   // maybe rotated: one retry with whatever the file says now
                continue;
            }
            if (response.IsSuccessStatusCode) return response;
            using (response) throw await ReadProblemAsync(response, linked.Token).ConfigureAwait(false);
        }
    }

    private static async Task<ApiException> ReadProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        int status = (int)response.StatusCode;
        if (status == 401) return new ApiException(status, Unauthorized, "unauthorized");
        if (status is 403 or 421) return new ApiException(status, UnexpectedResponse, "unexpected response");
        try
        {
            JsonNode? node = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            string code = (string?)node?["code"] ?? "http-" + status;
            string title = (string?)node?["title"] ?? response.ReasonPhrase ?? "";
            return new ApiException(status, code, title);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return new ApiException(status, "http-" + status, response.ReasonPhrase ?? "");
        }
    }

    private async Task<T> GetAsync<T>(string path, CancellationToken ct)
    {
        using var response = await SendAsync(HttpMethod.Get, path, null, false, ct).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<T>(WireJson.Options, ct).ConfigureAwait(false))
            ?? throw new ApiException(500, "empty-response", "The host sent an empty answer.");
    }

    /// <summary>The <c>llm</c> label ("ok", "unavailable: ..."), or null when the host has no value yet. Throws toolset-off.</summary>
    public async Task<string?> GetLlmStatusAsync(CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, "status", null, false, ct).ConfigureAwait(false);
        return (string?)JsonNode.Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false))?["llm"];
    }

    private sealed record Listed<T>(IReadOnlyList<T> Items);

    public async Task<IReadOnlyList<CharacterDto>> ListCharactersAsync(CancellationToken ct = default) =>
        (await GetAsync<Listed<CharacterDto>>("characters", ct).ConfigureAwait(false)).Items;

    public Task<ModelList> ListModelsAsync(CancellationToken ct = default) => GetAsync<ModelList>("models", ct);

    public async Task<IReadOnlyList<ConversationItemDto>> ListConversationsAsync(CancellationToken ct = default) =>
        (await GetAsync<Listed<ConversationItemDto>>("conversations", ct).ConfigureAwait(false)).Items;

    public Task<ConversationPage> GetConversationAsync(string id, string? before, int limit, CancellationToken ct = default) =>
        GetAsync<ConversationPage>($"conversations/{id}?limit={limit}" + (before is null ? "" : "&before=" + Uri.EscapeDataString(before)), ct);

    public async Task<CreatedConversation> CreateConversationAsync(string characterId, string? modelId, CancellationToken ct = default)
    {
        var body = new JsonObject { ["characterId"] = characterId };
        if (modelId is not null) body["modelId"] = modelId;
        using var response = await SendAsync(HttpMethod.Post, "conversations", body.ToJsonString(), false, ct).ConfigureAwait(false);
        return (await response.Content.ReadFromJsonAsync<CreatedConversation>(WireJson.Options, ct).ConfigureAwait(false))
            ?? throw new ApiException(500, "empty-response", "The host sent an empty answer.");
    }

    public async Task SetModelAsync(string conversationId, string modelId, CancellationToken ct = default)
    {
        string json = new JsonObject { ["modelId"] = modelId }.ToJsonString();
        using var response = await SendAsync(HttpMethod.Patch, $"conversations/{conversationId}", json, false, ct).ConfigureAwait(false);
    }

    public async Task CancelAsync(string conversationId, CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"conversations/{conversationId}/cancel", null, false, ct).ConfigureAwait(false);
    }

    /// <summary>Opens the reply stream. The caller disposes the response; problems known before the first byte throw <see cref="ApiException"/>.</summary>
    public Task<HttpResponseMessage> OpenSendAsync(string conversationId, string text, CancellationToken ct)
    {
        string json = new JsonObject { ["text"] = text }.ToJsonString();
        return SendAsync(HttpMethod.Post, $"conversations/{conversationId}/messages", json, true, ct);
    }

    public Task<HttpResponseMessage> OpenRetryAsync(string conversationId, CancellationToken ct) =>
        SendAsync(HttpMethod.Post, $"conversations/{conversationId}/retry", "", true, ct);
}
