using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input.Platform;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Pages;
using LaunchResult = ToolBox.Desktop.Friends.Launch.LaunchResult;

namespace ToolBox.Desktop.Friends;

/// <summary>Writes text to the system clipboard. An interface because a real clipboard is not available in CI.</summary>
public interface IClipboardService
{
    Task SetTextAsync(string text);
}

/// <summary>The real clipboard, reached through the main window.</summary>
public sealed class AvaloniaClipboardService : IClipboardService
{
    public async Task SetTextAsync(string text)
    {
        var window = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (window?.Clipboard is not { } clipboard) throw new InvalidOperationException("No clipboard is available.");
        await clipboard.SetTextAsync(text);
    }
}

/// <summary>What the page needs from the machine, so tests supply fakes and never start a process.</summary>
public sealed record FriendsPageServices(Func<ChatTool> ResolveTool, IChatLauncher Launcher, ILaunchEnvironment Environment, IClipboardService Clipboard, IFilePicker? FilePicker = null)
{
    public static FriendsPageServices CreateDefault()
    {
        var env = new SystemLaunchEnvironment();
        return new FriendsPageServices(() => ChatToolResolver.Resolve(env), new MacTerminalLauncher(env, new SystemProcessRunner()), env, new AvaloniaClipboardService(), new AvaloniaFilePicker());
    }
}

public sealed class CharacterItem(CharacterDto dto)
{
    public string Id { get; } = dto.Id;
    public string Name { get; } = dto.Name;
    public string Description { get; } = dto.Description ?? "";
    public string? DefaultModelId { get; } = dto.DefaultModelId;
    public string Provenance { get; } = dto.IsImported ? "imported" : "authored";
    public bool IsImported { get; } = dto.IsImported;
    public bool IsTrusted { get; } = !string.IsNullOrEmpty(dto.TrustedBy);
    public string DefaultModelText => string.IsNullOrEmpty(DefaultModelId) ? "no default model" : $"default model: {DefaultModelId}";
    public string Marker => IsImported ? (IsTrusted ? "imported · trusted" : "imported · not trusted") : "authored";
}

public sealed class ModelItem(ModelProfileDto dto)
{
    public string Id { get; } = dto.Id;
    public string Model { get; } = dto.Model ?? "";
    public bool? Pulled { get; } = dto.Pulled;
    public string PulledText => Pulled switch { true => "pulled", false => "not pulled", null => "unknown" };
    public string Display => $"{Id} ({Model}) · {PulledText}";
}

/// <summary>
/// The AI Friends page (#191): Ollama status, characters, model profiles and Start chat. Loads on open and on Refresh; it
/// never polls (<c>GET /friends/models</c> calls Ollama each time). Start chat re-validates both ids at launch, so a stale
/// selection or a hand-edited value never reaches a command line. On macOS it asks the launcher for a Terminal window;
/// everywhere else, and when that fails, it shows the exact command with a Copy button.
/// </summary>
public sealed class FriendsPageViewModel : PageViewModel
{
    private readonly PageContext _context;
    private readonly FriendsPageServices _services;
    private int _loadId;
    private bool _loading, _toolsetOff, _starting, _importing;
    private string _llm = "", _status = "", _error = "", _commandText = "", _commandNote = "", _loadWarning = "";
    private CharacterItem? _character;
    private string? _pendingSelect;
    private IReadOnlyDictionary<string, string>? _rawModels;
    private string _importMessage = "";
    private ModelItem? _model;

