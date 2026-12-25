using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ToolBox.Desktop.Connection;
using ToolBox.Desktop.Friends;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Pages;
using ToolBox.Desktop.Tests.Friends.Launch;
using ToolBox.Desktop.Tests.Home;

namespace ToolBox.Desktop.Tests.Friends;

/// <summary>Layer 4: the real window and XAML, headless, with a fake admin client, launcher and clipboard.</summary>
public class FriendsPageViewTests
{
    private static void Settle(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static async Task<(MainWindow Window, MainWindowViewModel Vm, FakeClipboard Clipboard)> ShowPage()
    {
        var conn = new FakeHostConnection();
        conn.Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("friends", "AI Friends", "on"));
        conn.Client.JsonHandler = (_, path, _) => path switch
        {
            "friends/status" => new AdminJson(200, """{"llm":"ok"}"""),
            "friends/characters" => new AdminJson(200, FriendsPageTests.CharactersJson),
            "friends/models" => new AdminJson(200, FriendsPageTests.ModelsJson),
            _ => new AdminProblem(new ProblemInfo(404, "no", "nope")),
        };
        var clipboard = new FakeClipboard();
        var services = new FriendsPageServices(() => new ChatTool(["/opt/toolbox-chat"], true, null), new FakeLauncher(),
            new FakeLaunchEnvironment { IsMacOS = false }, clipboard);
        var home = new HomeViewModel(conn, TimeProvider.System, a => a());
        var vm = new MainWindowViewModel(home, conn, pages: new PageRegistry(services));
        await home.PollAsync();
        var window = new MainWindow { DataContext = vm, Width = 760, Height = 700 };
        window.Show();
        vm.Open(home.Rows.Single());
        await Task.Delay(100); // the page loads on open; let it finish
        Settle(window);
        return (window, vm, clipboard);
    }

    private static T Find<T>(Window w, string name) where T : Control =>
        w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public async Task The_page_lists_characters_and_models_and_start_chat_shows_a_copyable_command()
    {
        var (window, vm, clipboard) = await ShowPage();
        var page = Assert.IsType<FriendsPageViewModel>(vm.CurrentPage);

        Assert.NotEmpty(window.GetVisualDescendants().OfType<FriendsPageView>());
        Assert.Equal(2, Find<ListBox>(window, "CharacterList").ItemCount);
        Assert.Equal("Ollama: ok", Find<TextBlock>(window, "LlmText").Text);
        Assert.False(Find<Button>(window, "StartChatButton").IsEnabled);

        Find<ListBox>(window, "CharacterList").SelectedIndex = 0;
        Settle(window);
        Assert.Equal("ada", page.SelectedCharacter?.Id);
        Assert.Equal("llama-3b", page.SelectedModel?.Id);
        Assert.True(Find<Button>(window, "StartChatButton").IsEnabled);

        await page.StartChatAsync();
        Settle(window);
        Assert.Equal("/opt/toolbox-chat --character ada --model llama-3b", Find<TextBox>(window, "CommandBox").Text);

        await page.CopyAsync();
        Assert.Equal(["/opt/toolbox-chat --character ada --model llama-3b"], clipboard.Texts);
        window.Close();
    }
}
