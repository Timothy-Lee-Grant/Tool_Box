using System.Globalization;

namespace ToolBox.Core;

/// <summary>Why a render attempt did not produce an image.</summary>
public enum RenderFailureKind
{
    /// <summary>The deadline passed.</summary>
    Timeout,

    /// <summary>The caller's cancellation token fired.</summary>
    Cancelled,

    /// <summary>Anything else went wrong.</summary>
    Error,
}

/// <summary>
/// What a render callback hands back: encoded image bytes, or a failure with a reason
/// the tool can show the agent (for example "drew 412 of 5000 strokes before the deadline").
/// </summary>
public sealed record RenderResult
{
    private RenderResult(byte[]? bytes, RenderFailureKind kind, string reason)
    {
        Bytes = bytes;
        FailureKind = kind;
        Reason = reason;
    }

    /// <summary>Encoded image bytes; null on failure.</summary>
    public byte[]? Bytes { get; }

    /// <summary>Meaningful only when <see cref="Succeeded"/> is false.</summary>
    public RenderFailureKind FailureKind { get; }

    /// <summary>Human-readable detail for a failure; empty on success.</summary>
    public string Reason { get; }

    /// <summary>True when <see cref="Bytes"/> holds an image.</summary>
    public bool Succeeded => Bytes is not null;

    /// <summary>A successful render.</summary>
    public static RenderResult Success(byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return new RenderResult(bytes, default, string.Empty);
    }

    /// <summary>A failed render.</summary>
    public static RenderResult Failure(RenderFailureKind kind, string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return new RenderResult(null, kind, reason);
    }
}

/// <summary>Output size chosen by <see cref="ImageBounds.Fit"/>.</summary>
/// <param name="Width">Pixel width, at least 1.</param>
/// <param name="Height">Pixel height, at least 1.</param>
/// <param name="AskedLongSide">The longest side the caller asked for.</param>
/// <param name="Ceiling">The largest longest side allowed (hard cap and pixel budget).</param>
public sealed record FitResult(int Width, int Height, int AskedLongSide, int Ceiling)
{
    /// <summary>The longest side actually given.</summary>
    public int LongSide => Math.Max(Width, Height);

    /// <summary>True when the request had to change to fit the limits.</summary>
    public bool Clamped => LongSide != AskedLongSide;
}

/// <summary>How <see cref="ImageBounds.Bound"/> ended.</summary>
public enum BoundOutcome
{
    /// <summary>An image within the byte cap.</summary>
    Image,

    /// <summary>Every attempt was over the byte cap.</summary>
    TooLarge,

    /// <summary>The renderer failed, timed out or was cancelled; passed through unchanged.</summary>
    Failed,
}

/// <summary>Result of <see cref="ImageBounds.Bound"/>.</summary>
public sealed record BoundResult
{
    private BoundResult() { }

    /// <summary>How it ended.</summary>
    public required BoundOutcome Outcome { get; init; }

    /// <summary>Encoded PNG (or other) bytes when <see cref="Outcome"/> is Image.</summary>
    public byte[]? Bytes { get; init; }

    /// <summary>Pixel width of the image, or of the last attempt.</summary>
    public int Width { get; init; }

    /// <summary>Pixel height of the image, or of the last attempt.</summary>
    public int Height { get; init; }

    /// <summary>Number of render attempts made.</summary>
    public int Attempts { get; init; }

    /// <summary>Failure kind when Outcome is Failed.</summary>
    public RenderFailureKind FailureKind { get; init; }

    /// <summary>Reason text for TooLarge or Failed.</summary>
    public string Reason { get; init; } = string.Empty;

    internal static BoundResult Image(byte[] bytes, int w, int h, int attempts) =>
        new() { Outcome = BoundOutcome.Image, Bytes = bytes, Width = w, Height = h, Attempts = attempts };

    internal static BoundResult TooLarge(string reason, int w, int h, int attempts) =>
        new() { Outcome = BoundOutcome.TooLarge, Reason = reason, Width = w, Height = h, Attempts = attempts };

    internal static BoundResult Failed(RenderFailureKind kind, string reason, int w, int h, int attempts) =>
        new() { Outcome = BoundOutcome.Failed, FailureKind = kind, Reason = reason, Width = w, Height = h, Attempts = attempts };
}

/// <summary>
/// The image version of <see cref="OutputLimiter"/>: no tool returns an unbounded image.
/// Pure maths and a retry loop; the actual drawing and encoding are a callback, so Core
/// never references a native image library (ADR-003).
/// </summary>
public static class ImageBounds
{
    /// <summary>Smallest longest side a caller may get.</summary>
    public const int MinLongSide = 16;

    /// <summary>Largest encoded image, in bytes, that may be sent (about 1.33 MB once base64-encoded).</summary>
    public const int MaxEncodedBytes = 1_048_576;

    /// <summary>How many times to shrink and retry after the first attempt.</summary>
    public const int MaxRetries = 3;

    /// <summary>Each retry multiplies both sides by this.</summary>
    public const double ShrinkFactor = 0.7;

