// THROWAWAY spike code (issue #163). Not part of the product; never merged.
using System.Numerics;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
#pragma warning disable CS8981

namespace ToolBox.Spike.RenderLib;

public static class SharpProbes
{
    private static readonly Rgba32 WhitePx = new(255, 255, 255, 255);
    private static Color C(byte r, byte g, byte b, byte a = 255) => Color.FromPixel(new Rgba32(r, g, b, a));
    private static Image<Rgba32> NewImage(int size) => new(size, size, WhitePx);

    private static byte[] Png(Image img)
    {
        using var ms = new MemoryStream();
        img.SaveAsPng(ms);
        return ms.ToArray();
    }

    private static Pen RoundPen(float width, Color color) =>
        new SolidPen(new PenOptions(color, width) { StrokeOptions = new StrokeOptions { LineCap = LineCap.Round, LineJoin = LineJoin.Round } });

    private static PointF[] P(Vector2[] pts) => pts.Select(p => new PointF(p.X, p.Y)).ToArray();

    public static string Version() =>
        $"ImageSharp {typeof(Image).Assembly.GetName().Version}, Drawing {typeof(DrawingOptions).Assembly.GetName().Version}";

    public static byte[] Load()
    {
        using var img = NewImage(8);
        return Png(img);
    }

    public static byte[] A_CrossingStrokes()
    {
        using var img = NewImage(Geo.ProbeSize);
        (Vector2[] Pts, Color Col)[] strokes =
        [
            (Geo.CrossingStrokeA(), C(220, 40, 40, 128)),
            (Geo.CrossingStrokeB(), C(40, 80, 220, 128)),
            (Geo.CrossingStrokeC(), C(40, 180, 60, 128)),
        ];
        img.Mutate(ctx =>
        {
            ctx.Paint(canvas => { foreach (var (pts, col) in strokes) canvas.DrawLine(RoundPen(44, col), P(pts)); });
        });
        return Png(img);
    }

    public static byte[] B_BlendModes()
    {
        using var img = NewImage(Geo.ProbeSize);
        Color[] bands = [C(230, 80, 60), C(80, 190, 90), C(70, 110, 220), C(240, 200, 60)];
        PixelColorBlendingMode[] modes = [PixelColorBlendingMode.Multiply, PixelColorBlendingMode.Overlay, PixelColorBlendingMode.Screen];
        img.Mutate(ctx =>
        {
            ctx.Paint(canvas =>
            {
                for (int i = 0; i < bands.Length; i++)
                    canvas.Fill(new SolidBrush(bands[i]), new Rectangle(i * 100, 0, 100, Geo.ProbeSize));
            });
            for (int i = 0; i < modes.Length; i++)
            {
                float y = 70 + i * 130;
                var options = new DrawingOptions { GraphicsOptions = new GraphicsOptions { ColorBlendingMode = modes[i] } };
                ctx.Paint(options, canvas => canvas.DrawLine(RoundPen(60, C(150, 100, 200)), new PointF(40, y), new PointF(360, y)));
            }
        });
        return Png(img);
    }

    public static byte[] C_TextureStamping()
    {
        const int s = 32;
        float[] alpha = Geo.BrushTipAlpha(s);
        using var tip = new Image<Rgba32>(s, s);
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
                tip[x, y] = new Rgba32(20, 40, 120, (byte)(255 * alpha[y * s + x]));
        using var img = NewImage(Geo.ProbeSize);
        foreach (var (pos, angle) in Geo.StampPath(5f, 2f))
        {
            using var rotated = tip.Clone(c => c.Rotate(angle));
            var at = new Point((int)MathF.Round(pos.X - rotated.Width / 2f), (int)MathF.Round(pos.Y - rotated.Height / 2f));
            img.Mutate(c => c.DrawImage(rotated, at, 1f));
        }
        return Png(img);
    }

    public static byte[] D_SoftStroke()
    {
        using var img = NewImage(Geo.ProbeSize);
        using var layer = new Image<Rgba32>(Geo.ProbeSize, Geo.ProbeSize, new Rgba32(0, 0, 0, 0));
        layer.Mutate(c => c.Paint(canvas => canvas.DrawLine(RoundPen(30, C(190, 30, 60)), P(Geo.CrossingStrokeA()))));
        layer.Mutate(c => c.GaussianBlur(8f));
        img.Mutate(c => c.DrawImage(layer, 1f));
        return Png(img);
    }

    /// <summary>No shader language in ImageSharp: the honest equivalent is a managed per-pixel loop.</summary>
    public static byte[] E_CustomBlendPerPixel()
    {
        int n = Geo.ProbeSize;
        using var img = new Image<Rgba32>(n, n);
        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    var a = Geo.GradA(x, n);
                    var b = Geo.GradB(y, n);
                    row[x] = new Rgba32(MathF.Sqrt(a.R * b.R), MathF.Sqrt(a.G * b.G), MathF.Sqrt(a.B * b.B), 1f);
                }
            }
        });
        return Png(img);
    }

    public static (byte[] Png, string Detail) F_RawPixels()
    {
        using var img = NewImage(Geo.ProbeSize);
        int w = img.Width;
        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++) row[x] = new Rgba32((byte)(x * 255 / w), (byte)(y * 255 / w), 128, 255);
            }
        });
        img.Mutate(c => c.Paint(canvas => canvas.Fill(new SolidBrush(C(255, 0, 0)), new Rectangle(100, 100, 50, 50))));
        Rgba32 px = default;
        img.ProcessPixelRows(acc => px = acc.GetRowSpan(120)[120]);
        bool ok = px.R == 255 && px.G == 0 && px.B == 0;
        return (Png(img), $"write+draw+readback api={ok} raw={ok}");
    }

    public static (byte[] Png, double RenderMs, double EncodeMs) Bench(Stroke[] strokes)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        using var img = NewImage(Geo.BenchSize);
        img.Mutate(ctx =>
        {
            ctx.Paint(canvas =>
            {
                foreach (var s in strokes)
                    canvas.DrawLine(RoundPen(s.Width, C(s.R, s.G, s.B, 128)), P(s.Points));
            });
        });
        double render = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        byte[] png = Png(img);
        return (png, render, sw.Elapsed.TotalMilliseconds);
    }
}
