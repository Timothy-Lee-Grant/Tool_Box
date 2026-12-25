namespace ToolBox.Desktop.Friends;

/// <summary>
/// What an editor needs from the page: a connected client (or null), a way to say "the toolset is off", and a callback after
/// a change so the page reloads its lists and selects <c>selectId</c> (a character id, or null).
/// </summary>
public sealed record EditorContext(
    Func<CancellationToken, Task<FriendsClient?>> Connect,
    Action ToolsetOff,
    Func<string?, Task> Changed);
