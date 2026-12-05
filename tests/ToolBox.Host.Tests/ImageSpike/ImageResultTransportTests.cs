// THROWAWAY (#164, P-B spike): proves a text + image tool result survives stdio and HTTP,
// and measures sizes. See the findings comment on issue #164.
using System.IO.Pipelines;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ToolBox.Host.Tests.ImageSpike;

public class ImageResultTransportTests(Xunit.Abstractions.ITestOutputHelper output)
{
    public static TheoryData<string> Transports => ["stdio", "http"];

    public static TheoryData<string, int, string> Sizes()
    {
        var d = new TheoryData<string, int, string>();
        foreach (var t in new[] { "stdio", "http" })
        foreach (var s in new[] { 256, 512, 1024, 2048 })
        foreach (var c in new[] { "flat", "noisy" })
            d.Add(t, s, c);
        return d;
    }

    private sealed class Rig : IAsyncDisposable
    {
        public required McpClient Client { get; init; }
        public required Func<ValueTask> Stop { get; init; }
        public async ValueTask DisposeAsync() { await Client.DisposeAsync(); await Stop(); }
    }

    private static async Task<Rig> StartAsync(string transport)
    {
        if (transport == "stdio")
        {
            var c2s = new Pipe();
            var s2c = new Pipe();
            var b = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();
            b.Logging.ClearProviders();
            b.Services.AddMcpServer().WithTools<SpikeImageTools>()
                .WithStreamServerTransport(c2s.Reader.AsStream(), s2c.Writer.AsStream());
            var host = b.Build();
            await host.StartAsync();
            var client = await McpClient.CreateAsync(new StreamClientTransport(
                c2s.Writer.AsStream(), s2c.Reader.AsStream()));
            return new Rig { Client = client, Stop = async () => { await host.StopAsync(); host.Dispose(); } };
        }

        var wb = WebApplication.CreateBuilder();
        wb.Logging.ClearProviders();
        wb.WebHost.UseUrls("http://127.0.0.1:0");
        wb.Services.AddMcpServer().WithHttpTransport(o => o.Stateless = true).WithTools<SpikeImageTools>();
        var app = wb.Build();
        app.MapMcp("/mcp");
        await app.StartAsync();
        var url = app.Urls.First().TrimEnd('/');
        var hc = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri($"{url}/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
        }));
        return new Rig { Client = hc, Stop = async () => await app.DisposeAsync() };
    }

    private static Task<CallToolResult> CallAsync(McpClient client, int size, string content) =>
        client.CallToolAsync("render_test_image",
            new Dictionary<string, object?> { ["size"] = size, ["content"] = content }).AsTask();

    [Theory]
    [MemberData(nameof(Transports))]
    public async Task TextThenPng_SurvivesTransport(string transport)
    {
        await using var rig = await StartAsync(transport);
        var result = await CallAsync(rig.Client, 256, "flat");

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(2, result.Content.Count);

        var text = Assert.IsType<TextContentBlock>(result.Content[0]);
        Assert.Matches(@"^canvas 256x256, 2 strokes, dominant: #[0-9a-f]{6} \d+%, ", text.Text);
        Assert.Contains("#ffffff", text.Text);
        Assert.Contains("#0000ff", text.Text);
        Assert.Contains("#ff0000", text.Text);

        var image = Assert.IsType<ImageContentBlock>(result.Content[1]);
        Assert.Equal("image/png", image.MimeType);
        var png = image.DecodedData.ToArray();
        Assert.Equal(ThrowawayPng.Signature, png.Take(8).ToArray());

        var (w, h, p) = ThrowawayPng.Decode(png, (128, 128), (2, 2), (40, 40));
        Assert.Equal((256, 256), (w, h));
        Assert.Equal(((byte)255, (byte)0, (byte)0), p[0]);     // centre: red circle
        Assert.Equal(((byte)255, (byte)255, (byte)255), p[1]); // corner: white
        Assert.Equal(((byte)0, (byte)0, (byte)255), p[2]);     // inside square, outside circle: blue
        output.WriteLine($"[{transport}] {text.Text}");
    }

    /// <summary>Measurement, not a limit test: sizes up to 1024 must work; larger ones are recorded either way.</summary>
    [Theory]
    [MemberData(nameof(Sizes))]
    public async Task Measure_ImageSizes(string transport, int size, string content)
    {
        await using var rig = await StartAsync(transport);
        string row;
        try
        {
            var result = await CallAsync(rig.Client, size, content);
            var image = Assert.IsType<ImageContentBlock>(result.Content[1]);
            row = $"SIZE|{transport}|{size}x{size}|{content}|png={image.DecodedData.Length}|base64={image.Data.Length}|ok";
        }
        catch (Exception ex) when (size > 1024)
        {
            row = $"SIZE|{transport}|{size}x{size}|{content}|FAILED {ex.GetType().Name}: {ex.Message}";
        }
        output.WriteLine(row);
        Console.WriteLine(row);
    }
}