    /// <summary>
    /// Chooses the output size for an image whose source has the aspect ratio
    /// <paramref name="srcWidth"/>:<paramref name="srcHeight"/>. The longest side is clamped to
    /// [<see cref="MinLongSide"/>, ceiling], where the ceiling is the smaller of
    /// <paramref name="hardMax"/> and the side that keeps width × height within
    /// <paramref name="maxPixels"/>. A lowered pixel budget therefore wins over the hard cap.
    /// The ratio is kept; neither side drops below 1.
    /// </summary>
    public static FitResult Fit(int srcWidth, int srcHeight, int requestedMax, int hardMax, long maxPixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcWidth);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(srcHeight);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(hardMax);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxPixels);

        int ceiling = Math.Min(hardMax, LongSideForPixels(srcWidth, srcHeight, maxPixels));
        ceiling = Math.Max(ceiling, 1);
        int floor = Math.Min(MinLongSide, ceiling);
        int longSide = Math.Clamp(requestedMax, floor, ceiling);
        var (w, h) = Dimensions(srcWidth, srcHeight, longSide);
        return new FitResult(w, h, requestedMax, ceiling);
    }

    /// <summary>
    /// Renders, checks the encoded size against <paramref name="maxBytes"/>, and if it is over,
    /// shrinks by <see cref="ShrinkFactor"/> and retries up to <see cref="MaxRetries"/> times.
    /// One <paramref name="deadline"/> covers every attempt: it is checked before each one and
    /// passed to the callback, so the whole call can never take retries × the per-render time.
    /// A callback failure (timeout, cancel, error, or a thrown exception) is returned unchanged
    /// and is never retried as "too large".
    /// </summary>
    public static BoundResult Bound(
        int width,
        int height,
        DateTimeOffset deadline,
        Func<int, int, DateTimeOffset, CancellationToken, RenderResult> render,
        CancellationToken ct,
        long maxBytes = MaxEncodedBytes,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(render);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        time ??= TimeProvider.System;

        int w = width, h = height, attempts = 0;
        long lastSize = 0;
        while (true)
        {
            if (ct.IsCancellationRequested)
            {
                return BoundResult.Failed(RenderFailureKind.Cancelled, "the request was cancelled", w, h, attempts);
            }

            if (time.GetUtcNow() >= deadline)
            {
                return BoundResult.Failed(RenderFailureKind.Timeout, "the deadline passed before rendering finished", w, h, attempts);
            }

            attempts++;
            RenderResult result;
            try
            {
                result = render(w, h, deadline, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return BoundResult.Failed(RenderFailureKind.Cancelled, "the request was cancelled", w, h, attempts);
            }
            catch (Exception ex)
            {
                return BoundResult.Failed(RenderFailureKind.Error, ex.Message, w, h, attempts);
            }

            if (!result.Succeeded)
            {
                return BoundResult.Failed(result.FailureKind, result.Reason, w, h, attempts);
            }

            byte[] bytes = result.Bytes!;
            if (bytes.LongLength <= maxBytes)
            {
                return BoundResult.Image(bytes, w, h, attempts);
            }

            lastSize = bytes.LongLength;
            int nextW = Math.Max(1, (int)(w * ShrinkFactor));
            int nextH = Math.Max(1, (int)(h * ShrinkFactor));
            bool noRoomLeft = (nextW == w && nextH == h) || attempts > MaxRetries;
            if (noRoomLeft)
            {
                string reason = string.Create(
                    CultureInfo.InvariantCulture,
                    $"the encoded image was {lastSize:N0} bytes at {w}x{h} px, over the {maxBytes:N0} byte limit, after {attempts} attempt(s)");
                return BoundResult.TooLarge(reason, w, h, attempts);
            }

            w = nextW;
            h = nextH;
        }
    }

    private static (int W, int H) Dimensions(int srcW, int srcH, int longSide)
    {
        if (srcW >= srcH)
        {
            int h = Math.Max(1, (int)Math.Round((double)longSide * srcH / srcW, MidpointRounding.AwayFromZero));
            return (longSide, h);
        }

        int w = Math.Max(1, (int)Math.Round((double)longSide * srcW / srcH, MidpointRounding.AwayFromZero));
        return (w, longSide);
    }

    // Largest long side whose derived width × height stays within maxPixels. Starts from the
    // closed-form estimate and then corrects by integer steps, so rounding never overshoots.
    private static int LongSideForPixels(int srcW, int srcH, long maxPixels)
    {
        double scale = Math.Sqrt((double)maxPixels / ((double)srcW * srcH));
        long estimate = (long)(scale * Math.Max(srcW, srcH));
        int side = (int)Math.Clamp(estimate, 1, int.MaxValue / 2);

        while (side > 1 && Pixels(srcW, srcH, side) > maxPixels)
        {
            side--;
        }

        while (side < int.MaxValue / 2 && Pixels(srcW, srcH, side + 1) <= maxPixels)
        {
            side++;
        }

        return side;
    }

    private static long Pixels(int srcW, int srcH, int longSide)
    {
        var (w, h) = Dimensions(srcW, srcH, longSide);
        return (long)w * h;
    }
}
