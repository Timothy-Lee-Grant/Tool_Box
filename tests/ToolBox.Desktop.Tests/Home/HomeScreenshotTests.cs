using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Tests.Home;

/// <summary>Renders the home page through Skia and writes a PNG for the PR description.</summary>
public class HomeScreenshotTests
{
    [AvaloniaFact]
    public void Home_page_renders_to_a_png()
    {
        var conn = new FakeHostConnection();
        conn.Client.Status = FakeAdminClient.Ok(
            FakeAdminClient.Row("voxel", "Voxel", "on"),
            FakeAdminClient.Row("basics", "Basics", "off"),
            FakeAdminClient.Row("embedded", "Embedded", "failed", reason: "Toolchain not found on PATH"),
            FakeAdminClient.Row("pinned", "Pinned", "on", pinnedBy: "environment"));
        var home = new HomeViewModel(conn, TimeProvider.System, a => a());
        var window = new MainWindow { DataContext = new MainWindowViewModel(home), Width = 700, Height = 420 };

        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        string dir = Environment.GetEnvironmentVariable("TOOLBOX_SCREENSHOT_DIR") ?? Path.GetTempPath();
        string path = Path.Combine(dir, "home-page.png");
        using (var fs = File.Create(path))
        {
#pragma warning disable CS0618 // the replacement needs an encoder-options subclass Avalonia 12.2 does not expose publicly; PNG is the default
            frame!.Save(fs);
#pragma warning restore CS0618
        }
        Assert.True(new FileInfo(path).Length > 1000);
        window.Close();
    }
}
