using System.Text.Json;

namespace ToolBox.Chat;

// Chat's own copies of the wire shapes (Chat cannot reference the Friends toolset). A contract test in
// ToolBox.Host.Tests parses the real host's answers with these, so drift fails CI.

public sealed record CharacterDto(string Id, string Name, string? DefaultModelId);
public sealed record ModelDto(string Id, string Model, bool? Pulled);
public sealed record ConversationDto(string Id, string CharacterId, string ModelId, string Title, DateTimeOffset UpdatedAt);
public sealed record ConversationItemDto(ConversationDto Header, DateTimeOffset LastActivity);
public sealed record MessageDto(string Id, DateTimeOffset At, string Role, string Text, bool Interrupted = false)
{
    public const string RoleUser = "user", RoleAssistant = "assistant", RoleSystemNote = "system-note";
}
public sealed record ConversationPage(ConversationDto? Conversation, IReadOnlyList<MessageDto> Messages, bool HasMore, IReadOnlyList<string> Warnings);
public sealed record CreatedConversation(ConversationDto Conversation, IReadOnlyList<MessageDto> Messages);
public sealed record ModelList(IReadOnlyList<ModelDto> Profiles, string? Ollama);

public static class WireJson
{
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web);
}
