using Avalonia.Headless.XUnit;

namespace ToolBox.Desktop.Tests;

public class MainWindowSmokeTests
{
    [AvaloniaFact]
    public void Window_opens_and_title_follows_the_compiled_binding()
    {
        var vm = new MainWindowViewModel();
        var window = new MainWindow { DataContext = vm };

        window.Show();

        Assert.True(window.IsVisible);
        Assert.Equal(vm.Title, window.Title);

        vm.Title = "Changed";
        Assert.Equal("Changed", window.Title);
    }
}
