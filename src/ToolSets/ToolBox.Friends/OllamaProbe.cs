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

    public async Task<string> ProbeAsync(CancellationToken cancellationToken)
    {
        string status;
        try
        {
            var s = FriendsSettings.From(settings.Get(FriendsSettings.ToolsetId));
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(Timeout);
            var uri = new Uri(new Uri(s.OllamaUrl.TrimEnd('/') + "/"), "api/tags");
            using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            status = response.IsSuccessStatusCode ? "ok" : $"unavailable: HTTP {(int)response.StatusCode}";
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            status = $"unavailable: timed out after {Timeout.TotalSeconds:0.#} s";
        }
        catch (HttpRequestException)
        {
            status = "unavailable: connection refused";
        }
        catch (Exception)
        {
            status = "unavailable: probe failed";
        }
        registry.Set(Component, status);
        return status;
    }

    public void Clear() => registry.Remove(Component);
}
