using ToolBox.Core.Toolsets;
using ToolBox.Paint.Live;

namespace ToolBox.Paint;

/// <summary>
/// What "on" and "off" mean for Paint (#166, #168). Start loads the saved painting the first time in this process
/// (never again, so off -> on keeps the in-memory canvas), then starts the live viewer; Stop stops the viewer (releasing its
/// port) and flushes any pending save. A viewer that cannot bind never fails Start (ADR-016, ADR-041): it reports itself
/// unavailable and the tools keep working. Registration itself does nothing (ADR-018).
/// </summary>
public sealed class PaintLifecycle(PaintPersistence persistence, PaintLiveViewer? viewer = null) : IToolsetLifecycle
{
    public string ToolsetId => PaintLimits.ToolsetId;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        persistence.Start();
        if (viewer is not null) await viewer.StartAsync(cancellationToken);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try { if (viewer is not null) await viewer.StopAsync(cancellationToken); }
        finally { persistence.Flush(); }
    }
}
