// THROWAWAY spike code (issue #163). Not part of the product; never merged.
using System.Numerics;
using SkiaSharp;

namespace ToolBox.Spike.RenderLib;

public static class SkiaProbes
{
    private static SKBitmap NewBitmap(int size)
    {
        var bmp = new SKBitmap(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var c = new SKCanvas(bmp);
        c.Clear(SKColors.White);
        return bmp;
    }

    private static byte[] Png(SKBitmap bmp)
    {
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static SKPaint RoundPaint(float width, SKColor color) => new()
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round,
        StrokeWidth = width, Color = color,
    };

    private static SKPath Poly(Vector2[] pts)
    {
        using var b = new SKPathBuilder();
        b.MoveTo(pts[0].X, pts[0].Y);
        for (int i = 1; i < pts.Length; i++) b.LineTo(pts[i].X, pts[i].Y);
        return b.Detach();
    }

    public static string Version() => $"SkiaSharp {typeof(SKBitmap).Assembly.GetName().Version}";

    public static byte[] Load()
    {
        using var bmp = NewBitmap(8);
        return Png(bmp);
    }

    public static byte[] A_CrossingStrokes()
    {
        using var bmp = NewBitmap(Geo.ProbeSize);
        using var c = new SKCanvas(bmp);
        (Vector2[] Pts, SKColor Col)[] strokes =
        [
            (Geo.CrossingStrokeA(), new SKColor(220, 40, 40, 128)),
            (Geo.CrossingStrokeB(), new SKColor(40, 80, 220, 128)),
            (Geo.CrossingStrokeC(), new SKColor(40, 180, 60, 128)),
        ];
        foreach (var (pts, col) in strokes)
        {
            using var paint = RoundPaint(44, col);
            using var path = Poly(pts);
            c.DrawPath(path, paint);
        }
        return Png(bmp);
    }

    public static byte[] B_BlendModes()
    {
        using var bmp = NewBitmap(Geo.ProbeSize);
        using var c = new SKCanvas(bmp);
        SKColor[] bands = [new(230, 80, 60), new(80, 190, 90), new(70, 110, 220), new(240, 200, 60)];
        for (int i = 0; i < bands.Length; i++)
        {
            using var fill = new SKPaint { Color = bands[i], Style = SKPaintStyle.Fill };
            c.DrawRect(i * 100, 0, 100, Geo.ProbeSize, fill);
        }
        SKBlendMode[] modes = [SKBlendMode.Multiply, SKBlendMode.Overlay, SKBlendMode.Screen];
        for (int i = 0; i < modes.Length; i++)
        {
            using var paint = RoundPaint(60, new SKColor(150, 100, 200, 255));
            paint.BlendMode = modes[i];
            float y = 70 + i * 130;
            c.DrawLine(40, y, 360, y, paint);
        }
        return Png(bmp);
    }

    public static byte[] C_TextureStamping()
    {
        const int s = 32;
        float[] alpha = Geo.BrushTipAlpha(s);
        using var tip = new SKBitmap(new SKImageInfo(s, s, SKColorType.Rgba8888, SKAlphaType.Premul));
        var span = tip.GetPixelSpan();
        for (int i = 0; i < alpha.Length; i++)
        {
            float a = alpha[i];
            span[i * 4 + 0] = (byte)(20 * a);
            span[i * 4 + 1] = (byte)(40 * a);
            span[i * 4 + 2] = (byte)(120 * a);
            span[i * 4 + 3] = (byte)(255 * a);
        }
        using var bmp = NewBitmap(Geo.ProbeSize);
        using var c = new SKCanvas(bmp);
        using var img = SKImage.FromBitmap(tip);
        using var paint = new SKPaint { IsAntialias = true };
        foreach (var (pos, angle) in Geo.StampPath(5f, 2f))
        {
            c.Save();
            c.Translate(pos.X, pos.Y);
            c.RotateDegrees(angle);
            c.DrawImage(img, -s / 2f, -s / 2f, new SKSamplingOptions(SKFilterMode.Linear), paint);
            c.Restore();
        }
        return Png(bmp);
    }

    public static byte[] D_SoftStroke()
    {
        using var bmp = NewBitmap(Geo.ProbeSize);
        using var c = new SKCanvas(bmp);
        using var paint = RoundPaint(30, new SKColor(190, 30, 60, 255));
        paint.MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, 8f);
        using var path = Poly(Geo.CrossingStrokeA());
        c.DrawPath(path, paint);
        return Png(bmp);
    }

    public static byte[] E_CustomBlendSkSl()
    {
        const string sksl = """
            uniform shader a;
            uniform shader b;
            half4 main(float2 p) {
                half4 x = a.eval(p);
                half4 y = b.eval(p);
                return half4(sqrt(x.rgb * y.rgb), 1);
            }
            """;
        using var effect = SKRuntimeEffect.CreateShader(sksl, out string errors)
            ?? throw new InvalidOperationException("SkSL compile failed: " + errors);
        float n = Geo.ProbeSize;
        using var ga = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(n, 0),
            [new SKColor(26, 51, 255), new SKColor(51, 230, 51)], SKShaderTileMode.Clamp);
        using var gb = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, n),
            [new SKColor(255, 230, 26), new SKColor(230, 26, 77)], SKShaderTileMode.Clamp);
        var children = new SKRuntimeEffectChildren(effect) { ["a"] = ga, ["b"] = gb };
        using var shader = effect.ToShader(new SKRuntimeEffectUniforms(effect), children);
        using var bmp = NewBitmap(Geo.ProbeSize);
        using var c = new SKCanvas(bmp);
        using var paint = new SKPaint { Shader = shader };
        c.DrawRect(0, 0, n, n, paint);
        return Png(bmp);
    }

    public static (byte[] Png, string Detail) F_RawPixels()
    {
        using var bmp = NewBitmap(Geo.ProbeSize);
        var span = bmp.GetPixelSpan();
        int w = bmp.Width;
        for (int y = 0; y < bmp.Height; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                span[i] = (byte)(x * 255 / w); span[i + 1] = (byte)(y * 255 / w); span[i + 2] = 128; span[i + 3] = 255;
            }
        // Draw through the API, then read the raw buffer back: both views see the same memory.
        using (var c = new SKCanvas(bmp))
        using (var paint = new SKPaint { Color = new SKColor(255, 0, 0, 255), IsAntialias = false })
            c.DrawRect(100, 100, 50, 50, paint);
        var px = bmp.GetPixel(120, 120);
        bool ok = px.Red == 255 && px.Green == 0 && px.Blue == 0;
        var raw = bmp.GetPixelSpan();
        int j = (120 * w + 120) * 4;
        bool rawOk = raw[j] == 255 && raw[j + 1] == 0;
        return (Png(bmp), $"write+draw+readback api={ok} raw={rawOk}");
    }

    public static (byte[] Png, double RenderMs, double EncodeMs) Bench(Stroke[] strokes)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var bmp = NewBitmap(Geo.BenchSize);
        using (var c = new SKCanvas(bmp))
            foreach (var s in strokes)
            {
                using var paint = RoundPaint(s.Width, new SKColor(s.R, s.G, s.B, 128));
                using var path = Poly(s.Points);
                c.DrawPath(path, paint);
            }
        double render = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        byte[] png = Png(bmp);
        return (png, render, sw.Elapsed.TotalMilliseconds);
    }
}
