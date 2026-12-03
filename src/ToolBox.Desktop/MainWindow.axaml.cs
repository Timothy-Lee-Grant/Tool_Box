using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;

namespace ToolBox.Desktop;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // "Visible" = shown and not minimised. Occlusion by other windows is deliberately not detected (ADR-028).
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty || e.Property == WindowStateProperty || e.Property == DataContextProperty)
                UpdateVisibility();
        };
        Closed += (_, _) => (DataContext as MainWindowViewModel)?.Home.Dispose();
    }

    /// <summary>The default quit: close the window only. The host keeps running.</summary>
    private void OnQuitLeaveRunning(object? sender, RoutedEventArgs e) => Close();

    private async void OnQuitAndStop(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainWindowViewModel vm) return;
        if (!await ConfirmAsync(MainWindowViewModel.StopConfirmText)) return;
        if (await vm.StopHostAsync()) Close();
    }

    private async Task<bool> ConfirmAsync(string text)
    {
        var dialog = new Window
        {
            Title = "Quit and stop host",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        var stop = new Button { Content = "Stop host and quit", IsDefault = false };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        stop.Click += (_, _) => dialog.Close(true);
        cancel.Click += (_, _) => dialog.Close(false);
        dialog.Content = new StackPanel
        {
            Margin = new Avalonia.Thickness(16),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, stop },
                },
            },
        };
        return await dialog.ShowDialog<bool>(this);
    }

    private void UpdateVisibility() =>
        (DataContext as MainWindowViewModel)?.Home.SetVisible(IsVisible && WindowState != WindowState.Minimized);
}
