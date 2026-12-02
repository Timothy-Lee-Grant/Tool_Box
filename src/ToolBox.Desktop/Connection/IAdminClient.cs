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

    /// <summary>202 → <see cref="AdminAccepted"/>; the host exits shortly after.</summary>
    Task<AdminResult> ShutdownAsync(CancellationToken ct = default);

    /// <summary>204 → <see cref="AdminNoContent"/>. The old token dies at once; the next call re-reads the file.</summary>
    Task<AdminResult> RotateTokenAsync(CancellationToken ct = default);
}
