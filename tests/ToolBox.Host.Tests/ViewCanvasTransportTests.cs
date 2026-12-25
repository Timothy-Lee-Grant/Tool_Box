using System.IO.Pipelines;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ToolBox.Core.Toolsets;
using ToolBox.Paint;

namespace ToolBox.Host.Tests;

/// <summary>
/// view_canvas through the real MCP pipeline on both transports (replaces the #164 spike): a text block first, then an
/// image block with mime type image/png whose bytes are a PNG of the size the text claims.
/// </summary>
public class ViewCanvasTransportTests
{
    public static TheoryData<string> Transports => ["stdio", "http"];

    private sealed class NoSettings : IToolsetSettingsSource
    {
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) => new Dictionary<string, JsonElement>();
    }

    private static void AddPaint(IServiceCollection services)
    {
        services.AddSingleton<IToolsetSettingsSource, NoSettings>();
        services.AddSingleton<PaintLimits>();
        services.AddSingleton<PaintCanvas>();
        services.AddSingleton(sp => new PaintViewer(sp.GetRequiredService<PaintCanvas>(), sp.GetRequiredService<PaintLimits>()));
    }

    private static async Task<(McpClient Client, Func<ValueTask> Stop)> StartAsync(string transport)
    {
        if (transport == "stdio")
        {
            var c2s = new Pipe();
            var s2c = new Pipe();
            var b = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
            b.Logging.ClearProviders();
            AddPaint(b.Services);
            b.Services.AddMcpServer().WithTools<PaintTools>()
                .WithStreamServerTransport(c2s.Reader.AsStream(), s2c.Writer.AsStream());
            var host = b.Build();
            await host.StartAsync();
            var client = await McpClient.CreateAsync(new StreamClientTransport(c2s.Writer.AsStream(), s2c.Reader.AsStream()));
            return (client, async () => { await host.StopAsync(); host.Dispose(); });
        }

        var wb = WebApplication.CreateBuilder();
        wb.Logging.ClearProviders();
        wb.WebHost.UseUrls("http://127.0.0.1:0");
        AddPaint(wb.Services);
        wb.Services.AddMcpServer().WithHttpTransport(o => o.Stateless = true).WithTools<PaintTools>();
        var app = wb.Build();
        app.MapMcp("/mcp");
        await app.StartAsync();
        var url = app.Urls.First().TrimEnd('/');
        var hc = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri($"{url}/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
        }));
        return (hc, async () => await app.DisposeAsync());
    }

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task view_canvas_returns_text_then_a_png(string transport)
    {
        var (client, stop) = await StartAsync(transport);
        try
        {
            await client.CallToolAsync("fill_rect", new Dictionary<string, object?>
            { ["x1"] = 0, ["y1"] = 0, ["x2"] = 500, ["y2"] = 1000, ["color"] = "#FF0000" });

            var result = await client.CallToolAsync("view_canvas", new Dictionary<string, object?> { ["max_size"] = 256 });

            Assert.NotEqual(true, result.IsError);
            Assert.Equal(2, result.Content.Count);
            var text = Assert.IsType<TextContentBlock>(result.Content[0]);
            Assert.Contains("image 256x256 px", text.Text);
            Assert.Contains("revision 1, 1 strokes", text.Text);

            var image = Assert.IsType<ImageContentBlock>(result.Content[1]);
            Assert.Equal("image/png", image.MimeType);
            var png = image.DecodedData.ToArray();
            Assert.Equal([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], png.Take(8).ToArray());
            // IHDR: width and height are big-endian ints at bytes 16 and 20.
            Assert.Equal(256, (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19]);
            Assert.Equal(256, (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23]);
            Assert.True(png.Length < 1_048_576);
        }
        finally
        {
            await client.DisposeAsync();
            await stop();
        }
    }
}
