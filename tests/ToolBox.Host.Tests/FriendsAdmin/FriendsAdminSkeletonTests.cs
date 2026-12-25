using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using ToolBox.Friends;
using ToolBox.Friends.Admin;

namespace ToolBox.Host.Tests.FriendsAdmin;

/// <summary>
/// #189 Step 2: the gate, the token, the problem shape and the route inventory for <c>/api/v1/friends</c>.
/// </summary>
[Collection(VoxelViewerCollection.Name)]
public sealed class FriendsAdminSkeletonTests : IDisposable
{
    private readonly FriendsAdminHarness _h = new();
    public void Dispose() => _h.Dispose();

    /// <summary>
    /// Every route under /api/v1/friends as "METHOD pattern". A route cannot appear without this list changing, which is
    /// a CODEOWNERS-protected file, so a new admin route is always reviewed. Each step of #189 extends it.
    /// </summary>
    private static readonly string[] ExpectedRoutes =
    [
        "GET /api/v1/friends/status",
        "POST /api/v1/friends/recheck",
        "GET /api/v1/friends/characters",
        "GET /api/v1/friends/characters/{id}",
        "PUT /api/v1/friends/characters/{id}",
        "DELETE /api/v1/friends/characters/{id}",
        "POST /api/v1/friends/characters/import",
        "PUT /api/v1/friends/characters/{id}/trust",
        "GET /api/v1/friends/models",
        "PUT /api/v1/friends/models/{id}",
        "DELETE /api/v1/friends/models/{id}",
        "GET /api/v1/friends/user",
        "PUT /api/v1/friends/user",
        "GET /api/v1/friends/conversations",
        "POST /api/v1/friends/conversations",
        "GET /api/v1/friends/conversations/{id}",
        "PATCH /api/v1/friends/conversations/{id}",
        "DELETE /api/v1/friends/conversations/{id}",
        "POST /api/v1/friends/conversations/{id}/messages",
        "POST /api/v1/friends/conversations/{id}/retry",
        "POST /api/v1/friends/conversations/{id}/cancel",
    ];

    public static TheoryData<string, string> Routes => new()
    {
        { "GET", "/friends/status" },
        { "POST", "/friends/recheck" },
        { "GET", "/friends/characters" },
        { "GET", "/friends/characters/ada" },
        { "PUT", "/friends/characters/ada" },
        { "DELETE", "/friends/characters/ada" },
        { "POST", "/friends/characters/import" },
        { "PUT", "/friends/characters/ada/trust" },
        { "GET", "/friends/models" },
        { "PUT", "/friends/models/fast" },
        { "DELETE", "/friends/models/fast" },
        { "GET", "/friends/user" },
        { "PUT", "/friends/user" },
        { "GET", "/friends/conversations" },
        { "POST", "/friends/conversations" },
        { "GET", "/friends/conversations/abc" },
        { "PATCH", "/friends/conversations/abc" },
        { "DELETE", "/friends/conversations/abc" },
        { "POST", "/friends/conversations/abc/messages" },
        { "POST", "/friends/conversations/abc/retry" },
        { "POST", "/friends/conversations/abc/cancel" },
    };

