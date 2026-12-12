using System.Text.Json;
using ToolBox.Core;
using ToolBox.Core.Desired;

namespace ToolBox.Host;

/// <summary>What running a toolset's settings validator produced. Exactly one of the three shapes.</summary>
internal readonly record struct SettingsCheck(IReadOnlyList<SettingsError> Errors, string? ThrewType)
{
    public bool Threw => ThrewType is not null;
    public bool IsValid => !Threw && Errors.Count == 0;
}

/// <summary>
/// Runs a catalog entry's optional settings validator (ADR-032) and never lets it crash the host.
/// The same check backs the admin PUT (reject) and the roster load (drop the bad keys, keep the rest).
/// </summary>
internal static class SettingsChecks
{
    public static SettingsCheck Run(ToolsetCatalogEntry entry, IReadOnlyDictionary<string, JsonElement> settings)
    {
        if (entry.ValidateSettings is null) return new SettingsCheck([], null);
        try
        {
            return new SettingsCheck(entry.ValidateSettings(settings) ?? [], null);
        }
        catch (Exception ex)
        {
            // Keep only the type: a message could echo the stored values.
            return new SettingsCheck([], ex.GetType().Name);
        }
    }

    /// <summary>
    /// Load-time policy: per KEY, drop keys the validator objects to (or does not know) and keep the rest.
    /// A validator that throws, or still objects after the drop (a cross-key rule), means this toolset's whole
    /// stored settings are treated as invalid: an empty dictionary, i.e. defaults. The file is never rewritten.
    /// Warnings name keys and exception types only, never values.
    /// </summary>
    public static void SanitizeLoaded(
        DesiredState state, IReadOnlyDictionary<string, ToolsetCatalogEntry> entries,
        Action<string> warn, HashSet<string> alreadyWarned)
    {
        foreach (var (id, intent) in state.Toolsets)
        {
            if (intent.Settings is not { Count: > 0 } settings || !entries.TryGetValue(id, out var entry)) continue;
            if (entry.ValidateSettings is null) continue;

            SettingsCheck first = Run(entry, settings);
            if (first.IsValid) continue;

            string message;
            if (first.Threw)
            {
                intent.Settings = [];
                message = $"settings for toolset '{id}': the validator threw {first.ThrewType}; using defaults for the whole toolset.";
            }
            else
            {
                var bad = first.Errors.Select(e => e.Key).Where(k => k.Length > 0 && settings.ContainsKey(k))
                    .Distinct(StringComparer.Ordinal).ToList();
                var kept = settings.Where(kv => !bad.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
                SettingsCheck second = Run(entry, kept);
                if (second.IsValid)
                {
                    intent.Settings = kept;
                    message = $"settings for toolset '{id}': ignoring invalid or unknown keys ({string.Join(", ", bad)}); the other keys are kept.";
                }
                else
                {
                    intent.Settings = [];
                    message = $"settings for toolset '{id}' are invalid{(bad.Count > 0 ? $" (keys: {string.Join(", ", bad)})" : "")}; using defaults for the whole toolset.";
                }
            }

            // The roster refreshes on every reconcile; say each distinct problem once.
            if (alreadyWarned.Add(message)) warn(message);
        }
    }
}
