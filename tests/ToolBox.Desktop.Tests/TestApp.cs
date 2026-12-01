using Avalonia;
using Avalonia.Headless;
using ToolBox.Desktop;
using ToolBox.Desktop.Tests;

[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

namespace ToolBox.Desktop.Tests;

/// <summary>Headless platform with no renderer: enough to open windows and walk the visual tree.</summary>
public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
}
