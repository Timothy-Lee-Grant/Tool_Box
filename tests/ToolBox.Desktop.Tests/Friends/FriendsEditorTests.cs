using System.Text.Json;
using System.Text.Json.Nodes;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Friends;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Pages;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Tests.Friends.Launch;
using ToolBox.Desktop.Tests.Home;

namespace ToolBox.Desktop.Tests.Friends;

/// <summary>A stateful stand-in for the host's Friends routes: it remembers what was saved and every write it was sent.</summary>
public sealed class FakeFriendsHost
{
    public Dictionary<string, JsonObject> Characters { get; } = new()
    {
        ["ada"] = JsonNode.Parse("""{"id":"ada","name":"Ada","description":"A mathematician","provenance":"authored","defaultModelId":"llama-3b","tags":["math"],"avatar":{"image":"ada.png"},"exampleDialogue":[{"role":"user","text":"Hi"},{"role":"assistant","text":"Hello"}]}""")!.AsObject(),
        ["zed"] = JsonNode.Parse("""{"id":"zed","name":"Zed","provenance":"imported","trustedBy":null}""")!.AsObject(),
    };
    public Dictionary<string, JsonObject> Models { get; } = new()
    {
        ["llama-3b"] = JsonNode.Parse("""{"id":"llama-3b","provider":"ollama","model":"llama3.2:3b","options":{"numCtx":4096},"keepAlive":"5m"}""")!.AsObject(),
    };
    public List<(string Method, string Path, JsonElement? Body)> Writes { get; } = [];
    public List<string> Reads { get; } = [];
    public string ImportReply { get; set; } = """{"character":{"id":"card-one","name":"Card One","provenance":"imported"},"dropped":[{"path":"data.extensions.foo","reason":"unknown extension"}],"warnings":[]}""";

    /// <summary>When set, answers every call instead of the routes (for "the toolset went off" cases).</summary>
    public AdminResult? Override { get; set; }

    public AdminResult Handle(HttpMethod method, string path, JsonElement? body)
    {
        if (Override is not null) return Override;
        if (method != HttpMethod.Get) lock (Writes) Writes.Add((method.Method, path, body));
        else lock (Reads) Reads.Add(path);
        string[] parts = path.Split('/');
        if (method == HttpMethod.Get && path == "friends/status") return new AdminJson(200, """{"llm":"ok"}""");
        if (method == HttpMethod.Get && path == "friends/characters")
            return new AdminJson(200, new JsonObject { ["items"] = new JsonArray(Characters.Values.Select(c => (JsonNode)c.DeepClone()).ToArray()), ["warnings"] = new JsonArray() }.ToJsonString());
        if (method == HttpMethod.Get && path == "friends/models")
        {
            var profiles = new JsonArray();
            foreach (JsonObject m in Models.Values) { var o = (JsonObject)m.DeepClone(); o["pulled"] = true; profiles.Add(o); }
            return new AdminJson(200, new JsonObject { ["profiles"] = profiles, ["installed"] = new JsonArray(), ["ollama"] = "ok", ["warnings"] = new JsonArray() }.ToJsonString());
        }
        if (parts is ["friends", "characters", "import"] && method == HttpMethod.Post)
        {
            var card = JsonNode.Parse(ImportReply)!["character"]!.AsObject();
            Characters[card["id"]!.GetValue<string>()] = (JsonObject)card.DeepClone();
            return new AdminJson(201, ImportReply);
        }
        if (parts is ["friends", "characters", var id])
        {
            if (method == HttpMethod.Get)
                return Characters.TryGetValue(id, out var c)
                    ? new AdminJson(200, new JsonObject { ["character"] = c.DeepClone() }.ToJsonString())
                    : new AdminProblem(new ProblemInfo(404, "There is no character with that id.", "unknown-character"));
            if (method == HttpMethod.Put)
            {
                bool existed = Characters.TryGetValue(id, out var old);
                var saved = JsonNode.Parse(body!.Value.GetRawText())!.AsObject();
                saved["id"] = id;
                saved["provenance"] = existed ? old!["provenance"]!.DeepClone() : "authored"; // the host ignores the body's
                if (existed && old!["trustedBy"] is { } t) saved["trustedBy"] = t.DeepClone();
                Characters[id] = saved;
                return new AdminJson(existed ? 200 : 201, new JsonObject { ["character"] = saved.DeepClone() }.ToJsonString());
            }
        }
        if (parts is ["friends", "characters", var tid, "trust"] && method == HttpMethod.Put)
        {
            if (!Characters.TryGetValue(tid, out var c)) return new AdminProblem(new ProblemInfo(404, "no", "unknown-character"));
            c["trustedBy"] = body!.Value.GetProperty("trustedBy").ValueKind == JsonValueKind.Null ? null : body.Value.GetProperty("trustedBy").GetString();
            return new AdminJson(200, new JsonObject { ["character"] = c.DeepClone() }.ToJsonString());
        }
        if (parts is ["friends", "models", var mid])
        {
            if (method == HttpMethod.Put)
            {
                var saved = JsonNode.Parse(body!.Value.GetRawText())!.AsObject();
                saved["id"] = mid;
                Models[mid] = saved;
                return new AdminJson(200, new JsonObject { ["profile"] = saved.DeepClone() }.ToJsonString());
            }
            if (method == HttpMethod.Delete)
                return Models.Remove(mid) ? new AdminJson(204, "") : new AdminProblem(new ProblemInfo(404, "no", "unknown-model"));
        }
        return new AdminProblem(new ProblemInfo(404, "no", "nope"));
    }
}

