namespace ToolBox.Friends;

/// <summary>Why a reply ended, in our own words. Mapped from the model library's finish reason, never from a vendor string.</summary>
public enum FinishKind { Stop, Length, Other }

/// <summary>
/// The whole event vocabulary of brainstorm 006 §2.6, as a closed set (the base constructor is private, so nothing outside
/// this file can add a case). F1 emits only <see cref="State"/>, <see cref="Token"/>, <see cref="Done"/> and <see cref="Error"/>;
/// the rest are defined now because the avatar will listen to this stream later.
/// </summary>
public abstract record ChatEvent
{
    private ChatEvent() { }

    /// <summary><c>thinking</c>, <c>speaking</c> or <c>idle</c>.</summary>
    public sealed record State(string Value) : ChatEvent;
    public sealed record Token(string Text) : ChatEvent;
    /// <summary>
    /// <see cref="Interrupted"/> is true only when the user cut the reply off. A reply the model itself cut short has
    /// <see cref="Finish"/> = <see cref="FinishKind.Length"/> and is not interrupted.
    /// </summary>
    public sealed record Done(string MessageId, Usage? Usage, FinishKind Finish, bool Interrupted) : ChatEvent;
    /// <summary>A plain-language <see cref="Message"/> and a stable <see cref="Code"/> for the caller to map (problem+json in F-E).</summary>
    public sealed record Error(string Code, string Message) : ChatEvent;

    // Not emitted in F1.
    public sealed record Emotion(string Name, double Intensity) : ChatEvent;
    public sealed record Memory(IReadOnlyList<string> Added) : ChatEvent;
    public sealed record Audio(string ChunkRef) : ChatEvent;
    public sealed record Viseme(string Name, double AtSeconds) : ChatEvent;
}

/// <summary>A second send on a conversation that is already generating. F-E maps it to 409 busy.</summary>
public sealed class ConversationBusyException(string conversationId)
    : InvalidOperationException($"Conversation {conversationId} is already generating a reply. Wait for it to finish or cancel it.")
{
    public string ConversationId { get; } = conversationId;
}
