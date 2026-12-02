using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var connection = new HostConnection();
            var home = new HomeViewModel(connection, TimeProvider.System, a => Dispatcher.UIThread.Post(a), HostLauncher.CreateDefault());
            desktop.MainWindow = new MainWindow { DataContext = new MainWindowViewModel(home, connection, TimeProvider.System) };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
