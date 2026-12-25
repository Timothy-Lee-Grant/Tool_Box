using SkiaSharp;

namespace ToolBox.Paint.Tests;

/// <summary>
/// Pixel checks at interior points only, ±2 per channel, never edges or hashes: anti-aliasing differs per OS (ADR-031).
/// Rendered at 200 px wide, so one logical unit is 0.2 px.
/// </summary>
public class PaintRendererTests
{
    private const int Px = 200;

    private static Stroke Path(string color, double w, double opacity, params (double X, double Y)[] pts) =>
        new(StrokeKind.Path, color, opacity, w, "round", [.. pts.Select(p => new PaintPoint(p.X, p.Y))]);

    private static Stroke Shape(StrokeKind k, string color, double x1, double y1, double x2, double y2, double opacity = 1) =>
        new(k, color, opacity, 0, "round", [new(x1, y1), new(x2, y2)]);

    private static Stroke Grad(string shape, string c1, string c2, (double X, double Y) a, (double X, double Y) b, double opacity = 1,
        (double, double, double, double)? rect = null)
    {
        List<PaintPoint> pts = [new(a.X, a.Y), new(b.X, b.Y)];
        if (rect is var (x1, y1, x2, y2)) { pts.Add(new(x1, y1)); pts.Add(new(x2, y2)); }
        return new(StrokeKind.Gradient, c1, opacity, 0, "round", pts, c2, shape);
    }

    private static SKBitmap Draw(string background, params Stroke[] strokes)
    {
        var snap = new PaintSnapshot(1000, 1000, background, strokes, 1);
        var r = PaintRenderer.Render(snap, Px, Px, DateTimeOffset.MaxValue, CancellationToken.None);
        Assert.True(r.Succeeded);
        return SKBitmap.Decode(r.Bytes!);
    }

    /// <summary>Colour at a LOGICAL point.</summary>
    private static void AssertAt(SKBitmap b, double x, double y, string hex, int tol = 2)
    {
        var want = PaintRenderer.ParseColor(hex);
        var got = b.GetPixel((int)(x * Px / 1000), (int)(y * Px / 1000));
        Assert.True(Math.Abs(got.Red - want.Red) <= tol && Math.Abs(got.Green - want.Green) <= tol && Math.Abs(got.Blue - want.Blue) <= tol,
            $"at ({x},{y}) wanted {hex}, got #{got.Red:X2}{got.Green:X2}{got.Blue:X2}");
    }

    [Fact]
    public void Background_shows_through_and_a_rect_fills_its_interior()
    {
        using var b = Draw("#FFFFFF", Shape(StrokeKind.Rect, "#FF0000", 200, 200, 600, 600));
        AssertAt(b, 400, 400, "#FF0000");
        AssertAt(b, 50, 50, "#FFFFFF");
        AssertAt(b, 800, 800, "#FFFFFF");
    }

    [Fact]
    public void An_ellipse_fills_its_centre_but_not_the_box_corner()
    {
        using var b = Draw("#FFFFFF", Shape(StrokeKind.Ellipse, "#0000FF", 200, 200, 800, 800));
        AssertAt(b, 500, 500, "#0000FF");
        AssertAt(b, 230, 230, "#FFFFFF");
    }

    [Fact]
    public void A_path_is_as_wide_as_its_brush_and_a_one_point_stroke_is_a_dab()
    {
        using var b = Draw("#FFFFFF",
            Path("#00FF00", 100, 1, (100, 500), (900, 500)),
            Path("#FF0000", 100, 1, (500, 200), (500, 200)));
        AssertAt(b, 300, 500, "#00FF00");
        AssertAt(b, 300, 530, "#00FF00");
        AssertAt(b, 300, 600, "#FFFFFF");
        AssertAt(b, 500, 200, "#FF0000");
        AssertAt(b, 500, 100, "#FFFFFF");
    }

    [Fact]
    public void A_stroke_off_the_canvas_clips_at_the_edge()
    {
        using var b = Draw("#FFFFFF", Shape(StrokeKind.Rect, "#FF0000", -500, -500, 300, 300),
            Path("#0000FF", 80, 1, (-400, 900), (400, 900)));
        AssertAt(b, 100, 100, "#FF0000");
        AssertAt(b, 400, 400, "#FFFFFF");
        AssertAt(b, 100, 900, "#0000FF");
    }

