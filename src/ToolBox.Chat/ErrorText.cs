using ToolBox.Chat.Sse;

namespace ToolBox.Chat;

/// <summary>Every message a user can see for a server problem, keyed by the stable <c>code</c> (never by prose).</summary>
public static class ErrorText
{
    /// <summary>The pinned exit code for problems that end the program, or null when the session can go on.</summary>
    public static int? ExitCodeFor(string code) => code switch
    {
        "toolset-off" => ExitCodes.FriendsOff,
        FriendsApi.Unauthorized or FriendsApi.UnexpectedResponse => ExitCodes.HostUnreachable,
        _ => null,
    };

    public static string ForProblem(ApiException ex) => ex.Code switch
    {
        "toolset-off" => "AI Friends is off. Turn it on in the Tool_Box app, then try again.",
        "unknown-conversation" => "That conversation no longer exists. Type /new to start another.",
        "unknown-character" => "There's no character with that id.",
        "model-profile-missing" => "That model profile doesn't exist. Type /model to list the profiles.",
        "busy" => "That conversation is still generating a reply (maybe in another window). Wait, or press Ctrl-C there to cancel it.",
        "empty-message" => "Write something to send.",
        "nothing-to-regenerate" => "There's no unanswered message to retry.",
        "payload-too-large" => "That message is too long to send (the limit is 64 KiB).",
        "invalid-limit" or "invalid-cursor" => "The host did not accept that history request.",
        FriendsApi.Unauthorized => "The host rejected the admin token. Was it rotated? Restart toolbox-chat.",
        FriendsApi.UnexpectedResponse => $"Unexpected response from the host (HTTP {ex.Status}).",
        _ => $"The host refused the request ({ex.Code}): {ex.Title}",
    };

    /// <summary>Lines for an <c>error</c> event. The not-saved marker is added by the renderer.</summary>
    public static IReadOnlyList<string> ForStreamError(string code, string message)
    {
        switch (code)
        {
            case "model-not-pulled":
            {
                // The server's message ends with "Run: ollama pull <tag>"; put the command on its own copy-pasteable line.
                int at = message.IndexOf("Run: ", StringComparison.Ordinal);
                return at < 0
                    ? [message]
                    : [message[..at].Trim(), "  " + message[(at + "Run: ".Length)..].Trim()];
            }
            case "model-error":
                return [$"The model failed: {message}", "Your message was kept. Type /retry to ask again."];
            case "prompt-too-large":
                return ["This conversation no longer fits the model's context. Try /new, or pick a model profile with a larger context."];
            case ChatStreamEvent.BadStreamCode:
                return [message];
            default:
                return [$"error ({code}): {message}"];
        }
    }

    public static string OllamaDown(string label) =>
        $"Ollama isn't reachable (friends.llm: {label}). Start Ollama; you can still read your history.";
}
