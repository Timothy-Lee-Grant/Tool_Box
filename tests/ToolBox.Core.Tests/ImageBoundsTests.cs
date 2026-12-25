using System.Reflection;
using ToolBox.Core;

namespace ToolBox.Core.Tests;

public class ImageBoundsTests
{
    private static readonly DateTimeOffset Far = DateTimeOffset.UtcNow.AddHours(1);

    private sealed class FakeTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // ---- Fit ----

    [Fact]
    public void Fit_KeepsAspectRatio()
    {
        var f = ImageBounds.Fit(1000, 600, 500, 1024, 1_048_576);
        Assert.Equal(500, f.Width);
        Assert.Equal(300, f.Height);
        Assert.False(f.Clamped);
    }

    [Fact]
    public void Fit_ExtremeRatio_KeepsOtherSideAtLeastOne()
    {
        var f = ImageBounds.Fit(4096, 64, 1024, 1024, 1_048_576);
        Assert.Equal(1024, f.Width);
        Assert.Equal(16, f.Height);

        var thin = ImageBounds.Fit(100_000, 1, 512, 1024, 1_048_576);
        Assert.Equal(512, thin.Width);
        Assert.Equal(1, thin.Height);
    }

    [Fact]
    public void Fit_TallCanvas_ScalesHeightAsLongSide()
    {
        var f = ImageBounds.Fit(500, 1000, 400, 1024, 1_048_576);
        Assert.Equal(200, f.Width);
        Assert.Equal(400, f.Height);
    }

    [Theory]
    [InlineData(4000, 1024)]
    [InlineData(1025, 1024)]
    [InlineData(1, 16)]
    [InlineData(0, 16)]
    [InlineData(-5, 16)]
    public void Fit_ClampsToFloorAndHardCap_AndSaysSo(int asked, int expectedLong)
    {
        var f = ImageBounds.Fit(1000, 1000, asked, 1024, 1_048_576);
        Assert.Equal(expectedLong, f.LongSide);
        Assert.Equal(asked, f.AskedLongSide);
        Assert.True(f.Clamped);
    }

    [Fact]
    public void Fit_PixelBudgetWinsOverHardCap()
    {
        var f = ImageBounds.Fit(1000, 1000, 1024, 1024, 250_000);
        Assert.Equal(500, f.Width);
        Assert.Equal(500, f.Height);
        Assert.Equal(500, f.Ceiling);
        Assert.True(f.Clamped);
        Assert.True((long)f.Width * f.Height <= 250_000);
    }

    [Fact]
    public void Fit_DefaultBudgetAgreesWithHardCap()
    {
        var f = ImageBounds.Fit(1000, 1000, 1024, 1024, 1_048_576);
        Assert.Equal(1024, f.Width);
        Assert.Equal(1024, f.Ceiling);
        Assert.False(f.Clamped);
    }

    [Fact]
    public void Fit_BudgetNeverExceeded_ForOddRatios()
    {
        for (int w = 1; w <= 40; w += 7)
        {
            for (int h = 1; h <= 40; h += 5)
            {
                var f = ImageBounds.Fit(w * 37, h * 53, 100_000, 100_000, 90_000);
                Assert.True((long)f.Width * f.Height <= 90_000);
                Assert.True(f.Width >= 1 && f.Height >= 1);
            }
        }
    }

    [Fact]
    public void Fit_OneByOne()
    {
        var f = ImageBounds.Fit(1, 1, 512, 1024, 1_048_576);
        Assert.Equal(512, f.Width);
        Assert.Equal(512, f.Height);
    }

    [Fact]
    public void Fit_TinyBudget_StillReturnsAtLeastOnePixel()
    {
        var f = ImageBounds.Fit(1000, 1000, 512, 1024, 1);
        Assert.Equal(1, f.Width);
        Assert.Equal(1, f.Height);
    }

    // ---- Bound ----

    private static RenderResult Bytes(int n) => RenderResult.Success(new byte[n]);

