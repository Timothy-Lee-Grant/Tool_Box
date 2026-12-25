using System.Text.Json;
using ToolBox.Desktop.Connection;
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

    /// <summary>Calls Ollama on every request (to flag pulled models): load on open and on Refresh, never on a timer.</summary>
    public Task<FriendsReply<ModelsDto>> ListModelsAsync(CancellationToken ct = default) => CallAsync<ModelsDto>(HttpMethod.Get, "friends/models", ct);

    private async Task<FriendsReply<T>> CallAsync<T>(HttpMethod method, string path, CancellationToken ct)
    {
        AdminResult result = await admin.SendJsonAsync(method, path, null, ct);
        switch (result)
        {
            case AdminJson j:
                try
                {
                    T? value = JsonSerializer.Deserialize<T>(j.Body, Json);
                    if (value is not null) return new FriendsReply<T>(value, null, false);
                }
                catch (JsonException) { /* falls through */ }
                return new FriendsReply<T>(default, "The host sent a response the GUI could not read.", false);
            case AdminConflict { Problem.Code: "toolset-off" }:
                return new FriendsReply<T>(default, null, true);
            case AdminConflict k:
                return new FriendsReply<T>(default, GenericToolsetPageViewModel.Describe(k.Problem), false);
            case AdminProblem p:
                return new FriendsReply<T>(default, GenericToolsetPageViewModel.Describe(p.Problem), false);
            case AdminTokenUnavailable t:
                return new FriendsReply<T>(default, t.Message, false);
            case AdminUnauthorized:
                return new FriendsReply<T>(default, "The host refused the admin token.", false);
            case AdminUnreachable r:
                return new FriendsReply<T>(default, $"Can't reach Tool_Box: {r.Reason}", false);
            default:
                return new FriendsReply<T>(default, "Unexpected answer from Tool_Box.", false);
        }
    }
}
