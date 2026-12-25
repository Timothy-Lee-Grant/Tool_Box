using System.Text.Json;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;

namespace ToolBox.Desktop.Tests.Home;

public sealed class FakeAdminClient : IAdminClient
{
    public AdminResult Status { get; set; } = new AdminOk<StatusDto>(Dto());
    public AdminResult SetEnabledResult { get; set; } = new AdminAccepted();
    public List<(string Id, bool Enabled)> SetCalls { get; } = [];
    public int StatusCalls;
    /// <summary>When set, GetStatusAsync waits for it (to hold a poll in flight).</summary>
    public TaskCompletionSource<AdminResult>? Gate { get; set; }

    public Task<AdminResult> GetStatusAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref StatusCalls);
        return Gate is { } g ? g.Task : Task.FromResult(Status);
    }

    public Task<AdminResult> SetEnabledAsync(string toolsetId, bool enabled, CancellationToken ct = default)
    {
        SetCalls.Add((toolsetId, enabled));
        return Task.FromResult(SetEnabledResult);
    }

    public Task<AdminResult> GetToolsetsAsync(CancellationToken ct = default) => throw new NotSupportedException();
    public Task<AdminResult> SetSettingsAsync(string toolsetId, IReadOnlyDictionary<string, JsonElement> settings, CancellationToken ct = default) => throw new NotSupportedException();
    public AdminResult SetSettingsResult { get; set; } = new AdminAccepted();
    public List<(string Id, string Json)> SettingsCalls { get; } = [];
    public Task<AdminResult> SetSettingsRawAsync(string toolsetId, string json, CancellationToken ct = default)
    {
        SettingsCalls.Add((toolsetId, json));
        return Task.FromResult(SetSettingsResult);
    }
    public AdminResult ShutdownResult { get; set; } = new AdminAccepted();
    public int ShutdownCalls;
    /// <summary>Runs when /shutdown is called, e.g. to make the fake connection report the host gone.</summary>
    public Action? OnShutdown { get; set; }

    public Task<AdminResult> ShutdownAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref ShutdownCalls);
        OnShutdown?.Invoke();
        return Task.FromResult(ShutdownResult);
    }
    public Task<AdminResult> RotateTokenAsync(CancellationToken ct = default) => throw new NotSupportedException();
    /// <summary>Answers <see cref="SendJsonAsync"/>; null means "not expected in this test".</summary>
    public Func<HttpMethod, string, JsonElement?, AdminResult>? JsonHandler { get; set; }
    public List<(HttpMethod Method, string Path)> JsonCalls { get; } = [];
    public Task<AdminResult> SendJsonAsync(HttpMethod method, string relativePath, JsonElement? body, CancellationToken ct = default)
    {
        lock (JsonCalls) JsonCalls.Add((method, relativePath));
        if (JsonHandler is null) throw new NotSupportedException();
        return Task.FromResult(JsonHandler(method, relativePath, body));
    }

    public static AdminToolsetDto Row(string id, string name, string actual, string? reason = null, string? pinnedBy = null, Dictionary<string, JsonElement>? settings = null) =>
        new(id, name, name + " description", actual is "on" or "starting", actual == "on", actual, reason, pinnedBy, settings);

    public static StatusDto Dto(params AdminToolsetDto[] rows) =>
        new("ok", "1.0", "00:00:01", null, null, rows.ToDictionary(r => r.Id));

    public static AdminResult Ok(params AdminToolsetDto[] rows) => new AdminOk<StatusDto>(Dto(rows));
}

public sealed class FakeHostConnection : IHostConnection
{
    public FakeAdminClient Client { get; } = new();
    public HostConnectionResult Result { get; set; }
    public int ConnectCalls;

    public FakeHostConnection() => Result = new HostConnected(Client);

    public Task<HostConnectionResult> ConnectAsync(CancellationToken ct = default)
    {
        Interlocked.Increment(ref ConnectCalls);
        return Task.FromResult(Result);
    }
}
