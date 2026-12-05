using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;

namespace ToolBox.Desktop;

public partial class MainWindow : Window
{
    private bool _quitting;

    public MainWindow()
    {
        InitializeComponent();
        // "Visible" = shown and not minimised. Occlusion by other windows is deliberately not detected (ADR-028).
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty || e.Property == WindowStateProperty || e.Property == DataContextProperty)
                UpdateVisibility();
        };
        Closing += OnClosing;
        Closed += (_, _) => (DataContext as MainWindowViewModel)?.Home.Dispose();
    }

    /// <summary>
    /// True once a tray icon exists (#138, ADR-030). Then the user's X hides the window instead of closing it; hiding
    /// stops polling through the visibility path. False (no tray) keeps the old behaviour: X closes and the app exits.
    /// </summary>
    public bool CloseToTray { get; set; }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // Only the user's own X is turned into "hide". App shutdown, OS shutdown and Cmd-Q arrive with another
        // reason and must never be swallowed; Quit() sets _quitting for the rest.
        if (CloseToTray && !_quitting && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            Hide();
        }
    }

    /// <summary>Bring the window back from the tray (or from minimised) and to the front.</summary>
    public void ShowFromTray()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Really quit the GUI. The host is not touched.</summary>
    public void Quit()
    {
        _quitting = true;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
        else
            Close();
    }

    /// <summary>The default quit: leave the host running.</summary>
    private void OnQuitLeaveRunning(object? sender, RoutedEventArgs e) => Quit();

    private async void OnQuitAndStop(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (!await StopConfirmDialog.ShowAsync(this, MainWindowViewModel.StopConfirmText, "Quit and stop host", "Stop host and quit")) return;
        if (await vm.StopHostAsync() != StopOutcome.Failed) Quit();
    }

    private void UpdateVisibility() =>
        (DataContext as MainWindowViewModel)?.Home.SetVisible(IsVisible && WindowState != WindowState.Minimized);
}
