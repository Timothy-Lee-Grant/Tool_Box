using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace ToolBox.Friends;

/// <summary>Everything the builder needs. <see cref="History"/> ends with the message being answered.</summary>
public sealed record PromptInput(
    Character Character, UserProfile User, string SystemTemplate,
    IReadOnlyList<Message> History, ModelProfile Model, double EstimateFactor = 1.0);

/// <param name="EstimatedTokens">The counter's own estimate for the whole prompt, NOT scaled by the correction factor
/// (the engine compares it with the real count to learn the factor).</param>
public sealed record PromptResult(
    IReadOnlyList<ChatMessage> Messages, int EstimatedTokens, int DroppedHistoryTurns, bool ExamplesDropped);

/// <summary>The prompt can't be built within the model's context. <see cref="Code"/> is stable; the message is for people.</summary>
public sealed class PromptTooLargeException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>
/// Turns a character, a model profile and a history into the messages for one model call (brainstorm 006 §2.7):
/// system template, then example dialogue as real turns, then history oldest first, then the post-history instruction, then the newest user message LAST
/// (the user turn must be final or some chat templates make the model emit a stray "assistant" line).
/// <para>Budget = NumCtx − reply reserve − fixed parts. The reserve is min(1024, NumCtx/4). The correction factor scales
/// the PROMPT estimate (our estimate × factor), never the reserve. Trimming order: never the newest message; oldest history
/// turns first (the greeting is an ordinary turn); then the examples; and only then a clear error. The system prompt is never cut.</para>
/// </summary>
public sealed partial class PromptBuilder(ITokenCounter counter)
{
    public const int MaxReplyReserve = 1024;
    /// <summary>Per-message framing overhead (role markers) in estimated tokens.</summary>
    public const int MessageOverhead = 4;

    public static int ReplyReserve(int numCtx) => Math.Min(MaxReplyReserve, numCtx / 4);

    [GeneratedRegex(@"\{\{\s*([A-Za-z_]+)\s*\}\}")]
    private static partial Regex MacroPattern();

    /// <summary>Replaces known macros (case-insensitive); an unknown macro is left exactly as written.</summary>
    public static string Expand(string text, IReadOnlyDictionary<string, string> vars) =>
        MacroPattern().Replace(text ?? "", m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : m.Value);

    public PromptResult Build(PromptInput input)
    {
        var c = input.Character;
        string userName = string.IsNullOrWhiteSpace(input.User.Name) ? "User" : input.User.Name;
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["char"] = c.Name, ["user"] = userName };
        // Fields are expanded first and then inserted, so a macro inside a description works and nothing is expanded twice.
        var vars = new Dictionary<string, string>(names, StringComparer.OrdinalIgnoreCase)
        {
            ["description"] = Expand(c.Description, names),
            ["personality"] = Expand(c.Personality, names),
            ["scenario"] = Expand(c.Scenario, names),
            ["user_about"] = Expand(input.User.About ?? "", names),
        };
        string template = string.IsNullOrWhiteSpace(c.SystemTemplate) ? input.SystemTemplate : c.SystemTemplate!;
        string system = Collapse(Expand(template, vars));
        string post = Expand(string.IsNullOrWhiteSpace(c.PostHistory) ? FriendsSeedData.DefaultPostHistory : c.PostHistory!, names).Trim();

        // Examples: real turns when the card parsed; otherwise the raw mes_example text rides in the system block.
        var exampleMessages = c.ExampleDialogue
            .Select(t => new ChatMessage(t.Role == "assistant" ? ChatRole.Assistant : ChatRole.User, Expand(t.Text, names)))
            .ToList();
        string? rawExamples = null;
        if (exampleMessages.Count == 0
            && c.Unknown?["data"]?["mes_example"] is { } raw && raw.GetValueKind() == System.Text.Json.JsonValueKind.String
            && !string.IsNullOrWhiteSpace(raw.GetValue<string>()))
            rawExamples = "Example conversation:\n" + Expand(raw.GetValue<string>(), names).Trim();

        var turns = input.History
            .Where(m => m.Role != Role.SystemNote && m.Text.Length > 0)
            .Select(m => new ChatMessage(m.Role == Role.User ? ChatRole.User : ChatRole.Assistant, m.Text))
            .ToList();
        if (turns.Count == 0 || turns[^1].Role != ChatRole.User)
            throw new PromptTooLargeException("nothing-to-answer", "There is no user message to answer.");

        // ---- costs, in estimated tokens scaled by the correction factor ----
        int Scaled(string text) => Scale(counter.Count(text) + MessageOverhead, input.EstimateFactor);

        int numCtx = input.Model.Options.NumCtx;
        int available = numCtx - ReplyReserve(numCtx);

        var newest = turns[^1];
        int newestCost = Scaled(newest.Text!);
        int fixedCost = Scaled(system) + Scaled(post);
        if (newestCost > available)
            throw new PromptTooLargeException("message-too-long", "That message is too long for this model's context. Shorten it or choose a model with a larger context.");
        if (fixedCost + newestCost > available)
            throw new PromptTooLargeException("prompt-too-large",
                "The character's instructions plus your message don't fit this model's context. Shorten the character, shorten the message, or raise num_ctx.");

        int remaining = available - fixedCost - newestCost;
        int examplesCost = exampleMessages.Sum(m => Scaled(m.Text!)) + (rawExamples is null ? 0 : Scaled(rawExamples));
        var older = turns.Take(turns.Count - 1).ToList();

        List<ChatMessage> Pick(int budget)
        {
            var picked = new List<ChatMessage>();
            for (int i = older.Count - 1; i >= 0; i--)
            {
                int cost = Scaled(older[i].Text!);
                if (cost > budget) break;   // a contiguous suffix: the oldest turns are what goes
                budget -= cost;
                picked.Add(older[i]);
            }
            picked.Reverse();
            return picked;
        }

        bool dropExamples = examplesCost > remaining;
        var history = Pick(dropExamples ? remaining : remaining - examplesCost);
        if (!dropExamples && examplesCost > 0 && history.Count == 0 && older.Count > 0)
        {
            // No history fits next to the examples: history wins, the examples go.
            dropExamples = true;
            history = Pick(remaining);
        }
        bool hasExamples = examplesCost > 0;
        if (dropExamples) { exampleMessages.Clear(); rawExamples = null; }

        // ---- assemble ----
        var messages = new List<ChatMessage>
        {
            new(ChatRole.System, rawExamples is null ? system : system + "\n\n" + rawExamples),
        };
        messages.AddRange(exampleMessages);
        messages.AddRange(history);
        // The post-history instruction goes just BEFORE the newest user message: chat templates (llama3.x on Ollama) only
        // emit the assistant header when the last message is a user turn, otherwise the model writes "assistant" itself.
        messages.Add(new ChatMessage(ChatRole.System, post));
        messages.Add(newest);

        int estimate = messages.Sum(m => counter.Count(m.Text ?? "") + MessageOverhead);
        return new PromptResult(messages, estimate, older.Count - history.Count, hasExamples && dropExamples);
    }

    private static int Scale(int tokens, double factor) => (int)Math.Ceiling(tokens * Math.Max(1.0, factor));

    private static string Collapse(string s) => Regex.Replace(s.Trim(), @"\n{3,}", "\n\n");
}
