using Avalonia.Headless.XUnit;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Tests.Home;

namespace ToolBox.Desktop.Tests;

public class MainWindowSmokeTests
{
    [AvaloniaFact]
    public void Window_opens_and_title_follows_the_compiled_binding()
    {
        var home = new HomeViewModel(new FakeHostConnection(), TimeProvider.System, a => a());
        var vm = new MainWindowViewModel(home);
        var window = new MainWindow { DataContext = vm };

        window.Show();

        Assert.True(window.IsVisible);
        Assert.Equal(vm.Title, window.Title);

        vm.Title = "Changed";
        Assert.Equal("Changed", window.Title);
        window.Close();
    }
}
