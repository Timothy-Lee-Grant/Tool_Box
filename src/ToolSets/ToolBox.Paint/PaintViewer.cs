using System.Globalization;
using System.Text;
using SkiaSharp;
using ToolBox.Core;

namespace ToolBox.Paint;

/// <summary>What <c>view_canvas</c> sends: always the text, and the PNG unless there was a reason not to (ADR-040).</summary>
public sealed record ViewResult(string Text, byte[]? Png);

/// <summary>
/// The policy behind <c>view_canvas</c> (ADR-040): clamp the size, render outside any lock on a pool thread, serialise
/// renders, keep one cached result, and fall back to text when the picture cannot be made in time or under the byte cap.
/// </summary>
public sealed class PaintViewer
{
    public const int DefaultSide = 512;
    public const int MaxSide = 1024;
    public static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    public delegate RenderResult RenderFunc(PaintSnapshot snapshot, int width, int height, DateTimeOffset deadline, CancellationToken ct);

    private sealed record CacheEntry((long Revision, int Width, int Height) Key, byte[] Png, int Width, int Height, string Colours);

    private readonly PaintCanvas _canvas;
    private readonly PaintLimits _limits;
    private readonly TimeProvider _time;
    private readonly RenderFunc _render;
    private readonly SemaphoreSlim _renderGate = new(1, 1);
    private readonly object _cacheLock = new();
    private CacheEntry? _cache;

    public PaintViewer(PaintCanvas canvas, PaintLimits limits, TimeProvider? time = null, RenderFunc? render = null)
    {
        _canvas = canvas;
        _limits = limits;
        _time = time ?? TimeProvider.System;
        var t = _time;
        _render = render ?? ((snap, w, h, dl, ct) => PaintRenderer.Render(snap, w, h, dl, ct, t));
    }

    /// <summary>The largest longest side view_canvas will render for these settings and this canvas height.</summary>
    public static int Ceiling(int canvasHeight, PaintSettings s) =>
        ImageBounds.Fit(PaintCanvas.LogicalWidth, canvasHeight, MaxSide, MaxSide, s.MaxImagePixels).LongSide;

    public async Task<ViewResult> ViewAsync(int maxSize, CancellationToken ct)
    {
        var snap = _canvas.Snapshot();
        var fit = ImageBounds.Fit(snap.Width, snap.Height, maxSize, MaxSide, _limits.Current.MaxImagePixels);
        var key = (snap.Revision, fit.Width, fit.Height);

        if (TryCache(key) is { } hit) return Build(snap, fit, hit);

        var deadline = _time.GetUtcNow() + Deadline;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Deadline);
        try
        {
            await _renderGate.WaitAsync(cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return Fail(snap, fit, ct.IsCancellationRequested
                ? "the request was cancelled while waiting for another render"
                : $"another render held the renderer for over {Deadline.TotalSeconds:0} s");
        }

        try
        {
            if (TryCache(key) is { } again) return Build(snap, fit, again);

            var bound = await Task.Run(
                () => ImageBounds.Bound(fit.Width, fit.Height, deadline, (w, h, dl, t) => _render(snap, w, h, dl, t), cts.Token, time: _time),
                CancellationToken.None).ConfigureAwait(false);

            switch (bound.Outcome)
            {
                case BoundOutcome.Image:
                    var entry = new CacheEntry(key, bound.Bytes!, bound.Width, bound.Height, DominantColours(bound.Bytes!));
                    lock (_cacheLock) _cache = entry;
                    return Build(snap, fit, entry);
                case BoundOutcome.TooLarge:
                    return Fail(snap, fit, $"{bound.Reason}. Draw fewer or simpler strokes, or ask for a smaller max_size");
                default:
                    return Fail(snap, fit, bound.FailureKind switch
                    {
                        RenderFailureKind.Timeout =>
                            $"rendering took longer than {Deadline.TotalSeconds:0} s at {snap.Strokes.Count} strokes ({bound.Reason}); call undo or new_canvas, or lower maxStrokes",
                        RenderFailureKind.Cancelled => "the request was cancelled before the render finished",
                        _ => $"rendering failed: {bound.Reason}",
                    });
            }
        }
        finally
        {
            _renderGate.Release();
        }
    }

    private CacheEntry? TryCache((long, int, int) key)
    {
        lock (_cacheLock) return _cache is { } c && c.Key.Equals(key) ? c : null;
    }

    private static string Header(PaintSnapshot snap, int w, int h)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"canvas {snap.Width}x{snap.Height} logical");
        if (w > 0) sb.Append(CultureInfo.InvariantCulture, $", image {w}x{h} px");
        sb.Append(CultureInfo.InvariantCulture, $".\nrevision {snap.Revision}, {snap.Strokes.Count} strokes.\nbackground {snap.Background}.");
        return sb.ToString();
    }

    private static string ClampNote(FitResult fit) =>
        fit.Clamped ? $"\nnote: asked {fit.AskedLongSide}, rendered {fit.LongSide} (limit {ImageBounds.MinLongSide} to {fit.Ceiling})." : "";

    private static ViewResult Build(PaintSnapshot snap, FitResult fit, CacheEntry e)
    {
        var text = Header(snap, e.Width, e.Height) + "\ncolours: " + e.Colours + "." + ClampNote(fit);
        if (e.Width != fit.Width || e.Height != fit.Height)
            text += $"\nnote: downscaled from {fit.Width}x{fit.Height} to stay under the {ImageBounds.MaxEncodedBytes / 1024 / 1024} MB image limit.";
        return new ViewResult(OutputLimiter.Limit(text), e.Png);
    }

    private static ViewResult Fail(PaintSnapshot snap, FitResult fit, string reason) =>
        new(OutputLimiter.Limit(Header(snap, 0, 0) + "\nno image: " + reason + "." + ClampNote(fit)), null);

    /// <summary>
    /// 2 bits per channel = 64 buckets, so anti-aliasing and the OS never change a bucket. Reports the mean colour of
    /// each of the top 3 to 5 buckets above 2 % of the pixels, sampled from the rendered (composited) picture.
    /// </summary>
    internal static string DominantColours(byte[] png)
    {
        using var bmp = SKBitmap.Decode(png);
        if (bmp is null) return "unknown";
        var count = new long[64];
        var sum = new long[64, 3];
        foreach (var p in bmp.Pixels)
        {
            int b = ((p.Red >> 6) << 4) | ((p.Green >> 6) << 2) | (p.Blue >> 6);
            count[b]++;
            sum[b, 0] += p.Red; sum[b, 1] += p.Green; sum[b, 2] += p.Blue;
        }
        long total = Math.Max(1, (long)bmp.Width * bmp.Height);
        var top = Enumerable.Range(0, 64).Where(i => count[i] > 0).OrderByDescending(i => count[i]).Take(5)
            .Where((i, rank) => rank == 0 || count[i] * 100.0 / total >= 2).ToList();
        return string.Join(", ", top.Select(i =>
            string.Create(CultureInfo.InvariantCulture,
                $"about #{sum[i, 0] / count[i]:X2}{sum[i, 1] / count[i]:X2}{sum[i, 2] / count[i]:X2} ({Math.Round(count[i] * 100.0 / total):0}%)")));
    }
}
