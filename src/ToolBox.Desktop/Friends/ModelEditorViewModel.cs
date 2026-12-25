using System.Text.Json;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Friends;

/// <summary>
/// The model profile editor for F1: one JSON text box per profile. It checks that the text is a JSON object and the id is
/// valid, then sends it as written; the host is the authority on the shape and its answer is shown as is. Deleting asks first,
/// because the host does not check whether a character still uses the profile (a chat with it then answers
/// <c>model-profile-missing</c>).
/// </summary>
public sealed class ModelEditorViewModel : ObservableObject
{
    public const string NewTemplate = """
        {
          "provider": "ollama",
          "model": "llama3.2:3b",
          "options": { "numCtx": 4096 },
          "keepAlive": "5m"
        }
        """;

    private readonly EditorContext _context;
    private bool _open, _isNew, _busy, _deletePending;
    private string _id = "", _json = "", _message = "";

    public ModelEditorViewModel(EditorContext context)
    {
        _context = context;
        SaveCommand = new RelayCommand(() => _ = SaveAsync(), () => _open && !_busy);
        CancelCommand = new RelayCommand(Close, () => _open);
        RequestDeleteCommand = new RelayCommand(() => DeletePending = true, () => _open && !_isNew && !_busy && !_deletePending);
        ConfirmDeleteCommand = new RelayCommand(() => _ = DeleteAsync(), () => _deletePending && !_busy);
        CancelDeleteCommand = new RelayCommand(() => DeletePending = false, () => _deletePending);
    }

    public RelayCommand SaveCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand RequestDeleteCommand { get; }
    public RelayCommand ConfirmDeleteCommand { get; }
    public RelayCommand CancelDeleteCommand { get; }

    public bool IsOpen { get => _open; private set { if (Set(ref _open, value)) RaiseStates(); } }
    public bool IsNew { get => _isNew; private set { if (Set(ref _isNew, value)) { Raise(nameof(IdIsEditable)); RaiseStates(); } } }
    public bool IdIsEditable => _isNew;
    public bool IsBusy { get => _busy; private set { if (Set(ref _busy, value)) RaiseStates(); } }

    /// <summary>The profile id. Editable only for a new profile; the host takes the id from the route, not from the JSON.</summary>
    public string ProfileId { get => _id; set => Set(ref _id, value); }
    public string Json { get => _json; set => Set(ref _json, value); }
    public string Message { get => _message; private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }
    public bool HasMessage => _message.Length > 0;

    public bool DeletePending { get => _deletePending; private set { if (Set(ref _deletePending, value)) { Raise(nameof(DeleteRequestVisible)); RaiseStates(); } } }
    public bool DeleteRequestVisible => !_deletePending;
    public string DeleteConfirmText => $"Delete the profile \"{_id}\"? A character that still uses it will fail to chat until you pick another model.";

    public void OpenNew()
    {
        ProfileId = "";
        Json = NewTemplate;
        IsNew = true;
        DeletePending = false;
        Message = "";
        IsOpen = true;
    }

    /// <summary>Opens an existing profile with the JSON the host sent (without the <c>pulled</c> flag).</summary>
    public void OpenExisting(ModelItem item, IReadOnlyDictionary<string, string>? rawById)
    {
        ProfileId = item.Id;
        Json = rawById is not null && rawById.TryGetValue(item.Id, out string? raw) ? raw : "";
        IsNew = false;
        DeletePending = false;
        Message = Json.Length == 0 ? "The host did not send this profile's JSON. Refresh and try again." : "";
        Raise(nameof(DeleteConfirmText));
        IsOpen = Json.Length > 0;
    }

    public void Close()
    {
        IsOpen = false;
        DeletePending = false;
        Message = "";
    }

    /// <summary>Null means "valid"; otherwise the reason, shown before anything is sent.</summary>
    public static string? Validate(string id, string json, bool idMustBeChecked, out JsonElement element)
    {
        element = default;
        if (idMustBeChecked && !FriendsIds.IsValid(id)) return "The profile id must be 1 to 64 lowercase letters, digits or '-'.";
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return "The profile must be a JSON object.";
            element = doc.RootElement.Clone();
            return null;
        }
        catch (JsonException ex) { return $"That is not valid JSON: {ex.Message}"; }
    }

    public async Task SaveAsync(CancellationToken ct = default)
    {
        if (!_open || _busy) return;
        Message = "";
        string? problem = Validate(_id, _json, idMustBeChecked: true, out JsonElement element);
        if (problem is not null) { Message = problem; return; }

        await RunAsync(async () =>
        {
            FriendsClient? client = await _context.Connect(ct);
            if (client is null) { Message = "Not connected to Tool_Box."; return; }
            var saved = await client.SaveModelAsync(_id, element, ct);
            if (!Accept(saved)) return;
            // A save to an existing id replaces it; for a new one, make the next click an edit of the saved profile.
            IsNew = false;
            Message = $"Saved {_id}.";
            await _context.Changed(null);
        });
    }

    public async Task DeleteAsync(CancellationToken ct = default)
    {
        if (!_deletePending || _busy || _isNew || !FriendsIds.IsValid(_id)) return;
        string id = _id;
        await RunAsync(async () =>
        {
            FriendsClient? client = await _context.Connect(ct);
            if (client is null) { Message = "Not connected to Tool_Box."; return; }
            var deleted = await client.DeleteModelAsync(id, ct);
            if (!Accept(deleted)) { DeletePending = false; return; }
            IsOpen = false;
            DeletePending = false;
            await _context.Changed(null);
        });
    }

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

    private void RaiseStates()
    {
        SaveCommand.RaiseCanExecuteChanged();
        CancelCommand.RaiseCanExecuteChanged();
        RequestDeleteCommand.RaiseCanExecuteChanged();
        ConfirmDeleteCommand.RaiseCanExecuteChanged();
        CancelDeleteCommand.RaiseCanExecuteChanged();
    }
}
