using System.Net;
using System.Text.Json;
using ToolBox.Core.Health;
using ToolBox.Core.Toolsets;
using ToolBox.Friends;

namespace ToolBox.Friends.Tests;

public sealed class FriendsLifecycleTests
{
    private sealed class FakeSettings : IToolsetSettingsSource
    {
        public Dictionary<string, JsonElement> Values { get; set; } = [];
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) => Values;
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Requests.Add(r.RequestUri!);
            return send(r, ct);
        }
    }

    private static (FriendsLifecycle, OllamaProbe, ComponentStatusRegistry, FakeSettings, Handler) Make(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send, TimeSpan? timeout = null, TempStorage? storage = null)
    {
        var settings = new FakeSettings();
        var registry = new ComponentStatusRegistry();
        var handler = new Handler(send);
        var probe = new OllamaProbe(settings, registry, new HttpClient(handler))
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(2),
        };
        storage ??= new TempStorage();
        return (new FriendsLifecycle(probe, new FriendsSeeder(new FriendsFiles(storage))), probe, registry, settings, handler);
    }

    private static Task<HttpResponseMessage> Respond(HttpStatusCode c) =>
        Task.FromResult(new HttpResponseMessage(c));

    [Fact]
    public async Task Ollama_up_is_ok_and_the_probe_calls_api_tags()
    {
        var (life, _, reg, _, h) = Make((_, _) => Respond(HttpStatusCode.OK));
        await life.StartAsync(default);
        Assert.Equal("ok", reg.Snapshot()["friends.llm"]);
        Assert.Equal("http://localhost:11434/api/tags", h.Requests.Single().ToString());
    }

    [Fact]
    public async Task Connection_refused_is_unavailable_and_start_does_not_throw()
    {
        var (life, _, reg, _, _) = Make((_, _) => throw new HttpRequestException("refused"));
        await life.StartAsync(default);
        Assert.Equal("unavailable: connection refused", reg.Snapshot()["friends.llm"]);
    }

    [Fact]
    public async Task A_500_is_unavailable()
    {
        var (life, _, reg, _, _) = Make((_, _) => Respond(HttpStatusCode.InternalServerError));
        await life.StartAsync(default);
        Assert.Equal("unavailable: HTTP 500", reg.Snapshot()["friends.llm"]);
    }

    [Fact]
    public async Task A_server_that_never_answers_times_out()
    {
        var (life, _, reg, _, _) = Make(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage();
        }, TimeSpan.FromMilliseconds(100));
        await life.StartAsync(default);
        Assert.StartsWith("unavailable: timed out after ", reg.Snapshot()["friends.llm"]);
    }

    [Fact]
    public async Task Caller_cancellation_is_not_swallowed()
    {
        var (life, _, _, _, _) = Make(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage();
        });
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => life.StartAsync(cts.Token));
    }

    [Fact]
    public async Task No_status_value_contains_the_url()
    {
        foreach (var send in new Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>>[]
        {
            (_, _) => Respond(HttpStatusCode.OK),
            (_, _) => throw new HttpRequestException("http://localhost:11434 refused"),
            (_, _) => Respond(HttpStatusCode.BadGateway),
        })
        {
            var (life, _, reg, _, _) = Make(send);
            await life.StartAsync(default);
            Assert.DoesNotContain("localhost", reg.Snapshot()["friends.llm"]);
            Assert.DoesNotContain("11434", reg.Snapshot()["friends.llm"]);
        }
    }

    [Fact]
    public async Task Stop_removes_the_key_and_start_stop_start_works()
    {
        var (life, _, reg, _, _) = Make((_, _) => Respond(HttpStatusCode.OK));
        await life.StartAsync(default);
        await life.StopAsync(default);
        Assert.False(reg.Snapshot().ContainsKey("friends.llm"));
        await life.StartAsync(default);
        Assert.Equal("ok", reg.Snapshot()["friends.llm"]);
    }

    [Fact]
    public async Task A_changed_url_is_used_by_the_next_probe()
    {
        var (_, probe, _, settings, h) = Make((_, _) => Respond(HttpStatusCode.OK));
        await probe.ProbeAsync(default);
        settings.Values = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>("""{"ollamaUrl":"http://127.0.0.1:9999"}""")!;
        await probe.ProbeAsync(default);
        Assert.Equal("http://127.0.0.1:9999/api/tags", h.Requests[1].ToString());
    }

    [Fact]
    public async Task Nothing_is_written_to_disk_while_the_toolset_has_never_been_started()
    {
        using var storage = new TempStorage();
        var (life, _, _, _, _) = Make((_, _) => Respond(HttpStatusCode.OK), storage: storage);
        await life.StopAsync(default);
        Assert.False(Directory.Exists(storage.DirectoryFor("friends")));
    }

    [Fact]
    public async Task Seeding_happens_on_first_start_only()
    {
        using var storage = new TempStorage();
        var (life, _, _, _, _) = Make((_, _) => Respond(HttpStatusCode.OK), storage: storage);
        await life.StartAsync(default);
        string juniper = Path.Combine(storage.DirectoryFor("friends"), "characters", "juniper.json");
        Assert.True(File.Exists(juniper));

        File.Delete(juniper);
        await life.StopAsync(default);
        await life.StartAsync(default);
        Assert.False(File.Exists(juniper));
    }

    [Fact]
    public async Task A_disk_error_while_seeding_fails_start_with_a_reason_that_has_no_path()
    {
        using var storage = new TempStorage();
        string blocker = Path.Combine(storage.Root, "blocker");
        File.WriteAllText(blocker, "a file where the folder should go");
        var blocked = new TempStorage.Fixed(Path.Combine(blocker, "friends"));
        var settings = new FakeSettings();
        var probe = new OllamaProbe(settings, new ComponentStatusRegistry(), new HttpClient(new Handler((_, _) => Respond(HttpStatusCode.OK))));
        var life = new FriendsLifecycle(probe, new FriendsSeeder(new FriendsFiles(blocked)));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => life.StartAsync(default));
        Assert.Contains("could not prepare its data folder", ex.Message);
        Assert.DoesNotContain(storage.Root, ex.Message);
    }

    [Fact]
    public void The_catalog_entry_is_friends_and_has_no_mcp_tools()
    {
        Assert.Equal("friends", FriendsToolsetExtensions.CatalogEntry.Id);
        Assert.Equal("AI Friends", FriendsToolsetExtensions.CatalogEntry.Name);
        var withTools = typeof(FriendsSettings).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributes(typeof(ModelContextProtocol.Server.McpServerToolTypeAttribute), false).Length > 0);
        Assert.Empty(withTools);
    }
}
