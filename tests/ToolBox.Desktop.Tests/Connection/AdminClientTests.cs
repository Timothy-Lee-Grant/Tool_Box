using System.Net;
using System.Text.Json;
using ToolBox.Core.Admin;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Tests.Connection;

/// <summary>Layer 2: AdminClient against a stub handler. A real token file in a temp dir; never the user's.</summary>
public sealed class AdminClientTests : IDisposable
{
    private const string Secret = "s3cret-token-value";
    private static readonly Uri Admin = new("http://127.0.0.1:5123");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-desktop-").FullName;
    private string TokenPath => Path.Combine(_dir, "admin-token");

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private AdminClient Client(HttpMessageHandler handler, TimeSpan? timeout = null, string? token = Secret)
    {
        if (token is not null) File.WriteAllText(TokenPath, token);
        return new AdminClient(Admin, new AdminTokenStore(TokenPath), timeout, handler);
    }

    [Fact]
    public async Task Put_enabled_202_is_Accepted_with_bearer_and_no_origin()
    {
        var stub = StubHandler.Always(HttpStatusCode.Accepted, "{}");
        using var client = Client(stub);

        AdminResult result = await client.SetEnabledAsync("basics", false, Ct);

        Assert.IsType<AdminAccepted>(result);
        StubHandler.Seen seen = Assert.Single(stub.Requests);
        Assert.Equal(HttpMethod.Put, seen.Method);
        Assert.Equal("/api/v1/toolsets/basics/enabled", seen.Uri.AbsolutePath);
        Assert.Equal("Bearer " + Secret, seen.Authorization);
        Assert.False(seen.HasOrigin);
        Assert.Contains("\"enabled\":false", seen.Body);
    }

    [Fact]
    public async Task Conflict_409_problem_json_is_AdminConflict_with_code()
    {
        var stub = StubHandler.Always(HttpStatusCode.Conflict,
            """{"title":"pinned","status":409,"code":"pinned-by-env","pinnedBy":"TOOLBOX_TOOLSETS"}""", "application/problem+json");
        using var client = Client(stub);

        var conflict = Assert.IsType<AdminConflict>(await client.SetEnabledAsync("basics", true, Ct));

        Assert.Equal(409, conflict.Problem.Status);
        Assert.Equal("pinned-by-env", conflict.Problem.Code);
        Assert.Equal("pinned", conflict.Problem.Title);
    }

    [Fact]
    public async Task Problem_detail_is_parsed_and_missing_detail_is_null()
    {
        using var withDetail = Client(StubHandler.Always(HttpStatusCode.BadRequest,
            """{"title":"Invalid body","code":"invalid-body","detail":"Settings must be an object."}""", "application/problem+json"));
        var p1 = Assert.IsType<AdminProblem>(await withDetail.SetSettingsRawAsync("a", "[1]", Ct));
        Assert.Equal("Settings must be an object.", p1.Problem.Detail);

        using var without = Client(StubHandler.Always(HttpStatusCode.BadRequest, """{"title":"Invalid body"}""", "application/problem+json"));
        Assert.Null(Assert.IsType<AdminProblem>(await without.SetSettingsRawAsync("a", "[1]", Ct)).Problem.Detail);

        using var notJson = Client(StubHandler.Always(HttpStatusCode.BadRequest, "oops", "text/plain"));
        Assert.Null(Assert.IsType<AdminProblem>(await notJson.SetSettingsRawAsync("a", "[1]", Ct)).Problem.Detail);
    }

    [Fact]
    public async Task SetSettingsRaw_sends_non_object_json_as_is_and_refuses_non_json()
    {
        var stub = StubHandler.Always(HttpStatusCode.Accepted, "{}");
        using var client = Client(stub);

        Assert.IsType<AdminAccepted>(await client.SetSettingsRawAsync("a", "[1,2]", Ct));
        StubHandler.Seen seen = Assert.Single(stub.Requests);
        Assert.Equal(HttpMethod.Put, seen.Method);
        Assert.Equal("/api/v1/toolsets/a/settings", seen.Uri.AbsolutePath);
        Assert.Equal("[1,2]", seen.Body);

        Assert.IsType<AdminProblem>(await client.SetSettingsRawAsync("a", "{bad", Ct));
        Assert.Single(stub.Requests); // nothing more was sent
    }

