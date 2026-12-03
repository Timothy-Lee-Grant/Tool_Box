using System.ComponentModel;
using System.Runtime.CompilerServices;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop;

/// <summary>What <see cref="MainWindowViewModel.StopHostAsync"/> did. <c>NothingRunning</c> is not a failure.</summary>
public enum StopOutcome { Stopped, NothingRunning, Failed }

/// <summary>View-model for the main window; later issues add navigation between pages.</summary>
public sealed class MainWindowViewModel(HomeViewModel home, IHostConnection? connection = null, TimeProvider? time = null) : INotifyPropertyChanged
{
    public static readonly TimeSpan StopWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan StopPoll = TimeSpan.FromMilliseconds(200);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private string _title = "Tool_Box";
    private string _quitError = "";
    private bool _stopping;

    /// <summary>Shown in the confirmation dialog. It says "any host" because the GUI may not have started it.</summary>
    public const string StopConfirmText =
        "This stops the Tool_Box host, even if this window did not start it. Every client connected to it (Claude, scripts) loses its tools. Stop it and quit?";

    /// <summary>The tray's version of the confirmation: it stops the host but the GUI stays open.</summary>
    public const string StopOnlyConfirmText =
        "This stops the Tool_Box host, even if this window did not start it. Every client connected to it (Claude, scripts) loses its tools. Stop it?";

    /// <summary>Why "Quit and stop host" did not quit; empty when there is nothing to say.</summary>
    public string QuitError { get => _quitError; private set { if (_quitError == value) return; _quitError = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasQuitError)); } }
    public bool HasQuitError => _quitError.Length > 0;

    /// <summary>
    /// Ask the host to stop, via <c>POST /shutdown</c> only (never a kill by PID: /shutdown runs the persist hooks),
    /// then wait up to 5 s for it to stop answering. <c>Stopped</c> or <c>NothingRunning</c> means the host is gone and the window may close. <c>Failed</c> means
    /// the window stays open and <see cref="QuitError"/> says why. Closing the window never calls this.
    /// </summary>
    public async Task<StopOutcome> StopHostAsync(CancellationToken ct = default)
    {
        if (connection is null || _stopping) return StopOutcome.Failed;
        _stopping = true;
        QuitError = "";
        try
        {
            HostConnectionResult conn = await connection.ConnectAsync(ct);
            if (conn is not HostConnected c)
                return StopOutcome.NothingRunning; // Nothing to stop; a quitting caller proceeds, the tray says so.

            AdminResult result = await c.Client.ShutdownAsync(ct);
            string? problem = result switch
            {
                AdminAccepted => null,
                AdminTokenUnavailable t => t.Message,
                AdminUnauthorized => "The host refused the admin token.",
                AdminUnreachable r => $"Can't reach Tool_Box: {r.Reason}",
                AdminProblem p => $"Tool_Box answered with an error: HTTP {p.Problem.Status} {p.Problem.Title}",
                _ => "Unexpected answer from Tool_Box.",
            };
            if (problem is not null)
            {
                QuitError = $"Couldn't stop the host: {problem} The window stays open.";
                return StopOutcome.Failed;
            }

            DateTimeOffset deadline = _time.GetUtcNow() + StopWait;
            while (await connection.ConnectAsync(ct) is HostConnected)
            {
                if (_time.GetUtcNow() >= deadline)
                {
                    QuitError = "The host accepted the stop request but is still answering after 5 s. The window stays open.";
                    return StopOutcome.Failed;
                }
                await Task.Delay(StopPoll, _time, ct);
            }
            return StopOutcome.Stopped;
        }
        catch (OperationCanceledException)
        {
            return StopOutcome.Failed;
        }
        catch (Exception ex)
        {
            QuitError = $"Couldn't stop the host: {ex.Message} The window stays open.";
            return StopOutcome.Failed;
        }
        finally
        {
            _stopping = false;
        }
    }

    /// <summary>Show a short message in the window's message line (used by the tray's "Stop host" when nothing runs).</summary>
    public void ShowNotice(string text) => QuitError = text;

    public HomeViewModel Home { get; } = home;

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
