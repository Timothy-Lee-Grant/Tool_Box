using System.Text.Json;
using SkiaSharp;
using ToolBox.Core;
using ToolBox.Core.Toolsets;

namespace ToolBox.Paint.Tests;

public class PaintViewerTests
{
    private sealed class Source(Dictionary<string, JsonElement>? values = null) : IToolsetSettingsSource
    {
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) => values ?? [];
    }

    private static JsonElement Num(int n) => JsonDocument.Parse(n.ToString()).RootElement;

    private sealed class Rig
    {
        public required PaintCanvas Canvas { get; init; }
        public required PaintViewer Viewer { get; init; }
        public int Renders;
        public List<(int W, int H)> Sizes = [];
    }

    private static (Rig Rig, PaintViewer Viewer) Build(Dictionary<string, JsonElement>? settings = null, Func<int, int, RenderResult?>? fake = null, TimeProvider? time = null)
    {
        var limits = new PaintLimits(new Source(settings));
        var canvas = new PaintCanvas(limits);
        var rig = new Rig { Canvas = canvas, Viewer = null! };
        var viewer = new PaintViewer(canvas, limits, time, (snap, w, h, dl, ct) =>
        {
            Interlocked.Increment(ref rig.Renders);
            lock (rig.Sizes) rig.Sizes.Add((w, h));
            return fake?.Invoke(w, h) ?? PaintRenderer.Render(snap, w, h, dl, ct);
        });
        return (rig, viewer);
    }

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public async Task Default_is_512_and_the_text_has_size_revision_strokes_background_and_colours()
    {
        var (rig, v) = Build();
        rig.Canvas.AddStroke(StrokeKind.Rect, [new(0, 0), new(1000, 500)], "#FF0000");
        var r = await v.ViewAsync(PaintViewer.DefaultSide, default);
        Assert.NotNull(r.Png);
        Assert.Equal(PngSignature, r.Png!.Take(8).ToArray());
        using var bmp = SKBitmap.Decode(r.Png);
        Assert.Equal((512, 512), (bmp.Width, bmp.Height));
        Assert.Contains("canvas 1000x1000 logical, image 512x512 px", r.Text);
        Assert.Contains("revision 1, 1 strokes", r.Text);
        Assert.Contains("background #FFFFFF", r.Text);
        Assert.Contains("about #FF0000 (50%)", r.Text);
        Assert.Contains("about #FFFFFF (50%)", r.Text);
        Assert.DoesNotContain("note:", r.Text);
    }

    [Fact]
    public async Task The_empty_canvas_is_one_colour()
    {
        var (_, v) = Build();
        var r = await v.ViewAsync(64, default);
        Assert.Contains("colours: about #FFFFFF (100%).", r.Text);
        Assert.Contains("0 strokes", r.Text);
    }

    [Theory]
    [InlineData(4000, 1024, "asked 4000, rendered 1024")]
    [InlineData(1, 16, "asked 1, rendered 16")]
    public async Task Out_of_range_max_size_is_clamped_and_the_text_says_so(int asked, int rendered, string note)
    {
        var (_, v) = Build();
        var r = await v.ViewAsync(asked, default);
        using var bmp = SKBitmap.Decode(r.Png!);
        Assert.Equal(rendered, Math.Max(bmp.Width, bmp.Height));
        Assert.Contains(note, r.Text);
    }

    [Fact]
    public async Task A_lowered_maxImagePixels_wins_over_the_1024_cap()
    {
        var (_, v) = Build(new() { ["maxImagePixels"] = Num(10_000) });
        var r = await v.ViewAsync(1024, default);
        using var bmp = SKBitmap.Decode(r.Png!);
        Assert.Equal((100, 100), (bmp.Width, bmp.Height));
        Assert.Contains("asked 1024, rendered 100", r.Text);
    }

    [Fact]
    public async Task The_aspect_ratio_is_kept_for_a_wide_canvas()
    {
        var (_, v) = Build(new() { ["canvasWidth"] = Num(4096), ["canvasHeight"] = Num(64) });
        var r = await v.ViewAsync(1024, default);
        using var bmp = SKBitmap.Decode(r.Png!);
        Assert.Equal((1024, 16), (bmp.Width, bmp.Height));
    }

    [Fact]
    public async Task An_oversized_render_is_downscaled_and_retried_then_the_text_says_so()
    {
        var (rig, v) = Build(fake: (w, h) => w > 400 ? RenderResult.Success(new byte[ImageBounds.MaxEncodedBytes + 1]) : null);
        var r = await v.ViewAsync(512, default);
        Assert.NotNull(r.Png);
        Assert.Equal([(512, 512), (358, 358)], rig.Sizes);
        Assert.Contains("image 358x358 px", r.Text);
        Assert.Contains("downscaled from 512x512", r.Text);
    }

    [Fact]
    public async Task Still_over_the_cap_after_the_retries_is_text_only_with_the_reason()
    {
        var (rig, v) = Build(fake: (_, _) => RenderResult.Success(new byte[ImageBounds.MaxEncodedBytes + 1]));
        var r = await v.ViewAsync(512, default);
        Assert.Null(r.Png);
        Assert.Contains("no image:", r.Text);
        Assert.Contains("byte limit", r.Text);
        Assert.Equal(ImageBounds.MaxRetries + 1, rig.Renders);
        Assert.StartsWith("canvas 1000x1000 logical", r.Text);
    }

    [Fact]
    public async Task A_timeout_is_text_only_names_the_stroke_count_and_is_not_cached()
    {
        bool slow = true;
        var (rig, v) = Build(fake: (_, _) => slow ? RenderResult.Failure(RenderFailureKind.Timeout, "drew 1 of 2 strokes before the deadline") : null);
        rig.Canvas.AddStroke(StrokeKind.Rect, [new(0, 0), new(10, 10)], "#FF0000");
        rig.Canvas.AddStroke(StrokeKind.Rect, [new(0, 0), new(10, 10)], "#FF0000");

        var first = await v.ViewAsync(64, default);
        Assert.Null(first.Png);
        Assert.Contains("rendering took longer than 10 s at 2 strokes", first.Text);
        Assert.Contains("undo or new_canvas, or lower maxStrokes", first.Text);

        slow = false;
        var second = await v.ViewAsync(64, default);
        Assert.NotNull(second.Png);
        Assert.Equal(2, rig.Renders);
    }

    [Fact]
    public async Task A_renderer_error_is_text_only_and_not_retried()
    {
        var (rig, v) = Build(fake: (_, _) => RenderResult.Failure(RenderFailureKind.Error, "boom"));
        var r = await v.ViewAsync(64, default);
        Assert.Null(r.Png);
        Assert.Contains("rendering failed: boom", r.Text);
        Assert.Equal(1, rig.Renders);
    }

    [Fact]
    public async Task A_cancelled_token_is_text_only()
    {
        var (_, v) = Build();
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var r = await v.ViewAsync(64, cts.Token);
        Assert.Null(r.Png);
        Assert.Contains("cancelled", r.Text);
    }

    [Fact]
    public async Task Waiting_for_the_render_gate_honours_the_token()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var (_, v) = Build(fake: (_, _) => { entered.Set(); release.Wait(TimeSpan.FromSeconds(30)); return null; });

        var first = v.ViewAsync(64, default);
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        var second = await v.ViewAsync(64, cts.Token);
        Assert.Null(second.Png);
        Assert.Contains("cancelled while waiting", second.Text);

        release.Set();
        Assert.NotNull((await first).Png);
    }

    [Fact]
    public async Task The_same_revision_and_size_is_a_cache_hit_and_any_change_is_a_miss()
    {
        var (rig, v) = Build();
        await v.ViewAsync(128, default);
        await v.ViewAsync(128, default);
        Assert.Equal(1, rig.Renders);

        await v.ViewAsync(129, default); // size change
        Assert.Equal(2, rig.Renders);

        await v.ViewAsync(129, default);
        rig.Canvas.AddStroke(StrokeKind.Rect, [new(0, 0), new(10, 10)], "#FF0000"); // stroke
        await v.ViewAsync(129, default);
        Assert.Equal(3, rig.Renders);

        rig.Canvas.Undo(1);
        await v.ViewAsync(129, default);
        Assert.Equal(4, rig.Renders);

        rig.Canvas.Reset(null);
        await v.ViewAsync(129, default);
        Assert.Equal(5, rig.Renders);

        rig.Canvas.Restore(1000, "#000000", []);
        var restored = await v.ViewAsync(129, default);
        Assert.Equal(6, rig.Renders);
        Assert.Contains("about #000000", restored.Text);
    }

    [Fact]
    public async Task A_big_request_that_was_downscaled_still_hits_the_cache_under_the_requested_size()
    {
        var (rig, v) = Build(fake: (w, _) => w > 400 ? RenderResult.Success(new byte[ImageBounds.MaxEncodedBytes + 1]) : null);
        var a = await v.ViewAsync(512, default);
        var b = await v.ViewAsync(512, default);
        Assert.Equal(2, rig.Renders); // first call: 512 then 358; the second call: no render at all
        Assert.Equal(a.Png, b.Png);
        Assert.Contains("downscaled", b.Text);
    }

    [Fact]
    public async Task The_revision_in_the_text_moves_with_each_stroke()
    {
        var (rig, v) = Build();
        var a = await v.ViewAsync(32, default);
        rig.Canvas.AddStroke(StrokeKind.Path, [new(1, 1)], "#000000");
        var b = await v.ViewAsync(32, default);
        Assert.Contains("revision 0, 0 strokes", a.Text);
        Assert.Contains("revision 1, 1 strokes", b.Text);
    }
}
