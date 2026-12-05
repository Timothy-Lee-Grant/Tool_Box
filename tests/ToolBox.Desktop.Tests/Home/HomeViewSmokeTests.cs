using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Tests.Home;

/// <summary>Layer 4: the real window and XAML, headless, with a fake connection.</summary>
public class HomeViewSmokeTests
{
    [AvaloniaFact]
    public void Rows_render_and_the_pinned_switch_is_disabled()
    {
        var conn = new FakeHostConnection();
        conn.Client.Status = FakeAdminClient.Ok(
            FakeAdminClient.Row("a", "Alpha", "on"),
            FakeAdminClient.Row("b", "Beta", "off", pinnedBy: "environment"));
        var home = new HomeViewModel(conn, TimeProvider.System, a => a());
        var window = new MainWindow { DataContext = new MainWindowViewModel(home) };

        window.Show();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();

        var switches = window.GetVisualDescendants().OfType<ToggleSwitch>().ToList();
        Assert.Equal(2, switches.Count);
        Assert.True(switches[0].IsEnabled);
        Assert.True(switches[0].IsChecked);
        Assert.False(switches[1].IsEnabled);

        var texts = window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
        Assert.Contains("Alpha", texts);
        Assert.Contains("Beta", texts);
        Assert.Contains("Connected", texts);
        Assert.Contains("Set by environment", texts);
        window.Close();
    }
}
