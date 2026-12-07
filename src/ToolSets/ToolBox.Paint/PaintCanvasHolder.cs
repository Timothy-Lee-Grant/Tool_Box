namespace ToolBox.Paint;

/// <summary>
/// PLACEHOLDER for the painting (P-D replaces it with the stroke list). It exists now to pin one rule: the
/// painting is a singleton that outlives the toolset being switched off and on, like VoxelWorld (ADR-018).
/// Paint has no lifecycle, so off/on only closes and opens the gate and never touches this object.
/// Disk persistence arrives with the stroke list in P-D and S3.
/// </summary>
public sealed class PaintCanvasHolder
{
    private long _revision;

    /// <summary>Counts changes to the painting. Stands in for "the painting has content".</summary>
    public long Revision => Interlocked.Read(ref _revision);

    public long Bump() => Interlocked.Increment(ref _revision);
}
