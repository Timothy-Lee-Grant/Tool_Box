using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Pages;
using ToolBox.Desktop.Tests.Home;

namespace ToolBox.Desktop.Tests.Pages;

/// <summary>Layer 4: the real window and XAML, headless.</summary>
public class PageViewSmokeTests
{
    private static async Task<(MainWindow, MainWindowViewModel)> Show()
    {
        var conn = new FakeHostConnection();
        conn.Client.Status = FakeAdminClient.Ok(
            FakeAdminClient.Row("mystery", "Mystery", "on"),
            FakeAdminClient.Row("pinned", "Pinned", "on", pinnedBy: "environment"));
        var home = new HomeViewModel(conn, TimeProvider.System, a => a());
        var vm = new MainWindowViewModel(home, conn);
        await home.PollAsync();
        var window = new MainWindow { DataContext = vm, Width = 700, Height = 520 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return (window, vm);
    }

    private static void Settle(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    [AvaloniaFact]
    public async Task Unknown_toolset_renders_the_generic_page_and_back_returns_home()
    {
        var (window, vm) = await Show();
        vm.Open(vm.Home.Rows.Single(r => r.Id == "mystery"));
        Settle(window);

        Assert.NotEmpty(window.GetVisualDescendants().OfType<GenericToolsetPageView>());
        Assert.Contains(window.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "SettingsEditor");

        vm.Back();
        Settle(window);
        Assert.Empty(window.GetVisualDescendants().OfType<GenericToolsetPageView>());
        Assert.Equal(2, window.GetVisualDescendants().OfType<ToggleSwitch>().Count());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Rag_entry_renders_the_stub()
    {
        var (window, vm) = await Show();
        vm.OpenRag();
        Settle(window);
        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("RAG (coming soon)", texts);
        Assert.NotEmpty(window.GetVisualDescendants().OfType<RagComingSoonPageView>());
        window.Close();
    }

    [AvaloniaFact]
    public async Task Screenshots_of_the_generic_page_and_the_rag_stub()
    {
        var (window, vm) = await Show();
        string dir = Environment.GetEnvironmentVariable("TOOLBOX_SCREENSHOT_DIR") ?? Path.GetTempPath();

        vm.Open(vm.Home.Rows.Single(r => r.Id == "pinned"));
        Settle(window);
        Save(window, Path.Combine(dir, "toolset-page.png"));

        vm.OpenRag();
        Settle(window);
        Save(window, Path.Combine(dir, "rag-stub.png"));
        window.Close();
    }

    private static void Save(Window window, string path)
    {
        var frame = window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        using (var fs = File.Create(path))
        {
#pragma warning disable CS0618 // see HomeScreenshotTests
            frame!.Save(fs);
#pragma warning restore CS0618
        }
        Assert.True(new FileInfo(path).Length > 1000);
    }
}
