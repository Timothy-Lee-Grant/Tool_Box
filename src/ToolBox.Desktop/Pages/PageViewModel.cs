using System.Windows.Input;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Pages;

/// <summary>What a page needs from the window: a way to reach the host and a way back home.</summary>
public sealed record PageContext(IHostConnection? Connection, Action Back);

/// <summary>Base for every page the window can show besides home. Views are chosen by DataTemplate on the concrete type.</summary>
public abstract class PageViewModel : ObservableObject, IDisposable
{
    protected PageViewModel(string title, Action back)
    {
        Title = title;
        BackCommand = new RelayCommand(back, () => true);
    }

    public string Title { get; }
    public ICommand BackCommand { get; }

    /// <summary>The toolset this page shows, or null for a page that is not about one (the RAG stub).</summary>
    public virtual string? ToolsetId => null;

    /// <summary>The toolset vanished from the host's roster while the page was open.</summary>
    public virtual void MarkGone() { }

    public virtual void Dispose() { }
}
