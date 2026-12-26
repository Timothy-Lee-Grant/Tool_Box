using System.Text.Json;
using System.Text.Json.Serialization;

namespace ToolBox.Paint.Live;

/// <summary>
/// The Paint live viewer's wire format (ADR-041): JSON text frames, strokes and never pixels.
/// <c>reset</c> says "forget everything, the canvas is now this size"; <c>strokes</c> appends strokes at
/// <c>fromIndex</c>. A joining browser, undo, new_canvas and a disk load all send reset then strokes, so the
/// browser has exactly one append path. Pure functions, no I/O, so the rules are testable without a socket.
/// </summary>
public static class PaintWire
{
    /// <summary>At most this many strokes per message ...</summary>
    public const int MaxStrokesPerMessage = 1000;
    /// <summary>... and about this many points, so one message of long paths stays well under a megabyte.</summary>
    public const int MaxPointsPerMessage = 50_000;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record WireStroke(
        string Kind, string Color, double Opacity, double Width, double[][] Points, string? Color2, string? Shape);

    private sealed record ResetMessage(string Type, int Width, int Height, string Background, long Revision);

    private sealed record StrokesMessage(string Type, int FromIndex, long Revision, IReadOnlyList<WireStroke> Strokes);

    public static string Reset(PaintSnapshot s) =>
        JsonSerializer.Serialize(new ResetMessage("reset", s.Width, s.Height, s.Background, s.Revision), Options);

    /// <summary>One <c>strokes</c> message for <c>all[from..to)</c>.</summary>
    public static string Strokes(IReadOnlyList<Stroke> all, int from, int to, long revision) =>
        JsonSerializer.Serialize(
            new StrokesMessage("strokes", from, revision, [.. Enumerable.Range(from, to - from).Select(i => ToWire(all[i]))]),
            Options);

    /// <summary>Splits <c>[from, count)</c> into message-sized ranges (never empty ranges, never a stroke split).</summary>
    public static IEnumerable<(int From, int To)> Chunks(IReadOnlyList<Stroke> all, int from)
    {
        int start = from;
        while (start < all.Count)
        {
            int end = start, points = 0;
            while (end < all.Count && end - start < MaxStrokesPerMessage && (end == start || points + all[end].Points.Count <= MaxPointsPerMessage))
                points += all[end++].Points.Count;
            yield return (start, end);
            start = end;
        }
    }

    /// <summary>
    /// True when <paramref name="current"/> is <paramref name="previous"/> plus zero or more new strokes on the same
    /// canvas: same size and background, and every earlier stroke is the same (immutable) instance. Anything else
    /// (undo, new_canvas, a disk load) needs a reset.
    /// </summary>
    public static bool IsAppendOnly(PaintSnapshot previous, PaintSnapshot current)
    {
        if (current.Width != previous.Width || current.Height != previous.Height || current.Background != previous.Background) return false;
        if (current.Strokes.Count < previous.Strokes.Count) return false;
        for (int i = 0; i < previous.Strokes.Count; i++)
            if (!ReferenceEquals(previous.Strokes[i], current.Strokes[i])) return false;
        return true;
    }

    private static WireStroke ToWire(Stroke s) => new(
        s.Kind.ToString().ToLowerInvariant(), s.Color, s.Opacity, s.Width,
        [.. s.Points.Select(p => new[] { p.X, p.Y })], s.Color2, s.Shape);
}
