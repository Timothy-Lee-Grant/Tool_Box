using System.Net;
using System.Text.Json;
using ToolBox.Core.Admin;
using ToolBox.Desktop.Connection;

namespace ToolBox.Desktop.Tests.Connection;

/// <summary>ADR-039: SendJsonAsync is a door for friends/ paths only. A refused path sends nothing, not even the token read.</summary>
public sealed class FriendsSeamTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("toolbox-desktop-").FullName;

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private AdminClient Client(HttpMessageHandler handler)
    {
        string token = Path.Combine(_dir, "admin-token");
        File.WriteAllText(token, "s3cret");
        return new AdminClient(new Uri("http://127.0.0.1:5123"), new AdminTokenStore(token), null, handler);
    }

    [Theory]
    [InlineData("friends/characters")]
    [InlineData("friends/characters/ada/trust")]
    [InlineData("friends/status")]
    [InlineData("friends/characters/import")]
    public void Allowed_paths(string path) => Assert.True(FriendsPath.IsAllowed(path));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("friends")]
    [InlineData("friends/")]
    [InlineData("status")]
    [InlineData("toolsets/basics/enabled")]
    [InlineData("shutdown")]
    [InlineData("token/rotate")]
    [InlineData("/friends/characters")]
    [InlineData("http://evil.example/friends/x")]
    [InlineData("//evil.example/friends/x")]
    [InlineData("friends/../shutdown")]
    [InlineData("friends/..")]
    [InlineData("friends/%2e%2e/shutdown")]
    [InlineData("friends/%2E%2E/shutdown")]
    [InlineData("friends/characters/..%2fshutdown")]
    [InlineData("friends\\characters")]
    [InlineData("friends/characters\\..\\x")]
    [InlineData("friends/characters?x=1")]
    [InlineData("friends/characters#frag")]
    [InlineData("friends//characters")]
    [InlineData("friends/characters/")]
    [InlineData("friends/chars ters")]
    [InlineData("friends/characters\n")]
    [InlineData("Friends/characters")]
    [InlineData("friends/c:/x")]
    public void Rejected_paths(string? path) => Assert.False(FriendsPath.IsAllowed(path));

    [Fact]
    public async Task A_rejected_path_sends_nothing()
    {
        var stub = StubHandler.Always(HttpStatusCode.OK, "{}");
        using var client = Client(stub);

        foreach (string bad in new[] { "shutdown", "friends/../shutdown", "http://x/friends/a", "friends/a?b" })
        {
            var result = Assert.IsType<AdminProblem>(await client.SendJsonAsync(HttpMethod.Post, bad, null, Ct));
            Assert.Equal(0, result.Problem.Status);
        }
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public async Task A_method_outside_the_four_is_refused()
    {
        var stub = StubHandler.Always(HttpStatusCode.OK, "{}");
        using var client = Client(stub);
        Assert.IsType<AdminProblem>(await client.SendJsonAsync(HttpMethod.Patch, "friends/status", null, Ct));
        Assert.Empty(stub.Requests);
    }

    [Fact]
    public async Task Ok_sends_bearer_to_api_v1_and_returns_status_and_body()
    {
        var stub = StubHandler.Always(HttpStatusCode.Created, """{"id":"ada"}""");
        using var client = Client(stub);
        using JsonDocument body = JsonDocument.Parse("""{"name":"Ada"}""");

        var json = Assert.IsType<AdminJson>(await client.SendJsonAsync(HttpMethod.Put, "friends/characters/ada", body.RootElement, Ct));

        Assert.Equal(201, json.Status);
        Assert.Equal("""{"id":"ada"}""", json.Body);
        StubHandler.Seen seen = Assert.Single(stub.Requests);
        Assert.Equal("/api/v1/friends/characters/ada", seen.Uri.AbsolutePath);
        Assert.Equal("Bearer s3cret", seen.Authorization);
        Assert.False(seen.HasOrigin);
        Assert.Contains("\"name\":\"Ada\"", seen.Body);
    }

    [Fact]
    public async Task Not_found_is_a_typed_problem_with_its_status()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.NotFound, """{"title":"nope","code":"unknown-character"}""", "application/problem+json"));
        var p = Assert.IsType<AdminProblem>(await client.SendJsonAsync(HttpMethod.Get, "friends/characters/x", null, Ct));
        Assert.Equal(404, p.Problem.Status);
        Assert.Equal("unknown-character", p.Problem.Code);
    }

    [Fact]
    public async Task Conflict_is_AdminConflict()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.Conflict, """{"code":"toolset-off"}""", "application/problem+json"));
        var c = Assert.IsType<AdminConflict>(await client.SendJsonAsync(HttpMethod.Get, "friends/status", null, Ct));
        Assert.Equal("toolset-off", c.Problem.Code);
    }

    [Fact]
    public async Task No_content_is_AdminJson_with_empty_body()
    {
        using var client = Client(StubHandler.Always(HttpStatusCode.NoContent));
        var json = Assert.IsType<AdminJson>(await client.SendJsonAsync(HttpMethod.Delete, "friends/characters/ada", null, Ct));
        Assert.Equal(204, json.Status);
        Assert.Equal("", json.Body);
    }
}
