using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using ToolBox.Desktop;
using ToolBox.Desktop.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace ToolBox.Desktop.Tests;

/// <summary>
/// Headless platform with the Skia renderer (ADR-028), so a test can capture a real frame. Windows still open without
/// a display server, so Linux CI needs no Xvfb.
/// </summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
