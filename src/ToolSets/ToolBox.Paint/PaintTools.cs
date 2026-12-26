using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ToolBox.Core;

namespace ToolBox.Paint;

/// <summary>
/// Paint's tools. Every write adds exactly one stroke (or resets/undoes) and returns one short line; only view_canvas returns an
/// image. Bad input comes back as "refused: ..." text the agent can act on, not an exception.
/// </summary>
[McpServerToolType]
public sealed class PaintTools(PaintCanvas canvas, PaintViewer viewer, ToolBox.Paint.Live.PaintLiveViewer? live = null)
{
    private const string Coords = "Coordinates are logical units: x 0 to 1000, y 0 to the canvas height (call canvas_info). Points may lie up to half the canvas size outside it (x -500 to 1500); drawing is clipped at the edge.";

    private static string Say(PaintResult r) => OutputLimiter.Limit(r.Message);

    [McpServerTool(Name = "canvas_info")]
    [Description("Report the canvas size in logical units, background, revision, stroke count, limits and the image size view_canvas will give. Call this first.")]
    public string CanvasInfo() =>
        OutputLimiter.Limit(canvas.Describe() + (live?.Url is { } url ? $" Live viewer: {url}" : ""));

    [McpServerTool(Name = "new_canvas")]
    [Description("Start over: removes every stroke and sets the background. Size comes from settings, not from here.")]
    public string NewCanvas(
        [Description("Background colour as #RRGGBB or #RRGGBBAA. Default #FFFFFF.")] string? background = null)
        => Say(canvas.Reset(background));

    [McpServerTool(Name = "stroke")]
    [Description("Draw a round-brush polyline through the points. One call is one stroke. " + Coords)]
    public string Stroke(
        [Description("The path, 1 or more points in order. One point paints a dab of the brush width.")] PaintPoint[] points,
        [Description("Colour as #RRGGBB or #RRGGBBAA.")] string color,
        [Description("Brush width in logical units, 0.5 to 200. Default 4.")] double width = 4,
        [Description("Opacity 0 (clear) to 1 (solid). Default 1.")] double opacity = 1)
        => Say(canvas.AddStroke(StrokeKind.Path, points, color, opacity, width));

    [McpServerTool(Name = "fill_rect")]
    [Description("Fill a rectangle given two opposite corners. One call is one stroke. " + Coords)]
    public string FillRect(
        [Description("First corner X.")] double x1, [Description("First corner Y.")] double y1,
        [Description("Opposite corner X.")] double x2, [Description("Opposite corner Y.")] double y2,
        [Description("Colour as #RRGGBB or #RRGGBBAA.")] string color,
        [Description("Opacity 0 to 1. Default 1.")] double opacity = 1)
        => Say(canvas.AddStroke(StrokeKind.Rect, [new(x1, y1), new(x2, y2)], color, opacity));

    [McpServerTool(Name = "fill_ellipse")]
    [Description("Fill an ellipse that fits the box with the two given opposite corners. One call is one stroke. " + Coords)]
    public string FillEllipse(
        [Description("Bounding box corner X.")] double x1, [Description("Bounding box corner Y.")] double y1,
        [Description("Opposite corner X.")] double x2, [Description("Opposite corner Y.")] double y2,
        [Description("Colour as #RRGGBB or #RRGGBBAA.")] string color,
        [Description("Opacity 0 to 1. Default 1.")] double opacity = 1)
        => Say(canvas.AddStroke(StrokeKind.Ellipse, [new(x1, y1), new(x2, y2)], color, opacity));

    [McpServerTool(Name = "gradient")]
    [Description("Fill with a gradient from color to color2. Linear: color at point 1 to color2 at point 2, clamped beyond both ends. " +
                 "Radial: point 1 is the centre, the distance from point 1 to point 2 is the radius, color at the centre to color2 at the radius and beyond. " +
                 "Fills the whole canvas unless all four rect parameters are given. One call is one stroke. " + Coords)]
    public string Gradient(
        [Description("Axis start X (linear) or centre X (radial).")] double x1,
        [Description("Axis start Y (linear) or centre Y (radial).")] double y1,
        [Description("Axis end X (linear) or a point on the radius X (radial).")] double x2,
        [Description("Axis end Y (linear) or a point on the radius Y (radial).")] double y2,
        [Description("Start colour as #RRGGBB or #RRGGBBAA.")] string color,
        [Description("End colour as #RRGGBB or #RRGGBBAA.")] string color2,
        [Description("'linear' (default) or 'radial'.")] string shape = "linear",
        [Description("Opacity 0 to 1. Default 1.")] double opacity = 1,
        [Description("Optional fill rect corner X; give all four rect values or none.")] double? rectX1 = null,
        [Description("Optional fill rect corner Y.")] double? rectY1 = null,
        [Description("Optional fill rect opposite corner X.")] double? rectX2 = null,
        [Description("Optional fill rect opposite corner Y.")] double? rectY2 = null)
    {
        var points = new List<PaintPoint> { new(x1, y1), new(x2, y2) };
        int given = new[] { rectX1, rectY1, rectX2, rectY2 }.Count(v => v.HasValue);
        if (given is not (0 or 4))
            return Say(PaintResult.Rejected("give all four rect values (rectX1, rectY1, rectX2, rectY2) or none."));
        if (given == 4) { points.Add(new(rectX1!.Value, rectY1!.Value)); points.Add(new(rectX2!.Value, rectY2!.Value)); }
        return Say(canvas.AddStroke(StrokeKind.Gradient, points, color, opacity, 0, color2, shape));
    }

    [McpServerTool(Name = "view_canvas")]
    [Description("See the painting. Returns a text block (size, revision, stroke count, background, dominant colours) " +
                 "followed by a PNG image, rendered from the strokes in drawing order. The revision tells you whether your " +
                 "latest stroke is in the picture. Images cost tokens, so the default is small. If the image cannot be made " +
                 "in time or under 1 MB you get the text only, with the reason.")]
    public async Task<IEnumerable<ContentBlock>> ViewCanvas(
        [Description("Longest side of the image in pixels. Default 512; clamped to 16 up to 1024 (less if the maxImagePixels setting is lower), and the text says what was rendered. The aspect ratio is kept.")] int max_size = PaintViewer.DefaultSide,
        CancellationToken cancellationToken = default)
    {
        var result = await viewer.ViewAsync(max_size, cancellationToken).ConfigureAwait(false);
        List<ContentBlock> blocks = [new TextContentBlock { Text = result.Text }];
        if (result.Png is not null) blocks.Add(ImageContentBlock.FromBytes(result.Png, "image/png"));
        return blocks;
    }

    [McpServerTool(Name = "undo")]
    [Description("Remove the last N strokes (one stroke per write call). Works even when the canvas is over its limit.")]
    public string Undo([Description("How many strokes to remove. Default 1; more than exist removes them all.")] int count = 1)
        => Say(canvas.Undo(count));
}