    [Fact]
    public void Strokes_composite_in_drawing_order_with_opacity()
    {
        using var redThenBlue = Draw("#FFFFFF", Shape(StrokeKind.Rect, "#FF0000", 0, 0, 1000, 1000),
            Shape(StrokeKind.Rect, "#0000FF", 0, 0, 1000, 1000, 0.5));
        using var blueThenRed = Draw("#FFFFFF", Shape(StrokeKind.Rect, "#0000FF", 0, 0, 1000, 1000, 0.5),
            Shape(StrokeKind.Rect, "#FF0000", 0, 0, 1000, 1000));
        AssertAt(redThenBlue, 500, 500, "#800080"); // 50 % blue over solid red
        AssertAt(blueThenRed, 500, 500, "#FF0000"); // solid red covers it
    }

    [Fact]
    public void A_colour_with_its_own_alpha_is_multiplied_by_opacity()
    {
        using var b = Draw("#FFFFFF", Shape(StrokeKind.Rect, "#00000080", 0, 0, 1000, 1000, 0.5)); // 0.5 * 0.5 = 25 % black
        AssertAt(b, 500, 500, "#BFBFBF", tol: 3);
    }

    [Fact]
    public void Linear_gradient_runs_from_point_one_to_point_two_and_clamps_beyond()
    {
        using var b = Draw("#FFFFFF", Grad("linear", "#000000", "#FFFFFF", (200, 500), (800, 500)));
        AssertAt(b, 100, 500, "#000000");   // before point 1: clamped to colour
        AssertAt(b, 205, 500, "#000000", tol: 4);
        AssertAt(b, 500, 500, "#808080", tol: 3); // midpoint
        AssertAt(b, 795, 300, "#FFFFFF", tol: 4);
        AssertAt(b, 950, 500, "#FFFFFF");   // beyond point 2: clamped to color2
    }

    [Fact]
    public void Radial_gradient_centre_is_point_one_and_the_radius_is_the_distance_to_point_two()
    {
        // Point 2 sits up-and-right of the centre; only its DISTANCE (300) matters, not its direction.
        using var b = Draw("#FFFFFF", Grad("radial", "#000000", "#FF0000", (500, 500), (500 + 180, 500 + 240)));
        AssertAt(b, 500, 500, "#000000", tol: 3);
        AssertAt(b, 650, 500, "#800000", tol: 4);  // half the radius
        AssertAt(b, 500, 350, "#800000", tol: 4);  // the same distance in another direction
        AssertAt(b, 500 + 300, 500, "#FF0000", tol: 5); // at the radius
        AssertAt(b, 50, 50, "#FF0000");            // outside: clamped to color2
    }

    [Fact]
    public void A_zero_length_axis_or_radius_is_solid_color2()
    {
        using var lin = Draw("#FFFFFF", Grad("linear", "#000000", "#00FF00", (500, 500), (500, 500)));
        using var rad = Draw("#FFFFFF", Grad("radial", "#000000", "#00FF00", (500, 500), (500, 500)));
        AssertAt(lin, 500, 500, "#00FF00");
        AssertAt(rad, 100, 100, "#00FF00");
    }

    [Fact]
    public void A_gradient_with_a_rect_fills_only_the_rect_and_opacity_multiplies_both_stops()
    {
        using var b = Draw("#FFFFFF",
            Grad("linear", "#000000", "#000000", (0, 0), (1000, 0), 0.5, (200, 200, 600, 600)));
        AssertAt(b, 400, 400, "#808080", tol: 3);
        AssertAt(b, 800, 800, "#FFFFFF");
    }

    [Fact]
    public void A_background_with_alpha_is_parsed_with_alpha_last()
    {
        var c = PaintRenderer.ParseColor("#11223344");
        Assert.Equal((0x11, 0x22, 0x33, 0x44), (c.Red, c.Green, c.Blue, c.Alpha));
    }

    [Fact]
    public void A_passed_deadline_is_a_timeout_failure_with_the_stroke_count_and_no_image()
    {
        var snap = new PaintSnapshot(1000, 1000, "#FFFFFF", [Shape(StrokeKind.Rect, "#FF0000", 0, 0, 10, 10), Shape(StrokeKind.Rect, "#FF0000", 0, 0, 10, 10)], 1);
        var r = PaintRenderer.Render(snap, 64, 64, DateTimeOffset.MinValue, CancellationToken.None);
        Assert.False(r.Succeeded);
        Assert.Equal(ToolBox.Core.RenderFailureKind.Timeout, r.FailureKind);
        Assert.Contains("0 of 2 strokes", r.Reason);
    }

    [Fact]
    public void A_cancelled_token_is_a_cancelled_failure()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var snap = new PaintSnapshot(1000, 1000, "#FFFFFF", [Shape(StrokeKind.Rect, "#FF0000", 0, 0, 10, 10)], 1);
        var r = PaintRenderer.Render(snap, 64, 64, DateTimeOffset.MaxValue, cts.Token);
        Assert.Equal(ToolBox.Core.RenderFailureKind.Cancelled, r.FailureKind);
    }
}
