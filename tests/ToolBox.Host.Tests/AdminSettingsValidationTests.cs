using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ToolBox.Core;
using ToolBox.Core.Desired;
using ToolBox.Core.Health;
using ToolBox.Core.Toolsets;

namespace ToolBox.Host.Tests;

/// <summary>
/// ADR-032: a toolset's optional settings validator runs before the admin PUT writes, and again (per key, fail-soft)
/// when the roster loads the file. The catalog has no injection seam, so these tests mount the real admin routes
/// over fake catalog entries instead of booting the full host.
/// </summary>
public sealed class AdminSettingsValidationTests : IAsyncLifetime
{
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-settings-validation-").FullName;
    private readonly HttpClient _http = new();
    private WebApplication? _app;

    private string FilePath => Path.Combine(_dir, "desired-state.json");

    /// <summary>"strict" allows only {width: 1..100}; "boom" throws; "free" has no validator.</summary>
    private static ToolsetCatalogEntry[] Entries() =>
    [
        new("strict", "Strict", "validated", _ => { }, Strict),
        new("boom", "Boom", "throws", _ => { }, _ => throw new InvalidOperationException("secret-value-123")),
        new("free", "Free", "no validator", _ => { }),
    ];

    private static IReadOnlyList<SettingsError> Strict(IReadOnlyDictionary<string, JsonElement> s)
    {
        var errors = new List<SettingsError>();
        foreach (var (key, value) in s)
        {
            if (key != "width") errors.Add(new(key, "unknown setting"));
            else if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out int w) || w is < 1 or > 100)
                errors.Add(new(key, "must be a whole number from 1 to 100"));
        }
        return errors;
    }

    private sealed class CountingReconciler : IToolsetReconciler
    {
        public int Requests;
        public void RequestReconcile() => Requests++;
    }

    private readonly CountingReconciler _reconciler = new();

    public async Task InitializeAsync()
    {
        var store = new DesiredStateStore(FilePath);
        var config = new ConfigurationBuilder().Build();
        var entries = Entries();
        var resolution = EnabledResolution.Resolve(config, store.Load().State, entries.Select(e => e.Id));
        var roster = new DesiredRosterSource(store, config, entries, new ComponentStatusRegistry(), resolution);
        var writes = new AdminWriteService(store, roster, config, new ToolsetStatusBoard(), _reconciler);

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(roster);
        builder.Services.AddSingleton(writes);
        builder.Services.AddSingleton<IToolsetReconciler>(_reconciler);
        builder.Services.AddSingleton(new ToolsetStatusBoard());
        // Never called here, but registered so the minimal-API parameter binder sees services, not bodies.
        builder.Services.AddSingleton(new ComponentStatusRegistry());
        builder.Services.AddSingleton(new ToolBox.Core.ServerInfoProvider(TimeProvider.System, []));
        builder.Services.AddSingleton(new ToolBox.Core.Admin.AdminTokenStore(Path.Combine(_dir, "token")));
        _app = builder.Build();
        _app.MapAdminApi();
        await _app.StartAsync();
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        if (_app is not null) { await _app.StopAsync(); await _app.DisposeAsync(); }
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private Task<HttpResponseMessage> PutSettings(string id, string body) =>
        _http.PutAsync($"{_app!.Urls.First().TrimEnd('/')}/api/v1/toolsets/{id}/settings",
            new StringContent(body, Encoding.UTF8, "application/json"));

    private static async Task<JsonNode> JsonAsync(HttpResponseMessage r) => JsonNode.Parse(await r.Content.ReadAsStringAsync())!;

    [Fact]
    public async Task A_valid_put_is_accepted_and_saved()
    {
        var response = await PutSettings("strict", """{"width":40}""");
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(40, (int)JsonNode.Parse(File.ReadAllText(FilePath))!["toolsets"]!["strict"]!["settings"]!["width"]!);
        Assert.Equal(1, _reconciler.Requests);
    }

    [Fact]
    public async Task An_invalid_put_is_400_with_errors_and_a_readable_detail_and_writes_nothing()
    {
        var response = await PutSettings("strict", """{"width":500,"widht":1}""");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var body = await JsonAsync(response);
        Assert.Equal("invalid-settings", (string)body["code"]!);
        var errors = body["errors"]!.AsArray();
        Assert.Equal(2, errors.Count);
        Assert.Equal("width", (string)errors[0]!["key"]!);
        Assert.Equal("must be a whole number from 1 to 100", (string)errors[0]!["message"]!);
        string detail = (string)body["detail"]!;
        Assert.Contains("width: must be a whole number from 1 to 100", detail);
        Assert.Contains("widht: unknown setting", detail);
        Assert.False(File.Exists(FilePath));
        Assert.Equal(0, _reconciler.Requests);
    }

    [Fact]
    public async Task An_unknown_key_is_rejected_on_put()
    {
        var response = await PutSettings("strict", """{"nope":1}""");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("nope: unknown setting", (string)(await JsonAsync(response))["detail"]!);
    }

    [Fact]
    public async Task A_long_error_list_is_summarised_in_detail_but_complete_in_errors()
    {
        string keys = string.Join(",", Enumerable.Range(0, 8).Select(i => $"\"k{i}\":1"));
        var body = await JsonAsync(await PutSettings("strict", "{" + keys + "}"));
        Assert.Equal(8, body["errors"]!.AsArray().Count);
        Assert.EndsWith("…and 3 more", (string)body["detail"]!);
    }

    [Fact]
    public async Task A_toolset_without_a_validator_accepts_anything_as_before()
    {
        Assert.Equal(HttpStatusCode.Accepted, (await PutSettings("free", """{"anything":[1,2]}""")).StatusCode);
    }

    [Fact]
    public async Task A_validator_that_throws_is_500_with_its_own_code_and_leaks_nothing()
    {
        var response = await PutSettings("boom", """{"x":"secret-value-123"}""");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        string text = await response.Content.ReadAsStringAsync();
        Assert.Equal("settings-validator-failed", (string)JsonNode.Parse(text)!["code"]!);
        Assert.Contains("InvalidOperationException", text);
        Assert.DoesNotContain("secret-value-123", text);
        Assert.False(File.Exists(FilePath));

        // The host is still up.
        Assert.Equal(HttpStatusCode.Accepted, (await PutSettings("free", "{}")).StatusCode);
    }

    [Fact]
    public async Task The_body_shape_is_checked_before_the_settings()
    {
        var response = await PutSettings("strict", "[1]");
        Assert.Equal("invalid-body", (string)(await JsonAsync(response))["code"]!);
    }

    // ---- load-time policy (roster) ----

    private (DesiredRosterSource Roster, List<string> Warnings) LoadRoster(string json)
    {
        File.WriteAllText(FilePath, json);
        var store = new DesiredStateStore(FilePath);
        var config = new ConfigurationBuilder().Build();
        var entries = Entries();
        var resolution = EnabledResolution.Resolve(config, new DesiredState(), entries.Select(e => e.Id));
        return (new DesiredRosterSource(store, config, entries, new ComponentStatusRegistry(), resolution), []);
    }

    [Fact]
    public void Load_drops_only_the_invalid_and_unknown_keys_and_keeps_the_valid_ones()
    {
        var state = new DesiredStateStore(WriteFile("""{"schemaVersion":1,"toolsets":{"strict":{"settings":{"width":7,"bad":1}}}}""")).Load().State;
        var warnings = new List<string>();
        SettingsChecks.SanitizeLoaded(state, EntryMap(), warnings.Add, []);

        var kept = state.Toolsets["strict"].Settings!;
        Assert.Equal(7, kept["width"].GetInt32());
        Assert.False(kept.ContainsKey("bad"));
        var warning = Assert.Single(warnings);
        Assert.Contains("bad", warning);
        Assert.DoesNotContain("width", warning);
    }

    [Fact]
    public void Load_drops_a_key_whose_value_is_invalid_without_echoing_the_value()
    {
        var state = new DesiredStateStore(WriteFile("""{"schemaVersion":1,"toolsets":{"strict":{"settings":{"width":"abc-secret"}}}}""")).Load().State;
        var warnings = new List<string>();
        SettingsChecks.SanitizeLoaded(state, EntryMap(), warnings.Add, []);

        Assert.Empty(state.Toolsets["strict"].Settings!);
        Assert.DoesNotContain("abc-secret", Assert.Single(warnings));
    }

    [Fact]
    public void Load_treats_a_throwing_validator_as_invalid_settings_with_one_warning_naming_the_type_only()
    {
        var state = new DesiredStateStore(WriteFile("""{"schemaVersion":1,"toolsets":{"boom":{"enabled":true,"settings":{"x":"secret-value-123"}}}}""")).Load().State;
        var warnings = new List<string>();
        SettingsChecks.SanitizeLoaded(state, EntryMap(), warnings.Add, []);

        Assert.Empty(state.Toolsets["boom"].Settings!);
        Assert.True(state.Toolsets["boom"].Enabled);
        string warning = Assert.Single(warnings);
        Assert.Contains("InvalidOperationException", warning);
        Assert.DoesNotContain("secret-value-123", warning);
    }

    [Fact]
    public void Load_warns_once_per_distinct_problem_across_refreshes_and_never_rewrites_the_file()
    {
        string json = """{"schemaVersion":1,"toolsets":{"strict":{"settings":{"width":7,"bad":1}}}}""";
        var (roster, _) = LoadRoster(json);
        var warned = new HashSet<string>();
        var warnings = new List<string>();
        for (int i = 0; i < 3; i++)
        {
            var state = new DesiredStateStore(FilePath).Load().State;
            SettingsChecks.SanitizeLoaded(state, EntryMap(), warnings.Add, warned);
        }
        Assert.Single(warnings);
        Assert.Equal(json, File.ReadAllText(FilePath));
        roster.Refresh();
        Assert.Equal(7, roster.Current.Settings["strict"]["width"].GetInt32());
        Assert.False(roster.Current.Settings["strict"].ContainsKey("bad"));
    }

    [Fact]
    public void Refresh_survives_a_throwing_validator()
    {
        var (roster, _) = LoadRoster("""{"schemaVersion":1,"toolsets":{"boom":{"enabled":true,"settings":{"x":1}}}}""");
        var roundTrip = Record.Exception(() => roster.Refresh());
        Assert.Null(roundTrip);
        Assert.False(roster.Current.Settings.ContainsKey("boom"));
    }

    private string WriteFile(string json) { File.WriteAllText(FilePath, json); return FilePath; }

    private static Dictionary<string, ToolsetCatalogEntry> EntryMap() =>
        Entries().ToDictionary(e => e.Id, StringComparer.OrdinalIgnoreCase);
}