    [Fact]
    public void Bound_FirstTryFits()
    {
        int calls = 0;
        var r = ImageBounds.Bound(512, 300, Far, (w, h, _, _) => { calls++; return Bytes(100); }, CancellationToken.None);
        Assert.Equal(BoundOutcome.Image, r.Outcome);
        Assert.Equal(512, r.Width);
        Assert.Equal(300, r.Height);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Bound_ShrinksAndRetries_ThenSucceeds()
    {
        var sizes = new List<(int, int)>();
        var r = ImageBounds.Bound(
            1000,
            500,
            Far,
            (w, h, _, _) =>
            {
                sizes.Add((w, h));
                return Bytes(sizes.Count == 1 ? 2000 : 10);
            },
            CancellationToken.None,
            maxBytes: 1000);
        Assert.Equal(BoundOutcome.Image, r.Outcome);
        Assert.Equal(2, r.Attempts);
        Assert.Equal((700, 350), sizes[1]);
        Assert.Equal(700, r.Width);
    }

    [Fact]
    public void Bound_StillOver_AfterRetries_IsTooLarge()
    {
        int calls = 0;
        var r = ImageBounds.Bound(1000, 1000, Far, (_, _, _, _) => { calls++; return Bytes(5000); }, CancellationToken.None, maxBytes: 1000);
        Assert.Equal(BoundOutcome.TooLarge, r.Outcome);
        Assert.Equal(1 + ImageBounds.MaxRetries, calls);
        Assert.Contains("5,000", r.Reason);
        Assert.Null(r.Bytes);
    }

    [Fact]
    public void Bound_FailureIsPassedThroughUnchanged_AndNeverRetried()
    {
        int calls = 0;
        var r = ImageBounds.Bound(
            500,
            500,
            Far,
            (_, _, _, _) =>
            {
                calls++;
                return RenderResult.Failure(RenderFailureKind.Timeout, "drew 412 of 5000 strokes");
            },
            CancellationToken.None);
        Assert.Equal(BoundOutcome.Failed, r.Outcome);
        Assert.Equal(RenderFailureKind.Timeout, r.FailureKind);
        Assert.Equal("drew 412 of 5000 strokes", r.Reason);
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Bound_ThrowingCallback_IsAnErrorFailure()
    {
        var r = ImageBounds.Bound(500, 500, Far, (_, _, _, _) => throw new InvalidOperationException("boom"), CancellationToken.None);
        Assert.Equal(BoundOutcome.Failed, r.Outcome);
        Assert.Equal(RenderFailureKind.Error, r.FailureKind);
        Assert.Equal("boom", r.Reason);
    }

    [Fact]
    public void Bound_CancelledBeforeStart_DoesNotRender()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        int calls = 0;
        var r = ImageBounds.Bound(500, 500, Far, (_, _, _, _) => { calls++; return Bytes(1); }, cts.Token);
        Assert.Equal(RenderFailureKind.Cancelled, r.FailureKind);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Bound_CancelledDuringRender_IsCancelled()
    {
        using var cts = new CancellationTokenSource();
        var r = ImageBounds.Bound(
            500,
            500,
            Far,
            (_, _, _, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Bytes(1);
            },
            cts.Token);
        Assert.Equal(BoundOutcome.Failed, r.Outcome);
        Assert.Equal(RenderFailureKind.Cancelled, r.FailureKind);
    }

    [Fact]
    public void Bound_DeadlineAlreadyPassed_TimesOutWithoutRendering()
    {
        int calls = 0;
        var r = ImageBounds.Bound(500, 500, DateTimeOffset.UtcNow.AddSeconds(-1), (_, _, _, _) => { calls++; return Bytes(1); }, CancellationToken.None);
        Assert.Equal(RenderFailureKind.Timeout, r.FailureKind);
        Assert.Equal(0, calls);
    }

    [Fact]
    public void Bound_OneDeadlineCoversAllRetries()
    {
        var start = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var clock = new FakeTime(start);
        var deadline = start.AddSeconds(10);
        int calls = 0;
        var seen = new List<DateTimeOffset>();

        var r = ImageBounds.Bound(
            1000,
            1000,
            deadline,
            (_, _, d, _) =>
            {
                calls++;
                seen.Add(d);
                clock.Now = clock.Now.AddSeconds(6);
                return Bytes(5000);
            },
            CancellationToken.None,
            maxBytes: 1000,
            time: clock);

        Assert.Equal(2, calls);
        Assert.Equal(BoundOutcome.Failed, r.Outcome);
        Assert.Equal(RenderFailureKind.Timeout, r.FailureKind);
        Assert.All(seen, d => Assert.Equal(deadline, d));
    }

    // ---- Architecture ----

    [Fact]
    public void Core_HasNoNativeImageLibraryReference()
    {
        var refs = typeof(ImageBounds).Assembly.GetReferencedAssemblies().Select(a => a.Name);
        Assert.DoesNotContain(refs, n => n is not null && n.StartsWith("SkiaSharp", StringComparison.OrdinalIgnoreCase));
    }
}
