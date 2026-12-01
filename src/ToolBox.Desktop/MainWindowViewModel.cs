using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ToolBox.Desktop;

/// <summary>View-model for the empty shell window. Later issues add real state.</summary>
public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private string _title = "Tool_Box";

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
