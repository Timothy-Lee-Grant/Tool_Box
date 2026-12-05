using System.ComponentModel;
using System.Text.Json;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Pages;

/// <summary>
/// The fallback page for any toolset: state, reason, and a JSON settings editor.
/// <list type="bullet">
/// <item>A save is an intent (ADR-020). A 202 says "Saved, applying…", never "applied": the server's settings arrive with a poll.</item>
/// <item>Polls update the editor only while it is clean. Typed text is never overwritten; if the server copy changes
/// underneath unsaved edits, <see cref="ServerChanged"/> shows a notice and Reload takes the server copy.</item>
/// <item>Failures keep the user's text and leave the server-confirmed settings (the row's) untouched.</item>
/// <item>The settings text may hold paths: it is never logged and never put in an error message.</item>
/// </list>
/// </summary>
public sealed class GenericToolsetPageViewModel : PageViewModel
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly PageContext _context;
    private string _text;
    private string _baseline;   // what the editor was last loaded with; dirty = text differs from it
    private string _serverJson; // the last server copy we saw
    private string _status = "";
    private string _error = "";
    private bool _saving, _serverChanged, _gone;

    public GenericToolsetPageViewModel(ToolsetRowViewModel row, PageContext context) : base(row.Name.Length > 0 ? row.Name : row.Id, context.Back)
    {
        Row = row;
        _context = context;
        _text = _baseline = _serverJson = row.SettingsJson;
        SaveCommand = new RelayCommand(() => _ = SaveAsync(), () => CanSave);
        ReloadCommand = new RelayCommand(Reload, () => ServerChanged);
        row.PropertyChanged += OnRowChanged;
    }

    public ToolsetRowViewModel Row { get; }
    public override string? ToolsetId => Row.Id;
    public RelayCommand SaveCommand { get; }
    public RelayCommand ReloadCommand { get; }

    public string EditorText
    {
        get => _text;
        set
        {
            if (!Set(ref _text, value)) return;
            RaiseEditState();
            // Typing back to the server copy clears the notice; typing away from the baseline keeps it if the server moved.
            ServerChanged = IsDirty && _serverJson != _baseline;
        }
    }

    public bool IsDirty => _text != _baseline;
    public bool CanSave => IsDirty && !_saving && !Row.IsStale && !_gone;
    public bool IsSaving => _saving;
    public bool ServerChanged { get => _serverChanged; private set { if (Set(ref _serverChanged, value)) ReloadCommand.RaiseCanExecuteChanged(); } }
    public bool IsGone => _gone;
    public string GoneText => "This toolset is no longer reported by the host.";

    public string Status { get => _status; private set { if (Set(ref _status, value)) Raise(nameof(HasStatus)); } }
    public bool HasStatus => _status.Length > 0;
    public string Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => _error.Length > 0;

    public override void MarkGone()
    {
        if (_gone) return;
        _gone = true;
        Raise(nameof(IsGone));
        RaiseEditState();
    }

    public override void Dispose() => Row.PropertyChanged -= OnRowChanged;

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolsetRowViewModel.IsStale)) RaiseEditState();
        if (e.PropertyName != nameof(ToolsetRowViewModel.SettingsJson)) return;

        _serverJson = Row.SettingsJson;
        if (!IsDirty)
            Load(_serverJson);
        else if (Normalize(_text) == _serverJson)
        {
            Load(_serverJson); // our own save landed (maybe formatted differently)
            Status = "Applied.";
        }
        else
            ServerChanged = _serverJson != _baseline;
    }

    private void Reload()
    {
        Load(_serverJson);
        Error = "";
        Status = "";
    }

    private void Load(string json)
    {
        _baseline = json;
        EditorText = json;
        ServerChanged = false;
        RaiseEditState();
    }

    private void RaiseEditState()
    {
        Raise(nameof(IsDirty));
        Raise(nameof(CanSave));
        Raise(nameof(IsSaving));
        SaveCommand.RaiseCanExecuteChanged();
    }

    /// <summary>The text re-serialised the way the row's <c>SettingsJson</c> is, or null if it does not parse.</summary>
    private static string? Normalize(string text)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(text);
            return JsonSerializer.Serialize(doc.RootElement, Indented);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public async Task SaveAsync(CancellationToken ct = default)
    {
        if (!CanSave) return;
        Error = "";
        Status = "";

        // Fast local feedback for a syntax error. Valid JSON that is not an object still goes to the server, the authority.
        string text = _text;
        try
        {
            using JsonDocument _ = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            Error = $"Not valid JSON: {ex.Message}"; // System.Text.Json reports line and position, not content
            return;
        }

        _saving = true;
        RaiseEditState();
        try
        {
            if (_context.Connection is null)
            {
                Error = "Not connected to a host.";
                return;
            }
            HostConnectionResult conn = await _context.Connection.ConnectAsync(ct);
            if (conn is not HostConnected c)
            {
                Error = "Tool_Box is not running.";
                return;
            }
            AdminResult result = await c.Client.SetSettingsRawAsync(Row.Id, text, ct);
            switch (result)
            {
                case AdminAccepted:
                    Status = "Saved, applying…";
                    break;
                case AdminConflict k:
                    Error = Describe(k.Problem);
                    break;
                case AdminProblem p:
                    Error = Describe(p.Problem);
                    break;
                case AdminTokenUnavailable t:
                    Error = t.Message;
                    break;
                case AdminUnauthorized:
                    Error = "The host refused the admin token.";
                    break;
                case AdminUnreachable r:
                    Error = $"Can't reach Tool_Box: {r.Reason}";
                    break;
                default:
                    Error = "Unexpected answer from Tool_Box.";
                    break;
            }
        }
        catch (OperationCanceledException)
        {
            Error = "The save was cancelled.";
        }
        catch (Exception ex)
        {
            Error = $"Couldn't save: {ex.GetType().Name}";
        }
        finally
        {
            _saving = false;
            RaiseEditState();
        }
    }

    /// <summary>Title plus detail from the server's problem+json; the code is for branching, shown in brackets.</summary>
    internal static string Describe(ProblemInfo p)
    {
        string head = string.IsNullOrEmpty(p.Title) ? $"HTTP {p.Status}" : p.Title;
        string msg = string.IsNullOrEmpty(p.Detail) ? head : $"{head}: {p.Detail}";
        return string.IsNullOrEmpty(p.Code) ? msg : $"{msg} ({p.Code})";
    }
}
