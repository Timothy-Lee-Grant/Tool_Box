using System.Text.Json;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Friends;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Pages;
using ToolBox.Desktop.Tests.Friends.Launch;
using ToolBox.Desktop.Tests.Home;
using LaunchResult = ToolBox.Desktop.Friends.Launch.LaunchResult;

namespace ToolBox.Desktop.Tests.Friends;

public sealed class FakeClipboard : IClipboardService
{
    public List<string> Texts { get; } = [];
    public bool Throw { get; set; }
    public Task SetTextAsync(string text)
    {
        if (Throw) throw new InvalidOperationException("no clipboard");
        Texts.Add(text);
        return Task.CompletedTask;
    }
}

public sealed class FakeLauncher : IChatLauncher
{
    public List<(string? Character, string? Model)> Calls { get; } = [];
    public LaunchResult Result { get; set; } = LaunchResult.Ok;
    public Task<LaunchResult> LaunchAsync(ChatTool tool, string? characterId, string? modelId, CancellationToken ct = default)
    {
        Calls.Add((characterId, modelId));
        return Task.FromResult(Result);
    }
}

/// <summary>Layer 1: the Friends page view-model against a fake admin client, fake launcher and fake clipboard. No process is started.</summary>
public class FriendsPageTests
{
    public const string CharactersJson = """
        {"items":[
          {"id":"ada","name":"Ada","description":"A mathematician","defaultModelId":"llama-3b","provenance":"authored"},
          {"id":"zed","name":"Zed","description":"From a card","provenance":"imported","trustedBy":null}
        ],"warnings":[]}
        """;

    public const string ModelsJson = """
        {"profiles":[
          {"id":"llama-3b","provider":"ollama","model":"llama3.2:3b","pulled":true},
          {"id":"big","provider":"ollama","model":"llama3:70b","pulled":false}
        ],"installed":["llama3.2:3b"],"ollama":"ok","warnings":[]}
        """;

    private sealed class Rig
    {
        public FakeHostConnection Conn { get; } = new();
        public FakeLauncher Launcher { get; } = new();
        public FakeClipboard Clipboard { get; } = new();
        public FakeLaunchEnvironment Env { get; } = new() { IsMacOS = false };
        public ChatTool Tool { get; set; } = new(["/usr/local/bin/toolbox-chat"], true, null);
        public string Characters { get; set; } = CharactersJson;
        public string Models { get; set; } = ModelsJson;
        public string Llm { get; set; } = "ok";
        public bool Off { get; set; }
        public int ModelCalls, CharacterCalls, StatusCalls, RecheckCalls;

        public Rig()
        {
            Conn.Client.JsonHandler = (method, path, _) =>
            {
                if (Off) return new AdminConflict(new ProblemInfo(409, "AI Friends is off", "toolset-off"));
                switch (path)
                {
                    case "friends/status": StatusCalls++; return new AdminJson(200, $$"""{"llm":"{{Llm}}"}""");
                    case "friends/recheck": RecheckCalls++; return new AdminJson(200, """{"llm":"unavailable: down"}""");
                    case "friends/characters": CharacterCalls++; return new AdminJson(200, Characters);
                    case "friends/models": ModelCalls++; return new AdminJson(200, Models);
                    default: return new AdminProblem(new ProblemInfo(404, "no", "nope"));
                }
            };
        }

        public async Task<FriendsPageViewModel> Page(string? settingsJson = null)
        {
            var settings = settingsJson is null ? null : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(settingsJson);
            var home = new HomeViewModel(Conn, TimeProvider.System, a => a());
            Conn.Client.Status = new AdminOk<StatusDto>(FakeAdminClient.Dto(FakeAdminClient.Row("friends", "AI Friends", "on", settings: settings)));
            await home.PollAsync();
            var row = home.Rows.Single(r => r.Id == "friends");
            return new FriendsPageViewModel(row, new PageContext(Conn, () => { }), new FriendsPageServices(() => Tool, Launcher, Env, Clipboard));
        }
    }

