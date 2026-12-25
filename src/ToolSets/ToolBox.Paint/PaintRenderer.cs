using System.Globalization;
using SkiaSharp;
using ToolBox.Core;

namespace ToolBox.Paint;

/// <summary>
/// Strokes to PNG (ADR-031, ADR-040). Works only on an immutable <see cref="PaintSnapshot"/>, so it takes no lock.
/// It draws at the output size directly (the Skia canvas is scaled from logical units), checks the deadline and the
/// token between strokes, and on a timeout returns a failure, never a half-drawn picture.
/// <para>
/// Gradients: <b>linear</b> is the colour at point 1 running to <c>color2</c> at point 2, clamped beyond both ends
/// (a zero-length axis is solid <c>color2</c>). <b>Radial</b>: point 1 is the centre, the distance from point 1 to
/// point 2 is the radius, <c>color</c> at the centre to <c>color2</c> at the radius, <c>color2</c> outside (the angle of
/// point 2 does not matter; radius 0 is solid <c>color2</c>). Points 3 and 4, if present, are the rect it fills,
/// otherwise the whole canvas. Opacity multiplies both stops.
/// </para>
/// </summary>
public static class PaintRenderer
{
    /// <summary>Parses #RRGGBB or #RRGGBBAA (alpha LAST, unlike Skia's own parser, which wants alpha first).</summary>
    public static SKColor ParseColor(string hex)
    {
        uint v = uint.Parse(hex.AsSpan(1), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return hex.Length == 9
            ? new SKColor((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v)
            : new SKColor((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    private static SKColor WithOpacity(SKColor c, double opacity) =>
        c.WithAlpha((byte)Math.Round(c.Alpha * Math.Clamp(opacity, 0, 1)));

    public static RenderResult Render(
        PaintSnapshot snap, int pixelWidth, int pixelHeight, DateTimeOffset deadline, CancellationToken ct,
        TimeProvider? time = null)
    {
        time ??= TimeProvider.System;
        using var bitmap = new SKBitmap(pixelWidth, pixelHeight);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(ParseColor(snap.Background));
            canvas.Scale((float)pixelWidth / snap.Width, (float)pixelHeight / snap.Height);

            for (int i = 0; i < snap.Strokes.Count; i++)
            {
                if (ct.IsCancellationRequested)
                    return RenderResult.Failure(RenderFailureKind.Cancelled, $"cancelled after {i} of {snap.Strokes.Count} strokes");
                if (time.GetUtcNow() >= deadline)
                    return RenderResult.Failure(RenderFailureKind.Timeout, $"drew {i} of {snap.Strokes.Count} strokes before the deadline");
                DrawStroke(canvas, snap, snap.Strokes[i]);
            }
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return RenderResult.Success(data.ToArray());
    }

    private static void DrawStroke(SKCanvas canvas, PaintSnapshot snap, Stroke s)
    {
        var color = WithOpacity(ParseColor(s.Color), s.Opacity);
        var pts = s.Points;
        using var paint = new SKPaint { IsAntialias = true, Color = color, BlendMode = SKBlendMode.SrcOver };

        switch (s.Kind)
        {
            case StrokeKind.Path:
                if (pts.All(p => p.X == pts[0].X && p.Y == pts[0].Y))
                {
                    // A dab: a dot of the brush width, however Skia treats zero-length lines.
                    canvas.DrawCircle((float)pts[0].X, (float)pts[0].Y, (float)(s.Width / 2), paint);
                    break;
                }
                paint.Style = SKPaintStyle.Stroke;
                paint.StrokeWidth = (float)s.Width;
                paint.StrokeCap = SKStrokeCap.Round;
                paint.StrokeJoin = SKStrokeJoin.Round;
                using (var builder = new SKPathBuilder())
                {
                    builder.MoveTo((float)pts[0].X, (float)pts[0].Y);
                    for (int i = 1; i < pts.Count; i++) builder.LineTo((float)pts[i].X, (float)pts[i].Y);
                    using var path = builder.Detach();
                    canvas.DrawPath(path, paint);
                }
                break;
            case StrokeKind.Rect:
                canvas.DrawRect(Box(pts[0], pts[1]), paint);
                break;
            case StrokeKind.Ellipse:
                canvas.DrawOval(Box(pts[0], pts[1]), paint);
                break;
            case StrokeKind.Gradient:
                DrawGradient(canvas, snap, s, color, paint);
                break;
        }
    }

    private static SKRect Box(PaintPoint a, PaintPoint b) =>
        new((float)Math.Min(a.X, b.X), (float)Math.Min(a.Y, b.Y), (float)Math.Max(a.X, b.X), (float)Math.Max(a.Y, b.Y));

    private static void DrawGradient(SKCanvas canvas, PaintSnapshot snap, Stroke s, SKColor c1, SKPaint paint)
    {
        var c2 = WithOpacity(ParseColor(s.Color2 ?? s.Color), s.Opacity);
        var a = new SKPoint((float)s.Points[0].X, (float)s.Points[0].Y);
        var b = new SKPoint((float)s.Points[1].X, (float)s.Points[1].Y);
        var fill = s.Points.Count >= 4 ? Box(s.Points[2], s.Points[3]) : new SKRect(0, 0, snap.Width, snap.Height);

        float dist = SKPoint.Distance(a, b);
        if (dist <= 0f)
        {
            paint.Color = c2; // degenerate axis or radius: everything is "beyond" the end
        }
        else
        {
            SKColor[] colors = [c1, c2];
            paint.Color = SKColors.Black; // a shader's output is multiplied by the paint alpha; opacity is already in the stops
            paint.Shader = s.Shape == "radial"
                ? SKShader.CreateRadialGradient(a, dist, colors, null, SKShaderTileMode.Clamp)
                : SKShader.CreateLinearGradient(a, b, colors, null, SKShaderTileMode.Clamp);
        }

        canvas.DrawRect(fill, paint);
        paint.Shader?.Dispose();
    }
}
