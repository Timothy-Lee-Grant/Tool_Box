using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace ToolBox.Host.Tests.FriendsAdmin;

/// <summary>#189 Step 3: characters, model profiles and the user profile, plus the body rules (gate first, then size, then JSON).</summary>
[Collection(VoxelViewerCollection.Name)]
public sealed class FriendsAdminDataTests : IDisposable
{
    private readonly FriendsAdminHarness _h = new();
    public void Dispose() => _h.Dispose();

    private static string Code(JsonNode n) => (string)n["code"]!;

    private async Task<(HttpStatusCode Status, JsonNode Body)> Call(HttpMethod m, string path, string? body = null)
    {
        using var r = await _h.Send(m, path, body);
        string text = await r.Content.ReadAsStringAsync();
        return (r.StatusCode, text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!);
    }

    private async Task StartOn()
    {
        await _h.StartAsync();
        await _h.TurnFriendsOnAsync();
    }

    private static string Card(string name, string extra = "") =>
        "{\"spec\":\"chara_card_v3\",\"spec_version\":\"3.0\",\"data\":{\"name\":\"" + name
        + "\",\"description\":\"d\",\"first_mes\":\"hi\"" + extra + "}}";

    // ---- body rules ----

    [Theory]
    [InlineData("PUT", "/friends/characters/ada")]
    [InlineData("POST", "/friends/characters/import")]
    [InlineData("PUT", "/friends/characters/ada/trust")]
    [InlineData("PUT", "/friends/models/fast")]
    [InlineData("PUT", "/friends/user")]
    public async Task With_the_toolset_off_an_oversized_body_gets_409_toolset_off_and_is_not_read(string method, string path)
    {
        await _h.StartAsync();
        var (status, body) = await Call(new HttpMethod(method), path, "{\"x\":\"" + new string('a', 2 * 1024 * 1024) + "\"}");
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal("toolset-off", Code(body));
    }

    [Theory]
    [InlineData("PUT", "/friends/characters/ada", 64 * 1024)]
    [InlineData("POST", "/friends/characters/import", 1024 * 1024)]
    [InlineData("PUT", "/friends/characters/ada/trust", 64 * 1024)]
    [InlineData("PUT", "/friends/models/fast", 64 * 1024)]
    [InlineData("PUT", "/friends/user", 64 * 1024)]
    public async Task With_the_toolset_on_an_oversized_body_gets_413_and_malformed_json_gets_400(string method, string path, int limit)
    {
        await StartOn();
        var big = await Call(new HttpMethod(method), path, "{\"x\":\"" + new string('a', limit) + "\"}");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, big.Status);
        Assert.Equal("payload-too-large", Code(big.Body));