    [Fact]
    public async Task The_friends_route_inventory_is_exactly_the_expected_list()
    {
        await _h.StartAsync();
        var actual = _h.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText!.StartsWith("/api/v1/friends", StringComparison.OrdinalIgnoreCase))
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"])
                .Select(m => $"{m} {e.RoutePattern.RawText}"))
            .Order().ToArray();
        Assert.Equal(ExpectedRoutes.Order().ToArray(), actual);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task Without_the_token_every_route_is_401(string method, string path)
    {
        await _h.StartAsync();
        using var response = await _h.Send(new HttpMethod(method), path, token: null);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Routes))]
    public async Task While_the_toolset_is_off_every_route_is_409_toolset_off_and_nothing_is_created(string method, string path)
    {
        await _h.StartAsync();
        using var response = await _h.Send(new HttpMethod(method), path);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.Equal("toolset-off", (string)body["code"]!);
        Assert.False(Directory.Exists(_h.FriendsFolder));
    }

    [Fact]
    public async Task The_friends_services_resolve_while_the_toolset_is_off()
    {
        await _h.StartAsync();
        var sp = _h.App.Services;
        Assert.NotNull(sp.GetRequiredService<ChatEngine>());
        Assert.NotNull(sp.GetRequiredService<OllamaProbe>());
        Assert.NotNull(sp.GetRequiredService<ICharacterStore>());
        Assert.False(Directory.Exists(_h.FriendsFolder));
    }

    [Fact]
    public async Task Status_and_recheck_report_the_probe_label_without_the_url_when_on()
    {
        await _h.StartAsync();
        await _h.TurnFriendsOnAsync();

        var recheck = await _h.Json(HttpMethod.Post, "/friends/recheck");
        string llm = (string)recheck["llm"]!;
        // Linux refuses the connection at once; Windows silently drops it until the probe times out.
        Assert.StartsWith("unavailable: ", llm);
        Assert.DoesNotContain("127.0.0.1", llm);

        var status = await _h.Json(HttpMethod.Get, "/friends/status");
        Assert.Equal(llm, (string)status["llm"]!);
    }

    [Fact]
    public async Task Turning_the_toolset_off_again_closes_the_gate_and_clears_the_status()
    {
        await _h.StartAsync();
        await _h.TurnFriendsOnAsync();
        await _h.TurnFriendsOffAsync();

        using var response = await _h.Send(HttpMethod.Get, "/friends/status");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Null((await _h.Json(HttpMethod.Get, "/status"))["components"]!["friends.llm"]);
    }

    [Fact]
    public async Task FriendsProblems_has_the_same_shape_as_the_Hosts_AdminProblems()
    {
        var theirs = await Render(AdminProblems.Create(StatusCodes.Status409Conflict, "x-code", "A title"));
        var ours = await Render(FriendsProblems.Create(StatusCodes.Status409Conflict, "x-code", "A title"));

        Assert.Equal(theirs.Status, ours.Status);
        Assert.Equal(theirs.ContentType, ours.ContentType);
        Assert.Equal(theirs.Body.Select(kv => kv.Key).Order(), ours.Body.Select(kv => kv.Key).Order());
        Assert.Equal((string)theirs.Body["code"]!, (string)ours.Body["code"]!);
        Assert.Equal((string)theirs.Body["title"]!, (string)ours.Body["title"]!);
    }

    private static async Task<(int Status, string? ContentType, JsonObject Body)> Render(IResult result)
    {
        var ctx = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider(),
        };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        var body = JsonNode.Parse(ctx.Response.Body)!.AsObject();
        return (ctx.Response.StatusCode, ctx.Response.ContentType, body);
    }

    [Fact]
    public async Task BodyLimit_rejects_a_declared_or_a_streamed_body_over_the_limit()
    {
        var declared = new DefaultHttpContext();
        declared.Request.ContentLength = 11;
        declared.Request.Body = new MemoryStream(new byte[11]);
        var (_, p1) = await BodyLimit.ReadAsync(declared.Request, 10, default);
        Assert.NotNull(p1);

        var chunked = new DefaultHttpContext();
        chunked.Request.Body = new MemoryStream(new byte[11]);
        var (_, p2) = await BodyLimit.ReadAsync(chunked.Request, 10, default);
        Assert.NotNull(p2);

        var fits = new DefaultHttpContext();
        fits.Request.Body = new MemoryStream(new byte[10]);
        var (body, p3) = await BodyLimit.ReadAsync(fits.Request, 10, default);
        Assert.Null(p3);
        Assert.Equal(10, body!.Length);

        var response = await Render(FriendsProblems.PayloadTooLarge(10));
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, response.Status);
        Assert.Equal("payload-too-large", (string)response.Body["code"]!);
    }
}