    public FriendsPageViewModel(ToolsetRowViewModel row, PageContext context, FriendsPageServices services) : base(row.Name.Length > 0 ? row.Name : row.Id, context.Back)
    {
        Row = row;
        _context = context;
        _services = services;
        RefreshCommand = new RelayCommand(() => _ = RefreshAsync(), () => !_loading);
        RecheckCommand = new RelayCommand(() => _ = RecheckAsync(), () => !_loading && !_toolsetOff);
        StartChatCommand = new RelayCommand(() => _ = StartChatAsync(), () => CanStartChat);
        CopyCommand = new RelayCommand(() => _ = CopyAsync(), () => HasCommand);
        var editors = new EditorContext(ct => ConnectQuietAsync(ct), SetOff, async select => { _pendingSelect = select; await RefreshAsync(); });
        CharacterEditor = new CharacterEditorViewModel(editors);
        ModelEditor = new ModelEditorViewModel(editors);
        NewCharacterCommand = new RelayCommand(() => CharacterEditor.OpenNew(), () => !_toolsetOff);
        EditCharacterCommand = new RelayCommand(() => _ = CharacterEditor.OpenAsync(_character!.Id), () => !_toolsetOff && _character is not null);
        ImportCommand = new RelayCommand(() => _ = ImportAsync(), () => !_toolsetOff && !_importing);
        NewModelCommand = new RelayCommand(() => ModelEditor.OpenNew(), () => !_toolsetOff);
        EditModelCommand = new RelayCommand(() => ModelEditor.OpenExisting(_model!, _rawModels), () => !_toolsetOff && _model is not null);
        row.PropertyChanged += OnRowChanged;
    }

    public CharacterEditorViewModel CharacterEditor { get; }
    public ModelEditorViewModel ModelEditor { get; }
    public RelayCommand NewCharacterCommand { get; }
    public RelayCommand EditCharacterCommand { get; }
    public RelayCommand ImportCommand { get; }
    public RelayCommand NewModelCommand { get; }
    public RelayCommand EditModelCommand { get; }

    /// <summary>What the last import did, including which card fields were dropped.</summary>
    public string ImportMessage { get => _importMessage; private set { if (Set(ref _importMessage, value)) Raise(nameof(HasImportMessage)); } }
    public bool HasImportMessage => _importMessage.Length > 0;
    public ObservableCollection<string> DroppedFields { get; } = [];
    public bool HasDroppedFields => DroppedFields.Count > 0;

    public ToolsetRowViewModel Row { get; }
    public override string? ToolsetId => Row.Id;
    public ObservableCollection<CharacterItem> Characters { get; } = [];
    public ObservableCollection<ModelItem> Models { get; } = [];
    public RelayCommand RefreshCommand { get; }
    public RelayCommand RecheckCommand { get; }
    public RelayCommand StartChatCommand { get; }
    public RelayCommand CopyCommand { get; }

    public bool IsLoading { get => _loading; private set { if (Set(ref _loading, value)) RaiseStates(); } }
    public bool ToolsetOff { get => _toolsetOff; private set { if (Set(ref _toolsetOff, value)) { Raise(nameof(ShowContent)); RaiseStates(); } } }
    public bool ShowContent => !_toolsetOff;
    public string ToolsetOffText => "AI Friends is off. Turn it on from Home.";

    /// <summary>"Ollama: ok" or "Ollama: unavailable: …".</summary>
    public string LlmText { get => _llm; private set => Set(ref _llm, value); }
    public string Status { get => _status; private set { if (Set(ref _status, value)) Raise(nameof(HasStatus)); } }
    public bool HasStatus => _status.Length > 0;
    public string Error { get => _error; private set { if (Set(ref _error, value)) Raise(nameof(HasError)); } }
    public bool HasError => _error.Length > 0;
    public string LoadWarning { get => _loadWarning; private set { if (Set(ref _loadWarning, value)) Raise(nameof(HasLoadWarning)); } }
    public bool HasLoadWarning => _loadWarning.Length > 0;

    public CharacterItem? SelectedCharacter
    {
        get => _character;
        set
        {
            if (!Set(ref _character, value)) return;
            // Choosing a character picks its default model when it names one that exists; the user can still change it.
            if (value?.DefaultModelId is { Length: > 0 } d && Models.FirstOrDefault(m => m.Id == d) is { } match) SelectedModel = match;
            RaiseStates();
        }
    }