        var bad = await Call(new HttpMethod(method), path, "{not json");
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.Equal("invalid-body", Code(bad.Body));
    }

    // ---- characters ----

    [Fact]
    public async Task Characters_can_be_listed_created_read_and_deleted()
    {
        await StartOn();
        var list = await Call(HttpMethod.Get, "/friends/characters");
        Assert.Equal(HttpStatusCode.OK, list.Status);
        int seeded = list.Body["items"]!.AsArray().Count;
        Assert.True(seeded >= 1);

        var put = await Call(HttpMethod.Put, "/friends/characters/ada", """{"name":"Ada","greeting":"Hello"}""");
        Assert.Equal(HttpStatusCode.Created, put.Status);
        Assert.Equal("ada", (string)put.Body["character"]!["id"]!);
        Assert.Equal("authored", (string)put.Body["character"]!["provenance"]!);

        var again = await Call(HttpMethod.Put, "/friends/characters/ada", """{"name":"Ada L","greeting":"Hello"}""");
        Assert.Equal(HttpStatusCode.OK, again.Status);

        var get = await Call(HttpMethod.Get, "/friends/characters/ada");
        Assert.Equal("Ada L", (string)get.Body["character"]!["name"]!);
        Assert.NotNull(get.Body["warnings"]);

        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Delete, "/friends/characters/ada")).Status);
        var gone = await Call(HttpMethod.Get, "/friends/characters/ada");
        Assert.Equal(HttpStatusCode.NotFound, gone.Status);
        Assert.Equal("unknown-character", Code(gone.Body));
        Assert.Equal("unknown-character", Code((await Call(HttpMethod.Delete, "/friends/characters/ada")).Body));
    }

    [Fact]
    public async Task A_character_needs_a_valid_id_and_a_name()
    {
        await StartOn();
        var noName = await Call(HttpMethod.Put, "/friends/characters/ada", """{"name":" "}""");
        Assert.Equal("invalid-character", Code(noName.Body));
        var badId = await Call(HttpMethod.Put, "/friends/characters/Bad_Id", """{"name":"X"}""");
        Assert.Equal(HttpStatusCode.BadRequest, badId.Status);
        Assert.Equal("invalid-character", Code(badId.Body));
    }

    [Fact]
    public async Task Import_returns_the_dropped_fields_and_a_location_and_a_bad_card_creates_no_file()
    {
        await StartOn();
        using var ok = await _h.Send(HttpMethod.Post, "/friends/characters/import",
            Card("Zed", ",\"extensions\":{\"toolbox\":{\"trustedBy\":\"evil\"}}"));
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        Assert.Equal("/api/v1/friends/characters/zed", ok.Headers.Location!.OriginalString);
        var body = JsonNode.Parse(await ok.Content.ReadAsStringAsync())!;
        Assert.Equal("imported", (string)body["character"]!["provenance"]!);
        Assert.NotNull(body["dropped"]);
        Assert.NotEmpty(body["dropped"]!.AsArray());

        string dir = Path.Combine(_h.FriendsFolder, "characters");
        int before = Directory.GetFiles(dir).Length;
        var bad = await Call(HttpMethod.Post, "/friends/characters/import", """{"hello":"world"}""");
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.Equal("invalid-card", Code(bad.Body));
        Assert.Equal(before, Directory.GetFiles(dir).Length);
    }

    [Fact]
    public async Task Trust_changes_only_through_its_own_route_and_a_save_ignores_provenance_and_trustedBy()
    {
        await StartOn();
        await Call(HttpMethod.Post, "/friends/characters/import", Card("Zed"));

        var save = await Call(HttpMethod.Put, "/friends/characters/zed",
            """{"name":"Zed","provenance":"authored","trustedBy":"me"}""");
        Assert.Equal(HttpStatusCode.OK, save.Status);
        Assert.Equal("imported", (string)save.Body["character"]!["provenance"]!);
        Assert.Null(save.Body["character"]!["trustedBy"]);

        var trust = await Call(HttpMethod.Put, "/friends/characters/zed/trust", """{"trustedBy":"me"}""");
        Assert.Equal("me", (string)trust.Body["character"]!["trustedBy"]!);
        Assert.Equal("imported", (string)trust.Body["character"]!["provenance"]!);

        var resave = await Call(HttpMethod.Put, "/friends/characters/zed", """{"name":"Zed 2","trustedBy":null}""");
        Assert.Equal("me", (string)resave.Body["character"]!["trustedBy"]!);

        var clear = await Call(HttpMethod.Put, "/friends/characters/zed/trust", """{"trustedBy":null}""");
        Assert.Null(clear.Body["character"]!["trustedBy"]);

        Assert.Equal(HttpStatusCode.BadRequest, (await Call(HttpMethod.Put, "/friends/characters/zed/trust", """{"other":1}""")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await Call(HttpMethod.Put, "/friends/characters/zed/trust", """{"trustedBy":5}""")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Call(HttpMethod.Put, "/friends/characters/nobody/trust", """{"trustedBy":"me"}""")).Status);
    }

    [Fact]
    public async Task A_corrupt_character_file_is_a_warning_and_the_others_still_load()
    {
        await StartOn();
        await File.WriteAllTextAsync(Path.Combine(_h.FriendsFolder, "characters", "broken.json"), "{ not json");
        var list = await Call(HttpMethod.Get, "/friends/characters");
        Assert.NotEmpty(list.Body["items"]!.AsArray());
        Assert.Contains(list.Body["warnings"]!.AsArray(), w => ((string)w!).Contains("broken.json"));
    }

    // ---- models ----

    [Fact]
    public async Task Models_lists_profiles_and_a_down_Ollama_is_still_200_with_pulled_unknown()
    {
        await StartOn();
        var r = await Call(HttpMethod.Get, "/friends/models");
        Assert.Equal(HttpStatusCode.OK, r.Status);
        Assert.NotEmpty(r.Body["profiles"]!.AsArray());
        Assert.Empty(r.Body["installed"]!.AsArray());
        string ollama = (string)r.Body["ollama"]!;
        Assert.StartsWith("unavailable: ", ollama);
        Assert.DoesNotContain("127.0.0.1", ollama);
        Assert.All(r.Body["profiles"]!.AsArray(), p => Assert.Null(p!["pulled"]));
    }

    [Fact]
    public async Task Model_profiles_can_be_saved_and_deleted_and_bad_ones_are_400()
    {
        await StartOn();
        const string profile = """{"provider":"ollama","model":"tiny","options":{"numCtx":2048},"keepAlive":"5m"}""";
        var put = await Call(HttpMethod.Put, "/friends/models/tiny", profile);
        Assert.Equal(HttpStatusCode.OK, put.Status);
        Assert.Equal("tiny", (string)put.Body["profile"]!["id"]!);

        var bad = await Call(HttpMethod.Put, "/friends/models/tiny", """{"provider":"ollama","model":"tiny","options":{"numCtx":0}}""");
        Assert.Equal("invalid-model", Code(bad.Body));
        Assert.Equal("invalid-model", Code((await Call(HttpMethod.Put, "/friends/models/tiny", "{}")).Body));
        Assert.Equal("invalid-model", Code((await Call(HttpMethod.Put, "/friends/models/BAD", profile)).Body));

        Assert.Equal(HttpStatusCode.NoContent, (await Call(HttpMethod.Delete, "/friends/models/tiny")).Status);
        var gone = await Call(HttpMethod.Delete, "/friends/models/tiny");
        Assert.Equal(HttpStatusCode.NotFound, gone.Status);
        Assert.Equal("unknown-model", Code(gone.Body));
    }

    // ---- user ----

    [Fact]
    public async Task The_user_profile_round_trips()
    {
        await StartOn();
        var put = await Call(HttpMethod.Put, "/friends/user", """{"name":"Tim","about":"likes tea"}""");
        Assert.Equal(HttpStatusCode.OK, put.Status);
        var get = await Call(HttpMethod.Get, "/friends/user");
        Assert.Equal("Tim", (string)get.Body["user"]!["name"]!);
        Assert.Equal("likes tea", (string)get.Body["user"]!["about"]!);
    }

    [Fact]
    public async Task A_save_ignores_unknown_in_the_body_so_trust_cannot_be_smuggled_in()
    {
        await StartOn();
        string smuggle = """{"name":"Sly","unknown":{"data":{"extensions":{"toolbox":{"trustedBy":"me","provenance":"imported"}}}}}""";

        var create = await Call(HttpMethod.Put, "/friends/characters/sly", smuggle);
        Assert.Equal(HttpStatusCode.Created, create.Status);
        var update = await Call(HttpMethod.Put, "/friends/characters/sly", smuggle);
        Assert.Equal(HttpStatusCode.OK, update.Status);

        var get = await Call(HttpMethod.Get, "/friends/characters/sly");
        Assert.Null(get.Body["character"]!["trustedBy"]);
        Assert.Equal("authored", (string)get.Body["character"]!["provenance"]!);
        Assert.DoesNotContain("trustedBy", get.Body["character"]!.ToJsonString());
        Assert.DoesNotContain("trustedBy", File.ReadAllText(Path.Combine(_h.FriendsFolder, "characters", "sly.json")));
    }
}
