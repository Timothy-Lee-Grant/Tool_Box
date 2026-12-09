using ToolBox.Core.Toolsets;

namespace ToolBox.Friends;

/// <summary>
/// On and off for AI Friends. Start probes Ollama once (bounded by the probe's own timeout); Ollama being down
/// is "degraded" (friends.llm), never a failed toolset. Creates nothing on disk (ADR-034).
/// </summary>
public sealed class FriendsLifecycle(OllamaProbe probe) : IToolsetLifecycle
{
    public string ToolsetId => FriendsSettings.ToolsetId;

    public async Task StartAsync(CancellationToken cancellationToken) =>
        await probe.ProbeAsync(cancellationToken).ConfigureAwait(false);

    public Task StopAsync(CancellationToken cancellationToken)
    {
        probe.Clear();
        return Task.CompletedTask;
    }
}
