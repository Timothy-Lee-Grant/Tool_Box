// THROWAWAY (#164, P-B spike): the tool under test. Lives only in the test project; it is
// registered in no Host. Shape of the real thing (P-E): text block first, then the image.
using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace ToolBox.Host.Tests.ImageSpike;

[McpServerToolType]
public sealed class SpikeImageTools
{
    [McpServerTool(Name = "render_test_image")]
    [Description("SPIKE. Renders a test PNG: content 'flat' = red circle on a blue square on white, " +
                 "'noisy' = seeded random pixels. Returns a text summary, then the image.")]
    public static IEnumerable<ContentBlock> RenderTestImage(
        [Description("Width and height in pixels (1 to 4096).")] int size = 512,
        [Description("'flat' or 'noisy'.")] string content = "flat")
    {
        size = Math.Clamp(size, 1, 4096);
        byte[] rgb = ThrowawayPng.DrawRgb(size, content);
        byte[] png = ThrowawayPng.Encode(rgb, size);
        return
        [
            new TextContentBlock { Text = ThrowawayPng.Describe(rgb, size, content) },
            ImageContentBlock.FromBytes(png, "image/png"),
        ];
    }
}
