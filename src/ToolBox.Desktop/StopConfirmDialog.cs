using Avalonia.Controls;
using Avalonia.Layout;

namespace ToolBox.Desktop;

/// <summary>The "stop the host?" confirmation, shared by the File menu and the tray so the wording and behaviour match.</summary>
internal static class StopConfirmDialog
{
    public static async Task<bool> ShowAsync(Window owner, string text, string title, string confirmLabel)
    {
        var dialog = new Window
        {
            Title = title,
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false,
        };
        var stop = new Button { Content = confirmLabel, IsDefault = false };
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
        return await dialog.ShowDialog<bool>(owner);
    }
}
