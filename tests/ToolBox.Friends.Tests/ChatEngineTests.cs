using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ToolBox.Friends.Tests;

public sealed class ChatEngineTests
{
    private static readonly TimeSpan Overall = TimeSpan.FromSeconds(30);

    // ---- fakes ----

    private delegate IAsyncEnumerable<ChatResponseUpdate> Script(IReadOnlyList<ChatMessage> messages, CancellationToken ct);

    private sealed class FakeClient(Script script, Action<IReadOnlyList<ChatMessage>> seen) : IChatClient
    {
        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var list = messages.ToList();
            seen(list);
            return script(list, cancellationToken);
        }
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeClients : IChatClientFactory
    {
        public Script Script { get; set; } = (_, _) => Tokens("hi");
        public Func<Exception, bool> NotInstalled { get; set; } = _ => false;
        public List<string> ModelsUsed { get; } = [];
        public List<IReadOnlyList<ChatMessage>> Prompts { get; } = [];
        public IChatClient Create(ModelProfile profile) { ModelsUsed.Add(profile.Id); return new FakeClient(Script, Prompts.Add); }
        public ChatOptions OptionsFor(ModelProfile profile) => new();
        public bool IsModelNotInstalled(Exception error) => NotInstalled(error);
    }

    private sealed class FakeStatus : IFriendsLlmStatus
    {
        public int Oks, Rechecks;
        public void MarkOk() => Oks++;
        public Task RecheckAsync(CancellationToken cancellationToken) { Rechecks++; return Task.CompletedTask; }
    }

    private sealed class ListLogger : ILogger<ChatEngine>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        { if (logLevel == LogLevel.Warning) Warnings.Add(formatter(state, exception)); }
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Tokens(params string[] pieces)
    {
        foreach (var p in pieces) yield return new ChatResponseUpdate(ChatRole.Assistant, p);
        await Task.CompletedTask;
    }

