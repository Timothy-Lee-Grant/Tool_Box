using ToolBox.Core.Toolsets;

namespace ToolBox.Friends;

/// <summary>
/// On and off for AI Friends. Start probes Ollama once (bounded by the probe's own timeout; Ollama being down is
/// "degraded" (friends.llm), never a failed toolset), then seeds the data folder on first start. Turning AI Friends on is
/// the user's intent to have a folder; a toolset that was never started leaves nothing on disk (ADR-034). A disk error while
/// seeding fails the start with a clear reason: the toolset can't work without its folder.
/// </summary>
public sealed class FriendsLifecycle(OllamaProbe probe, FriendsSeeder seeder) : IToolsetLifecycle
{
    public string ToolsetId => FriendsSettings.ToolsetId;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        probe.Activate();
        await probe.ProbeAsync(cancellationToken).ConfigureAwait(false);
        try { await seeder.EnsureSeededAsync(cancellationToken).ConfigureAwait(false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The type, not the message: IO messages carry full paths.
            throw new InvalidOperationException(
                $"AI Friends could not prepare its data folder ({ex.GetType().Name}). Check that the folder next to the desired-state file is writable.", ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        probe.Clear();
        return Task.CompletedTask;
    }
}