    [Fact]
    public async Task Problem_json_404_is_AdminProblem()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.NotFound,
            """{"title":"No toolset","code":"unknown-toolset"}""", "application/problem+json"));

        var problem = Assert.IsType<AdminProblem>(await client.SetEnabledAsync("nope", true, Ct));

        Assert.Equal(404, problem.Problem.Status);
        Assert.Equal("unknown-toolset", problem.Problem.Code);
    }

    [Theory]
    [InlineData(HttpStatusCode.OK)]          // a write must be 202; 200 is not an accepted intent
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task Unexpected_status_for_a_write_is_Problem_never_success(HttpStatusCode status)
    {
        using var client = Client(StubHandler.Always(status, "not json at all", "text/plain"));

        var problem = Assert.IsType<AdminProblem>(await client.SetEnabledAsync("basics", true, Ct));

        Assert.Equal((int)status, problem.Problem.Status);
        Assert.Null(problem.Problem.Code);
    }

    [Fact]
    public async Task Status_without_toolset_ids_is_Problem_with_the_host_version()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.OK,
            """{"status":"ok","version":"0.9-old","uptime":"00:00:01","toolsets":{"a":{"name":"Alpha","description":"","desired":true,"effective":true,"actual":"on"}}}""",
            "application/json"));

        var problem = Assert.IsType<AdminProblem>(await client.GetStatusAsync(Ct));
        Assert.Equal(ProblemInfo.UnreadableCode, problem.Problem.Code);
        Assert.Equal("0.9-old", problem.Problem.HostVersion);
    }

    [Fact]
    public async Task Unparseable_200_body_is_Problem_not_Ok()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.OK, "<html>nope</html>", "text/html"));

        Assert.IsType<AdminProblem>(await client.GetToolsetsAsync(Ct));
    }

    [Fact]
    public async Task Toolsets_200_parses_display_fields_and_ignores_unknown_ones()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.OK, """
            {"toolsets":{"basics":{"id":"basics","name":"Basics","description":"d","desired":true,"effective":true,
             "actual":"on","somethingNew":1}}}
            """));

        var ok = Assert.IsType<AdminOk<ToolsetsDto>>(await client.GetToolsetsAsync(Ct));

        AdminToolsetDto basics = ok.Value.Toolsets["basics"];
        Assert.Equal(("basics", "Basics", "d", "on"), (basics.Id, basics.Name, basics.Description, basics.Actual));
    }

    [Fact]
    public async Task Rotate_204_is_NoContent()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.NoContent));

        Assert.IsType<AdminNoContent>(await client.RotateTokenAsync(Ct));
    }

    [Fact]
    public async Task Shutdown_202_is_Accepted()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.Accepted, """{"shutdown":"requested"}"""));

        Assert.IsType<AdminAccepted>(await client.ShutdownAsync(Ct));
    }

    [Fact]
    public async Task Settings_body_is_the_object_itself()
    {
        var stub = StubHandler.Always(HttpStatusCode.Accepted, "{}");
        using var client = Client(stub);
        var settings = new Dictionary<string, JsonElement> { ["k"] = JsonDocument.Parse("1").RootElement.Clone() };

        Assert.IsType<AdminAccepted>(await client.SetSettingsAsync("basics", settings, Ct));

        Assert.Equal("""{"k":1}""", stub.Requests[0].Body);
    }

    [Fact]
    public async Task A_401_rereads_the_token_once_and_retries()
    {
        string path = TokenPath;
        var stub = new StubHandler((i, _, _) =>
        {
            if (i == 0) { File.WriteAllText(path, "rotated-token"); return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)); }
            return Task.FromResult(StubHandler.Json(HttpStatusCode.Accepted, "{}"));
        });
        using var client = Client(stub);

        Assert.IsType<AdminAccepted>(await client.SetEnabledAsync("basics", true, Ct));

        Assert.Equal(2, stub.Requests.Count);
        Assert.Equal("Bearer " + Secret, stub.Requests[0].Authorization);
        Assert.Equal("Bearer rotated-token", stub.Requests[1].Authorization);
    }

    [Fact]
    public async Task Two_401s_are_Unauthorized_after_exactly_two_requests()
    {
        var stub = StubHandler.Always(HttpStatusCode.Unauthorized);
        using var client = Client(stub);

        Assert.IsType<AdminUnauthorized>(await client.GetStatusAsync(Ct));
        Assert.Equal(2, stub.Requests.Count);
    }

    [Fact]
    public async Task Missing_token_is_TokenUnavailable_with_path_and_no_request()
    {
        var stub = StubHandler.Always(HttpStatusCode.OK, "{}");
        using var client = Client(stub, token: null);

        var unavailable = Assert.IsType<AdminTokenUnavailable>(await client.GetStatusAsync(Ct));

        Assert.Equal(TokenPath, unavailable.TokenPath);
        Assert.Contains(TokenPath, unavailable.Message);
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public async Task Empty_token_file_is_TokenUnavailable_and_message_never_holds_contents()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.OK, "{}"), token: "   ");

        var unavailable = Assert.IsType<AdminTokenUnavailable>(await client.GetStatusAsync(Ct));

        Assert.DoesNotContain(Secret, unavailable.Message);
    }

    [Fact]
    public async Task The_token_is_read_per_request_so_a_rotation_is_picked_up()
    {
        var stub = StubHandler.Always(HttpStatusCode.Accepted, "{}");
        using var client = Client(stub);

        await client.ShutdownAsync(Ct);
        File.WriteAllText(TokenPath, "second");
        await client.ShutdownAsync(Ct);

        Assert.Equal(["Bearer " + Secret, "Bearer second"], stub.Requests.Select(r => r.Authorization));
    }

    [Fact]
    public async Task Caller_cancellation_propagates_but_an_HttpClient_timeout_is_Unreachable()
    {
        static Task<HttpResponseMessage> Hang(int _, HttpRequestMessage __, CancellationToken ct) =>
            Task.Delay(Timeout.Infinite, ct).ContinueWith<HttpResponseMessage>(_ => throw new InvalidOperationException(), ct);

        // Timeout: nobody cancels; the client's own short timeout fires.
        using (var client = Client(new StubHandler(Hang), timeout: TimeSpan.FromMilliseconds(100)))
        {
            var unreachable = Assert.IsType<AdminUnreachable>(await client.GetStatusAsync(Ct));
            Assert.DoesNotContain(Secret, unreachable.Reason);
        }

        // Cancel: the caller gives up; that is not an outage, so it must throw.
        using (var client = Client(new StubHandler(Hang), timeout: TimeSpan.FromSeconds(30)))
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            cts.CancelAfter(TimeSpan.FromMilliseconds(100));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetStatusAsync(cts.Token));
        }
    }

    [Fact]
    public async Task Transport_failure_is_Unreachable()
    {
        using var client = Client(new StubHandler((_, _, _) => throw new HttpRequestException("refused")));

        var unreachable = Assert.IsType<AdminUnreachable>(await client.GetStatusAsync(Ct));
        Assert.DoesNotContain("refused", unreachable.Reason);
    }

    [Theory]
    [InlineData("http://example.com:5123")]
    [InlineData("http://192.168.1.5:5123")]
    [InlineData("http://localhost:5123")]
    [InlineData("https://127.0.0.1:5123")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://user:pw@127.0.0.1:5123")]
    public void A_non_loopback_admin_url_is_rejected_at_construction(string url)
    {
        Assert.Throws<ArgumentException>(() =>
            new AdminClient(new Uri(url), new AdminTokenStore(TokenPath), null, StubHandler.Always(HttpStatusCode.OK)));
    }
}
