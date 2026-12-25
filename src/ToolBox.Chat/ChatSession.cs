using ToolBox.Chat.Sse;

namespace ToolBox.Chat;

/// <summary>
/// The conversation loop: startup (resume or create), the prompt, slash commands, and one reply at a time.
/// <para>
/// Ctrl-C while a reply streams: the first press POSTs /cancel and KEEPS READING the stream, because the server then
/// tells us whether the partial reply was saved (done{interrupted} or idle). If /cancel itself fails, the stream's own
/// token is cancelled (closing the connection cancels it server-side too). The second press quits. At the prompt,
/// Ctrl-C quits at once.
/// </para>
/// </summary>
public sealed class ChatSession(FriendsApi api, IChatConsole console, Action<int>? exit = null)
{
    public const int PageSize = 20;

    private readonly Action<int> _exit = exit ?? (code => Environment.Exit(code));
    private readonly Dictionary<string, string> _names = new();
    private ConversationDto _conv = null!;
    private string? _oldestId, _knownLastId;
    private bool _hasMore;
    private int _exitCode;

    // A lost connection is only a non-zero exit for non-interactive runs; a person at a terminal who quits normally gets 0.
    private int ExitCode => console.IsInputRedirected ? _exitCode : 0;

    private volatile bool _replying, _cancelAsked, _quit;
    private CancellationTokenSource? _streamCts;

    private string Name(string characterId) => _names.GetValueOrDefault(characterId, characterId);

    public async Task<int> RunAsync(ChatOptions options)
    {
        console.Interrupt += OnInterrupt;
        try
        {
            try { await StartAsync(options); }
            catch (ApiException ex) { throw new ChatExitException(ErrorText.ExitCodeFor(ex.Code) ?? ExitCodes.InvalidArguments, ErrorText.ForProblem(ex)); }
            return await LoopAsync();
        }
        catch (Exception ex) when (IsConnectionLoss(ex))
        {
            throw new ChatExitException(ExitCodes.HostUnreachable, "Lost contact with Tool_Box.");
        }
        finally { console.Interrupt -= OnInterrupt; }
    }

    private bool IsConnectionLoss(Exception ex) => ex is HttpRequestException or IOException || (ex is OperationCanceledException && !_quit);

    // ---- Ctrl-C ----

    private void OnInterrupt()
    {
        if (!_replying) { console.WriteLine(); _quit = true; _exit(ExitCode); return; }
        if (!_cancelAsked)
        {
            _cancelAsked = true;
            _ = CancelRemoteAsync();
            return;
        }
        _quit = true;
        Cancel(_streamCts);
        _exit(ExitCode);
    }

