using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace ToolBox.Friends;

/// <summary>
/// The heart of AI Friends: a character, a model profile and a conversation in; a streamed, saved, cancellable reply out.
/// <list type="bullet">
/// <item>One generation per conversation: a non-blocking lock, taken eagerly, so a busy conversation throws
/// <see cref="ConversationBusyException"/> from <see cref="SendAsync"/> itself, not on the first read.</item>
/// <item>The user's message is saved once the prompt is known to fit. A model error saves no reply and keeps that message;
/// <see cref="RegenerateAsync"/> answers it later without adding a second copy.</item>
/// <item>Cancelling (a quiet stream end or an <see cref="OperationCanceledException"/>, ADR-035) saves the partial reply as
/// <c>Interrupted</c>, or nothing when no token had arrived. That save ignores the caller's cancelled token.</item>
/// <item>Ollama silently trims a prompt that exceeds <c>num_ctx</c>. After each reply the real prompt count is compared with
/// our estimate; a per-model correction factor (memory only, rises only) scales later estimates.</item>
/// </list>
/// A caller MUST enumerate the returned stream (or dispose it): the lock is released when enumeration ends or is disposed.
/// </summary>
public sealed class ChatEngine(
    ICharacterStore characters, IModelProfileStore models, IUserProfileStore users, IConversationStore conversations,
    FriendsFiles files, PromptBuilder prompts, IChatClientFactory clients, IFriendsLlmStatus llmStatus,
    ILogger<ChatEngine>? logger = null)
{
    /// <summary>The correction factor never exceeds this: a runaway estimate must not starve the history.</summary>
    public const double MaxCorrectionFactor = 3.0;
    /// <summary>A real prompt count may exceed the estimate by this much before it is worth a warning.</summary>
    public const double WarnMargin = 1.10;

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<string, double> _factors = new();   // per model profile id: the error comes from the model's tokenizer

    /// <summary>The correction factor now in force for a model profile (1.0 until a real count proves the estimate low).</summary>
    public double CorrectionFactor(string modelProfileId) => _factors.GetValueOrDefault(modelProfileId, 1.0);

    private readonly ConcurrentDictionary<string, CancellationTokenSource> _running = new();   // conversation id -> its running reply's cancel source

    /// <summary>
    /// Cancels the reply now running in a conversation, if any: the partial text is saved as interrupted, exactly as when the
    /// caller's own token is cancelled. Idempotent and race-safe: a reply that has just ended (its source already removed or
    /// disposed) counts as "nothing running". Returns whether a running reply was asked to stop.
    /// </summary>
    public bool Cancel(string conversationId)
    {
        if (conversationId is null || !_running.TryGetValue(conversationId, out var cts)) return false;
        try { cts.Cancel(); return true; }
        catch (ObjectDisposedException) { return false; }
    }

    /// <summary>True while a reply is being generated in the conversation (a snapshot: it can change right after the call).</summary>
    public bool IsRunning(string conversationId) => conversationId is not null && _running.ContainsKey(conversationId);

    public IAsyncEnumerable<ChatEvent> SendAsync(string conversationId, string text, CancellationToken ct = default) =>
        Start(conversationId, text ?? "", ct);

    /// <summary>Streams a reply to a trailing user message that has no answer yet, without appending anything new.</summary>
    public IAsyncEnumerable<ChatEvent> RegenerateAsync(string conversationId, CancellationToken ct = default) =>
        Start(conversationId, null, ct);

    private IAsyncEnumerable<ChatEvent> Start(string conversationId, string? userText, CancellationToken ct)
    {
        FriendsFiles.RequireValidId(conversationId, "conversation id");
        var gate = _gates.GetOrAdd(conversationId, _ => new SemaphoreSlim(1, 1));
        if (!gate.Wait(0)) throw new ConversationBusyException(conversationId);
        // One owner for the lock and the cancel: the source is linked to the caller's token and lives exactly as long as the lease.
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _running[conversationId] = cts;   // safe to overwrite: we hold the gate, and the previous lease removed itself before releasing it
        var lease = new Lease(gate, _running, conversationId, cts);
        return new LeasedStream(RunAsync(conversationId, userText, lease), lease);
    }

    private async IAsyncEnumerable<ChatEvent> RunAsync(
        string conversationId, string? userText, Lease lease,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken enumerationToken = default)
    {
        try
        {
            // Cancelled by the caller's token, by Cancel(), or by the token given to WithCancellation.
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(lease.Token, enumerationToken);
            var ct = linked.Token;

            // ---- load everything; a missing piece is an error event, never an exception ----
            var loaded = await conversations.GetAsync(conversationId, ct).ConfigureAwait(false);
            if (loaded.Value is not { } data) { yield return Fail("conversation-not-found", "That conversation doesn't exist."); yield break; }
            var header = data.Header;

            var profile = (await models.GetAsync(header.ModelId, ct).ConfigureAwait(false)).Value;
            if (profile is null)
            {
                yield return Fail("model-profile-missing", $"The model profile '{header.ModelId}' no longer exists. Pick another model for this conversation.");
                yield break;
            }
            var character = (await characters.GetAsync(header.CharacterId, ct).ConfigureAwait(false)).Value;
            if (character is null) { yield return Fail("character-missing", "This conversation's character no longer exists."); yield break; }
            var user = (await users.GetAsync(ct).ConfigureAwait(false)).Value ?? new UserProfile("", "");

            var history = data.Messages.ToList();
            Message? newUser = null;
            if (userText is null)
            {
                if (history.Count == 0 || history[^1].Role != Role.User)
                { yield return Fail("nothing-to-regenerate", "There is no unanswered message to retry."); yield break; }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(userText)) { yield return Fail("empty-message", "Write something to send."); yield break; }
                newUser = new Message("", files.Time.GetUtcNow(), Role.User, userText, "", null, null);
                history.Add(newUser);
            }

            // ---- build the prompt BEFORE saving, so a message that can't fit leaves nothing behind ----
            string template = File.Exists(files.TemplatePath)
                ? File.ReadAllText(files.TemplatePath, FriendsFiles.Utf8) : FriendsSeedData.DefaultSystemTemplate;
            double factor = CorrectionFactor(profile.Id);
            PromptResult? prompt = null;
            PromptTooLargeException? tooLarge = null;
            try { prompt = prompts.Build(new PromptInput(character, user, template, history, profile, factor)); }
            catch (PromptTooLargeException ex) { tooLarge = ex; }
            if (prompt is null) { yield return Fail(tooLarge!.Code, tooLarge.Message); yield break; }

            string? saveError = null;
            if (newUser is not null)
            {
                try { await conversations.AppendAsync(conversationId, newUser, ct).ConfigureAwait(false); }
                catch (IOException) { saveError = "Your message could not be saved. Check that the data folder is writable."; }
            }
            if (saveError is not null) { yield return Fail("save-failed", saveError); yield break; }

            // ---- stream the reply ----
            yield return new ChatEvent.State("thinking");
            var reply = new StringBuilder();
            int? promptTokens = null, completionTokens = null;
            FinishKind? finish = null;
            Exception? failure = null;
            bool speaking = false;
            var clock = Stopwatch.StartNew();

            using var client = clients.Create(profile);
            await using var e = client.GetStreamingResponseAsync(prompt.Messages, clients.OptionsFor(profile), ct)
                .GetAsyncEnumerator(ct);
            while (true)
            {
                bool moved;
                try { moved = await e.MoveNextAsync().ConfigureAwait(false); }
                // Once the caller has cancelled, ANY exception is part of the cancellation: the HTTP stream may surface an
                // IOException ("response ended prematurely") instead of OperationCanceledException. Not a model failure.
                catch (Exception) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { failure = ex; break; }
                if (!moved) break;

                var update = e.Current;
                foreach (var content in update.Contents)
                    if (content is UsageContent u)
                    {
                        promptTokens = u.Details.InputTokenCount is { } p ? (int)p : promptTokens;
                        completionTokens = u.Details.OutputTokenCount is { } o ? (int)o : completionTokens;
                    }
                if (update.FinishReason is { } fr) finish = Map(fr);
                string piece = string.Concat(update.Contents.OfType<TextContent>().Select(t => t.Text));
                if (piece.Length == 0) continue;
                if (!speaking) { speaking = true; yield return new ChatEvent.State("speaking"); }
                reply.Append(piece);
                yield return new ChatEvent.Token(piece);
            }
            clock.Stop();

            // ---- a failure: no reply is saved, the user message stays ----
            if (failure is not null)
            {
                await llmStatus.RecheckAsync(CancellationToken.None).ConfigureAwait(false);
                logger?.LogWarning("Model call failed for conversation {Conversation}: {Type}", conversationId, failure.GetType().Name);
                yield return clients.IsModelNotInstalled(failure)
                    ? Fail("model-not-pulled", $"Model {profile.Model} isn't installed in Ollama. Run: ollama pull {profile.Model}")
                    : Fail("model-error", "The model didn't finish its reply. Check that Ollama is running, then try again.");
                yield return new ChatEvent.State("idle");
                yield break;
            }

            llmStatus.MarkOk();
            bool interrupted = ct.IsCancellationRequested && finish is null;
            if (reply.Length == 0)
            {
                if (!interrupted) yield return Fail("empty-reply", "The model sent an empty reply. Try again.");
                yield return new ChatEvent.State("idle");
                yield break;
            }

            Usage? usage = promptTokens is null && completionTokens is null
                ? null : new Usage(promptTokens ?? 0, completionTokens ?? 0, clock.ElapsedMilliseconds);
            Message? saved = null;
            try
            {
                // CancellationToken.None: when the user cancels, the caller's token is already cancelled and the partial must still be saved.
                saved = await conversations.AppendAsync(conversationId,
                    new Message("", files.Time.GetUtcNow(), Role.Assistant, reply.ToString(), profile.Id, null, usage, interrupted),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (IOException) { }
            if (saved is null) { yield return Fail("save-failed", "The reply could not be saved. Check that the data folder is writable."); yield return new ChatEvent.State("idle"); yield break; }

            if (!interrupted) CheckTruncation(profile, conversationId, prompt, usage);
            yield return new ChatEvent.Done(saved.Id, usage, finish ?? FinishKind.Stop, interrupted);
            yield return new ChatEvent.State("idle");
        }
        finally { lease.Dispose(); }
    }

    /// <summary>
    /// A real count BELOW our estimate is no evidence (Ollama reuses its cached prompt prefix and may count only the new
    /// tokens, or omit the count): it is ignored and never lowers the factor. Only a count above the estimate raises it.
    /// </summary>
    private void CheckTruncation(ModelProfile profile, string conversationId, PromptResult prompt, Usage? usage)
    {
        if (usage is null || usage.PromptTokens <= 0 || prompt.EstimatedTokens <= 0) return;
        int real = usage.PromptTokens;
        int numCtx = profile.Options.NumCtx;
        double factor = CorrectionFactor(profile.Id);
        double estimate = prompt.EstimatedTokens * factor;

        bool nearLimit = real >= numCtx - PromptBuilder.ReplyReserve(numCtx);
        bool tooLow = real > estimate * WarnMargin;
        if (tooLow || nearLimit)
            logger?.LogWarning(
                "Prompt for conversation {Conversation} on model {Model}: Ollama counted {Real} tokens, we estimated {Estimate} (num_ctx {NumCtx}). Ollama may have trimmed the prompt.",
                conversationId, profile.Id, real, (int)Math.Ceiling(estimate), numCtx);

        if (real > estimate)
        {
            double needed = Math.Min(MaxCorrectionFactor, (double)real / prompt.EstimatedTokens);
            _factors.AddOrUpdate(profile.Id, needed, (_, old) => Math.Max(old, needed));
        }
    }

    private static FinishKind Map(ChatFinishReason r) =>
        r == ChatFinishReason.Stop ? FinishKind.Stop : r == ChatFinishReason.Length ? FinishKind.Length : FinishKind.Other;

    private static ChatEvent.Error Fail(string code, string message) => new(code, message);

    /// <summary>Releases the conversation's gate exactly once, whichever path ends the run.</summary>
    private sealed class Lease(
        SemaphoreSlim gate, ConcurrentDictionary<string, CancellationTokenSource> running, string id, CancellationTokenSource cts) : IDisposable
    {
        private int _released;
        // Cached: the iterator's finally disposes the lease before the enumerator's catch filter runs, and cts.Token throws once disposed.
        public CancellationToken Token { get; } = cts.Token;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0) return;
            // Order matters: remove from the map BEFORE disposing, so Cancel can't find a disposed source (and if it
            // raced and did, it catches ObjectDisposedException); release the gate last, so the next send's source
            // is never removed by this lease.
            running.TryRemove(new KeyValuePair<string, CancellationTokenSource>(id, cts));
            try { cts.Dispose(); }
            finally { gate.Release(); }
        }
    }

    /// <summary>Wraps the iterator so disposing the enumerator always frees the lock, even if the iterator body never started.</summary>
    private sealed class LeasedStream(IAsyncEnumerable<ChatEvent> inner, Lease lease) : IAsyncEnumerable<ChatEvent>
    {
        public IAsyncEnumerator<ChatEvent> GetAsyncEnumerator(CancellationToken cancellationToken = default) =>
            new Enumerator(inner.GetAsyncEnumerator(cancellationToken), lease);

        private sealed class Enumerator(IAsyncEnumerator<ChatEvent> e, Lease lease) : IAsyncEnumerator<ChatEvent>
        {
            private bool _idleSent, _ended;
            private ChatEvent? _current;
            public ChatEvent Current => _current ?? e.Current;

            // A cancel that lands before the model call starts (while loading or saving the user's message) surfaces as an
            // OperationCanceledException from the store. That is still just "cancelled": end with a plain idle, not an exception.
            public async ValueTask<bool> MoveNextAsync()
            {
                if (_ended) { _current = null; return false; }
                try
                {
                    _current = null;
                    return await e.MoveNextAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (lease.Token.IsCancellationRequested)
                {
                    _ended = true;
                    if (_idleSent) return false;
                    _idleSent = true;
                    _current = new ChatEvent.State("idle");
                    return true;
                }
            }
            public async ValueTask DisposeAsync()
            {
                try { await e.DisposeAsync().ConfigureAwait(false); }
                finally { lease.Dispose(); }
            }
        }
    }
}
