using ToolBox.Core.Toolsets;

namespace ToolBox.Host;

/// <summary>
/// <see cref="IToolsetStorage"/> rooted at the directory of the resolved desired-state file (ADR-034).
/// </summary>
internal sealed class HostToolsetStorage : IToolsetStorage
{
    private readonly string _root;

    public HostToolsetStorage(string desiredStatePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(desiredStatePath);
        _root = Path.GetDirectoryName(Path.GetFullPath(desiredStatePath))
            ?? throw new ArgumentException("The desired-state path has no directory.", nameof(desiredStatePath));
    }

    public string DirectoryFor(string toolsetId)
    {
        if (!IsValidId(toolsetId))
            throw new ArgumentException("A toolset id is lowercase letters, digits and '-'.", nameof(toolsetId));
        return Path.Combine(_root, toolsetId) + Path.DirectorySeparatorChar;
    }

    private static bool IsValidId(string? id) =>
        !string.IsNullOrEmpty(id) && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-')
        && id[0] != '-';
}
