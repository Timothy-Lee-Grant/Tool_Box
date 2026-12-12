using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ToolBox.Friends;

// Domain shapes for AI Friends (brainstorm 006 §2.3). Plain immutable records: no disk, no model calls.
// Reserved fields (Avatar, Voice, Emotion, Embedding, Summary) exist so later steps don't change the files' shape; nothing reads them yet.

/// <summary>Where a character came from. An edit never changes it (see <see cref="Character.ApplyEdit"/>).</summary>
public enum Provenance { Authored, Imported }

public enum Role { User, Assistant, SystemNote }

public enum MemoryKind { Fact, Preference, Event, Relationship }

/// <summary>One example-dialogue turn. <see cref="Role"/> is "user" or "assistant".</summary>
public sealed record Turn(string Role, string Text);

/// <summary>Reserved (F6).</summary>
public sealed record AvatarRef(string? Image, string? VrmPath, string? IdleAnimation);

/// <summary>Reserved (F5).</summary>
public sealed record VoiceRef(string? TtsEngine, string? VoiceId, double? Speed);

/// <summary>
/// A friend. There is deliberately no "honest about being an AI" switch: in F1 that rule is always on and lives in the
/// default system template (this overrides "configurable per character" in brainstorm 006 §2.7).
/// <see cref="Unknown"/> holds every card field we don't model, at the same nesting as in the card, so cards round-trip.
/// </summary>
public sealed record Character(
    string Id, string Name,
    string Description, string Personality, string Scenario, string Greeting,
    IReadOnlyList<Turn> ExampleDialogue,
    string? SystemTemplate, string? PostHistory,
    string? DefaultModelId,
    IReadOnlyList<string> Tags,
    Provenance Provenance,
    string? TrustedBy,
    AvatarRef? Avatar,
    VoiceRef? Voice,
    JsonObject? Unknown)
{
    /// <summary>
    /// The edit rule, as a pure function: an edit keeps the stored Id, Provenance and TrustedBy and ignores the incoming
    /// ones. An imported character stays imported; only an explicit SetTrustedBy (step 2) changes trust.
    /// </summary>
    public static Character ApplyEdit(Character existing, Character incoming) =>
        incoming with { Id = existing.Id, Provenance = existing.Provenance, TrustedBy = existing.TrustedBy };
}

public sealed record ModelOptions(double? Temperature, double? TopP, double? RepeatPenalty, int NumCtx, int? Seed);

/// <summary>Our id is separate from the Ollama tag (<see cref="Model"/>). <see cref="Think"/> null means "not sent" (ADR-035).</summary>
public sealed record ModelProfile(string Id, string Provider, string Model, ModelOptions Options, string KeepAlive, bool? Think);

public sealed record UserProfile(string Name, string About);

/// <summary>The header line of a conversation file. <see cref="Summary"/> is reserved (F2).</summary>
public sealed record Conversation(
    string Id, string CharacterId, string ModelId, string Title,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, string Summary);

public sealed record Usage(int PromptTokens, int CompletionTokens, long Ms);

/// <summary>
/// <see cref="ModelId"/> records which model wrote it ("" for user messages). <see cref="Emotion"/> is reserved.
/// <see cref="Interrupted"/> is true for a reply the user cut off; it is omitted from the file when false, so older files load unchanged.
/// </summary>
public sealed record Message(
    string Id, DateTimeOffset At, Role Role, string Text, string ModelId, string? Emotion, Usage? Usage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Interrupted = false);

/// <summary>Defined for F2, unused until then. <see cref="Embedding"/> is reserved (F3).</summary>
public sealed record MemoryItem(
    string Id, string CharacterId, string Text, MemoryKind Kind,
    IReadOnlyList<string> SourceMessageIds, int Importance,
    DateTimeOffset CreatedAt, DateTimeOffset? LastUsedAt, float[]? Embedding);

/// <summary>Serializer settings for the domain records: camelCase names, enums as lowercase text ("system-note"), nulls omitted.</summary>
public static class FriendsJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}