    public ModelItem? SelectedModel
    {
        get => _model;
        set { if (Set(ref _model, value)) { Raise(nameof(ModelWarning)); Raise(nameof(HasModelWarning)); RaiseStates(); } }
    }

    public string ModelWarning => _model?.Pulled == false ? "This model is not pulled in Ollama yet, so chat will fail until it is." : "";
    public bool HasModelWarning => ModelWarning.Length > 0;

    /// <summary>Set only when allowRemoteOllama is on: names the host (never the full URL, which may carry credentials).</summary>
    public string RemoteNotice
    {
        get
        {
            var settings = Row.Settings;
            if (settings is null || !settings.TryGetValue("allowRemoteOllama", out JsonElement allow) || allow.ValueKind != JsonValueKind.True) return "";
            string host = "localhost";
            bool http = true;
            if (settings.TryGetValue("ollamaUrl", out JsonElement url) && url.ValueKind == JsonValueKind.String
                && Uri.TryCreate(url.GetString(), UriKind.Absolute, out Uri? uri) && uri.Host.Length > 0)
            {
                host = uri.Host;
                http = uri.Scheme == Uri.UriSchemeHttp;
            }
            return http ? $"Conversations go to {host} over plain HTTP." : $"Conversations go to {host}.";
        }
    }
    public bool HasRemoteNotice => RemoteNotice.Length > 0;

    public bool CanStartChat => !_toolsetOff && !_starting && _character is not null && _model is not null
        && FriendsIds.IsValid(_character.Id) && FriendsIds.IsValid(_model.Id);

    /// <summary>The exact command to run, or empty. Quoted for the shell named in <see cref="CommandShell"/>.</summary>
    public string CommandText { get => _commandText; private set { if (Set(ref _commandText, value)) { Raise(nameof(HasCommand)); CopyCommand.RaiseCanExecuteChanged(); } } }
    public bool HasCommand => _commandText.Length > 0;
    public string CommandNote { get => _commandNote; private set => Set(ref _commandNote, value); }
    public string CommandShell => ChatCommand.ShellFor(_services.Environment) == ShellKind.PowerShell ? "PowerShell" : "a terminal (zsh or bash)";

