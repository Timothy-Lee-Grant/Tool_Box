using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Pages;

/// <summary>
/// Maps a toolset id to the page that shows it. Any id not registered gets <see cref="GenericToolsetPageViewModel"/>,
/// so a new toolset has a usable page from day one. S3 (voxel) and S5 (RAG) each add one <see cref="Register"/> line
/// and one DataTemplate in MainWindow.axaml. The row is null only for entries that are not toolsets (the RAG stub).
/// </summary>
public sealed class PageRegistry
{
    /// <summary>The id the RAG entry uses. S5 registers its real page under it, replacing the stub.</summary>
    public const string RagId = "rag";

    private readonly Dictionary<string, Func<ToolsetRowViewModel?, PageContext, PageViewModel>> _pages = new(StringComparer.Ordinal);

    public PageRegistry() => Register(RagId, (_, ctx) => new RagComingSoonPageViewModel(ctx.Back));

    public void Register(string id, Func<ToolsetRowViewModel?, PageContext, PageViewModel> factory) => _pages[id] = factory;

    public bool IsRegistered(string id) => _pages.ContainsKey(id);

    public PageViewModel Create(string id, ToolsetRowViewModel? row, PageContext context)
    {
        if (_pages.TryGetValue(id, out var factory)) return factory(row, context);
        if (row is null) throw new ArgumentException($"No page is registered for '{id}' and there is no toolset to show.", nameof(id));
        return new GenericToolsetPageViewModel(row, context);
    }
}
