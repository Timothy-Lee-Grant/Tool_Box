namespace ToolBox.Desktop.Pages;

/// <summary>A static stub. RAG is not a toolset yet: it makes no admin calls and has no toggle.</summary>
public sealed class RagComingSoonPageViewModel(Action back) : PageViewModel("RAG (coming soon)", back)
{
    public string Text => "Coming soon: knowledge-base search over your own documents.";
}
