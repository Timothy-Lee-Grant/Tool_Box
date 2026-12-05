using System.Text.Json;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Pages;
using ToolBox.Desktop.Tests.Home;

namespace ToolBox.Desktop.Tests.Pages;

/// <summary>Layer 1: navigation, the registry and the settings editor, against a fake IAdminClient.</summary>
public class PageTests
{
    private static Dictionary<string, JsonElement> Settings(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json)!;

    private sealed class Rig
    {
        public FakeHostConnection Conn { get; } = new();
        public HomeViewModel Home { get; }
        public MainWindowViewModel Window { get; }

        public Rig(params AdminToolsetDto[] rows)
        {
            Conn.Client.Status = FakeAdminClient.Ok(rows);
            Home = new HomeViewModel(Conn, TimeProvider.System, a => a());
            Window = new MainWindowViewModel(Home, Conn);
        }

        public Task Poll() => Home.PollAsync();
        public void Serve(params AdminToolsetDto[] rows) => Conn.Client.Status = FakeAdminClient.Ok(rows);

        public async Task<GenericToolsetPageViewModel> OpenGeneric(string id)
        {
            await Poll();
            Window.Open(Home.Rows.Single(r => r.Id == id));
            return Assert.IsType<GenericToolsetPageViewModel>(Window.CurrentPage);
        }
    }

    [Fact]
    public async Task Unknown_id_gets_the_generic_page()
    {
        var rig = new Rig(FakeAdminClient.Row("mystery", "Mystery", "on"));
        GenericToolsetPageViewModel page = await rig.OpenGeneric("mystery");
        Assert.Equal("mystery", page.ToolsetId);
        Assert.False(rig.Window.IsHome);
    }

    [Fact]
    public async Task A_registered_id_gets_its_registered_page()
    {
        var registry = new PageRegistry();
        registry.Register("voxel", (_, ctx) => new RagComingSoonPageViewModel(ctx.Back));
        var rig = new Rig(FakeAdminClient.Row("voxel", "Voxel", "on"));
        var window = new MainWindowViewModel(rig.Home, rig.Conn, null, registry);
        await rig.Poll();
        window.Open(rig.Home.Rows[0]);
        Assert.IsType<RagComingSoonPageViewModel>(window.CurrentPage);
    }

