using System.Globalization;

namespace ToolBox.Paint;

/// <summary>What a stroke draws. Everything on the canvas is a stroke; the kind says how P-E renders its points.</summary>
public enum StrokeKind { Path, Rect, Ellipse, Gradient }

/// <summary>A point in logical canvas units (x 0 to 1000, y 0 to the canvas height), never pixels.</summary>
[System.ComponentModel.Description("A point in logical canvas units (x 0 to 1000, y 0 to the canvas height).")]
public sealed record PaintPoint(
    [property: System.ComponentModel.Description("X, 0 (left) to 1000 (right).")] double X,
    [property: System.ComponentModel.Description("Y, 0 (top) to the canvas height (call canvas_info).")] double Y);

/// <summary>
/// One entry of the stroke list, the source of truth for the painting (pixels are always rendered from it).
/// Points mean: path = the polyline; rect and ellipse = two opposite corners of the (bounding) box;
/// gradient = axis start and end, optionally followed by two corners of the rect it fills.
/// </summary>
public sealed record Stroke(
    StrokeKind Kind, string Color, double Opacity, double Width, string Brush,
    IReadOnlyList<PaintPoint> Points, string? Color2 = null, string? Shape = null);

/// <summary>A consistent copy of the whole canvas, safe to serialise or render outside the lock.</summary>
public sealed record PaintSnapshot(
    int Width, int Height, string Background, IReadOnlyList<Stroke> Strokes, long Revision);

/// <summary>Outcome of a canvas operation. Tools turn it into one line of text; tests assert on the fields.</summary>
public sealed record PaintResult(bool Succeeded, string Message, int Index = -1, int StrokeCount = 0)
{
    public static PaintResult Ok(string message, int index, int count) => new(true, message, index, count);
    public static PaintResult Rejected(string reason) => new(false, "refused: " + reason);
}

/// <summary>Hex colours only (#RRGGBB or #RRGGBBAA). Named colours are a wide, ambiguous surface for no gain.</summary>
public static class PaintColor
{
    public static bool TryNormalize(string? value, out string normalized)
    {
        normalized = "";
        if (value is null || (value.Length != 7 && value.Length != 9) || value[0] != '#') return false;
        if (!uint.TryParse(value.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out _)) return false;
        normalized = value.ToUpperInvariant();
        return true;
    }
}