public sealed class FakePicker : IFilePicker
{
    public PickedFile? File { get; set; }
    public Task<PickedFile?> PickCardAsync(CancellationToken ct = default) => Task.FromResult(File);
}

/// <summary>Layer 1: the editors, trust, import and the model profile editor, against a stateful fake host.</summary>
public class FriendsEditorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(FriendsPageViewModel Page, FakeFriendsHost Host, FakePicker Picker)> OpenPage()
    {
        var host = new FakeFriendsHost();
        var picker = new FakePicker();
        var conn = new FakeHostConnection();
        conn.Client.JsonHandler = host.Handle;
        var home = new HomeViewModel(conn, TimeProvider.System, a => a());
        conn.Client.Status = new AdminOk<StatusDto>(FakeAdminClient.Dto(FakeAdminClient.Row("friends", "AI Friends", "on")));
        await home.PollAsync();
        var services = new FriendsPageServices(() => new ChatTool(["/opt/toolbox-chat"], true, null), new FakeLauncher(),
            new FakeLaunchEnvironment { IsMacOS = false }, new FakeClipboard(), picker);
        var page = new FriendsPageViewModel(home.Rows.Single(), new PageContext(conn, () => { }), services);
        await page.RefreshAsync(Ct);
        return (page, host, picker);
    }

    private static string PutBodyText(FakeFriendsHost host, string id) =>
        host.Writes.Single(w => w.Method == "PUT" && w.Path == $"friends/characters/{id}").Body!.Value.GetRawText();

    // ---- character editor ----

    [Fact]
    public async Task Editing_loads_the_whole_character_and_saving_keeps_fields_the_form_does_not_show()
    {
        var (page, host, _) = await OpenPage();
        var editor = page.CharacterEditor;
        await editor.OpenAsync("ada", Ct);

        Assert.True(editor.IsOpen);
        Assert.Equal("Ada", editor.Name);
        Assert.Equal("math", editor.Tags);
        Assert.Equal("user: Hi\nassistant: Hello", editor.ExampleDialogue);
        Assert.Equal("Provenance: authored (read-only)", editor.ProvenanceText);

        editor.Description = "Wrote the first program";
        await editor.SaveAsync(Ct);

        JsonObject sent = JsonNode.Parse(PutBodyText(host, "ada"))!.AsObject();
        Assert.Equal("Wrote the first program", sent["description"]!.GetValue<string>());
        Assert.Equal("ada.png", sent["avatar"]!["image"]!.GetValue<string>()); // untouched fields round-trip
        Assert.Equal("Saved ada.", editor.Message);
        Assert.Equal("Wrote the first program", host.Characters["ada"]["description"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_save_never_sends_provenance_trustedBy_or_unknown()
    {
        var (page, host, _) = await OpenPage();
        host.Characters["zed"]["unknown"] = JsonNode.Parse("""{"x":1}""");
        host.Characters["zed"]["trustedBy"] = "someone";
        var editor = page.CharacterEditor;
        await editor.OpenAsync("zed", Ct);
        editor.Name = "Zed Zed";
        await editor.SaveAsync(Ct);

        JsonObject sent = JsonNode.Parse(PutBodyText(host, "zed"))!.AsObject();
        Assert.False(sent.ContainsKey("provenance"));
        Assert.False(sent.ContainsKey("trustedBy"));
        Assert.False(sent.ContainsKey("unknown"));
        Assert.Equal("someone", host.Characters["zed"]["trustedBy"]!.GetValue<string>()); // the host kept it
        Assert.Equal("imported", host.Characters["zed"]["provenance"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_new_character_gets_an_id_from_its_name_and_the_page_selects_it()
    {
        var (page, host, _) = await OpenPage();
        var editor = page.CharacterEditor;
        editor.OpenNew();
        editor.Name = "Grace Hopper!";
        await editor.SaveAsync(Ct);

        Assert.Equal("grace-hopper", editor.Id);
        Assert.True(host.Characters.ContainsKey("grace-hopper"));
        Assert.Equal("grace-hopper", page.SelectedCharacter?.Id);
        Assert.Contains("grace-hopper", editor.IdText);
    }

    [Fact]
    public async Task A_new_character_never_overwrites_a_taken_id_it_adds_2_then_3()
    {
        var (page, host, _) = await OpenPage();
        host.Characters["ada-2"] = JsonNode.Parse("""{"id":"ada-2","name":"Other","provenance":"authored"}""")!.AsObject();
        var editor = page.CharacterEditor;
        editor.OpenNew();
        editor.Name = "Ada";
        await editor.SaveAsync(Ct);

        Assert.Equal("ada-3", editor.Id);
        Assert.Equal("Ada", host.Characters["ada"]["name"]!.GetValue<string>());
        Assert.Equal("Other", host.Characters["ada-2"]["name"]!.GetValue<string>());
        Assert.DoesNotContain(host.Writes, w => w.Path is "friends/characters/ada" or "friends/characters/ada-2");
        Assert.Contains(host.Writes, w => w.Path == "friends/characters/ada-3");
    }

    [Fact]
    public async Task A_name_with_no_letters_or_digits_still_gets_a_valid_id()
    {
        var (page, host, _) = await OpenPage();
        var editor = page.CharacterEditor;
        editor.OpenNew();
        editor.Name = "★ ☆ ★";
        await editor.SaveAsync(Ct);
        Assert.Equal("character", editor.Id);
        Assert.True(host.Characters.ContainsKey("character"));
    }

    [Fact]
    public async Task If_the_host_cannot_say_whether_an_id_is_free_nothing_is_saved()
    {
        var (page, host, _) = await OpenPage();
        var conn = new FakeHostConnection();
        // An answer that is neither "found" nor "unknown-character" must not look like a free id.
        conn.Client.JsonHandler = (m, p, b) => m == HttpMethod.Get && p.StartsWith("friends/characters/", StringComparison.Ordinal)
            ? new AdminProblem(new ProblemInfo(500, "boom", "server-error")) : host.Handle(m, p, b);
        var client = new FriendsClient(conn.Client);
        var exists = await client.CharacterExistsAsync("anything", Ct);
        Assert.False(exists.Ok);
        Assert.NotNull(exists.Error);
        Assert.DoesNotContain(host.Writes, w => w.Method == "PUT");
    }

    [Fact]
    public async Task A_character_needs_a_name()
    {
        var (page, host, _) = await OpenPage();
        page.CharacterEditor.OpenNew();
        await page.CharacterEditor.SaveAsync(Ct);
        Assert.Equal("The character needs a name.", page.CharacterEditor.Message);
        Assert.Empty(host.Writes);
    }

    [Fact]
    public async Task An_invalid_default_model_id_is_refused_before_anything_is_sent()
    {
        var (page, host, _) = await OpenPage();
        await page.CharacterEditor.OpenAsync("ada", Ct);
        page.CharacterEditor.DefaultModelId = "Bad Model!";
        await page.CharacterEditor.SaveAsync(Ct);
        Assert.Contains("default model", page.CharacterEditor.Message);
        Assert.Empty(host.Writes);
    }

    [Fact]
    public void Example_dialogue_text_round_trips_and_continues_lines()
    {
        var turns = CharacterEditorViewModel.ParseDialogue("user: Hello\nthere\nassistant: Hi!\n\nUser: again");
        Assert.Equal([("user", "Hello\nthere"), ("assistant", "Hi!"), ("user", "again")], turns);
    }

    [Fact]
    public void Slug_matches_the_host_rule_for_known_names()
    {
        Assert.Equal("grace-hopper", FriendsSlug.From("  Grace   Hopper! "));
        Assert.Equal("character", FriendsSlug.From("!!!"));
        Assert.Equal("a1-b2", FriendsSlug.From("A1__B2"));
        Assert.Equal(64, FriendsSlug.From(new string('x', 100)).Length);
        Assert.Equal(64, FriendsSlug.WithSuffix(new string('x', 64), 12).Length);
        Assert.Equal("ada-2", FriendsSlug.WithSuffix("ada", 2));
    }

    // ---- trust ----

    [Fact]
    public async Task Trust_needs_a_second_confirming_click_and_goes_through_its_own_route()
    {
        var (page, host, _) = await OpenPage();
        var editor = page.CharacterEditor;
        await editor.OpenAsync("zed", Ct);

        Assert.True(editor.ShowTrust);
        Assert.False(editor.IsTrusted);
        editor.RequestTrustCommand.Execute(null);
        Assert.True(editor.TrustPending);
        Assert.DoesNotContain(host.Writes, w => w.Path.EndsWith("/trust", StringComparison.Ordinal)); // nothing sent yet

        await editor.ConfirmTrustAsync(Ct);
        Assert.True(editor.IsTrusted);
        Assert.False(editor.TrustPending);
        var write = Assert.Single(host.Writes, w => w.Path == "friends/characters/zed/trust");
        Assert.Equal("PUT", write.Method);
        Assert.Equal("desktop", host.Characters["zed"]["trustedBy"]!.GetValue<string>());
        Assert.Equal("imported · trusted", page.Characters.Single(c => c.Id == "zed").Marker);
    }

    [Fact]
    public async Task Cancelling_the_trust_confirmation_sends_nothing_and_a_save_does_not_change_trust()
    {
        var (page, host, _) = await OpenPage();
        var editor = page.CharacterEditor;
        await editor.OpenAsync("zed", Ct);
        editor.RequestTrustCommand.Execute(null);
        editor.CancelTrustCommand.Execute(null);
        await editor.ConfirmTrustAsync(Ct); // not pending: a no-op
        await editor.SaveAsync(Ct);
        Assert.DoesNotContain(host.Writes, w => w.Path.EndsWith("/trust", StringComparison.Ordinal));
        Assert.False(editor.IsTrusted);
    }

    [Fact]
    public async Task Trust_can_be_removed_and_is_not_offered_for_authored_characters()
    {
        var (page, host, _) = await OpenPage();
        host.Characters["zed"]["trustedBy"] = "desktop";
        var editor = page.CharacterEditor;
        await editor.OpenAsync("zed", Ct);
        Assert.True(editor.IsTrusted);
        editor.RequestTrustCommand.Execute(null);
        await editor.ConfirmTrustAsync(Ct);
        Assert.False(editor.IsTrusted);
        Assert.Null(host.Characters["zed"]["trustedBy"]);

        await editor.OpenAsync("ada", Ct);
        Assert.False(editor.ShowTrust);
    }

    // ---- import ----

    private static PickedFile Card(string text, long? size = null, Action? onRead = null) =>
        new("card.json", size ?? text.Length, _ => { onRead?.Invoke(); return Task.FromResult(text); });

    [Fact]
    public async Task Import_shows_the_dropped_fields_and_selects_the_new_character()
    {
        var (page, host, picker) = await OpenPage();
        picker.File = Card("""{"spec":"chara_card_v3","data":{"name":"Card One"}}""");
        await page.ImportAsync(Ct);

        Assert.Contains("Imported \"Card One\" as card-one", page.ImportMessage);
        Assert.Equal(["data.extensions.foo: unknown extension"], page.DroppedFields);
        Assert.True(page.HasDroppedFields);
        Assert.Equal("card-one", page.SelectedCharacter?.Id);
        Assert.Equal("imported · not trusted", page.SelectedCharacter!.Marker);
        Assert.Contains(host.Writes, w => w is { Method: "POST", Path: "friends/characters/import" });
    }

    [Fact]
    public async Task A_file_over_the_limit_is_refused_before_it_is_read_or_sent()
    {
        var (page, host, picker) = await OpenPage();
        bool read = false;
        picker.File = Card("{}", size: FriendsLimits.ImportBytes + 1, onRead: () => read = true);
        await page.ImportAsync(Ct);

        Assert.False(read);
        Assert.Contains("larger than 1 MiB", page.ImportMessage);
        Assert.Empty(host.Writes);
    }

    [Fact]
    public async Task A_file_that_is_not_json_is_refused_locally_and_a_cancelled_dialog_does_nothing()
    {
        var (page, host, picker) = await OpenPage();
        picker.File = Card("not json at all");
        await page.ImportAsync(Ct);
        Assert.Contains("not valid JSON", page.ImportMessage);

        picker.File = null;
        await page.ImportAsync(Ct);
        Assert.Equal("", page.ImportMessage);
        Assert.Empty(host.Writes);
    }

    // ---- model profiles ----

    [Fact]
    public async Task The_profile_editor_shows_the_profiles_own_json_without_the_pulled_flag()
    {
        var (page, host, _) = await OpenPage();
        page.SelectedModel = page.Models.Single();
        page.EditModelCommand.Execute(null);

        var editor = page.ModelEditor;
        Assert.True(editor.IsOpen);
        Assert.False(editor.IdIsEditable);
        Assert.Equal("llama-3b", editor.ProfileId);
        Assert.Contains("\"keepAlive\": \"5m\"", editor.Json);
        Assert.DoesNotContain("pulled", editor.Json);

        editor.Json = editor.Json.Replace("5m", "10m");
        await editor.SaveAsync(Ct);
        Assert.Equal("10m", host.Models["llama-3b"]["keepAlive"]!.GetValue<string>());
        Assert.Equal("Saved llama-3b.", editor.Message);
    }

    [Fact]
    public async Task A_new_profile_needs_a_valid_id_and_a_json_object()
    {
        var (page, host, _) = await OpenPage();
        var editor = page.ModelEditor;
        editor.OpenNew();
        editor.ProfileId = "Not Valid";
        await editor.SaveAsync(Ct);
        Assert.Contains("profile id", editor.Message);

        editor.ProfileId = "fast";
        editor.Json = "[1]";
        await editor.SaveAsync(Ct);
        Assert.Equal("The profile must be a JSON object.", editor.Message);

        editor.Json = "{ not json";
        await editor.SaveAsync(Ct);
        Assert.StartsWith("That is not valid JSON", editor.Message);
        Assert.Empty(host.Writes);

        editor.Json = ModelEditorViewModel.NewTemplate;
        await editor.SaveAsync(Ct);
        Assert.True(host.Models.ContainsKey("fast"));
        Assert.Contains(page.Models, m => m.Id == "fast");
    }

    [Fact]
    public async Task Deleting_a_profile_asks_first_and_warns_it_may_be_in_use()
    {
        var (page, host, _) = await OpenPage();
        page.SelectedModel = page.Models.Single();
        page.EditModelCommand.Execute(null);
        var editor = page.ModelEditor;

        editor.RequestDeleteCommand.Execute(null);
        Assert.True(editor.DeletePending);
        Assert.Contains("still uses it", editor.DeleteConfirmText);
        Assert.DoesNotContain(host.Writes, w => w.Method == "DELETE");

        editor.CancelDeleteCommand.Execute(null);
        await editor.DeleteAsync(Ct); // not pending: a no-op
        Assert.True(host.Models.ContainsKey("llama-3b"));

        editor.RequestDeleteCommand.Execute(null);
        await editor.DeleteAsync(Ct);
        Assert.False(host.Models.ContainsKey("llama-3b"));
        Assert.False(editor.IsOpen);
        Assert.Empty(page.Models);
    }

    [Fact]
    public async Task When_the_toolset_goes_off_during_an_edit_the_page_shows_the_off_notice()
    {
        var (page, host, _) = await OpenPage();
        await page.CharacterEditor.OpenAsync("ada", Ct);
        host.Override = new AdminConflict(new ProblemInfo(409, "AI Friends is off", "toolset-off"));

        await page.CharacterEditor.SaveAsync(Ct);
        Assert.True(page.ToolsetOff);
        Assert.False(page.CharacterEditor.IsOpen);
    }
}