    private static ChatResponseUpdate Final(ChatFinishReason reason, long? prompt = null, long? completion = null)
    {
        var u = new ChatResponseUpdate { FinishReason = reason };
        if (prompt is not null || completion is not null)
            u.Contents.Add(new UsageContent(new UsageDetails { InputTokenCount = prompt, OutputTokenCount = completion }));
        return u;
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> WithFinal(ChatResponseUpdate final, params string[] pieces)
    {
        foreach (var p in pieces) yield return new ChatResponseUpdate(ChatRole.Assistant, p);
        yield return final;
        await Task.CompletedTask;
    }

    private sealed class Rig : IDisposable
    {
        public TempStorage Storage { get; } = new();
        public FakeClients Clients { get; } = new();
        public FakeStatus Status { get; } = new();
        public ListLogger Logger { get; } = new();
        public ConversationStore Conversations { get; }
        public ModelProfileStore Models { get; }
        public ChatEngine Engine { get; private set; } = null!;
        public string ConversationId { get; private set; } = "";

        public Rig()
        {
            var files = Storage.Files();
            Conversations = new ConversationStore(files);
            Models = new ModelProfileStore(files);
            new FriendsSeeder(files).EnsureSeededAsync().GetAwaiter().GetResult();
            Engine = new ChatEngine(new CharacterStore(files), Models, new UserProfileStore(files), Conversations, files,
                new PromptBuilder(new CharsPerFourTokenCounter()), Clients, Status, Logger);
            ConversationId = Conversations.CreateAsync("juniper", "llama-3b", "t").GetAwaiter().GetResult().Id;
        }

        public async Task<List<ChatEvent>> Drain(IAsyncEnumerable<ChatEvent> stream)
        {
            using var cts = new CancellationTokenSource(Overall);
            var l = new List<ChatEvent>();
            await foreach (var e in stream.WithCancellation(cts.Token)) l.Add(e);
            return l;
        }

        public Task<List<ChatEvent>> Send(string text) => Drain(Engine.SendAsync(ConversationId, text));
        public async Task<IReadOnlyList<Message>> Saved() => (await Conversations.GetAsync(ConversationId)).Value!.Messages;
        public void Dispose() => Storage.Dispose();
    }

    // ---- the happy path ----

    [Fact]
    public async Task A_send_streams_state_and_tokens_then_saves_the_reply_with_its_usage_and_model()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Stop, 40, 5), "Hel", "lo");

        var events = await rig.Send("hi there");

        Assert.Equal(["thinking", "speaking"], events.OfType<ChatEvent.State>().Take(2).Select(s => s.Value));
        Assert.Equal(["Hel", "lo"], events.OfType<ChatEvent.Token>().Select(t => t.Text));
        var done = Assert.Single(events.OfType<ChatEvent.Done>());
        Assert.False(done.Interrupted);
        Assert.Equal(FinishKind.Stop, done.Finish);
        Assert.Equal("idle", ((ChatEvent.State)events[^1]).Value);

        var saved = await rig.Saved();
        Assert.Equal([Role.User, Role.Assistant], saved.Select(m => m.Role));
        Assert.Equal("hi there", saved[0].Text);
        Assert.Equal("Hello", saved[1].Text);
        Assert.Equal("llama-3b", saved[1].ModelId);
        Assert.Equal(40, saved[1].Usage!.PromptTokens);
        Assert.Equal(5, saved[1].Usage!.CompletionTokens);
        Assert.Equal(saved[1].Id, done.MessageId);
        Assert.False(saved[1].Interrupted);
        Assert.Equal(1, rig.Status.Oks);
    }

    [Fact]
    public async Task The_prompt_sent_to_the_model_ends_with_the_user_message_preceded_by_the_post_history_instruction()
    {
        using var rig = new Rig();
        await rig.Send("hello Juniper");

        var prompt = rig.Clients.Prompts.Single();
        Assert.Equal(ChatRole.System, prompt[0].Role);
        Assert.Equal(ChatRole.User, prompt[^1].Role);
        Assert.Equal("hello Juniper", prompt[^1].Text);
        Assert.Equal(ChatRole.System, prompt[^2].Role);
        Assert.Contains("No emojis", prompt[^2].Text);
    }

    [Fact]
    public async Task A_length_stop_reaches_done_and_is_not_interrupted()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Length), "cut off mid");

        var done = (await rig.Send("hi")).OfType<ChatEvent.Done>().Single();

        Assert.Equal(FinishKind.Length, done.Finish);
        Assert.False(done.Interrupted);
        Assert.False((await rig.Saved())[1].Interrupted);
    }

    [Fact]
    public async Task Switching_the_conversations_model_is_reflected_in_each_messages_ModelId()
    {
        using var rig = new Rig();
        await rig.Send("one");
        await rig.Conversations.SetModelAsync(rig.ConversationId, "qwen-4b");
        await rig.Send("two");

        var replies = (await rig.Saved()).Where(m => m.Role == Role.Assistant).ToList();
        Assert.Equal(["llama-3b", "qwen-4b"], replies.Select(m => m.ModelId));
        Assert.Equal(["llama-3b", "qwen-4b"], rig.Clients.ModelsUsed);
    }

    // ---- cancellation ----

    private static async IAsyncEnumerable<ChatResponseUpdate> ThenHang(Action<CancellationToken> onCt, [EnumeratorCancellation] CancellationToken ct, params string[] pieces)
    {
        onCt(ct);
        foreach (var p in pieces) yield return new ChatResponseUpdate(ChatRole.Assistant, p);
        await Task.Delay(Timeout.Infinite, ct);   // the model is still "thinking" until cancelled
    }

    [Fact]
    public async Task Cancelling_mid_stream_saves_the_partial_as_interrupted_and_stops_the_model_call()
    {
        using var rig = new Rig();
        CancellationToken modelToken = default;
        rig.Clients.Script = (_, ct) => ThenHang(t => modelToken = t, ct, "Hel", "lo ");
        using var cts = new CancellationTokenSource(Overall);
        var events = new List<ChatEvent>();

        await foreach (var e in rig.Engine.SendAsync(rig.ConversationId, "hi", cts.Token))
        {
            events.Add(e);
            if (e is ChatEvent.Token { Text: "lo " }) cts.Cancel();
        }

        Assert.True(modelToken.IsCancellationRequested);
        var done = Assert.Single(events.OfType<ChatEvent.Done>());
        Assert.True(done.Interrupted);
        var saved = await rig.Saved();
        Assert.Equal("Hello ", saved[1].Text);
        Assert.True(saved[1].Interrupted);
        // the lock is free again
        rig.Clients.Script = (_, _) => Tokens("fine");
        await rig.Send("again");
    }

    [Fact]
    public async Task A_stream_that_just_ends_quietly_after_cancel_is_also_interrupted()
    {
        using var rig = new Rig();
        using var cts = new CancellationTokenSource(Overall);
        rig.Clients.Script = (_, _) => QuietEnd(cts);
        await rig.Drain(rig.Engine.SendAsync(rig.ConversationId, "hi", cts.Token));

        var m = (await rig.Saved())[1];
        Assert.Equal("par", m.Text);
        Assert.True(m.Interrupted);
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> QuietEnd(CancellationTokenSource cts)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant, "par");
        cts.Cancel();
        await Task.CompletedTask;   // ends without throwing, like OllamaSharp may
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> ThenThrowIo(Action? afterTokens, params string[] pieces)
    {
        foreach (var p in pieces) yield return new ChatResponseUpdate(ChatRole.Assistant, p);
        afterTokens?.Invoke();
        await Task.CompletedTask;
        throw new IOException("The response ended prematurely.");
    }

    [Fact]
    public async Task An_IOException_after_the_caller_cancelled_is_cancellation_not_a_model_error()
    {
        using var rig = new Rig();
        using var cts = new CancellationTokenSource(Overall);
        rig.Clients.Script = (_, _) => ThenThrowIo(cts.Cancel, "Hel", "lo");

        var events = await rig.Drain(rig.Engine.SendAsync(rig.ConversationId, "hi", cts.Token));

        Assert.Empty(events.OfType<ChatEvent.Error>());
        Assert.True(Assert.Single(events.OfType<ChatEvent.Done>()).Interrupted);
        var m = (await rig.Saved())[1];
        Assert.Equal("Hello", m.Text);
        Assert.True(m.Interrupted);
        Assert.Equal(0, rig.Status.Rechecks);
    }

    [Fact]
    public async Task The_same_IOException_without_cancellation_is_still_a_model_error()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => ThenThrowIo(null, "Hel", "lo");

        var events = await rig.Send("hi");

        Assert.Equal("model-error", Assert.Single(events.OfType<ChatEvent.Error>()).Code);
        Assert.Empty(events.OfType<ChatEvent.Done>());
        Assert.Equal([Role.User], (await rig.Saved()).Select(m => m.Role));
        Assert.Equal(1, rig.Status.Rechecks);
    }

    [Fact]
    public async Task Cancelling_before_any_token_saves_no_reply_but_keeps_the_user_message()
    {
        using var rig = new Rig();
        using var cts = new CancellationTokenSource(Overall);
        rig.Clients.Script = (_, ct) => ThenHang(_ => cts.Cancel(), ct);

        var events = new List<ChatEvent>();
        await foreach (var e in rig.Engine.SendAsync(rig.ConversationId, "hi", cts.Token)) events.Add(e);

        var saved = await rig.Saved();
        Assert.Equal([Role.User], saved.Select(m => m.Role));
        Assert.Empty(events.OfType<ChatEvent.Done>());
        Assert.Empty(events.OfType<ChatEvent.Error>());
    }

    // ---- Cancel(conversationId) ----

    [Fact]
    public async Task Cancel_with_tokens_saves_the_partial_as_interrupted_and_frees_the_lock()
    {
        using var rig = new Rig();
        CancellationToken modelToken = default;
        rig.Clients.Script = (_, ct) => ThenHang(t => modelToken = t, ct, "Hel", "lo ");
        var events = new List<ChatEvent>();
        bool cancelled = false;

        await foreach (var e in rig.Engine.SendAsync(rig.ConversationId, "hi"))
        {
            events.Add(e);
            if (e is ChatEvent.Token { Text: "lo " }) cancelled = rig.Engine.Cancel(rig.ConversationId);
        }

        Assert.True(cancelled);
        Assert.True(modelToken.IsCancellationRequested);
        Assert.True(Assert.Single(events.OfType<ChatEvent.Done>()).Interrupted);
        var saved = await rig.Saved();
        Assert.Equal("Hello ", saved[1].Text);
        Assert.True(saved[1].Interrupted);
        rig.Clients.Script = (_, _) => Tokens("fine");
        await rig.Send("again");
    }

    [Fact]
    public async Task Cancel_before_any_token_ends_with_idle_and_no_done_and_no_error()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, ct) => ThenHang(_ => { }, ct);
        var events = new List<ChatEvent>();

        await foreach (var e in rig.Engine.SendAsync(rig.ConversationId, "hi"))
        {
            events.Add(e);
            if (e is ChatEvent.State { Value: "thinking" }) Assert.True(rig.Engine.Cancel(rig.ConversationId));
        }

        Assert.Equal([Role.User], (await rig.Saved()).Select(m => m.Role));
        Assert.Empty(events.OfType<ChatEvent.Done>());
        Assert.Empty(events.OfType<ChatEvent.Error>());
        Assert.IsType<ChatEvent.State>(events[^1]);
        Assert.Equal("idle", ((ChatEvent.State)events[^1]).Value);
    }

    [Fact]
    public async Task Cancel_when_nothing_is_running_is_false_and_a_second_cancel_is_a_no_op()
    {
        using var rig = new Rig();
        Assert.False(rig.Engine.Cancel(rig.ConversationId));
        Assert.False(rig.Engine.Cancel("never-seen"));

        rig.Clients.Script = (_, ct) => ThenHang(_ => { }, ct, "a");
        await foreach (var e in rig.Engine.SendAsync(rig.ConversationId, "hi"))
            if (e is ChatEvent.Token)
            {
                Assert.True(rig.Engine.Cancel(rig.ConversationId));
                rig.Engine.Cancel(rig.ConversationId);   // second one: must not throw
            }

        Assert.False(rig.Engine.Cancel(rig.ConversationId));   // finished: nothing running
    }

    [Fact]
    public async Task Cancel_racing_the_end_of_a_reply_never_throws_and_the_lock_is_always_released()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => Tokens("a", "b", "c");
        for (int i = 0; i < 200; i++)
        {
            using var go = new ManualResetEventSlim();
            var canceller = Task.Run(() =>
            {
                go.Wait();
                for (int k = 0; k < 50; k++) rig.Engine.Cancel(rig.ConversationId);   // must never throw
            });
            var events = new List<ChatEvent>();
            await using (var it = rig.Engine.SendAsync(rig.ConversationId, $"m{i}").GetAsyncEnumerator())
            {
                go.Set();
                while (await it.MoveNextAsync()) events.Add(it.Current);
            }
            await canceller;   // surfaces any exception from Cancel
            Assert.Empty(events.OfType<ChatEvent.Error>());

            // the lock was released: the next send is accepted, not busy
            var next = rig.Engine.SendAsync(rig.ConversationId, "follow-up");
            await foreach (var _ in next) { }
        }
    }

    // ---- busy ----

    [Fact]
    public async Task A_second_send_on_a_busy_conversation_fails_at_once_with_a_clear_error()
    {
        using var rig = new Rig();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Clients.Script = (_, _) => Blocked(release.Task);

        var first = rig.Engine.SendAsync(rig.ConversationId, "one");
        await using var it = first.GetAsyncEnumerator();
        Assert.True(await it.MoveNextAsync());   // running now

        var ex = Assert.Throws<ConversationBusyException>(() => rig.Engine.SendAsync(rig.ConversationId, "two"));
        Assert.Contains("already generating", ex.Message);
        Assert.Throws<ConversationBusyException>(() => rig.Engine.RegenerateAsync(rig.ConversationId));

        release.SetResult();
        while (await it.MoveNextAsync()) { }
        await rig.Send("three");   // free again
    }

    private static async IAsyncEnumerable<ChatResponseUpdate> Blocked(Task release)
    {
        await release;
        yield return new ChatResponseUpdate(ChatRole.Assistant, "ok");
    }

    [Fact]
    public async Task Abandoning_the_stream_after_a_few_events_frees_the_lock()
    {
        using var rig = new Rig();
        await using (var it = rig.Engine.SendAsync(rig.ConversationId, "one").GetAsyncEnumerator())
            Assert.True(await it.MoveNextAsync());

        await rig.Send("two");   // would throw busy if the lock leaked
    }

    // ---- errors and retry ----

    private static async IAsyncEnumerable<ChatResponseUpdate> FailsAfter(string first)
    {
        yield return new ChatResponseUpdate(ChatRole.Assistant, first);
        await Task.Yield();
        throw new InvalidOperationException("boom");
    }

    [Fact]
    public async Task A_model_error_emits_error_saves_no_reply_and_keeps_the_users_message()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => FailsAfter("partial");

        var events = await rig.Send("hi");

        var err = Assert.Single(events.OfType<ChatEvent.Error>());
        Assert.Equal("model-error", err.Code);
        Assert.Empty(events.OfType<ChatEvent.Done>());
        Assert.Equal([Role.User], (await rig.Saved()).Select(m => m.Role));
        Assert.Equal(1, rig.Status.Rechecks);
        Assert.Equal(0, rig.Status.Oks);
    }

    [Fact]
    public async Task Regenerate_after_an_error_gives_exactly_one_user_message_and_one_reply()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => FailsAfter("partial");
        await rig.Send("hi");

        rig.Clients.Script = (_, _) => Tokens("second try");
        var events = await rig.Drain(rig.Engine.RegenerateAsync(rig.ConversationId));

        Assert.Single(events.OfType<ChatEvent.Done>());
        var saved = await rig.Saved();
        Assert.Equal([Role.User, Role.Assistant], saved.Select(m => m.Role));
        Assert.Equal("second try", saved[1].Text);
        // the retry's prompt contained the user message exactly once
        Assert.Single(rig.Clients.Prompts[^1], m => m.Role == ChatRole.User && m.Text == "hi");
        // and the user turn is last, with the post-history instruction just before it
        Assert.Equal(ChatRole.User, rig.Clients.Prompts[^1][^1].Role);
        Assert.Equal(ChatRole.System, rig.Clients.Prompts[^1][^2].Role);
    }

    [Fact]
    public async Task Regenerate_without_an_unanswered_user_message_fails_clearly()
    {
        using var rig = new Rig();
        await rig.Send("hi");

        var err = Assert.Single((await rig.Drain(rig.Engine.RegenerateAsync(rig.ConversationId))).OfType<ChatEvent.Error>());

        Assert.Equal("nothing-to-regenerate", err.Code);
        Assert.Equal(2, (await rig.Saved()).Count);
    }

    [Fact]
    public async Task A_model_that_is_not_pulled_gives_a_plain_message_naming_the_model_and_the_fix()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => FailsAfter("");
        rig.Clients.NotInstalled = _ => true;

        var err = Assert.Single((await rig.Send("hi")).OfType<ChatEvent.Error>());

        Assert.Equal("model-not-pulled", err.Code);
        Assert.Equal("Model llama3.2:3b isn't installed in Ollama. Run: ollama pull llama3.2:3b", err.Message);
    }

    [Fact]
    public async Task A_missing_model_profile_is_an_error_event_not_an_exception()
    {
        using var rig = new Rig();
        await rig.Models.DeleteAsync("llama-3b");

        var events = await rig.Send("hi");

        Assert.Equal("model-profile-missing", Assert.Single(events.OfType<ChatEvent.Error>()).Code);
        Assert.Empty(await rig.Saved());
    }

    [Fact]
    public async Task A_message_too_long_for_the_context_saves_nothing()
    {
        using var rig = new Rig();
        await rig.Models.SaveAsync(new ModelProfile("llama-3b", "ollama", "llama3.2:3b", new ModelOptions(null, null, null, 512, null), "10m", null));

        var events = await rig.Send(new string('x', 5000));

        Assert.Equal("message-too-long", Assert.Single(events.OfType<ChatEvent.Error>()).Code);
        Assert.Empty(await rig.Saved());
        Assert.Empty(rig.Clients.Prompts);
    }

    [Fact]
    public async Task A_missing_conversation_is_an_error_event()
    {
        using var rig = new Rig();
        var events = await rig.Drain(rig.Engine.SendAsync("20260101000000-abcdef", "hi"));
        Assert.Equal("conversation-not-found", Assert.Single(events.OfType<ChatEvent.Error>()).Code);
    }

    // ---- the truncation guard ----

    [Fact]
    public async Task A_real_prompt_count_above_the_estimate_raises_that_models_factor_and_logs_a_warning()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Stop, 6000, 5), "ok");

        await rig.Send("hi");

        Assert.True(rig.Engine.CorrectionFactor("llama-3b") > 1.0);
        Assert.Single(rig.Logger.Warnings);
        Assert.Contains("6000", rig.Logger.Warnings[0]);
        Assert.Equal(1.0, rig.Engine.CorrectionFactor("qwen-4b"));   // another model's tokenizer is not affected
    }

    [Fact]
    public async Task The_factor_is_capped()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Stop, 8000, 5), "ok");
        await rig.Send("hi");
        Assert.Equal(ChatEngine.MaxCorrectionFactor, rig.Engine.CorrectionFactor("llama-3b"));
    }

    [Fact]
    public async Task A_count_below_the_estimate_is_ignored_and_never_lowers_the_factor()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Stop, 3000, 5), "ok");
        await rig.Send("hi");
        double raised = rig.Engine.CorrectionFactor("llama-3b");
        Assert.True(raised > 1.0);
        rig.Logger.Warnings.Clear();

        // a prefix-cache style count: only the new tokens
        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Stop, 12, 5), "ok");
        await rig.Send("hi again");

        Assert.Equal(raised, rig.Engine.CorrectionFactor("llama-3b"));
        Assert.Empty(rig.Logger.Warnings);
    }

    [Fact]
    public async Task A_small_overshoot_within_ten_percent_does_not_warn_but_a_count_near_num_ctx_does()
    {
        using var rig = new Rig();
        int estimate = 0;
        rig.Clients.Script = (msgs, _) =>
        {
            estimate = msgs.Sum(m => (m.Text!.Length + 3) / 4 + PromptBuilder.MessageOverhead);
            return WithFinal(Final(ChatFinishReason.Stop, (long)(estimate * 1.05), 5), "ok");
        };
        await rig.Send("hi");
        Assert.Empty(rig.Logger.Warnings);

        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Stop, 8192 - 100, 5), "ok");
        await rig.Send("hi again");
        Assert.NotEmpty(rig.Logger.Warnings);
    }

    [Fact]
    public async Task A_missing_prompt_count_is_no_evidence()
    {
        using var rig = new Rig();
        rig.Clients.Script = (_, _) => WithFinal(Final(ChatFinishReason.Stop, null, 5), "ok");
        await rig.Send("hi");
        Assert.Equal(1.0, rig.Engine.CorrectionFactor("llama-3b"));
        Assert.Empty(rig.Logger.Warnings);
    }
}
