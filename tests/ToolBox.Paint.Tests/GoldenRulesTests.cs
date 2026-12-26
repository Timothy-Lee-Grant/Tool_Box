using System.Text.Json;
using SkiaSharp;

namespace ToolBox.Paint.Tests;

/// <summary>
/// Runs the shared golden fixture (Golden/paint-rules.json) through <see cref="PaintRenderer"/>. The viewer's pure
/// JS drawing rules run the same file with <c>node --test</c>, so the two renderers cannot drift apart (ADR-040).
/// The fixture is found by walking up to ToolBox.slnx, so no csproj change is needed.
/// </summary>
public class GoldenRulesTests
{
    private static string FixturePath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ToolBox.slnx")))
                return Path.Combine(dir.FullName, "tests", "ToolBox.Paint.Tests", "Golden", "paint-rules.json");
        throw new FileNotFoundException("ToolBox.slnx not found above " + AppContext.BaseDirectory);
    }

    private static readonly JsonElement Fixture = JsonDocument.Parse(File.ReadAllText(FixturePath())).RootElement;

    public static IEnumerable<object[]> CaseNames() =>
        Fixture.GetProperty("cases").EnumerateArray().Select(c => new object[] { c.GetProperty("name").GetString()! });

    private static Stroke ToStroke(JsonElement s)
    {
        var kind = s.GetProperty("kind").GetString() switch
        {
            "path" => StrokeKind.Path, "rect" => StrokeKind.Rect, "ellipse" => StrokeKind.Ellipse,
            "gradient" => StrokeKind.Gradient, var k => throw new InvalidOperationException("kind " + k),
        };
        var pts = s.GetProperty("points").EnumerateArray()
            .Select(p => new PaintPoint(p[0].GetDouble(), p[1].GetDouble())).ToList();
        return new Stroke(kind, s.GetProperty("color").GetString()!, s.GetProperty("opacity").GetDouble(),
            s.GetProperty("width").GetDouble(), "round", pts,
            s.TryGetProperty("color2", out var c2) ? c2.GetString() : null,
            s.TryGetProperty("shape", out var sh) ? sh.GetString() : null);
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void Renderer_follows_the_golden_rules(string name)
    {
        var canvas = Fixture.GetProperty("canvas");
        int w = canvas.GetProperty("width").GetInt32(), h = canvas.GetProperty("height").GetInt32();
        int tol = Fixture.GetProperty("tolerance").GetInt32();
        var c = Fixture.GetProperty("cases").EnumerateArray().Single(x => x.GetProperty("name").GetString() == name);

        var strokes = c.GetProperty("strokes").EnumerateArray().Select(ToStroke).ToList();
        var snap = new PaintSnapshot(w, h, canvas.GetProperty("background").GetString()!, strokes, 1);
        var result = PaintRenderer.Render(snap, w, h, DateTimeOffset.MaxValue, CancellationToken.None);
        Assert.True(result.Succeeded);
        using var bmp = SKBitmap.Decode(result.Bytes!);

        foreach (var probe in c.GetProperty("probes").EnumerateArray())
        {
            var at = probe.GetProperty("at");
            var rgb = probe.GetProperty("rgb");
            var got = bmp.GetPixel(at[0].GetInt32(), at[1].GetInt32());
            int[] have = [got.Red, got.Green, got.Blue];
            for (int i = 0; i < 3; i++)
                Assert.True(Math.Abs(have[i] - rgb[i].GetInt32()) <= tol,
                    $"{name} at ({at[0]},{at[1]}): channel {i} is {have[i]}, want {rgb[i]} ±{tol}");
        }
    }
}
