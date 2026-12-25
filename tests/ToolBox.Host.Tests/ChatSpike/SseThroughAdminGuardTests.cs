using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ToolBox.Core;
using ToolBox.Core.Admin;
using ToolBox.Core.Desired;
using ToolBox.Core.Health;
using ToolBox.Core.Toolsets;

namespace ToolBox.Host.Tests.ChatSpike;

/// <summary>
/// F-A spike (#185), test B: a server-sent-events response written by an admin-group route passes through
/// <see cref="PlaneSeparationMiddleware"/> and <see cref="AdminGuardMiddleware"/> event by event (not buffered),
/// and the token and JSON content-type rules still apply to the POST that starts the stream.
/// <para>
/// Deterministic, no wall-clock thresholds: the route writes event 1 and flushes, then waits for a signal the
/// test sends only after it has <em>received</em> event 1. If anything buffered, event 1 never arrives and the
/// test fails at its overall timeout.
/// </para>
/// </summary>
public sealed class SseThroughAdminGuardTests : IAsyncLifetime
{
    private static readonly TimeSpan Overall = TimeSpan.FromSeconds(30);
    private const string Route = "/api/v1/spike/stream";

    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-sse-spike-").FullName;
    private readonly HttpClient _http = new() { Timeout = Overall };
    private readonly TaskCompletionSource _releaseEvent2 = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _serverSawAbort = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WebApplication _app = null!;
    private string _token = "";
    private string _baseUrl = "";

    public async Task InitializeAsync()
    {
        var store = new DesiredStateStore(Path.Combine(_dir, "desired-state.json"));
        var config = new ConfigurationBuilder().Build();
        ToolsetCatalogEntry[] entries = [];
        var resolution = EnabledResolution.Resolve(config, store.Load().State, entries.Select(e => e.Id));
        var roster = new DesiredRosterSource(store, config, entries, new ComponentStatusRegistry(), resolution);
        var reconciler = new NoopReconciler();
        var tokens = new AdminTokenStore(Path.Combine(_dir, "token"));
        tokens.EnsureExists();
        _token = tokens.Read()!;

        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var listener = new AdminListener();
        builder.Services.AddSingleton(listener);
        builder.Services.AddSingleton(tokens);
        builder.Services.AddSingleton(roster);
        builder.Services.AddSingleton(new AdminWriteService(store, roster, config, new ToolsetStatusBoard(), reconciler));
        builder.Services.AddSingleton<IToolsetReconciler>(reconciler);
        builder.Services.AddSingleton(new ToolsetStatusBoard());
        builder.Services.AddSingleton(new ComponentStatusRegistry());
        builder.Services.AddSingleton(new ServerInfoProvider(TimeProvider.System, []));
        _app = builder.Build();

        // MIRRORS src/ToolBox.Host/ToolBoxHttpApp.cs (the "First in the pipeline" and "Second" middleware lines).
        // No shared extension method exists yet, so the order is copied; a follow-up could extract one.
        _app.UseMiddleware<PlaneSeparationMiddleware>();
        _app.UseMiddleware<AdminGuardMiddleware>();

        RouteGroupBuilder admin = _app.MapAdminApi();
        admin.MapPost("/spike/stream", async (HttpContext ctx) =>
        {
            ctx.RequestAborted.Register(() => _serverSawAbort.TrySetResult());
            ctx.Response.ContentType = "text/event-stream";
            ctx.Response.Headers.CacheControl = "no-cache";
            await ctx.Response.WriteAsync("data: one\n\n", ctx.RequestAborted);
            await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            try
            {
                await _releaseEvent2.Task.WaitAsync(ctx.RequestAborted); // released only after the test received event 1
                await ctx.Response.WriteAsync("data: two\n\n", ctx.RequestAborted);
                await ctx.Response.Body.FlushAsync(ctx.RequestAborted);
            }
            catch (OperationCanceledException) { }
        });

        await _app.StartAsync();
        _baseUrl = _app.Urls.First();
        listener.Resolve(new Uri(_baseUrl).Port); // port 0: the real port exists only after start (as in production)
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _app.StopAsync();
        await _app.DisposeAsync();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private sealed class NoopReconciler : IToolsetReconciler
    {
        public void RequestReconcile() { }
    }

    private HttpRequestMessage Post(string? token, string? contentType = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, _baseUrl + Route);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var content = new StringContent("{\"message\":\"hi\"}", Encoding.UTF8);
        content.Headers.ContentType = contentType is null ? null : new MediaTypeHeaderValue(contentType);
        request.Content = content;
        return request;
    }

    private static async Task<string> ReadEventAsync(StreamReader reader, CancellationToken ct)
    {
        string? data = null;
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal)) data = line["data: ".Length..];
            else if (line.Length == 0 && data is not null) return data; // blank line ends the event
        }
        throw new EndOfStreamException("stream ended before a full event");
    }

    [Fact]
    public async Task Events_arrive_one_by_one_through_both_middlewares()
    {
        using var cts = new CancellationTokenSource(Overall);
        using var response = await _http.SendAsync(Post(_token), HttpCompletionOption.ResponseHeadersRead, cts.Token);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cts.Token));
        Assert.Equal("one", await ReadEventAsync(reader, cts.Token)); // arrives while the server is still waiting
        Assert.False(_releaseEvent2.Task.IsCompleted);

        _releaseEvent2.SetResult();
        Assert.Equal("two", await ReadEventAsync(reader, cts.Token));
    }

    [Fact]
    public async Task Client_disconnect_after_the_first_event_reaches_the_server()
    {
        using var cts = new CancellationTokenSource(Overall);
        using var consumer = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        using var response = await _http.SendAsync(Post(_token), HttpCompletionOption.ResponseHeadersRead, cts.Token);
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cts.Token));
        Assert.Equal("one", await ReadEventAsync(reader, cts.Token));

        response.Dispose(); // the user closed the chat window; event 2 is never released
        await _serverSawAbort.Task.WaitAsync(Overall);
    }

    [Fact]
    public async Task The_stream_still_requires_the_token()
    {
        using var none = await _http.SendAsync(Post(token: null));
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);

        using var wrong = await _http.SendAsync(Post("wrong"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.False(_serverSawAbort.Task.IsCompleted);
    }

    [Fact]
    public async Task A_post_body_without_a_json_content_type_is_rejected()
    {
        using var response = await _http.SendAsync(Post(_token, contentType: "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }
}
