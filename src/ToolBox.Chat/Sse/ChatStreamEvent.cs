namespace ToolBox.Chat.Sse;

/// <summary>The events a chat reply can carry (ADR-037). Unknown events are skipped by the reader, never surfaced.</summary>
public abstract record ChatStreamEvent
{
    private ChatStreamEvent() { }
    public sealed record State(string Value) : ChatStreamEvent;
    public sealed record Token(string Text) : ChatStreamEvent;
    public sealed record Done(string MessageId, string Finish, bool Interrupted) : ChatStreamEvent;
    /// <summary><see cref="Partial"/>: tokens were already shown and were NOT saved.</summary>
    public sealed record Error(string Code, string Message, bool Partial) : ChatStreamEvent;

    public const string BadStreamCode = "bad-stream";
}
