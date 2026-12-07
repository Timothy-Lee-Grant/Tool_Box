using SkiaSharp;

namespace ToolBox.Paint.Tests;

/// <summary>
/// ADR-031: proves the native libSkiaSharp loads on this OS and can render. Nothing in Paint draws yet (P-E),
/// so this is the early warning for a native-loading failure. Compares only the PNG signature, never bytes
/// across OSes.
/// </summary>
public class SkiaSmokeTests
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [Fact]
    public void The_native_library_loads_and_draws_a_circle_into_a_png()
    {
        using var bitmap = new SKBitmap(64, 64);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Red, IsAntialias = true };
            canvas.DrawCircle(32, 32, 20, paint);
        }

        Assert.Equal(SKColors.Red, bitmap.GetPixel(32, 32));
        Assert.Equal(SKColors.White, bitmap.GetPixel(0, 0));

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        Assert.Equal(PngSignature, data.ToArray().Take(PngSignature.Length).ToArray());
    }
}