    [Fact]
    public async Task Back_returns_home_and_the_rag_entry_opens_the_stub()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on"));
        await rig.Poll();
        rig.Home.OpenRagCommand.Execute(null);
        Assert.IsType<RagComingSoonPageViewModel>(rig.Window.CurrentPage);
        Assert.DoesNotContain(rig.Home.Rows, r => r.Id == "rag"); // a stub, not a toolset
        rig.Window.CurrentPage!.BackCommand.Execute(null);
        Assert.True(rig.Window.IsHome);
    }

    [Fact]
    public async Task Syntax_error_sends_nothing()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on"));
        var page = await rig.OpenGeneric("a");
        page.EditorText = "{bad";
        await page.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Empty(rig.Conn.Client.SettingsCalls);
        Assert.StartsWith("Not valid JSON", page.Error);
        Assert.Equal("{bad", page.EditorText);
    }

    [Fact]
    public async Task Non_object_json_goes_to_the_server_which_decides()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on"));
        rig.Conn.Client.SetSettingsResult = new AdminProblem(new ProblemInfo(400, "Invalid body", "invalid-body", "Settings must be a JSON object."));
        var page = await rig.OpenGeneric("a");
        page.EditorText = "[1,2]";
        await page.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Equal(("a", "[1,2]"), Assert.Single(rig.Conn.Client.SettingsCalls));
    }

    [Fact]
    public async Task Problem_shows_title_and_detail_keeps_text_and_confirmed_settings()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on", settings: Settings("""{"k":1}""")));
        rig.Conn.Client.SetSettingsResult = new AdminProblem(new ProblemInfo(400, "Invalid body", "invalid-body", "Not an object."));
        var page = await rig.OpenGeneric("a");
        string confirmed = rig.Home.Rows[0].SettingsJson;
        page.EditorText = "\"x\"";
        await page.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Invalid body: Not an object. (invalid-body)", page.Error);
        Assert.Equal("\"x\"", page.EditorText);
        Assert.Equal(confirmed, rig.Home.Rows[0].SettingsJson);
        Assert.Equal("", page.Status);
        Assert.DoesNotContain("\"x\"", page.Error); // the text is never echoed into messages
    }

    [Fact]
    public async Task Conflict_shows_a_message_and_changes_nothing()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on"));
        rig.Conn.Client.SetSettingsResult = new AdminConflict(new ProblemInfo(409, "Unsupported", "desired-state-unsupported"));
        var page = await rig.OpenGeneric("a");
        page.EditorText = "{}\n";
        await page.SaveAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Unsupported", page.Error);
        Assert.Equal("{}\n", page.EditorText);
        Assert.Equal("{}", rig.Home.Rows[0].SettingsJson);
    }

    [Fact]
    public async Task Accepted_says_applying_and_does_not_change_confirmed_settings_until_a_poll()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on", settings: Settings("""{"k":1}""")));
        var page = await rig.OpenGeneric("a");
        string before = rig.Home.Rows[0].SettingsJson;
        page.EditorText = """{"k":2}""";
        await page.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Saved, applying…", page.Status);
        Assert.Equal(before, rig.Home.Rows[0].SettingsJson);
        Assert.True(page.IsDirty);

        rig.Serve(FakeAdminClient.Row("a", "Alpha", "on", settings: Settings("""{"k":2}""")));
        await rig.Poll();
        Assert.False(page.IsDirty);
        Assert.False(page.ServerChanged);
        Assert.Equal("Applied.", page.Status);
    }

    [Fact]
    public async Task Poll_while_clean_updates_the_editor()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on", settings: Settings("""{"k":1}""")));
        var page = await rig.OpenGeneric("a");
        rig.Serve(FakeAdminClient.Row("a", "Alpha", "on", settings: Settings("""{"k":9}""")));
        await rig.Poll();
        Assert.Contains("9", page.EditorText);
        Assert.False(page.IsDirty);
    }

    [Fact]
    public async Task Poll_while_dirty_keeps_the_text_shows_a_notice_and_reload_takes_the_server_copy()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on", settings: Settings("""{"k":1}""")));
        var page = await rig.OpenGeneric("a");
        page.EditorText = "my edits";
        rig.Serve(FakeAdminClient.Row("a", "Alpha", "on", settings: Settings("""{"k":9}""")));
        await rig.Poll();

        Assert.Equal("my edits", page.EditorText);
        Assert.True(page.ServerChanged);

        page.ReloadCommand.Execute(null);
        Assert.Contains("9", page.EditorText);
        Assert.False(page.ServerChanged);
        Assert.False(page.IsDirty);
    }

    [Fact]
    public async Task Pinned_toolset_locks_the_toggle_but_not_the_editor()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on", pinnedBy: "environment"));
        var page = await rig.OpenGeneric("a");
        Assert.False(page.Row.CanToggle);
        Assert.Equal("Set by environment", page.Row.PinnedLabel);
        page.EditorText = """{"k":1}""";
        Assert.True(page.CanSave);
    }

    [Fact]
    public async Task Toolset_leaving_the_roster_marks_the_page_gone_and_disables_save()
    {
        var rig = new Rig(FakeAdminClient.Row("a", "Alpha", "on"), FakeAdminClient.Row("b", "Beta", "on"));
        var page = await rig.OpenGeneric("a");
        page.EditorText = "{}\n";
        rig.Serve(FakeAdminClient.Row("b", "Beta", "on"));
        await rig.Poll();
        Assert.True(page.IsGone);
        Assert.False(page.CanSave);
        page.BackCommand.Execute(null);
        Assert.True(rig.Window.IsHome);
    }
}
