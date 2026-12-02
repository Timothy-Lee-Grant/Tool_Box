using System.ComponentModel;
using System.Runtime.CompilerServices;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop;

/// <summary>View-model for the main window; later issues add navigation between pages.</summary>
public sealed class MainWindowViewModel(HomeViewModel home) : INotifyPropertyChanged
{
    private string _title = "Tool_Box";

    public HomeViewModel Home { get; } = home;

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
