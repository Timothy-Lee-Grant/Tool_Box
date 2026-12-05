using System.Text.Json;
using System.Windows.Input;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Home;

/// <summary>
/// One toolset row. The host's <c>Actual</c> (off, starting, on, stopping, failed; see DesiredRosterSource) is the
/// source of truth and is shown as it comes, including values we do not know. The only state we add is "pending":
/// between a click and the poll that confirms it, so the switch is never optimistic.
/// </summary>
public sealed class ToolsetRowViewModel : ObservableObject
{
    private readonly Action<ToolsetRowViewModel> _onToggle;
    private string _actual = "";
    private string? _reason;
    private string? _pinnedBy;
    private bool _stale;
    private string _name = "";
    private string _description = "";
    private string? _note;

    // Pending toggle bookkeeping.
    private bool? _pendingTarget;
    private DateTimeOffset _pendingSince;
    private string _actualAtRequest = "";
    private bool _seenOther;

    public ToolsetRowViewModel(string id, Action<ToolsetRowViewModel> onToggle)
    {
        Id = id;
        _onToggle = onToggle;
        ToggleCommand = new RelayCommand(() => _onToggle(this), () => CanToggle);
        OpenCommand = new RelayCommand(() => OnOpen?.Invoke(this), () => true);
    }

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Set by <see cref="HomeViewModel"/>: opens this toolset's page.</summary>
    internal Action<ToolsetRowViewModel>? OnOpen { get; set; }
    public ICommand OpenCommand { get; }

    private Dictionary<string, JsonElement>? _settings;
    /// <summary>The host's settings, verbatim; null when it reported none.</summary>
    public Dictionary<string, JsonElement>? Settings => _settings;
    /// <summary>The host's settings as indented JSON (<c>{}</c> when none): what the settings editor loads.</summary>
    public string SettingsJson { get; private set; } = "{}";

    public string Id { get; }
    public string Name { get => _name; private set => Set(ref _name, value); }
    public string Description { get => _description; private set => Set(ref _description, value); }
    /// <summary>The host's value, verbatim.</summary>
    public string Actual { get => _actual; private set => Set(ref _actual, value); }
    public string? Reason { get => _reason; private set => Set(ref _reason, value); }
    public string? PinnedBy { get => _pinnedBy; private set => Set(ref _pinnedBy, value); }
    /// <summary>Shown when a toggle timed out without the host changing state.</summary>
    public string? Note { get => _note; private set => Set(ref _note, value); }

    public bool IsPending => _pendingTarget is not null;
    public bool IsPinned => !string.IsNullOrEmpty(PinnedBy);
    public string PinnedLabel => IsPinned ? $"Set by {PinnedBy}" : "";
    public bool HasReason => !string.IsNullOrEmpty(Reason);
    public bool HasNote => !string.IsNullOrEmpty(Note);

    /// <summary>True while the last poll failed: the row stays, dimmed, and cannot be toggled.</summary>
    public bool IsStale
    {
        get => _stale;
        set
        {
            if (!Set(ref _stale, value)) return;
            RaiseDerived();
        }
    }

    public double RowOpacity => IsStale ? 0.5 : 1.0;
    public bool CanToggle => !IsPinned && !IsPending && !IsStale;

    /// <summary>What the switch shows: the requested state while pending, otherwise on/starting means on.</summary>
    public bool IsOn => _pendingTarget ?? (Actual is "on" or "starting");

    public string DisplayState => _pendingTarget switch
    {
        true => "starting",
        false => "stopping",
        null => Actual,
    };

    public ICommand ToggleCommand { get; }

    internal void Update(AdminToolsetDto dto, DateTimeOffset now)
    {
        Name = dto.Name;
        Description = dto.Description;
        Reason = dto.Reason;
        PinnedBy = dto.PinnedBy;
        Actual = dto.Actual;
        _settings = dto.Settings;
        string json = dto.Settings is null ? "{}" : JsonSerializer.Serialize(dto.Settings, Indented);
        if (json != SettingsJson)
        {
            SettingsJson = json;
            Raise(nameof(SettingsJson));
        }

        if (_pendingTarget is bool target)
        {
            if (dto.Actual != _actualAtRequest) _seenOther = true;
            string settled = target ? "on" : "off";
            if (dto.Actual == settled || (dto.Actual == "failed" && _seenOther))
                _pendingTarget = null;
            else if (now - _pendingSince >= HomeViewModel.PendingTimeout)
            {
                _pendingTarget = null;
                Note = "The host did not change state.";
            }
        }
        RaiseDerived();
    }

    /// <summary>Called after a poll that did not produce rows (host gone): a pending toggle can still time out.</summary>
    internal void ExpirePending(DateTimeOffset now)
    {
        if (_pendingTarget is null || now - _pendingSince < HomeViewModel.PendingTimeout) return;
        _pendingTarget = null;
        Note = "The host did not change state.";
        RaiseDerived();
    }

    internal void BeginPending(bool target, DateTimeOffset now)
    {
        _pendingTarget = target;
        _pendingSince = now;
        _actualAtRequest = Actual;
        _seenOther = false;
        Note = null;
        RaiseDerived();
    }

    internal void ClearPending()
    {
        if (_pendingTarget is null) return;
        _pendingTarget = null;
        RaiseDerived();
    }

    private void RaiseDerived()
    {
        Raise(nameof(IsPending));
        Raise(nameof(IsPinned));
        Raise(nameof(PinnedLabel));
        Raise(nameof(HasReason));
        Raise(nameof(HasNote));
        Raise(nameof(RowOpacity));
        Raise(nameof(CanToggle));
        Raise(nameof(IsOn));
        Raise(nameof(DisplayState));
        ((RelayCommand)ToggleCommand).RaiseCanExecuteChanged();
    }
}
