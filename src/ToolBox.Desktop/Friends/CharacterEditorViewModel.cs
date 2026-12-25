using System.Text;
using System.Text.Json.Nodes;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Friends;

/// <summary>
/// The character editor: a form over the Character Card fields. Rules it keeps:
/// <list type="bullet">
/// <item>A save never sends <c>provenance</c>, <c>trustedBy</c> or <c>unknown</c>. The host ignores them anyway; not sending them means a bug here cannot change trust.</item>
/// <item>Trust changes only through its own control (<see cref="ConfirmTrustAsync"/>), behind a second click.</item>
/// <item>"New character" derives the id from the name, checks it is free (GET answers 404), and adds -2, -3 … like import does.
/// It never overwrites an existing character.</item>
/// <item>Editing keeps every field the form does not show (avatar, voice, …) by sending the loaded JSON back with the form's fields laid over it.</item>
/// </list>
/// </summary>
public sealed class CharacterEditorViewModel : ObservableObject
{
    /// <summary>How many "-N" suffixes to try before giving up on finding a free id.</summary>
    internal const int MaxIdAttempts = 200;

    private static readonly string[] NeverSent = ["provenance", "trustedBy", "unknown"];

    private readonly EditorContext _context;
    private JsonObject? _loaded;
    private bool _open, _isNew, _busy, _imported, _trusted, _trustPending;
    private string _id = "", _name = "", _description = "", _personality = "", _scenario = "", _greeting = "", _examples = "";
    private string _systemTemplate = "", _postHistory = "", _defaultModel = "", _tags = "", _message = "", _provenance = "";

    public CharacterEditorViewModel(EditorContext context)
    {
        _context = context;
        SaveCommand = new RelayCommand(() => _ = SaveAsync(), () => _open && !_busy);
        CancelCommand = new RelayCommand(Close, () => _open);
        RequestTrustCommand = new RelayCommand(() => TrustPending = true, () => CanChangeTrust);
        ConfirmTrustCommand = new RelayCommand(() => _ = ConfirmTrustAsync(), () => _trustPending && !_busy);
        CancelTrustCommand = new RelayCommand(() => TrustPending = false, () => _trustPending);
    }

    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand RequestTrustCommand { get; }
    public RelayCommand ConfirmTrustCommand { get; }
    public RelayCommand CancelTrustCommand { get; }

