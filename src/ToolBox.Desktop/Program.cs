using Avalonia;
using ToolBox.Desktop.Tray;

namespace ToolBox.Desktop;

internal static class Program
{
    /// <summary>Held for the life of the process (ADR-030). Null in tests and if the guard could not be set up.</summary>
    internal static SingleInstance? SingleInstance { get; private set; }

    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            SingleInstance = Tray.SingleInstance.TryClaim(Tray.SingleInstance.DefaultName(), Tray.SingleInstance.DefaultLockDir());
            if (SingleInstance is null)
            {
                // Another GUI is running: ask it to come to the front, then leave. No window, no second poller.
                Tray.SingleInstance.SignalAsync(Tray.SingleInstance.DefaultName(), TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
                return 0;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The guard is a convenience. If its folder or pipe can't be set up, run without it rather than not at all.
            SingleInstance = null;
        }

        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            SingleInstance?.Dispose();
        }
    }

    // Also used by the headless test application, so tests build the same App.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect();
}
