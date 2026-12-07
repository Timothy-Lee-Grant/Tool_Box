using System.Text.Json;

namespace ToolBox.Core.Toolsets;

/// <summary>
/// Lets a running toolset read its own settings (ADR-033). The Host implements it over the live roster, so a
/// settings change reaches the toolset on its next read with no restart. Core knows no toolset: it only moves
/// an opaque dictionary (ADR-003, ADR-017). Read per call, never cache the result for longer than one call.
/// </summary>
public interface IToolsetSettingsSource
{
    /// <summary>
    /// The stored settings for <paramref name="toolsetId"/> (case-insensitive), already stripped of keys the
    /// toolset's validator rejected (ADR-032). Empty when nothing is stored, which means "all defaults".
    /// </summary>
    IReadOnlyDictionary<string, JsonElement> Get(string toolsetId);
}
