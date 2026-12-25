using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ToolBox.Desktop.Friends;
using ToolBox.Desktop.Friends.Launch;
using ToolBox.Desktop.Home;
using ToolBox.Desktop.Pages;
using ToolBox.Desktop.Tests.Friends.Launch;
using ToolBox.Desktop.Tests.Home;

namespace ToolBox.Desktop.Tests.Friends;

/// <summary>Layer 4: the editor panels in the real window and XAML, headless, saving through a fake admin client.</summary>
public class FriendsEditorViewTests
{
    private static void Settle(Window w) { Dispatcher.UIThread.RunJobs(); w.UpdateLayout(); }

    private static T Find<T>(Window w, string name) where T : Control =>
        w.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    [AvaloniaFact]
    public async Task The_editor_panel_opens_and_a_save_goes_through_the_client()
    {
        var host = new FakeFriendsHost();
        var conn = new FakeHostConnection();
        conn.Client.Status = FakeAdminClient.Ok(FakeAdminClient.Row("friends", "AI Friends", "on"));
        conn.Client.JsonHandler = host.Handle;
        var services = new FriendsPageServices(() => new ChatTool(["/opt/toolbox-chat"], true, null), new FakeLauncher(),
            new FakeLaunchEnvironment { IsMacOS = false }, new FakeClipboard(), new FakePicker());
        var home = new HomeViewModel(conn, TimeProvider.System, a => a());
        var vm = new MainWindowViewModel(home, conn, pages: new PageRegistry(services));
        await home.PollAsync();
        var window = new MainWindow { DataContext = vm, Width = 760, Height = 900 };
        window.Show();
        vm.Open(home.Rows.Single());
        await Task.Delay(100);
        Settle(window);
        var page = Assert.IsType<FriendsPageViewModel>(vm.CurrentPage);

        Assert.False(Find<Border>(window, "CharacterEditorPanel").IsVisible);
        Assert.True(Find<Button>(window, "NewCharacterButton").IsEffectivelyEnabled);
        Assert.False(Find<Button>(window, "EditCharacterButton").IsEffectivelyEnabled); // nothing selected

        page.NewCharacterCommand.Execute(null);
        Settle(window);
        Assert.True(Find<Border>(window, "CharacterEditorPanel").IsVisible);

        Find<TextBox>(window, "EditorName").Text = "Grace";
        Settle(window);
        Assert.Equal("Grace", page.CharacterEditor.Name); // the form is bound two-way
        await page.CharacterEditor.SaveAsync(TestContext.Current.CancellationToken);
        Settle(window);

        Assert.True(host.Characters.ContainsKey("grace"));
        Assert.Equal("Saved grace.", Find<TextBlock>(window, "EditorMessageText").Text);
        Assert.Equal(3, Find<ListBox>(window, "CharacterList").ItemCount);

        page.SelectedModel = page.Models.Single();
        page.EditModelCommand.Execute(null);
        Settle(window);
        Assert.True(Find<Border>(window, "ModelEditorPanel").IsVisible);
        Assert.False(Find<TextBox>(window, "ModelIdBox").IsEnabled);
        window.Close();
    }
}
