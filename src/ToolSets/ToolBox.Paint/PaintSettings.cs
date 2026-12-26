using System.Text.Json;
using ToolBox.Core;

namespace ToolBox.Paint;

/// <summary>
/// Paint's limits (ADR-033). Every setting has a default, a minimum, and a CEILING compiled into this file:
/// a setting may lower a limit or raise it up to the ceiling, so a typo cannot remove the guard that stops a
/// looping agent growing a canvas without bound. A missing key means "default" (ADR-032).
/// </summary>
public sealed record PaintSettings(
    int CanvasWidth, int CanvasHeight, int MaxStrokes, int MaxPointsPerStroke, int MaxImagePixels, int? ViewerPort = null)
{
    /// <summary>One setting: its JSON key and its allowed range.</summary>
    public sealed record Spec(string Key, int Default, int Min, int Ceiling);

    public static readonly Spec Width = new("canvasWidth", 1024, 64, 4096);
    public static readonly Spec Height = new("canvasHeight", 1024, 64, 4096);
    public static readonly Spec Strokes = new("maxStrokes", 10_000, 1, 100_000);
    public static readonly Spec Points = new("maxPointsPerStroke", 2_000, 2, 20_000);
    /// <summary>Caps what view_canvas returns (P-E).</summary>
    public static readonly Spec ImagePixels = new("maxImagePixels", 1_048_576, 4_096, 16_777_216);

    /// <summary>
    /// The live viewer's port (P-F). Optional: unset means "use Ports:PaintViewer:Port". Applies the next time Paint is
    /// switched off and on, because a listener binds once. Default documents the port table's value but is not applied (null means unset). The Host also checks it
    /// against the MCP, admin and Voxel viewer ports, which this toolset cannot see.
    /// </summary>
    public static readonly Spec ViewerPortSpec = new("viewerPort", 8096, 1024, 65_535);

    public static readonly IReadOnlyList<Spec> All = [Width, Height, Strokes, Points, ImagePixels, ViewerPortSpec];

    public static PaintSettings Defaults { get; } = new(
        Width.Default, Height.Default, Strokes.Default, Points.Default, ImagePixels.Default);

    /// <summary>
    /// The catalog entry's <c>ValidateSettings</c>: used on PUT (reject) and on load (drop the bad keys).
    /// Unknown keys, non-integers and out-of-range values are errors. Pure and cheap (ADR-032).
    /// </summary>
    public static IReadOnlyList<SettingsError> Validate(IReadOnlyDictionary<string, JsonElement> settings)
    {
        var errors = new List<SettingsError>();
        foreach (var (key, value) in settings)
        {
            var spec = All.FirstOrDefault(s => s.Key == key);
            if (spec is null) errors.Add(new(key, "unknown setting"));
            else if (!TryInt(value, out int n) || n < spec.Min || n > spec.Ceiling)
                errors.Add(new(key, $"must be a whole number from {spec.Min} to {spec.Ceiling}"));
        }
        return errors;
    }

    /// <summary>
    /// Settings as the toolset uses them: per value, a missing or non-integer value is the default and a number
    /// outside the range is clamped to it. Never throws, so a bad stored value cannot break a tool call.
    /// </summary>
    public static PaintSettings From(IReadOnlyDictionary<string, JsonElement> settings)
    {
        int Pick(Spec s) =>
            settings.TryGetValue(s.Key, out var v) && TryInt(v, out int n) ? Math.Clamp(n, s.Min, s.Ceiling) : s.Default;
        return new(Pick(Width), Pick(Height), Pick(Strokes), Pick(Points), Pick(ImagePixels),
            settings.TryGetValue(ViewerPortSpec.Key, out var vp) && TryInt(vp, out int port) && port >= ViewerPortSpec.Min && port <= ViewerPortSpec.Ceiling ? port : null);
    }

    private static bool TryInt(JsonElement v, out int n)
    {
        n = 0;
        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out n);
    }
}