    public bool IsOpen { get => _open; private set { if (Set(ref _open, value)) RaiseStates(); } }
    public bool IsNew { get => _isNew; private set { if (Set(ref _isNew, value)) Raise(nameof(IdText)); } }
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) RaiseStates(); } }

    /// <summary>The id the host knows this character by. For a new character it is only known at save time.</summary>
    public string Id { get => _id; private set { if (Set(ref _id, value)) Raise(nameof(IdText)); } }
    public string IdText => _isNew ? (_id.Length > 0 ? $"Id: {_id}" : "Id: made from the name when you save") : $"Id: {_id}";
    public string Provenance { get => _provenance; private set { if (Set(ref _provenance, value)) Raise(nameof(ProvenanceText)); } }
    public string ProvenanceText => _provenance.Length == 0 ? "" : $"Provenance: {_provenance} (read-only)";

    public string Name { get => _name; set => Set(ref _name, value); }
    public string Description { get => _description; set => Set(ref _description, value); }
    public string Personality { get => _personality; set => Set(ref _personality, value); }
    public string Scenario { get => _scenario; set => Set(ref _scenario, value); }
    public string Greeting { get => _greeting; set => Set(ref _greeting, value); }
    /// <summary>One turn per line: <c>user: …</c> or <c>assistant: …</c>. A line with no prefix continues the turn above it.</summary>
    public string ExampleDialogue { get => _examples; set => Set(ref _examples, value); }
    public string SystemTemplate { get => _systemTemplate; set => Set(ref _systemTemplate, value); }
    public string PostHistory { get => _postHistory; set => Set(ref _postHistory, value); }
    public string DefaultModelId { get => _defaultModel; set => Set(ref _defaultModel, value); }
    /// <summary>Comma-separated.</summary>
    public string Tags { get => _tags; set => Set(ref _tags, value); }

    public string Message { get => _message; private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }
    public bool HasMessage => _message.Length > 0;

    // Trust: a separate control, shown for imported characters only.
    public bool ShowTrust => _open && !_isNew && _imported;
    public bool IsTrusted { get => _trusted; private set { if (Set(ref _trusted, value)) Raise(nameof(TrustText)); RaiseStates(); } }
    public string TrustText => _trusted ? "Trusted: this imported character may use its own system prompt." : "Not trusted: this imported character's own system prompt is ignored.";
    public bool TrustPending { get => _trustPending; private set { if (Set(ref _trustPending, value)) { Raise(nameof(TrustRequestVisible)); RaiseStates(); } } }
    public bool TrustRequestVisible => !_trustPending;
    public string TrustButtonText => _trusted ? "Remove trust…" : "Trust this character…";
    public string TrustConfirmText => _trusted
        ? "Stop trusting this character? Its own system prompt will be ignored again."
        : "Trust this character? Its own system prompt will be used in chats. Only do this for cards you read and accept.";
    private bool CanChangeTrust => ShowTrust && !_trustPending && !_busy;

    public void OpenNew()
    {
        _loaded = null;
        Fill(new JsonObject());
        Id = "";
        Provenance = "authored";
        _imported = false;
        IsTrusted = false;
        IsNew = true;
        Message = "";
        TrustPending = false;
        IsOpen = true;
        RaiseTrust();
    }

    /// <summary>Loads the whole character from the host and opens the form.</summary>
    public async Task OpenAsync(string id, CancellationToken ct = default)
    {
        Message = "";
        if (!FriendsIds.IsValid(id)) { Message = "That is not a valid character id."; return; }
        await RunAsync(async () =>
        {
            FriendsClient? client = await _context.Connect(ct);
            if (client is null) { Message = "Not connected to Tool_Box."; return; }
            var got = await client.GetCharacterAsync(id, ct);
            if (!Accept(got)) return;
            _loaded = got.Value!;
            Fill(_loaded);
            Id = id;
            IsNew = false;
            TrustPending = false;
            IsOpen = true;
            RaiseTrust();
        });
    }

    public void Close()
    {
        IsOpen = false;
        TrustPending = false;
        Message = "";
        RaiseTrust();
    }

    /// <summary>The body a save sends: the loaded JSON (or a fresh object) with the form's fields laid over it, minus the never-sent keys.</summary>
    public JsonObject BuildBody()
    {
        var body = _loaded is null ? new JsonObject() : (JsonObject)_loaded.DeepClone();
        foreach (string key in NeverSent) body.Remove(key);
        body["name"] = _name.Trim();
        body["description"] = _description;
        body["personality"] = _personality;
        body["scenario"] = _scenario;
        body["greeting"] = _greeting;
        body["exampleDialogue"] = ToJson(ParseDialogue(_examples));
        SetOptional(body, "systemTemplate", _systemTemplate);
        SetOptional(body, "postHistory", _postHistory);
        SetOptional(body, "defaultModelId", _defaultModel.Trim());
        var tags = new JsonArray();
        foreach (string t in _tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) tags.Add(t);
        body["tags"] = tags;
        return body;
    }

    public async Task SaveAsync(CancellationToken ct = default)
    {
        if (!_open || _busy) return;
        Message = "";
        if (string.IsNullOrWhiteSpace(_name)) { Message = "The character needs a name."; return; }
        if (_defaultModel.Trim().Length > 0 && !FriendsIds.IsValid(_defaultModel.Trim())) { Message = "The default model must be a model profile id: lowercase letters, digits and '-'."; return; }

        await RunAsync(async () =>
        {
            FriendsClient? client = await _context.Connect(ct);
            if (client is null) { Message = "Not connected to Tool_Box."; return; }

            string id = _id;
            if (_isNew)
            {
                string? free = await FindFreeIdAsync(client, _name, ct);
                if (free is null) return; // Message says why
                id = free;
            }

            var saved = await client.SaveCharacterAsync(id, BuildBody(), ct);
            if (!Accept(saved)) return;
            _loaded = saved.Value!.Character;
            bool replaced = _isNew && !saved.Value.Created; // someone else made this id between the check and the save
            Id = id;
            IsNew = false;
            Fill(_loaded);
            _imported = IsImportedJson(_loaded);
            RaiseTrust();
            Message = replaced ? $"Saved as {id}, but a character with that id already existed and was replaced." : $"Saved {id}.";
            await _context.Changed(id);
        });
    }

    /// <summary>
    /// The id for a new character: the name's slug if free, else -2, -3 … Only a definite "no such character" counts as free.
    /// Returns null (with <see cref="Message"/> set) if the host could not be asked or no free id turned up.
    /// </summary>
    private async Task<string?> FindFreeIdAsync(FriendsClient client, string name, CancellationToken ct)
    {
        string baseId = FriendsSlug.From(name);
        for (int n = 1; n <= MaxIdAttempts; n++)
        {
            string candidate = n == 1 ? baseId : FriendsSlug.WithSuffix(baseId, n);
            if (!FriendsIds.IsValid(candidate)) { Message = "Could not make a valid id from that name."; return null; }
            var exists = await client.CharacterExistsAsync(candidate, ct);
            if (!Accept(exists)) return null;
            if (!exists.Value) return candidate;
        }
        Message = "Could not find a free id for that name. Try a different name.";
        return null;
    }

    public async Task ConfirmTrustAsync(CancellationToken ct = default)
    {
        if (!_trustPending || _busy || _isNew || !FriendsIds.IsValid(_id)) return;
        string id = _id;
        bool trust = !_trusted;
        await RunAsync(async () =>
        {
            FriendsClient? client = await _context.Connect(ct);
            if (client is null) { Message = "Not connected to Tool_Box."; return; }
            // A fixed label: who trusted is recorded by the host; the GUI never sends user-typed text here.
            var result = await client.SetTrustAsync(id, trust ? "desktop" : null, ct);
            if (!Accept(result)) { TrustPending = false; return; }
            IsTrusted = !string.IsNullOrEmpty(result.Value!["trustedBy"]?.GetValue<string>());
            if (_loaded is not null) _loaded["trustedBy"] = result.Value["trustedBy"]?.DeepClone();
            TrustPending = false;
            Raise(nameof(TrustButtonText));
            Raise(nameof(TrustConfirmText));
            Message = IsTrusted ? "Trusted." : "Trust removed.";
            await _context.Changed(id);
        });
    }

    // ---- helpers ----

    private bool Accept<T>(FriendsReply<T> reply)
    {
        if (reply.ToolsetOff) { _context.ToolsetOff(); Close(); return false; }
        if (reply.Error is not null) { Message = reply.Error; return false; }
        return true;
    }

    private async Task RunAsync(Func<Task> work)
    {
        IsBusy = true;
        try { await work(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Message = $"Something went wrong: {ex.GetType().Name}"; }
        finally { IsBusy = false; }
    }

    private void Fill(JsonObject c)
    {
        Name = Str(c, "name");
        Description = Str(c, "description");
        Personality = Str(c, "personality");
        Scenario = Str(c, "scenario");
        Greeting = Str(c, "greeting");
        ExampleDialogue = FormatDialogue(c["exampleDialogue"] as JsonArray);
        SystemTemplate = Str(c, "systemTemplate");
        PostHistory = Str(c, "postHistory");
        DefaultModelId = Str(c, "defaultModelId");
        Tags = string.Join(", ", (c["tags"] as JsonArray ?? new JsonArray()).Select(t => t?.GetValue<string>() ?? "").Where(t => t.Length > 0));
        Provenance = Str(c, "provenance") is { Length: > 0 } p ? p : "authored";
        _imported = IsImportedJson(c);
        IsTrusted = !string.IsNullOrEmpty(Str(c, "trustedBy"));
        Raise(nameof(TrustButtonText));
        Raise(nameof(TrustConfirmText));
    }

    private static bool IsImportedJson(JsonObject c) => string.Equals(Str(c, "provenance"), "imported", StringComparison.OrdinalIgnoreCase);

    private static string Str(JsonObject o, string key) => o[key] is JsonValue v && v.TryGetValue(out string? s) ? s ?? "" : "";

    private static void SetOptional(JsonObject o, string key, string value)
    {
        if (value.Trim().Length == 0) o.Remove(key);
        else o[key] = value;
    }

    private void RaiseTrust()
    {
        Raise(nameof(ShowTrust));
        RaiseStates();
    }

    private void RaiseStates()
    {
        SaveCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        RequestTrustCommand.RaiseCanExecuteChanged();
        ConfirmTrustCommand.RaiseCanExecuteChanged();
        CancelTrustCommand.RaiseCanExecuteChanged();
    }

    // ---- example dialogue text <-> turns ----

    public static List<(string Role, string Text)> ParseDialogue(string text)
    {
        var turns = new List<(string Role, string Text)>();
        foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
        {
            string? role = line.StartsWith("user:", StringComparison.OrdinalIgnoreCase) ? "user"
                : line.StartsWith("assistant:", StringComparison.OrdinalIgnoreCase) ? "assistant" : null;
            if (role is not null) turns.Add((role, line[(line.IndexOf(':') + 1)..].TrimStart()));
            else if (turns.Count > 0 && line.Length > 0) turns[^1] = (turns[^1].Role, turns[^1].Text + "\n" + line);
        }
        return turns;
    }

    public static string FormatDialogue(JsonArray? turns)
    {
        if (turns is null) return "";
        var sb = new StringBuilder();
        foreach (JsonNode? t in turns)
        {
            if (t is not JsonObject o) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(Str(o, "role")).Append(": ").Append(Str(o, "text"));
        }
        return sb.ToString();
    }

    private static JsonArray ToJson(List<(string Role, string Text)> turns)
    {
        var array = new JsonArray();
        foreach (var (role, text) in turns) array.Add(new JsonObject { ["role"] = role, ["text"] = text });
        return array;
    }
}
