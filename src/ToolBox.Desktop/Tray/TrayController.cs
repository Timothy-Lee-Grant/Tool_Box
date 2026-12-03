using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace ToolBox.Desktop.Tray;

/// <summary>
/// The tray icon and its menu: Open, Stop host, Quit (#138, ADR-030). It keeps no host state: while the window is
/// hidden nothing polls, so "Stop host" simply asks and reports "nothing running" if there is nothing to stop.
/// </summary>
public sealed class TrayController(MainWindow window, Func<Window, Task<bool>>? confirm = null) : IDisposable
{
    public const string NothingRunningText = "Nothing running: there is no host to stop.";

    private readonly Func<Window, Task<bool>> _confirm = confirm ??
        (owner => StopConfirmDialog.ShowAsync(owner, MainWindowViewModel.StopOnlyConfirmText, "Stop host", "Stop host"));
    private TrayIcon? _icon;

    /// <summary>Create the icon. False means no tray here (headless, no desktop support), and the window then closes normally.</summary>
    public bool TryAttach(Application app)
    {
        try
        {
            var menu = new NativeMenu();
            var open = new NativeMenuItem("Open");
            open.Click += (_, _) => Open();
            var stop = new NativeMenuItem("Stop host");
            stop.Click += async (_, _) => await StopHostAsync();
            var quit = new NativeMenuItem("Quit");
            quit.Click += (_, _) => Quit();
            menu.Items.Add(open);
            menu.Items.Add(stop);
            menu.Items.Add(new NativeMenuItemSeparator());
            menu.Items.Add(quit);

            _icon = new TrayIcon
            {
                Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://ToolBox.Desktop/Assets/tray.png"))),
                ToolTipText = "Tool_Box",
                Menu = menu,
                IsVisible = true,
            };
            _icon.Clicked += (_, _) => Open();
            TrayIcon.SetIcons(app, [_icon]);
            window.CloseToTray = true;
            return true;
        }
        catch (Exception)
        {
            _icon?.Dispose();
            _icon = null;
            window.CloseToTray = false;
            return false;
        }
    }

    public void Open() => window.ShowFromTray();

    public void Quit() => window.Quit();

    /// <summary>Show the window first (the dialog needs an owner and the user should see what is being asked), confirm, stop. The GUI stays.</summary>
    public async Task StopHostAsync()
    {
        window.ShowFromTray();
        if (window.DataContext is not MainWindowViewModel vm) return;
        if (!await _confirm(window)) return;
        if (await vm.StopHostAsync() == StopOutcome.NothingRunning)
            vm.ShowNotice(NothingRunningText);
    }

    public void Dispose()
    {
        _icon?.Dispose();
        _icon = null;
    }
}
