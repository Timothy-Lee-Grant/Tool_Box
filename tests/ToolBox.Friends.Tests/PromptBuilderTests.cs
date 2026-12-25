using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace ToolBox.Friends.Tests;

public sealed class PromptBuilderTests
{
    /// <summary>One character is one token, so the arithmetic in these tests is exact.</summary>
    private sealed class LenCounter : ITokenCounter { public int Count(string text) => text.Length; }

    private static readonly PromptBuilder Builder = new(new LenCounter());

    private static ModelProfile Model(int numCtx) =>
        new("m", "ollama", "tag", new ModelOptions(null, null, null, numCtx, null), "10m", null);

    private static Character Char(string description = "", IReadOnlyList<Turn>? examples = null, JsonObject? unknown = null,
        string scenario = "", string post = "POST") =>
        new("mira", "Mira", description, "", scenario, "", examples ?? [], null, post, null, [], Provenance.Authored, null, null, null, unknown);

    private static Message Msg(Role role, string text) => new("m", DateTimeOffset.UnixEpoch, role, text, role == Role.User ? "" : "m", null, null);

    private static string Text(int n, char c = 'x') => new(c, n);

    private static PromptResult Build(Character c, IReadOnlyList<Message> history, int numCtx = 1000, string template = "SYS", double factor = 1.0) =>
        Builder.Build(new PromptInput(c, new UserProfile("Alex", ""), template, history, Model(numCtx), factor));

    // numCtx 500 => reserve 125, available 375. "SYS" costs 7, "POST" 8, a 10-char newest message 14 => 346 left.
    private static List<Message> Chat(int olderTurns, int turnLength = 100)
    {
        var l = new List<Message>();
        for (int i = 0; i < olderTurns; i++)
            l.Add(Msg(i % 2 == 0 ? Role.Assistant : Role.User, Text(turnLength, (char)('a' + i))));
        l.Add(Msg(Role.User, Text(10, 'n')));
        return l;
    }

    [Fact]
    public void Order_is_system_examples_history_then_the_post_history_instruction_then_the_newest_user_message_last()
    {
        var c = Char(examples: [new Turn("user", "exq"), new Turn("assistant", "exa")]);
        var r = Build(c, [Msg(Role.Assistant, "greeting"), Msg(Role.User, "hello")]);

        Assert.Equal([ChatRole.System, ChatRole.User, ChatRole.Assistant, ChatRole.Assistant, ChatRole.System, ChatRole.User],
            r.Messages.Select(m => m.Role));
        Assert.Equal(["SYS", "exq", "exa", "greeting", "POST", "hello"], r.Messages.Select(m => m.Text));
    }

    private static void AssertUserLastAndPostSecondToLast(PromptResult r)
    {
        Assert.Equal(ChatRole.User, r.Messages[^1].Role);
        Assert.Equal(ChatRole.System, r.Messages[^2].Role);
        Assert.Equal("POST", r.Messages[^2].Text);
    }

    [Fact]
    public void The_last_message_is_always_the_newest_user_message_with_post_history_just_before_it()
    {
        AssertUserLastAndPostSecondToLast(Build(Char(), [Msg(Role.User, "hello")]));
        AssertUserLastAndPostSecondToLast(Build(Char(), Chat(6), numCtx: 500));   // after trimming
        var unknown = new JsonObject { ["data"] = new JsonObject { ["mes_example"] = "{{user}}: hi\n{{char}}: hey" } };
        AssertUserLastAndPostSecondToLast(Build(Char(unknown: unknown), [Msg(Role.User, "hello")]));   // raw mes_example
    }

    [Fact]
    public void Trimming_drops_the_oldest_history_turns_first_and_the_greeting_is_an_ordinary_turn()
    {
        var history = Chat(6);   // the first one plays the greeting
        var r = Build(Char(), history, numCtx: 500);

        string[] kept = r.Messages.Skip(1).Take(r.Messages.Count - 3).Select(m => m.Text![0].ToString()).ToArray();
        Assert.Equal(["d", "e", "f"], kept);   // a, b, c (the greeting) dropped
        Assert.Equal(3, r.DroppedHistoryTurns);
        Assert.Equal("n", r.Messages[^1].Text![0].ToString());   // the newest is always kept
    }

    [Fact]
    public void When_no_history_fits_next_to_the_examples_the_examples_are_dropped_next()
    {
        // Examples cost 260; history gets 346 - 260 = 86 which is less than one turn (104), so the examples go.
        var c = Char(examples: [new Turn("user", Text(126, 'p')), new Turn("assistant", Text(126, 'q'))]);
        var r = Build(c, Chat(6), numCtx: 500);

        Assert.True(r.ExamplesDropped);
        Assert.DoesNotContain(r.Messages, m => m.Text!.StartsWith('p'));
        Assert.Equal(3, r.Messages.Count - 3);   // system, post and the newest are the other three
    }

