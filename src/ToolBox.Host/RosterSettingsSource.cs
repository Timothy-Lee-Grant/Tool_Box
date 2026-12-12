using System.Text.Json;
using ToolBox.Core.Toolsets;

namespace ToolBox.Host;

/// <summary>
/// <see cref="IToolsetSettingsSource"/> over the live roster (ADR-033). The reconciler refreshes the roster
/// on every reconcile, so this is as fresh as the last reconcile, usually within a second of a PUT or file edit.
/// </summary>
internal sealed class RosterSettingsSource(DesiredRosterSource roster) : IToolsetSettingsSource
{
    private static readonly IReadOnlyDictionary<string, JsonElement> None = new Dictionary<string, JsonElement>();

    public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) =>
        roster.Current.Settings.TryGetValue(toolsetId, out var settings) ? settings : None;
}
