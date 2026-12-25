namespace ToolBox.Desktop.Friends;

// Desktop's own copies of the Friends wire shapes (ADR-026: Desktop references Core only, never the toolset).
// Only the fields the page reads are declared; the serializer ignores the rest. A contract test against the real
// Host (tests/ToolBox.Desktop.Tests/Friends) is the guard that these still match.

/// <summary><c>GET /friends/status</c> and <c>POST /friends/recheck</c>: the Ollama label ("ok" or "unavailable: …", never a URL).</summary>
public sealed record FriendsStatusDto(string? Llm);

/// <summary>One character as the list route sends it. <see cref="Provenance"/> is "authored" or "imported".</summary>
public sealed record CharacterDto(
    string Id, string Name, string? Description, string? DefaultModelId, string? Provenance, string? TrustedBy)
{
    public bool IsImported => string.Equals(Provenance, "imported", StringComparison.OrdinalIgnoreCase);
}

public sealed record CharactersDto(List<CharacterDto>? Items, List<string>? Warnings);

/// <summary>A model profile. <see cref="Pulled"/> is null when Ollama could not be asked.</summary>
public sealed record ModelProfileDto(string Id, string? Provider, string? Model, bool? Pulled);

public sealed record ModelsDto(List<ModelProfileDto>? Profiles, List<string>? Installed, string? Ollama, List<string>? Warnings);