    [Fact]
    public async Task Refresh_lists_characters_models_and_the_ollama_status()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Equal("Ollama: ok", page.LlmText);
        Assert.Equal(["Ada", "Zed"], page.Characters.Select(c => c.Name));
        Assert.Equal("authored", page.Characters[0].Marker);
        Assert.Equal("imported · not trusted", page.Characters[1].Marker);
        Assert.Equal("default model: llama-3b", page.Characters[0].DefaultModelText);
        Assert.Equal(["pulled", "not pulled"], page.Models.Select(m => m.PulledText));
        Assert.False(page.ToolsetOff);
    }

    [Fact]
    public async Task Refresh_calls_models_once_and_nothing_polls_afterwards()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Assert.Equal(1, rig.ModelCalls);
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal(2, rig.ModelCalls);
    }

    [Fact]
    public async Task Toolset_off_shows_the_notice_and_makes_no_list_calls()
    {
        var rig = new Rig { Off = true };
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.True(page.ToolsetOff);
        Assert.False(page.ShowContent);
        Assert.Contains("Turn it on from Home", page.ToolsetOffText);
        Assert.Empty(page.Characters);
        Assert.All(rig.Conn.Client.JsonCalls, c => Assert.Equal("friends/status", c.Path));
        Assert.False(page.HasError);
    }

    [Fact]
    public async Task A_failed_call_shows_an_error_not_a_crash()
    {
        var rig = new Rig();
        rig.Conn.Client.JsonHandler = (_, _, _) => new AdminUnreachable("HttpRequestException");
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Contains("Can't reach Tool_Box", page.Error);
    }

    [Fact]
    public async Task Recheck_updates_the_status_line_only()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        await page.RecheckAsync(TestContext.Current.CancellationToken);
        Assert.Equal("Ollama: unavailable: down", page.LlmText);
        Assert.Equal(1, rig.RecheckCalls);
        Assert.Equal(1, rig.CharacterCalls);
    }

    [Fact]
    public async Task Choosing_a_character_selects_its_default_model_and_the_user_can_change_it()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        Assert.Equal("llama-3b", page.SelectedModel?.Id);
        page.SelectedModel = page.Models[1];
        Assert.Equal("big", page.SelectedModel.Id);
        Assert.True(page.HasModelWarning); // not pulled: warn, but allow
        Assert.True(page.CanStartChat);
    }

    [Fact]
    public async Task Start_chat_needs_both_a_character_and_a_model()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.False(page.CanStartChat);
        page.SelectedCharacter = page.Characters[1]; // Zed has no default model
        Assert.False(page.CanStartChat);
        page.SelectedModel = page.Models[0];
        Assert.True(page.CanStartChat);
    }

    [Fact]
    public async Task Stale_selection_after_a_refresh_disables_start_chat()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        Assert.True(page.CanStartChat);

        rig.Characters = """{"items":[{"id":"zed","name":"Zed","provenance":"imported"}]}""";
        await page.RefreshAsync(TestContext.Current.CancellationToken);

        Assert.Null(page.SelectedCharacter);
        Assert.False(page.CanStartChat);
        Assert.Contains("no longer there", page.Status);
        await page.StartChatAsync(TestContext.Current.CancellationToken);
        Assert.Empty(rig.Launcher.Calls);
        Assert.False(page.HasCommand);
    }

    [Fact]
    public async Task A_selection_that_still_exists_survives_a_refresh()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        Assert.Equal("ada", page.SelectedCharacter?.Id);
        Assert.Equal("llama-3b", page.SelectedModel?.Id);
    }

    [Fact]
    public async Task Linux_shows_the_exact_command_and_copy_writes_it()
    {
        var rig = new Rig();
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        await page.StartChatAsync(TestContext.Current.CancellationToken);

        Assert.Empty(rig.Launcher.Calls); // never launches off macOS
        Assert.Equal("/usr/local/bin/toolbox-chat --character ada --model llama-3b", page.CommandText);
        Assert.True(page.HasCommand);

        await page.CopyAsync();
        Assert.Equal(["/usr/local/bin/toolbox-chat --character ada --model llama-3b"], rig.Clipboard.Texts);
        Assert.Equal("Copied.", page.Status);
    }

    [Fact]
    public async Task Windows_shows_the_powershell_form()
    {
        var rig = new Rig();
        rig.Env.IsWindows = true;
        rig.Tool = new ChatTool([@"C:\Program Files\ToolBox\toolbox-chat.exe"], true, null);
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        await page.StartChatAsync(TestContext.Current.CancellationToken);

        Assert.Equal("PowerShell", page.CommandShell);
        Assert.StartsWith("& '", page.CommandText);
        Assert.EndsWith("--character ada --model llama-3b", page.CommandText);
    }

    [Fact]
    public async Task A_copy_failure_is_shown()
    {
        var rig = new Rig();
        rig.Clipboard.Throw = true;
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        await page.StartChatAsync(TestContext.Current.CancellationToken);
        await page.CopyAsync();
        Assert.Contains("Couldn't copy", page.Error);
    }

    [Fact]
    public async Task MacOS_launches_once_with_the_validated_ids_and_shows_no_command()
    {
        var rig = new Rig();
        rig.Env.IsMacOS = true;
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        await page.StartChatAsync(TestContext.Current.CancellationToken);

        Assert.Equal([("ada", "llama-3b")], rig.Launcher.Calls);
        Assert.False(page.HasCommand);
        Assert.Equal("Opened Terminal.", page.Status);
    }

    [Fact]
    public async Task A_failed_macOS_launch_falls_back_to_the_command_with_the_reason()
    {
        var rig = new Rig();
        rig.Env.IsMacOS = true;
        rig.Launcher.Result = LaunchResult.ShowCommand("Terminal could not be opened.");
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        await page.StartChatAsync(TestContext.Current.CancellationToken);

        Assert.Equal("/usr/local/bin/toolbox-chat --character ada --model llama-3b", page.CommandText);
        Assert.Contains("Terminal could not be opened.", page.CommandNote);
    }

    [Fact]
    public async Task When_toolbox_chat_is_not_found_the_documented_command_comes_with_the_note()
    {
        var rig = new Rig();
        rig.Tool = new ChatTool(["dotnet", "run", "--project", "src/ToolBox.Chat", "--"], false, "toolbox-chat wasn't found. Run this from the Tool_Box repository root.");
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        await page.StartChatAsync(TestContext.Current.CancellationToken);

        Assert.Equal("dotnet run --project src/ToolBox.Chat -- --character ada --model llama-3b", page.CommandText);
        Assert.Contains("wasn't found", page.CommandNote);
    }

    [Fact]
    public async Task A_hostile_id_from_the_host_never_reaches_a_command()
    {
        var rig = new Rig { Characters = """{"items":[{"id":"x; rm -rf ~","name":"Evil","provenance":"authored"}]}""" };
        rig.Env.IsMacOS = true;
        var page = await rig.Page();
        await page.RefreshAsync(TestContext.Current.CancellationToken);
        page.SelectedCharacter = page.Characters[0];
        page.SelectedModel = page.Models[0];

        Assert.False(page.CanStartChat);
        await page.StartChatAsync(TestContext.Current.CancellationToken);
        Assert.Empty(rig.Launcher.Calls);
        Assert.False(page.HasCommand);
    }

    [Theory]
    [InlineData("""{"allowRemoteOllama":true,"ollamaUrl":"http://gpu-box.lan:11434/secret?token=abc"}""", "Conversations go to gpu-box.lan over plain HTTP.")]
    [InlineData("""{"allowRemoteOllama":true,"ollamaUrl":"https://user:pw@ollama.example.com"}""", "Conversations go to ollama.example.com.")]
    [InlineData("""{"allowRemoteOllama":true}""", "Conversations go to localhost over plain HTTP.")]
    [InlineData("""{"allowRemoteOllama":false,"ollamaUrl":"http://gpu-box.lan:11434"}""", "")]
    [InlineData("""{"ollamaUrl":"http://gpu-box.lan:11434"}""", "")]
    public async Task Remote_notice_names_the_host_only(string settings, string expected)
    {
        var page = await new Rig().Page(settings);
        Assert.Equal(expected, page.RemoteNotice);
        Assert.DoesNotContain("secret", page.RemoteNotice);
        Assert.DoesNotContain("pw", page.RemoteNotice);
    }

    [Fact]
    public async Task The_registry_makes_the_friends_page_for_the_friends_row()
    {
        var rig = new Rig();
        var home = new HomeViewModel(rig.Conn, TimeProvider.System, a => a());
        rig.Conn.Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("friends", "AI Friends", "on"));
        await home.PollAsync();
        var services = new FriendsPageServices(() => rig.Tool, rig.Launcher, rig.Env, rig.Clipboard);
        var window = new MainWindowViewModel(home, rig.Conn, pages: new PageRegistry(services));

        window.Open(home.Rows.Single());

        Assert.IsType<FriendsPageViewModel>(window.CurrentPage);
    }
}