    public override void Dispose() => Row.PropertyChanged -= OnRowChanged;

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolsetRowViewModel.SettingsJson)) { Raise(nameof(RemoteNotice)); Raise(nameof(HasRemoteNotice)); }
        // The toolset was switched on while this page showed the off notice: load once. This is a reaction, not a poll.
        if (e.PropertyName == nameof(ToolsetRowViewModel.Actual) && _toolsetOff && Row.Actual == "on" && !_loading) _ = RefreshAsync();
    }

    private void RaiseStates()
    {
        Raise(nameof(CanStartChat));
        StartChatCommand.RaiseCanExecuteChanged();
        NewCharacterCommand.RaiseCanExecuteChanged();
        EditCharacterCommand.RaiseCanExecuteChanged();
        ImportCommand.RaiseCanExecuteChanged();
        NewModelCommand.RaiseCanExecuteChanged();
        EditModelCommand.RaiseCanExecuteChanged();
        RefreshCommand.RaiseCanExecuteChanged();
        RecheckCommand.RaiseCanExecuteChanged();
    }

    private async Task<FriendsClient?> ConnectAsync(CancellationToken ct)
    {
        if (_context.Connection is null) { Error = "Not connected to a host."; return null; }
        HostConnectionResult conn = await _context.Connection.ConnectAsync(ct);
        if (conn is HostConnected c) return new FriendsClient(c.Client);
        Error = "Tool_Box is not running.";
        return null;
    }

    /// <summary>Like <see cref="ConnectAsync"/> but leaves the page's error line alone: the editors show their own messages.</summary>
    private async Task<FriendsClient?> ConnectQuietAsync(CancellationToken ct)
    {
        if (_context.Connection is null) return null;
        return await _context.Connection.ConnectAsync(ct) is HostConnected c ? new FriendsClient(c.Client) : null;
    }

    /// <summary>Loads status, characters and models once. Selections are kept by id; one that no longer exists is cleared.</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        int id = ++_loadId;
        IsLoading = true;
        Error = "";
        Status = "";
        try
        {
            FriendsClient? client = await ConnectAsync(ct);
            if (client is null) return;

            var status = await client.GetStatusAsync(ct);
            if (id != _loadId) return;
            if (status.ToolsetOff) { SetOff(); return; }
            if (status.Error is not null) { Error = status.Error; return; }
            ToolsetOff = false;
            LlmText = LlmLabel(status.Value?.Llm);

            var characters = await client.ListCharactersAsync(ct);
            var models = await client.ListModelsAsync(ct);
            if (id != _loadId) return;
            if (characters.ToolsetOff || models.ToolsetOff) { SetOff(); return; }
            if (characters.Error is not null || models.Error is not null) { Error = characters.Error ?? models.Error!; return; }

            string? keepCharacter = _pendingSelect ?? _character?.Id, keepModel = _model?.Id;
            _pendingSelect = null;
            _rawModels = models.Value!.RawById;
            Replace(Models, (models.Value!.Profiles ?? []).Select(p => new ModelItem(p)));
            Replace(Characters, (characters.Value!.Items ?? []).Select(c => new CharacterItem(c)));
            int warnings = (characters.Value.Warnings?.Count ?? 0) + (models.Value.Warnings?.Count ?? 0);
            LoadWarning = warnings > 0 ? $"The host reported {warnings} warning(s) while loading. Some entries may be missing." : "";

            // Re-select by id. A missing one becomes null, which disables Start chat (the stale-selection guard).
            _character = Characters.FirstOrDefault(c => c.Id == keepCharacter);
            _model = Models.FirstOrDefault(m => m.Id == keepModel);
            Raise(nameof(SelectedCharacter));
            Raise(nameof(SelectedModel));
            Raise(nameof(ModelWarning));
            Raise(nameof(HasModelWarning));
            RaiseStates();
            if (keepCharacter is not null && _character is null) Status = "The selected character is no longer there.";
            else if (keepModel is not null && _model is null) Status = "The selected model is no longer there.";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = $"Couldn't load: {ex.GetType().Name}"; }
        finally
        {
            if (id == _loadId) IsLoading = false;
        }
    }

    private void SetOff()
    {
        ToolsetOff = true;
        Characters.Clear();
        Models.Clear();
        _character = null;
        _model = null;
        _rawModels = null;
        Raise(nameof(SelectedCharacter));
        Raise(nameof(SelectedModel));
        LlmText = "";
        CharacterEditor.Close();
        ModelEditor.Close();
        RaiseStates();
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (T item in items) target.Add(item);
    }

    private static string LlmLabel(string? llm) => string.IsNullOrEmpty(llm) ? "Ollama: unknown" : $"Ollama: {llm}";

    /// <summary>Probes Ollama again (<c>POST /friends/recheck</c>); the lists are not reloaded.</summary>
    public async Task RecheckAsync(CancellationToken ct = default)
    {
        Error = "";
        try
        {
            FriendsClient? client = await ConnectAsync(ct);
            if (client is null) return;
            var r = await client.RecheckAsync(ct);
            if (r.ToolsetOff) SetOff();
            else if (r.Error is not null) Error = r.Error;
            else LlmText = LlmLabel(r.Value?.Llm);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = $"Couldn't recheck: {ex.GetType().Name}"; }
    }

    /// <summary>
    /// Opens a Terminal window on macOS; elsewhere, or if that fails, shows the command. Ids are validated again here
    /// (not just when picked) and again inside the command builder.
    /// </summary>
    public async Task StartChatAsync(CancellationToken ct = default)
    {
        if (!CanStartChat) return;
        string character = _character!.Id, model = _model!.Id;
        Error = "";
        Status = "";
        CommandText = "";
        CommandNote = "";
        if (!FriendsIds.IsValid(character) || !FriendsIds.IsValid(model)) { Error = "The character or model is not valid."; return; }

        _starting = true;
        RaiseStates();
        try
        {
            ChatTool tool = _services.ResolveTool();
            LaunchResult result = _services.Environment.IsMacOS
                ? await _services.Launcher.LaunchAsync(tool, character, model, ct)
                : LaunchResult.ShowCommand("Opening a window is only supported on macOS. Run the command below in a terminal.");
            if (result.Launched) { Status = "Opened Terminal."; return; }

            ChatCommand command = ChatCommand.Build(tool, character, model);
            CommandText = command.Render(ChatCommand.ShellFor(_services.Environment));
            CommandNote = tool.Resolved || string.IsNullOrEmpty(tool.Note) ? result.Reason ?? "" : $"{result.Reason} {tool.Note}".Trim();
        }
        catch (ArgumentException) { Error = "The character or model is not valid."; }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Error = $"Couldn't start the chat: {ex.GetType().Name}"; }
        finally
        {
            _starting = false;
            RaiseStates();
        }
    }

    /// <summary>
    /// Imports a character card: the file's size is checked against the host's 1 MiB cap before it is read, the text must be
    /// JSON, and the host's list of dropped fields is shown. The new character is selected afterwards.
    /// </summary>
    public async Task ImportAsync(CancellationToken ct = default)
    {
        if (_importing || _toolsetOff) return;
        ImportMessage = "";
        DroppedFields.Clear();
        Raise(nameof(HasDroppedFields));
        _importing = true;
        RaiseStates();
        try
        {
            if (_services.FilePicker is not { } picker) { ImportMessage = "No file dialog is available here."; return; }
            PickedFile? file = await picker.PickCardAsync(ct);
            if (file is null) return; // cancelled
            if (file.Size > FriendsLimits.ImportBytes)
            {
                ImportMessage = $"{file.Name} is larger than 1 MiB, so it was not read. The host would refuse it too.";
                return;
            }

            JsonElement card;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(await file.ReadTextAsync(ct));
                card = doc.RootElement.Clone();
            }
            catch (JsonException) { ImportMessage = $"{file.Name} is not valid JSON."; return; }
            catch (InvalidDataException) { ImportMessage = $"{file.Name} is larger than 1 MiB."; return; }

            FriendsClient? client = await ConnectQuietAsync(ct);
            if (client is null) { ImportMessage = "Not connected to Tool_Box."; return; }
            var result = await client.ImportAsync(card, ct);
            if (result.ToolsetOff) { SetOff(); return; }
            if (result.Error is not null) { ImportMessage = result.Error; return; }

            var imported = result.Value!.Character!;
            foreach (DroppedFieldDto d in result.Value.Dropped ?? []) DroppedFields.Add(string.IsNullOrEmpty(d.Reason) ? $"{d.Path}" : $"{d.Path}: {d.Reason}");
            Raise(nameof(HasDroppedFields));
            ImportMessage = DroppedFields.Count == 0
                ? $"Imported \"{imported.Name}\" as {imported.Id}. Not trusted until you trust it."
                : $"Imported \"{imported.Name}\" as {imported.Id}. Not trusted until you trust it. {DroppedFields.Count} card field(s) were dropped:";
            _pendingSelect = imported.Id;
            await RefreshAsync(ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ImportMessage = $"Couldn't import: {ex.GetType().Name}"; }
        finally
        {
            _importing = false;
            RaiseStates();
        }
    }

    public async Task CopyAsync()
    {
        if (!HasCommand) return;
        try
        {
            await _services.Clipboard.SetTextAsync(_commandText);
            Status = "Copied.";
        }
        catch (Exception ex) { Error = $"Couldn't copy: {ex.GetType().Name}"; }
    }
}