    [Fact]
    public void Examples_are_kept_while_some_history_still_fits_beside_them()
    {
        var c = Char(examples: [new Turn("user", Text(50, 'p')), new Turn("assistant", Text(50, 'q'))]);   // cost 108
        var r = Build(c, Chat(6), numCtx: 500);   // history gets 346 - 108 = 238: two turns

        Assert.False(r.ExamplesDropped);
        Assert.Equal(2 + 2 + 3, r.Messages.Count);
    }

    [Fact]
    public void A_newest_message_that_cannot_fit_alone_fails_clearly_and_is_never_trimmed()
    {
        var history = new List<Message> { Msg(Role.User, Text(500)) };
        var ex = Assert.Throws<PromptTooLargeException>(() => Build(Char(), history, numCtx: 500));
        Assert.Equal("message-too-long", ex.Code);
        Assert.Contains("too long for this model's context", ex.Message);
    }

    [Fact]
    public void A_system_prompt_that_cannot_fit_fails_and_is_never_cut()
    {
        var history = new List<Message> { Msg(Role.User, "hi") };
        var ex = Assert.Throws<PromptTooLargeException>(() =>
            Build(Char(description: Text(400)), history, numCtx: 500, template: "{{description}}"));
        Assert.Equal("prompt-too-large", ex.Code);
    }

    [Fact]
    public void The_correction_factor_scales_the_prompt_estimate_not_the_reply_reserve()
    {
        Assert.Equal(125, PromptBuilder.ReplyReserve(500));
        Assert.Equal(1024, PromptBuilder.ReplyReserve(32768));

        int Kept(double f) => Build(Char(), Chat(6), numCtx: 500, factor: f).Messages.Count - 3;

        Assert.Equal(3, Kept(1.0));
        // factor 1.5: fixed 23 + newest 21 out of 375 leaves 331; a turn costs 156, so two fit.
        // (A scaled reserve would leave 268 and only one would fit.)
        Assert.Equal(2, Kept(1.5));
    }

    [Fact]
    public void The_estimate_in_the_result_is_the_raw_counter_value_not_the_scaled_one()
    {
        var plain = Build(Char(), Chat(1), factor: 1.0);
        var scaled = Build(Char(), Chat(1), factor: 2.0);
        Assert.Equal(plain.EstimatedTokens, scaled.EstimatedTokens);
    }

    [Fact]
    public void An_interrupted_reply_stays_in_the_history()
    {
        var partial = Msg(Role.Assistant, "half a sent") with { Interrupted = true };
        var r = Build(Char(), [partial, Msg(Role.User, "go on")]);
        Assert.Contains(r.Messages, m => m.Text == "half a sent");
    }

    [Fact]
    public void A_non_canonical_mes_example_rides_in_the_system_block_with_macros_substituted()
    {
        var unknown = new JsonObject { ["data"] = new JsonObject { ["mes_example"] = "{{user}}: hi there\n{{char}}: *waves* hey, odd format" } };
        var r = Build(Char(unknown: unknown), [Msg(Role.User, "hello")]);

        string system = r.Messages[0].Text!;
        Assert.Contains("Alex: hi there", system);
        Assert.Contains("Mira: *waves* hey, odd format", system);
        Assert.DoesNotContain("{{", system);
        Assert.Equal(3, r.Messages.Count);   // system, the user message, post-history: no example turns were invented
    }

    [Fact]
    public void Real_example_turns_win_over_a_raw_mes_example()
    {
        var unknown = new JsonObject { ["data"] = new JsonObject { ["mes_example"] = "RAW" } };
        var r = Build(Char(examples: [new Turn("user", "q")], unknown: unknown), [Msg(Role.User, "hello")]);
        Assert.DoesNotContain("RAW", r.Messages[0].Text);
    }

    [Fact]
    public void Macros_expand_everywhere_and_an_unknown_macro_is_left_as_written()
    {
        var c = Char(description: "{{char}} likes {{FOO}}", scenario: "{{user}} arrives", post: "Reply as {{char}} to {{user}}.");
        var r = Build(c, [Msg(Role.User, "hi")], template: "I am {{char}}. {{description}} {{scenario}}");

        Assert.Equal("I am Mira. Mira likes {{FOO}} Alex arrives", r.Messages[0].Text);
        Assert.Equal("Reply as Mira to Alex.", r.Messages[^2].Text);
    }

    [Fact]
    public void A_character_template_overrides_the_default()
    {
        var c = Char() with { SystemTemplate = "MINE {{char}}" };
        Assert.Equal("MINE Mira", Build(c, [Msg(Role.User, "hi")]).Messages[0].Text);
    }
}
