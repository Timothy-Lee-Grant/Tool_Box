using ToolBox.Core.Toolsets;

namespace ToolBox.Paint;

/// <summary>
/// Paint's live view of its settings (ADR-033). <see cref="Current"/> re-reads on every call, so a settings
/// change applies to the next tool call without restarting anything. A lowered limit only refuses NEW work:
/// nothing here, and nothing a tool does with it, ever deletes an existing painting.
/// </summary>
public sealed class PaintLimits(IToolsetSettingsSource source)
{
    public const string ToolsetId = "paint";

    public PaintSettings Current => PaintSettings.From(source.Get(ToolsetId));

    /// <summary>True when one more stroke fits under the current limit. Never trims anything.</summary>
    public bool CanAddStroke(int existingStrokes) => existingStrokes < Current.MaxStrokes;
}
