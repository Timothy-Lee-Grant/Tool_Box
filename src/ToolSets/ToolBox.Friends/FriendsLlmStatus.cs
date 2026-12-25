using ToolBox.Core.Health;

namespace ToolBox.Friends;

/// <summary>
/// The engine's one side effect on shared state: <c>friends.llm</c>. A successful call proves Ollama answers; a failed one
/// re-probes to learn why. The engine only runs while the toolset is on, so this cannot resurrect a stale status after a stop.
/// </summary>
public interface IFriendsLlmStatus
{
    void MarkOk();
    Task RecheckAsync(CancellationToken cancellationToken);
}

public sealed class FriendsLlmStatus(OllamaProbe probe, ComponentStatusRegistry registry) : IFriendsLlmStatus
{
    public void MarkOk() => registry.Set(OllamaProbe.Component, "ok");

    public async Task RecheckAsync(CancellationToken cancellationToken)
    {
        try { await probe.ProbeAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) { }   // a status refresh is never worth failing a reply over
    }
}
