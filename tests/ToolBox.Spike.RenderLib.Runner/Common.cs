// THROWAWAY spike code (issue #163). Not part of the product; never merged.
using System.Numerics;

namespace ToolBox.Spike.RenderLib;

public sealed record ProbeResult(string Probe, string Lib, string Status, string? Detail, double Ms, string? Sha256, string? File);

public sealed record Stroke(Vector2[] Points, float Width, byte R, byte G, byte B);

public static class Geo
{
    public const int BenchSize = 1000;
    public const int ProbeSize = 400;

    /// <summary>1000 seeded random-walk strokes, 50% alpha applied by the renderers.</summary>
    public static Stroke[] BenchStrokes(int count = 1000)
    {
        var rng = new Random(1234);
        var strokes = new Stroke[count];
        for (int i = 0; i < count; i++)
        {
            var pts = new Vector2[8];
            pts[0] = new Vector2(rng.Next(BenchSize), rng.Next(BenchSize));
            for (int j = 1; j < pts.Length; j++)
            {
                float a = (float)(rng.NextDouble() * Math.PI * 2);
                pts[j] = Vector2.Clamp(pts[j - 1] + 40 * new Vector2(MathF.Cos(a), MathF.Sin(a)), Vector2.Zero, new Vector2(BenchSize));
            }
            strokes[i] = new Stroke(pts, 8 + rng.Next(17), (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
        }
        return strokes;
    }

    public static Vector2[] CrossingStrokeA() => [new(40, 60), new(200, 340), new(360, 80)];
    public static Vector2[] CrossingStrokeB() => [new(40, 300), new(180, 60), new(360, 320)];
    public static Vector2[] CrossingStrokeC() => [new(30, 200), new(370, 200)];

    /// <summary>Points on a cubic Bezier, evenly spaced by approximate arc length, with seeded jitter.</summary>
    public static List<(Vector2 Pos, float AngleDeg)> StampPath(float spacing, float jitter)
    {
        Vector2 p0 = new(30, 300), p1 = new(120, 40), p2 = new(280, 380), p3 = new(370, 100);
        var dense = new List<Vector2>();
        for (int i = 0; i <= 2000; i++)
        {
            float t = i / 2000f, u = 1 - t;
            dense.Add(u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3);
        }
        var rng = new Random(99);
        var stamps = new List<(Vector2, float)>();
        float acc = 0;
        for (int i = 1; i < dense.Count; i++)
        {
            acc += Vector2.Distance(dense[i], dense[i - 1]);
            if (acc >= spacing)
            {
                acc = 0;
                var j = new Vector2((float)(rng.NextDouble() - .5) * 2 * jitter, (float)(rng.NextDouble() - .5) * 2 * jitter);
                stamps.Add((dense[i] + j, (float)(rng.NextDouble() - .5) * 60));
            }
        }
        return stamps;
    }

    /// <summary>A 32x32 brush-tip alpha mask: soft round falloff times seeded grain. Generated, no binary committed.</summary>
    public static float[] BrushTipAlpha(int size = 32)
    {
        var rng = new Random(7);
        var a = new float[size * size];
        float c = (size - 1) / 2f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float r = MathF.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                float falloff = MathF.Pow(MathF.Max(0, 1 - r), 1.2f);
                a[y * size + x] = falloff * (0.45f + 0.55f * (float)rng.NextDouble());
            }
        return a;
    }

    // Gradients used by the per-pixel blend probe (identical maths in both libraries).
    public static (float R, float G, float B) GradA(float x, float size) { float t = x / size; return (0.1f + 0.1f * t, 0.2f + 0.7f * t, 1f - 0.8f * t); }
    public static (float R, float G, float B) GradB(float y, float size) { float t = y / size; return (1f - 0.1f * t, 0.9f - 0.8f * t, 0.1f + 0.2f * t); }
}
