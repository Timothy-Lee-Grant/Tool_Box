using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Tray;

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
            var window = new MainWindow { DataContext = new MainWindowViewModel(home, connection, TimeProvider.System) };
            desktop.MainWindow = window;

            // With a tray, the app must outlive its window; without one it keeps the default (X quits).
            var tray = new TrayController(window);
            if (tray.TryAttach(this))
            {
                desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                desktop.Exit += (_, _) => tray.Dispose();
            }

            // A second launch asks this instance to come to the front (ADR-030). Runs on the pipe thread, so hop to the UI.
            Program.SingleInstance?.SetActivatedHandler(() => Dispatcher.UIThread.Post(window.ShowFromTray));
        }

        base.OnFrameworkInitializationCompleted();
    }
}
