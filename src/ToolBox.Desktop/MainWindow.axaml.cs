using Avalonia.Controls;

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

    private void UpdateVisibility() =>
        (DataContext as MainWindowViewModel)?.Home.SetVisible(IsVisible && WindowState != WindowState.Minimized);
}
