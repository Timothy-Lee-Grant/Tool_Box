using ToolBox.Core.Health;
using ToolBox.Core.Toolsets;

namespace ToolBox.Friends;

/// <summary>
/// Checks whether Ollama answers and reports it as <c>friends.llm</c> in the component registry. Public so later
/// callers can re-probe (F-D after a failed or successful chat call, F-E's recheck route). Reads the settings at
/// call time (ADR-033). The status text never contains the URL: /health shows it and settings must stay off /health.
/// </summary>
public sealed class OllamaProbe(IToolsetSettingsSource settings, ComponentStatusRegistry registry, HttpClient http)
{
    public const string Component = "friends.llm";

    /// <summary>How long a probe waits. A property so tests need not wait 2 real seconds.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(2);

    private readonly object _gate = new();
    private bool _stopped;

    /// <summary>
    /// Probes and records the result as <c>friends.llm</c>, unless the toolset has been stopped: a probe that was still in
    /// flight when Stop cleared the key must not write it back. The check and the write share one lock with
    /// <see cref="Clear"/>, so there is no window between "still on?" and "set".
    /// </summary>
    public async Task<string> ProbeAsync(CancellationToken cancellationToken)
    {
        var (status, _) = await QueryAsync(wantNames: false, cancellationToken).ConfigureAwait(false);
        TrySet(status);
        return status;
    }

    /// <summary>Probes and returns the status without recording it (F-E's recheck decides whether to write).</summary>
    public async Task<string> CheckAsync(CancellationToken cancellationToken) =>
        (await QueryAsync(wantNames: false, cancellationToken).ConfigureAwait(false)).Status;

    /// <summary>
    /// What Ollama has pulled (the names from <c>/api/tags</c>) plus the same status labels as the probe. Never writes the
    /// registry and never puts the URL in the status. Empty names whenever the status isn't "ok".
    /// </summary>
    public Task<(string Status, IReadOnlyList<string> Names)> ListModelsAsync(CancellationToken cancellationToken) =>
        QueryAsync(wantNames: true, cancellationToken);

    /// <summary>Writes the status unless stopped. Returns whether it was written.</summary>
    public bool TrySet(string status)
    {
        lock (_gate)
        {
            if (_stopped) return false;
            registry.Set(Component, status);
            return true;
        }
    }

    private async Task<(string Status, IReadOnlyList<string> Names)> QueryAsync(bool wantNames, CancellationToken cancellationToken)
    {
        try
        {
            var s = FriendsSettings.From(settings.Get(FriendsSettings.ToolsetId));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(Timeout);
            var uri = new Uri(new Uri(s.OllamaUrl.TrimEnd('/') + "/"), "api/tags");
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return ($"unavailable: HTTP {(int)response.StatusCode}", []);
            if (!wantNames) return ("ok", []);

            await using var body = await response.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var doc = await System.Text.Json.JsonDocument.ParseAsync(body, cancellationToken: cts.Token).ConfigureAwait(false);
            var names = new List<string>();
            if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && doc.RootElement.TryGetProperty("models", out var models)
                && models.ValueKind == System.Text.Json.JsonValueKind.Array)
                foreach (var m in models.EnumerateArray())
                    if (m.ValueKind == System.Text.Json.JsonValueKind.Object
                        && m.TryGetProperty("name", out var n) && n.ValueKind == System.Text.Json.JsonValueKind.String
                        && n.GetString() is { Length: > 0 } name)
                        names.Add(name);
            return ("ok", names);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return ($"unavailable: timed out after {Timeout.TotalSeconds:0.#} s", []);
        }
        catch (HttpRequestException)
        {
            // Refused, DNS failure, unreachable: we can't tell them apart reliably, so the label doesn't pretend to.
            return ("unavailable: cannot connect", []);
        }
        catch (System.Text.Json.JsonException)
        {
            return ("unavailable: unexpected reply", []);
        }
        catch (Exception)
        {
            return ("unavailable: probe failed", []);
        }
    }

    /// <summary>Stop: from now on nothing is written until <see cref="Activate"/>, and the key is removed.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _stopped = true;
            registry.Remove(Component);
        }
    }

    /// <summary>Start: probes may write again. A probe that never saw Start (a bare probe in a test) is active by default.</summary>
    public void Activate()
    {
        lock (_gate) _stopped = false;
    }
}
