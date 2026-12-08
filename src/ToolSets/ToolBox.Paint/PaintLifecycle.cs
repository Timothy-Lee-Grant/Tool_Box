using ToolBox.Core.Toolsets;

namespace ToolBox.Paint;

/// <summary>
/// What "on" and "off" mean for Paint (#166). Start loads the saved painting the first time in this process
/// (never again, so off -> on keeps the in-memory canvas); Stop flushes any pending save. Registration itself
/// does nothing (ADR-018): no file is read and no timer runs until a write happens.
/// </summary>
public sealed class PaintLifecycle(PaintPersistence persistence) : IToolsetLifecycle
{
    public string ToolsetId => PaintLimits.ToolsetId;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        persistence.Start();
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        persistence.Flush();
        return Task.CompletedTask;
    }
}