    private async Task CancelRemoteAsync()
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await api.CancelAsync(_conv.Id, timeout.Token);
        }
        catch (Exception ex) when (ex is ApiException or HttpRequestException or OperationCanceledException)
        {
            Cancel(_streamCts);   // fallback: closing the stream makes the server cancel through RequestAborted
        }
    }

    private static void Cancel(CancellationTokenSource? cts)
    {
        try { cts?.Cancel(); } catch (ObjectDisposedException) { }
    }

    // ---- startup ----

    private async Task StartAsync(ChatOptions o)
    {
        string? llm = await api.GetLlmStatusAsync();   // toolset-off ends the program; anything else is only a warning
        if (llm is not null && llm != "ok") console.WriteLine(console.Yellow(ErrorText.OllamaDown(llm)));

        foreach (var c in await api.ListCharactersAsync()) _names[c.Id] = c.Name;

        if (o.Conversation is not null)
        {
            if (o.Model is not null)
            {
                await api.SetModelAsync(o.Conversation, o.Model);
                console.WriteLine(console.Dim($"Switched this conversation to model profile '{o.Model}'."));
            }
            await ResumeAsync(o.Conversation);
        }
        else if (o.Character is not null)
        {
            await CreateAsync(o.Character, o.Model);
        }
        else
        {
            if (console.IsInputRedirected)
                throw new ChatExitException(ExitCodes.InvalidArguments, "toolbox-chat needs a terminal to pick a character; pass --character <id>.");
            await PickAsync();
        }
    }

    private async Task PickAsync()
    {
        var items = await api.ListConversationsAsync();
        if (items.Count > 0)
        {
            var labels = items.Select(i => $"{(i.Header.Title.Length == 0 ? "(untitled)" : i.Header.Title)}  {console.Dim($"with {Name(i.Header.CharacterId)}, {i.LastActivity.ToLocalTime():g}")}").ToList();
            int? choice = Picker.Pick(console, "Resume a conversation:", labels, extraLabel: "New conversation");
            if (choice is null) { _quit = true; return; }
            if (choice >= 0) { await ResumeAsync(items[choice.Value].Header.Id); return; }
        }
        await NewFromPickerAsync(null);
    }

    /// <summary>Asks for a character (unless given) and a model, then creates the conversation.</summary>
    private async Task NewFromPickerAsync(string? characterId)
    {
        if (characterId is null)
        {
            var characters = await api.ListCharactersAsync();
            if (characters.Count == 0) throw new ChatExitException(ExitCodes.InvalidArguments, "There are no characters yet. Add one in the Tool_Box app.");
            int? c = Picker.Pick(console, "Choose a character:", characters.Select(x => x.Name + console.Dim("  " + x.Id)).ToList());
            if (c is null) { _quit = true; return; }
            characterId = characters[c.Value].Id;
        }
        var models = await api.ListModelsAsync();
        var modelLabels = new List<string> { "the character's default" };
        modelLabels.AddRange(models.Profiles.Select(m => $"{m.Id}  {console.Dim(m.Model + (m.Pulled == false ? ", not pulled" : ""))}"));
        int? m2 = Picker.Pick(console, "Choose a model:", modelLabels, defaultIndex: 0);
        if (m2 is null) { _quit = true; return; }
        await CreateAsync(characterId, m2 == 0 ? null : models.Profiles[m2.Value - 1].Id);
    }

    private async Task CreateAsync(string characterId, string? modelId)
    {
        var created = await api.CreateConversationAsync(characterId, modelId);
        _conv = created.Conversation;
        _oldestId = null; _hasMore = false; _knownLastId = created.Messages.LastOrDefault()?.Id;
        console.WriteLine(console.Dim($"New conversation with {Name(_conv.CharacterId)} (model profile '{_conv.ModelId}'). Type /help for commands."));
        foreach (var m in created.Messages) PrintMessage(m);
    }

    private async Task ResumeAsync(string id)
    {
        var page = await api.GetConversationAsync(id, null, PageSize);
        _conv = page.Conversation ?? throw new ApiException(404, "unknown-conversation", "unknown conversation");
        console.WriteLine(console.Dim($"Resuming with {Name(_conv.CharacterId)} (model profile '{_conv.ModelId}'). Type /help for commands."));
        foreach (string w in page.Warnings) console.WriteLine(console.Dim("note: " + w));
        if (page.HasMore) console.WriteLine(console.Dim("— earlier messages exist; type /history to load more —"));
        foreach (var m in page.Messages) PrintMessage(m);
        _oldestId = page.Messages.FirstOrDefault()?.Id;
        _hasMore = page.HasMore;
        _knownLastId = page.Messages.LastOrDefault()?.Id;
    }

    private void PrintMessage(MessageDto m)
    {
        switch (m.Role)
        {
            case MessageDto.RoleUser:
                console.WriteLine(console.Cyan("You: ") + m.Text);
                break;
            case MessageDto.RoleSystemNote:
                console.WriteLine(console.Dim("[" + m.Text + "]"));
                break;
            default:
                console.WriteLine(console.Cyan(Name(_conv.CharacterId) + ": ") + m.Text + (m.Interrupted ? console.Dim(" (interrupted)") : ""));
                break;
        }
    }

    // ---- the loop ----

    private async Task<int> LoopAsync()
    {
        while (!_quit)
        {
            console.Write(console.Cyan("> "));
            string? line = console.ReadLine();
            if (line is null) { console.WriteLine(); break; }
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                if (line.StartsWith("//", StringComparison.Ordinal)) await ReplyAsync(ct => api.OpenSendAsync(_conv.Id, line[1..], ct));
                else if (line[0] == '/') { if (!await CommandAsync(line.Trim())) break; }
                else await ReplyAsync(ct => api.OpenSendAsync(_conv.Id, line, ct));
            }
            catch (ApiException ex)
            {
                if (ErrorText.ExitCodeFor(ex.Code) is { } fatal) throw new ChatExitException(fatal, ErrorText.ForProblem(ex));
                console.WriteLine(console.Red(ErrorText.ForProblem(ex)));
            }
            if (_exitCode != 0 && console.IsInputRedirected) break;
        }
        return ExitCode;
    }

    /// <summary>False means quit.</summary>
    private async Task<bool> CommandAsync(string line)
    {
        string[] parts = line.Split(' ', 2, StringSplitOptions.TrimEntries);
        string arg = parts.Length > 1 ? parts[1] : "";
        switch (parts[0].ToLowerInvariant())
        {
            case "/quit" or "/exit":
                return false;
            case "/new":
                await CreateAsync(_conv.CharacterId, _conv.ModelId);
                break;
            case "/character":
                if (arg.Length == 0) await NewFromPickerAsync(null);
                else if (ChatOptions.IsValidId(arg)) await CreateAsync(arg, null);
                else console.WriteLine(console.Red($"'{arg}' is not a valid character id."));
                break;
            case "/model":
                if (arg.Length == 0)
                {
                    foreach (var m in (await api.ListModelsAsync()).Profiles)
                        console.WriteLine($"  {m.Id}  {console.Dim(m.Model + (m.Pulled switch { true => ", pulled", false => ", not pulled", _ => "" }))}" + (m.Id == _conv.ModelId ? "  (current)" : ""));
                }
                else if (!ChatOptions.IsValidId(arg)) console.WriteLine(console.Red($"'{arg}' is not a valid model profile id."));
                else
                {
                    await api.SetModelAsync(_conv.Id, arg);
                    _conv = _conv with { ModelId = arg };
                    console.WriteLine(console.Dim($"Switched to model profile '{arg}'."));
                }
                break;
            case "/history":
                await HistoryAsync();
                break;
            case "/retry":
                await ReplyAsync(ct => api.OpenRetryAsync(_conv.Id, ct));
                break;
            case "/help":
                console.WriteLine("/new  /model [id]  /character [id]  /history  /retry  /quit  /help   (start a message with // to send a literal leading slash)");
                break;
            default:
                console.WriteLine(console.Red($"Unknown command {parts[0]}. Type /help."));
                break;
        }
        return true;
    }

    private async Task HistoryAsync()
    {
        if (_oldestId is null || !_hasMore) { console.WriteLine(console.Dim("No earlier messages.")); return; }
        var page = await api.GetConversationAsync(_conv.Id, _oldestId, PageSize);
        // Scrollback cannot be edited, so older messages are printed as a labelled block below what is already there.
        console.WriteLine(console.Dim("— earlier —"));
        foreach (var m in page.Messages) PrintMessage(m);
        console.WriteLine(console.Dim("— end of earlier messages —"));
        _oldestId = page.Messages.FirstOrDefault()?.Id ?? _oldestId;
        _hasMore = page.HasMore;
    }

    // ---- one reply ----

    private async Task ReplyAsync(Func<CancellationToken, Task<HttpResponseMessage>> open)
    {
        using var cts = new CancellationTokenSource();
        _streamCts = cts;
        _cancelAsked = false;
        _replying = true;
        var renderer = new ReplyRenderer(console, Name(_conv.CharacterId));
        bool localCancel = false;
        try
        {
            using HttpResponseMessage response = await open(cts.Token);
            await using Stream stream = await response.Content.ReadAsStreamAsync(cts.Token);
            try
            {
                await foreach (var ev in SseReader.ReadAsync(stream, cts.Token)) renderer.Handle(ev, _cancelAsked);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException) { /* cut: Finish() reports it as dropped */ }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            if (_quit) return;
            localCancel = true;   // the /cancel fallback closed the stream
        }
        finally
        {
            _replying = false;
            _streamCts = null;
        }

        var outcome = renderer.Finish(localCancel);
        if (renderer.SavedMessageId is { } id) _knownLastId = id;
        if (outcome == ReplyOutcome.Dropped) await CheckWhetherSavedAsync();
    }

    private async Task CheckWhetherSavedAsync()
    {
        console.WriteLine(console.Yellow("connection closed before the reply finished; checking whether it was saved…"));
        _exitCode = ExitCodes.HostUnreachable;
        var page = await api.GetConversationAsync(_conv.Id, null, 5);
        MessageDto? last = page.Messages.LastOrDefault();
        if (last is { Role: MessageDto.RoleAssistant } && last.Id != _knownLastId)
        {
            console.WriteLine(console.Dim(last.Interrupted ? "The reply was saved, marked as interrupted:" : "The reply was saved:"));
            console.WriteLine(last.Text);
            _knownLastId = last.Id;
        }
        else console.WriteLine(console.Red("The reply is not in the history. Type /retry to ask again."));
    }
}
