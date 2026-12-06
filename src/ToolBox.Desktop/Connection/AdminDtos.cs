using System.Text.Json;
using System.Text.Json.Serialization;

namespace ToolBox.Desktop.Connection;

// Desktop's own copies of the admin API shapes: ADR-026 forbids referencing Host, whose AdminToolsetView is internal.
// Nothing in the compiler keeps them in sync; the real-Host contract test is the guard. Unknown fields are ignored.

public sealed record AdminToolsetDto(
    [property: JsonRequired] string Id,
    [property: JsonRequired] string Name,
    string Description,
    bool Desired,
    bool Effective,
    string Actual,
    string? Reason,
    string? PinnedBy,
    Dictionary<string, JsonElement>? Settings);

public sealed record ToolsetsDto(Dictionary<string, AdminToolsetDto> Toolsets);

public sealed record DesiredStateDto(string Status, string? Path, string? Reason);

public sealed record StatusDto(
    string Status,
    string Version,
    string Uptime,
    Dictionary<string, string>? Components,
    DesiredStateDto? DesiredState,
    Dictionary<string, AdminToolsetDto> Toolsets);
