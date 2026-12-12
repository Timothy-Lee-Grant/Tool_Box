namespace ToolBox.Core.Toolsets;

/// <summary>
/// Where a toolset may keep its own files (ADR-034). The Host implements it so every toolset's data lives next to
/// the desired-state file, which means a test or a manual check that overrides <c>Desired:Path</c> moves all
/// toolset data with it. Core knows no toolset (ADR-003): it only hands out a directory per id.
/// </summary>
public interface IToolsetStorage
{
    /// <summary>
    /// The directory for <paramref name="toolsetId"/>: <c>&lt;directory of the desired-state file&gt;/&lt;toolsetId&gt;/</c>.
    /// The directory is NOT created; the caller creates it lazily on first save, so a toolset that never saves
    /// leaves no trace. Throws <see cref="ArgumentException"/> unless the id is lowercase letters, digits and
    /// '-', so an id can never point outside the storage root.
    /// </summary>
    string DirectoryFor(string toolsetId);
}
