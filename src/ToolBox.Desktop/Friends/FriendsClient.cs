using System.Text.Json;
using System.Text.Json.Nodes;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Pages;

namespace ToolBox.Desktop.Friends;

/// <summary>
/// What a Friends call produced for the page: a value, a toolset-off answer (a normal state, not an error), or a message.
/// </summary>
public sealed record FriendsReply<T>(T? Value, string? Error, bool ToolsetOff)
{
    public bool Ok => Error is null && !ToolsetOff;
}

/// <summary>
/// Typed AI Friends calls, built only on <see cref="IAdminClient.SendJsonAsync"/> (ADR-039), so this class can never reach
/// a route outside <c>friends/</c>. Expected failures become <see cref="FriendsReply{T}"/> values, never exceptions.
/// </summary>
public sealed class FriendsClient(IAdminClient admin)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<FriendsReply<FriendsStatusDto>> GetStatusAsync(CancellationToken ct = default) => CallAsync<FriendsStatusDto>(HttpMethod.Get, "friends/status", ct);

    /// <summary>Probes Ollama now. A down Ollama is a normal 200 with the label.</summary>
    public Task<FriendsReply<FriendsStatusDto>> RecheckAsync(CancellationToken ct = default) => CallAsync<FriendsStatusDto>(HttpMethod.Post, "friends/recheck", ct);

    public Task<FriendsReply<CharactersDto>> ListCharactersAsync(CancellationToken ct = default) => CallAsync<CharactersDto>(HttpMethod.Get, "friends/characters", ct);

    /// <summary>
    /// Calls Ollama on every request (to flag pulled models): load on open and on Refresh, never on a timer. Each profile's
    /// own JSON (without <c>pulled</c>) is kept in <see cref="ModelsDto.RawById"/> for the profile editor.
    /// </summary>
    public async Task<FriendsReply<ModelsDto>> ListModelsAsync(CancellationToken ct = default)
    {
        AdminResult result = await admin.SendJsonAsync(HttpMethod.Get, "friends/models", null, ct);
        if (result is not AdminJson j) return Fail<ModelsDto>(result);
        try
        {
            ModelsDto? dto = JsonSerializer.Deserialize<ModelsDto>(j.Body, Json);
            if (dto is null) return Unreadable<ModelsDto>();
            var raw = new Dictionary<string, string>();
            if (JsonNode.Parse(j.Body) is JsonObject root && root["profiles"] is JsonArray profiles)
                foreach (JsonNode? p in profiles)
                    if (p is JsonObject o && o["id"]?.GetValue<string>() is { } id)
                    {
                        o.Remove("pulled");
                        raw[id] = o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
                    }
            return new FriendsReply<ModelsDto>(dto with { RawById = raw }, null, false);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return Unreadable<ModelsDto>(); }
    }

    /// <summary>The whole character as the host stores it (every card field), for the editor to round-trip.</summary>
    public async Task<FriendsReply<JsonObject>> GetCharacterAsync(string id, CancellationToken ct = default) =>
        await CharacterCallAsync(HttpMethod.Get, id, null, ct);

    /// <summary>
    /// True when the host has a character with this id. Only a 404 whose code is <c>unknown-character</c> means "free";
    /// anything else unexpected is an error, so a flaky answer can never look like a free id.
    /// </summary>
    public async Task<FriendsReply<bool>> CharacterExistsAsync(string id, CancellationToken ct = default)
    {
        if (!FriendsIds.IsValid(id)) return new FriendsReply<bool>(false, "That is not a valid character id.", false);
        AdminResult r = await admin.SendJsonAsync(HttpMethod.Get, $"friends/characters/{id}", null, ct);
        if (r is AdminJson) return new FriendsReply<bool>(true, null, false);
        if (r is AdminProblem { Problem: { Status: 404, Code: "unknown-character" } }) return new FriendsReply<bool>(false, null, false);
        FriendsReply<bool> failed = Fail<bool>(r);
        return failed;
    }

    /// <summary>
    /// <c>PUT friends/characters/{id}</c>. The page builds the body; it must not carry provenance, trustedBy or unknown
    /// (the editor strips them, and the host ignores them anyway). <see cref="SavedCharacter.Created"/> is true for a 201.
    /// </summary>
    public async Task<FriendsReply<SavedCharacter>> SaveCharacterAsync(string id, JsonObject body, CancellationToken ct = default)
    {
        if (!FriendsIds.IsValid(id)) return new FriendsReply<SavedCharacter>(null, "That is not a valid character id.", false);
        AdminResult r = await admin.SendJsonAsync(HttpMethod.Put, $"friends/characters/{id}", ToElement(body), ct);
        if (r is not AdminJson j) return Fail<SavedCharacter>(r);
        JsonObject? character = ParseCharacter(j.Body);
        return character is null ? Unreadable<SavedCharacter>() : new FriendsReply<SavedCharacter>(new SavedCharacter(character, j.Status == 201), null, false);
    }

    /// <summary>The only way trust changes: <c>PUT friends/characters/{id}/trust</c> with <c>{"trustedBy": who | null}</c>.</summary>
    public async Task<FriendsReply<JsonObject>> SetTrustAsync(string id, string? trustedBy, CancellationToken ct = default) =>
        await CharacterCallAsync(HttpMethod.Put, id + "/trust", new JsonObject { ["trustedBy"] = trustedBy }, ct, validateId: id);

    /// <summary><c>POST friends/characters/import</c>. <paramref name="card"/> is the card JSON exactly as read from the file.</summary>
    public async Task<FriendsReply<ImportResultDto>> ImportAsync(JsonElement card, CancellationToken ct = default)
    {
        AdminResult r = await admin.SendJsonAsync(HttpMethod.Post, "friends/characters/import", card, ct);
        if (r is not AdminJson j) return Fail<ImportResultDto>(r);
        try
        {
            ImportResultDto? dto = JsonSerializer.Deserialize<ImportResultDto>(j.Body, Json);
            return dto?.Character is null ? Unreadable<ImportResultDto>() : new FriendsReply<ImportResultDto>(dto, null, false);
        }
        catch (JsonException) { return Unreadable<ImportResultDto>(); }
    }

    /// <summary><c>PUT friends/models/{id}</c> with the profile JSON the user edited. The host is the authority on its shape.</summary>
    public async Task<FriendsReply<bool>> SaveModelAsync(string id, JsonElement profile, CancellationToken ct = default)
    {
        if (!FriendsIds.IsValid(id)) return new FriendsReply<bool>(false, "That is not a valid model profile id.", false);
        AdminResult r = await admin.SendJsonAsync(HttpMethod.Put, $"friends/models/{id}", profile, ct);
        return r is AdminJson ? new FriendsReply<bool>(true, null, false) : Fail<bool>(r);
    }

    /// <summary><c>DELETE friends/models/{id}</c>. The host does not check whether a character still uses it.</summary>
    public async Task<FriendsReply<bool>> DeleteModelAsync(string id, CancellationToken ct = default)
    {
        if (!FriendsIds.IsValid(id)) return new FriendsReply<bool>(false, "That is not a valid model profile id.", false);
        AdminResult r = await admin.SendJsonAsync(HttpMethod.Delete, $"friends/models/{id}", null, ct);
        return r is AdminJson ? new FriendsReply<bool>(true, null, false) : Fail<bool>(r);
    }

    private async Task<FriendsReply<JsonObject>> CharacterCallAsync(HttpMethod method, string idAndRest, JsonObject? body, CancellationToken ct, string? validateId = null)
    {
        if (!FriendsIds.IsValid(validateId ?? idAndRest)) return new FriendsReply<JsonObject>(null, "That is not a valid character id.", false);
        AdminResult r = await admin.SendJsonAsync(method, $"friends/characters/{idAndRest}", body is null ? null : ToElement(body), ct);
        if (r is not AdminJson j) return Fail<JsonObject>(r);
        JsonObject? character = ParseCharacter(j.Body);
        return character is null ? Unreadable<JsonObject>() : new FriendsReply<JsonObject>(character, null, false);
    }

    private static JsonObject? ParseCharacter(string body)
    {
        try { return (JsonNode.Parse(body) as JsonObject)?["character"] as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static JsonElement ToElement(JsonNode node) => JsonSerializer.SerializeToElement(node);

    private async Task<FriendsReply<T>> CallAsync<T>(HttpMethod method, string path, CancellationToken ct)
    {
        AdminResult result = await admin.SendJsonAsync(method, path, null, ct);
        if (result is not AdminJson j) return Fail<T>(result);
        try
        {
            T? value = JsonSerializer.Deserialize<T>(j.Body, Json);
            if (value is not null) return new FriendsReply<T>(value, null, false);
        }
        catch (JsonException) { /* falls through */ }
        return Unreadable<T>();
    }

    private static FriendsReply<T> Unreadable<T>() => new(default, "The host sent a response the GUI could not read.", false);

    /// <summary>Turns every answer that is not a 2xx body into a reply: toolset-off is a state, the rest a message.</summary>
    private static FriendsReply<T> Fail<T>(AdminResult result) => result switch
    {
        AdminConflict { Problem.Code: "toolset-off" } => new FriendsReply<T>(default, null, true),
        AdminConflict k => new FriendsReply<T>(default, GenericToolsetPageViewModel.Describe(k.Problem), false),
        AdminProblem p => new FriendsReply<T>(default, GenericToolsetPageViewModel.Describe(p.Problem), false),
        AdminTokenUnavailable t => new FriendsReply<T>(default, t.Message, false),
        AdminUnauthorized => new FriendsReply<T>(default, "The host refused the admin token.", false),
        AdminUnreachable r => new FriendsReply<T>(default, $"Can't reach Tool_Box: {r.Reason}", false),
        _ => new FriendsReply<T>(default, "Unexpected answer from Tool_Box.", false),
    };
}
