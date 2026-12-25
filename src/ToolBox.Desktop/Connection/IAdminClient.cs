using System.Text.Json;

namespace ToolBox.Desktop.Connection;

/// <summary>The admin API as the GUI uses it. An interface so view models can be tested with a fake.</summary>
public interface IAdminClient
{
    /// <summary><see cref="AdminOk{T}"/> of <see cref="StatusDto"/>.</summary>
    Task<AdminResult> GetStatusAsync(CancellationToken ct = default);

    /// <summary><see cref="AdminOk{T}"/> of <see cref="ToolsetsDto"/>.</summary>
    Task<AdminResult> GetToolsetsAsync(CancellationToken ct = default);

    /// <summary>202 → <see cref="AdminAccepted"/>; a pinned toolset → <see cref="AdminConflict"/>.</summary>
    Task<AdminResult> SetEnabledAsync(string toolsetId, bool enabled, CancellationToken ct = default);

    Task<AdminResult> SetSettingsAsync(string toolsetId, IReadOnlyDictionary<string, JsonElement> settings, CancellationToken ct = default);

    /// <summary>
    /// Sends <paramref name="json"/> as the request body without requiring a JSON object, so the server (the authority)
    /// can reject <c>[1]</c> or <c>"x"</c> with its own problem+json. Text that is not JSON at all is not sent: <see cref="AdminProblem"/>.
    /// </summary>
    Task<AdminResult> SetSettingsRawAsync(string toolsetId, string json, CancellationToken ct = default);

    /// <summary>202 → <see cref="AdminAccepted"/>; the host exits shortly after.</summary>
    Task<AdminResult> ShutdownAsync(CancellationToken ct = default);

    /// <summary>204 → <see cref="AdminNoContent"/>. The old token dies at once; the next call re-reads the file.</summary>
    Task<AdminResult> RotateTokenAsync(CancellationToken ct = default);

    /// <summary>
    /// The narrow door for AI Friends (ADR-039): sends <paramref name="method"/> to <paramref name="relativePath"/> under
    /// <c>/api/v1/</c> with an optional JSON body. Only paths accepted by <see cref="FriendsPath.IsAllowed"/> are sent;
    /// anything else returns an <see cref="AdminProblem"/> with status 0 and nothing leaves the process. Any 2xx →
    /// <see cref="AdminJson"/>; 409 → <see cref="AdminConflict"/>; every other status (404 included) → <see cref="AdminProblem"/>.
    /// </summary>
    Task<AdminResult> SendJsonAsync(HttpMethod method, string relativePath, JsonElement? body, CancellationToken ct = default);
}
