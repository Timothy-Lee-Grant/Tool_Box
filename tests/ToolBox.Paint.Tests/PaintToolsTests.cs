using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Server;
using ToolBox.Core.Toolsets;

namespace ToolBox.Paint.Tests;

public class PaintToolsTests
{
    private sealed class FakeSource : IToolsetSettingsSource
    {
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) => new Dictionary<string, JsonElement>();
    }

    private static (PaintTools Tools, PaintCanvas Canvas) Make()
    {
        var limits = new PaintLimits(new FakeSource());
        var canvas = new PaintCanvas(limits);
        return (new PaintTools(canvas, new PaintViewer(canvas, limits)), canvas);
    }

    private static MethodInfo[] ToolMethods() =>
        [.. typeof(PaintTools).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(m => m.GetCustomAttribute<McpServerToolAttribute>() is not null)];

    [Fact]
    public void Eight_tools_every_tool_and_parameter_is_described()
    {
        var tools = ToolMethods();
        Assert.Equal(8, tools.Length);
        foreach (var t in tools)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.GetCustomAttribute<DescriptionAttribute>()?.Description), t.Name);
            foreach (var p in t.GetParameters().Where(p => p.ParameterType != typeof(CancellationToken)))
                Assert.False(string.IsNullOrWhiteSpace(p.GetCustomAttribute<DescriptionAttribute>()?.Description), $"{t.Name}.{p.Name}");
        }
        foreach (var p in typeof(PaintPoint).GetProperties())
            Assert.False(string.IsNullOrWhiteSpace(p.GetCustomAttribute<DescriptionAttribute>()?.Description), p.Name);
    }

    [Fact]
    public void Tool_names_are_the_documented_ones()
    {
        var names = ToolMethods().Select(m => m.GetCustomAttribute<McpServerToolAttribute>()!.Name).Order().ToArray<string?>();
        Assert.Equal(new string?[] {"canvas_info", "fill_ellipse", "fill_rect", "gradient", "new_canvas", "stroke", "undo", "view_canvas"}, names);
    }

    [Fact]
    public void Each_write_call_is_exactly_one_stroke()
    {
        var (t, c) = Make();
        Assert.Contains("added", t.Stroke([new(0, 0), new(10, 10)], "#FF0000"));
        Assert.Contains("added", t.FillRect(0, 0, 10, 10, "#00FF00"));
        Assert.Contains("added", t.FillEllipse(0, 0, 10, 10, "#0000FF"));
        Assert.Contains("added", t.Gradient(0, 0, 0, 100, "#000000", "#FFFFFF"));
        Assert.Equal(4, c.Snapshot().Strokes.Count);
        Assert.Contains("removed 2, 2 left", t.Undo(2));
    }

    [Fact]
    public void Refusals_are_text_not_exceptions()
    {
        var (t, c) = Make();
        Assert.StartsWith("refused:", t.Stroke([new(0, 0), new(2000, 0)], "#FF0000"));
        Assert.StartsWith("refused:", t.FillRect(0, 0, 10, 10, "red"));
        Assert.StartsWith("refused:", t.Undo(0));
        Assert.StartsWith("refused:", t.NewCanvas("nope"));
        Assert.Empty(c.Snapshot().Strokes);
    }

    [Fact]
    public void Gradient_rect_is_all_or_none()
    {
        var (t, c) = Make();
        Assert.StartsWith("refused:", t.Gradient(0, 0, 0, 1, "#000000", "#FFFFFF", rectX1: 1, rectY1: 1));
        Assert.Contains("added", t.Gradient(0, 0, 0, 1, "#000000", "#FFFFFF", "radial", 1, 1, 1, 5, 5));
        Assert.Equal(4, c.Snapshot().Strokes[0].Points.Count);
    }

    [Fact]
    public void Canvas_info_reports_size_and_counts()
    {
        var (t, _) = Make();
        t.FillRect(0, 0, 10, 10, "#00FF00");
        var info = t.CanvasInfo();
        Assert.Contains("1000 x 1000", info);
        Assert.Contains("1/10000 strokes", info);
        Assert.Contains("revision 1", info);
        Assert.Contains("view_canvas: default 512 px, up to 1024x1024 px", info);
    }

    [Fact]
    public void The_toolset_registers_its_tools_and_one_canvas()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IToolsetSettingsSource>(new FakeSource());
        PaintToolsetExtensions.CatalogEntry.Register(services);
        Assert.Contains(services, d => d.ServiceType == typeof(PaintCanvas));
    }
}
