using System.Text.Json;
using ToolBox.Core.Toolsets;

namespace ToolBox.Paint.Tests;

public class PaintCanvasTests
{
    private sealed class FakeSource : IToolsetSettingsSource
    {
        public Dictionary<string, JsonElement> Paint { get; set; } = [];
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) =>
            toolsetId == "paint" ? Paint : new Dictionary<string, JsonElement>();
    }

    private static Dictionary<string, JsonElement> Settings(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private static (PaintCanvas Canvas, FakeSource Source) Make(string? json = null)
    {
        var source = new FakeSource { Paint = json is null ? [] : Settings(json) };
        return (new PaintCanvas(new PaintLimits(source)), source);
    }

    private static PaintResult Line(PaintCanvas c, double x = 1) =>
        c.AddStroke(StrokeKind.Path, [new(0, 0), new(x, 5)], "#112233");

    [Fact]
    public void Points_slightly_outside_the_canvas_are_accepted_but_far_ones_refused()
    {
        var (c, _) = Make();
        Assert.True(c.AddStroke(StrokeKind.Path, [new(-500, -500), new(1500, 1500)], "#112233").Succeeded);
        Assert.False(c.AddStroke(StrokeKind.Path, [new(-501, 0), new(10, 10)], "#112233").Succeeded);
        Assert.False(c.AddStroke(StrokeKind.Path, [new(0, 0), new(1501, 10)], "#112233").Succeeded);
    }

    [Fact]
    public void A_single_point_is_stored_as_a_dab()
    {
        var (c, _) = Make();
        Assert.True(c.AddStroke(StrokeKind.Path, [new(10, 20)], "#112233", 1, 9).Succeeded);
        var stroke = Assert.Single(c.Snapshot().Strokes);
        Assert.Equal(9, stroke.Width);
        Assert.Equal(2, stroke.Points.Count);
        Assert.Equal(stroke.Points[0], stroke.Points[1]);
        Assert.False(c.AddStroke(StrokeKind.Path, [], "#112233").Succeeded);
    }

    [Fact]
    public void Logical_height_follows_the_settings_aspect_ratio()
    {
        Assert.Equal(1000, Make().Canvas.Snapshot().Height);
        Assert.Equal(562, Make("""{"canvasWidth":1920,"canvasHeight":1080}""").Canvas.Snapshot().Height);
    }

    [Fact]
    public void Every_kind_is_one_stroke_and_bumps_the_revision()
    {
        var (c, _) = Make();
        long rev = c.Revision;
        Assert.True(Line(c).Succeeded);
        Assert.True(c.AddStroke(StrokeKind.Rect, [new(0, 0), new(5, 5)], "#000000").Succeeded);
        Assert.True(c.AddStroke(StrokeKind.Ellipse, [new(0, 0), new(5, 5)], "#000000").Succeeded);
        Assert.True(c.AddStroke(StrokeKind.Gradient, [new(0, 0), new(5, 5)], "#000000", color2: "#ffffff").Succeeded);
        Assert.True(c.AddStroke(StrokeKind.Gradient, [new(0, 0), new(5, 5), new(1, 1), new(9, 9)], "#000000", color2: "#ffffff", shape: "radial").Succeeded);
        Assert.Equal(5, c.Snapshot().Strokes.Count);
        Assert.Equal(rev + 5, c.Revision);
    }

    [Fact]
    public void Success_text_reports_index_and_counts()
    {
        var (c, _) = Make();
        Line(c);
        var r = Line(c);
        Assert.Equal(1, r.Index);
        Assert.Equal(2, r.StrokeCount);
        Assert.Equal("stroke 1 added (path, 2 points). 2/10000 strokes.", r.Message);
    }

    [Theory]
    [InlineData("reddish")]
    [InlineData("#12345")]
    [InlineData("#GG0000")]
    [InlineData("")]
    public void A_bad_colour_is_refused_with_advice(string color)
    {
        var (c, _) = Make();
        var r = c.AddStroke(StrokeKind.Path, [new(0, 0), new(1, 1)], color);
        Assert.False(r.Succeeded);
        Assert.Contains("#RRGGBB", r.Message);
        Assert.Empty(c.Snapshot().Strokes);
    }

    [Fact]
    public void Colours_are_normalised_to_upper_case()
    {
        var (c, _) = Make();
        c.AddStroke(StrokeKind.Path, [new(0, 0), new(1, 1)], "#aabbccdd");
        Assert.Equal("#AABBCCDD", c.Snapshot().Strokes[0].Color);
    }

    [Fact]
    public void Opacity_and_width_are_range_checked()
    {
        var (c, _) = Make();
        Assert.Contains("opacity", c.AddStroke(StrokeKind.Path, [new(0, 0), new(1, 1)], "#000000", opacity: 1.5).Message);
        Assert.Contains("width", c.AddStroke(StrokeKind.Path, [new(0, 0), new(1, 1)], "#000000", width: 0.1).Message);
        Assert.Contains("width", c.AddStroke(StrokeKind.Path, [new(0, 0), new(1, 1)], "#000000", width: 500).Message);
    }

    [Fact]
    public void Coordinate_errors_are_reported_together_and_capped_at_five()
    {
        var (c, _) = Make();
        var pts = Enumerable.Range(0, 9).Select(i => new PaintPoint(1600 + i, 0)).ToList();
        var r = c.AddStroke(StrokeKind.Path, pts, "#000000");
        Assert.False(r.Succeeded);
        Assert.Contains("point 1 (x=1600", r.Message);
        Assert.Contains("point 5 ", r.Message);
        Assert.DoesNotContain("point 6 ", r.Message);
    }

    [Fact]
    public void A_non_finite_coordinate_is_refused()
    {
        var (c, _) = Make();
        Assert.False(c.AddStroke(StrokeKind.Rect, [new(double.NaN, 0), new(1, 1)], "#000000").Succeeded);
    }

    [Fact]
    public void Y_is_checked_against_the_canvas_height()
    {
        var (c, _) = Make("""{"canvasWidth":1920,"canvasHeight":1080}""");
        Assert.True(c.AddStroke(StrokeKind.Rect, [new(0, 0), new(10, 843)], "#000000").Succeeded);
        Assert.False(c.AddStroke(StrokeKind.Rect, [new(0, 0), new(10, 844)], "#000000").Succeeded);
    }

    [Fact]
    public void Too_many_points_is_refused_with_advice()
    {
        var (c, _) = Make("""{"maxPointsPerStroke":3}""");
        var r = c.AddStroke(StrokeKind.Path, [new(0, 0), new(1, 1), new(2, 2), new(3, 3)], "#000000");
        Assert.False(r.Succeeded);
        Assert.Contains("4 points, the limit is 3", r.Message);
        Assert.Contains("Split", r.Message);
    }

    [Fact]
    public void Wrong_point_counts_per_kind_are_refused()
    {
        var (c, _) = Make();
        Assert.False(c.AddStroke(StrokeKind.Path, [], "#000000").Succeeded);
        Assert.False(c.AddStroke(StrokeKind.Rect, [new(0, 0)], "#000000").Succeeded);
        Assert.False(c.AddStroke(StrokeKind.Gradient, [new(0, 0), new(1, 1), new(2, 2)], "#000000", color2: "#FFFFFF").Succeeded);
        Assert.False(c.AddStroke(StrokeKind.Gradient, [new(0, 0), new(1, 1)], "#000000").Succeeded);
        Assert.False(c.AddStroke(StrokeKind.Gradient, [new(0, 0), new(1, 1)], "#000000", color2: "#FFFFFF", shape: "conic").Succeeded);
    }

    [Fact]
    public void A_full_canvas_refuses_the_next_stroke()
    {
        var (c, _) = Make("""{"maxStrokes":2}""");
        Line(c); Line(c);
        var r = Line(c);
        Assert.False(r.Succeeded);
        Assert.Contains("canvas is full (2 of 2", r.Message);
        Assert.Equal(2, c.Snapshot().Strokes.Count);
    }

    [Fact]
    public void A_lowered_limit_refuses_without_trimming_and_undo_gets_back_under()
    {
        var (c, source) = Make();
        for (int i = 0; i < 5; i++) Line(c);
        source.Paint = Settings("""{"maxStrokes":2}""");

        var r = Line(c);
        Assert.False(r.Succeeded);
        Assert.Contains("canvas holds 5 strokes, over the limit of 2; nothing was removed", r.Message);
        Assert.Equal(5, c.Snapshot().Strokes.Count);

        Assert.True(c.Undo(4).Succeeded);
        Assert.True(Line(c).Succeeded);
    }

    [Fact]
    public void Undo_removes_the_last_n_and_keeps_state_consistent()
    {
        var (c, _) = Make();
        for (int i = 1; i <= 5; i++) Line(c, i);
        long rev = c.Revision;

        var r = c.Undo(2);
        Assert.Equal("removed 2, 3 left.", r.Message);
        Assert.Equal(3, r.StrokeCount);
        var strokes = c.Snapshot().Strokes;
        Assert.Equal(3, strokes.Count);
        Assert.Equal(3, strokes[^1].Points[1].X);
        Assert.Equal(rev + 1, c.Revision);
        Assert.Equal(3, Line(c).Index);
    }

    [Fact]
    public void Undo_clamps_refuses_non_positive_and_is_a_no_op_when_empty()
    {
        var (c, _) = Make();
        Line(c);
        Assert.Equal("removed 1, 0 left.", c.Undo(99).Message);

        long rev = c.Revision;
        var empty = c.Undo(1);
        Assert.True(empty.Succeeded);
        Assert.Contains("empty", empty.Message);
        Assert.Equal(rev, c.Revision);

        Assert.False(c.Undo(0).Succeeded);
        Assert.False(c.Undo(-3).Succeeded);
    }

    [Fact]
    public void New_canvas_clears_sets_background_and_takes_the_current_aspect_ratio()
    {
        var (c, source) = Make();
        Line(c);
        source.Paint = Settings("""{"canvasWidth":1920,"canvasHeight":1080}""");

        Assert.True(c.Reset("#000000").Succeeded);
        var snap = c.Snapshot();
        Assert.Empty(snap.Strokes);
        Assert.Equal("#000000", snap.Background);
        Assert.Equal(562, snap.Height);
        Assert.False(c.Reset("blue").Succeeded);
        Assert.Equal("#000000", c.Snapshot().Background);
    }

    [Fact]
    public void A_snapshot_is_a_copy_later_writes_do_not_change()
    {
        var (c, _) = Make();
        Line(c);
        var snap = c.Snapshot();
        Line(c);
        Assert.Single(snap.Strokes);
    }

    [Fact]
    public async Task Concurrent_adds_never_exceed_the_limit_or_lose_strokes()
    {
        var (c, _) = Make("""{"maxStrokes":100}""");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 50; i++) Line(c);
        })));
        Assert.Equal(100, c.Snapshot().Strokes.Count);
        Assert.Equal(100, c.Revision);
    }
}
