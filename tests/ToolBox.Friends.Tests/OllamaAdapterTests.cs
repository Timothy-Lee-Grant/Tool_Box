using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using ToolBox.Core.Toolsets;

namespace ToolBox.Friends.Tests;

/// <summary>
/// The real adapter and the real client library against a canned Ollama NDJSON stream (no network). This is where we pin what the
/// library reports for usage and finish reason, because the engine's truncation guard and Done event depend on it.
/// </summary>
public sealed class OllamaAdapterTests
{
    private sealed class NoSettings : IToolsetSettingsSource
    {
        public IReadOnlyDictionary<string, JsonElement> Get(string toolsetId) => new Dictionary<string, JsonElement>();
    }

    private sealed class Canned(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return respond(request);
        }
    }

    private static HttpResponseMessage Ndjson(params string[] lines) =>
        new(HttpStatusCode.OK) { Content = new StringContent(string.Join("\n", lines) + "\n", Encoding.UTF8, "application/x-ndjson") };

    private static string Line(string content, bool done = false, string? reason = null, int? prompt = null, int? eval = null)
    {
        var o = new Dictionary<string, object?>
        {
            ["model"] = "llama3.2:3b", ["created_at"] = "2026-01-01T00:00:00Z",
            ["message"] = new { role = "assistant", content }, ["done"] = done,
        };
        if (reason is not null) o["done_reason"] = reason;
        if (prompt is not null) o["prompt_eval_count"] = prompt;
        if (eval is not null) o["eval_count"] = eval;
        return JsonSerializer.Serialize(o);
    }

    private static readonly ModelProfile Profile = new("llama-3b", "ollama", "llama3.2:3b", new ModelOptions(0.5, null, null, 4096, 7), "10m", null);

    private static async Task<(List<ChatResponseUpdate> Updates, Canned Handler)> Run(ModelProfile profile, params string[] lines)
    {
        var handler = new Canned(_ => Ndjson(lines));
        var factory = new OllamaChatClientFactory(new NoSettings(), handler);
        using var client = factory.Create(profile);
        var updates = new List<ChatResponseUpdate>();
        await foreach (var u in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")], factory.OptionsFor(profile)))
            updates.Add(u);
        return (updates, handler);
    }

    [Fact]
    public async Task The_profile_reaches_the_wire_and_think_is_absent_unless_set()
    {
        var (_, handler) = await Run(Profile, Line("hi", done: true, reason: "stop"));

        using var doc = JsonDocument.Parse(handler.Body!);
        var root = doc.RootElement;
        Assert.Equal("llama3.2:3b", root.GetProperty("model").GetString());
        Assert.Equal("10m", root.GetProperty("keep_alive").GetString());
        Assert.Equal(4096, root.GetProperty("options").GetProperty("num_ctx").GetInt32());
        Assert.Equal(7, root.GetProperty("options").GetProperty("seed").GetInt32());
        Assert.False(root.TryGetProperty("think", out _));

        var (_, h2) = await Run(Profile with { Think = false }, Line("hi", done: true, reason: "stop"));
        using var doc2 = JsonDocument.Parse(h2.Body!);
        Assert.False(doc2.RootElement.GetProperty("think").GetBoolean());
    }

    [Theory]
    [InlineData("stop", "Stop")]
    [InlineData("length", "Length")]
    public async Task The_finish_reason_arrives_as_the_neutral_ChatFinishReason(string reason, string expected)
    {
        var (updates, _) = await Run(Profile, Line("a"), Line("", done: true, reason: reason, prompt: 30, eval: 2));

        var finish = updates.Select(u => u.FinishReason).LastOrDefault(r => r is not null);
        Assert.Equal(expected, finish!.Value.Value, ignoreCase: true);
    }

    [Fact]
    public async Task The_real_prompt_and_completion_counts_arrive_as_UsageContent()
    {
        var (updates, _) = await Run(Profile, Line("a"), Line("", done: true, reason: "stop", prompt: 123, eval: 9));

        var usage = updates.SelectMany(u => u.Contents).OfType<UsageContent>().Single().Details;
        Assert.Equal(123, usage.InputTokenCount);
        Assert.Equal(9, usage.OutputTokenCount);
    }

    [Fact]
    public async Task A_final_line_without_prompt_eval_count_gives_no_prompt_evidence()
    {
        // Ollama can omit prompt_eval_count when the whole prompt was served from its cache. The engine must read that as "no evidence".
        var (updates, _) = await Run(Profile, Line("a"), Line("", done: true, reason: "stop", eval: 4));

        var usage = updates.SelectMany(u => u.Contents).OfType<UsageContent>().SingleOrDefault()?.Details;
        Assert.True(usage?.InputTokenCount is null or 0);
    }

    [Fact]
    public async Task A_model_that_is_not_installed_is_recognised_from_the_404()
    {
        var handler = new Canned(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"error\":\"model 'llama3.2:3b' not found\"}", Encoding.UTF8, "application/json"),
        });
        var factory = new OllamaChatClientFactory(new NoSettings(), handler);
        using var client = factory.Create(Profile);

        var ex = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")], factory.OptionsFor(Profile))) { }
        });

        Assert.NotNull(ex);
        Assert.True(factory.IsModelNotInstalled(ex!), ex!.GetType().Name + ": " + ex.Message);
    }

    [Fact]
    public async Task Another_failure_is_not_mistaken_for_a_missing_model()
    {
        var handler = new Canned(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("{\"error\":\"out of memory\"}", Encoding.UTF8, "application/json"),
        });
        var factory = new OllamaChatClientFactory(new NoSettings(), handler);
        using var client = factory.Create(Profile);

        var ex = await Record.ExceptionAsync(async () =>
        {
            await foreach (var _ in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")], factory.OptionsFor(Profile))) { }
        });

        Assert.NotNull(ex);
        Assert.False(factory.IsModelNotInstalled(ex!));
    }

    [Fact]
    public async Task End_to_end_a_404_becomes_the_install_hint_through_the_engine()
    {
        using var t = new TempStorage();
        var files = t.Files();
        await new FriendsSeeder(files).EnsureSeededAsync();
        var conversations = new ConversationStore(files);
        var id = (await conversations.CreateAsync("juniper", "llama-3b", "t")).Id;
        var handler = new Canned(_ => new HttpResponseMessage(HttpStatusCode.NotFound)
        {
            Content = new StringContent("{\"error\":\"model 'llama3.2:3b' not found\"}", Encoding.UTF8, "application/json"),
        });
        var engine = new ChatEngine(new CharacterStore(files), new ModelProfileStore(files), new UserProfileStore(files), conversations, files,
            new PromptBuilder(new CharsPerFourTokenCounter()), new OllamaChatClientFactory(new NoSettings(), handler), new NullStatus());

        var events = new List<ChatEvent>();
        await foreach (var e in engine.SendAsync(id, "hi")) events.Add(e);

        var err = Assert.Single(events.OfType<ChatEvent.Error>());
        Assert.Equal("Model llama3.2:3b isn't installed in Ollama. Run: ollama pull llama3.2:3b", err.Message);
        Assert.Equal([Role.User], (await conversations.GetAsync(id)).Value!.Messages.Select(m => m.Role));
    }

    private sealed class NullStatus : IFriendsLlmStatus
    {
        public void MarkOk() { }
        public Task RecheckAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
