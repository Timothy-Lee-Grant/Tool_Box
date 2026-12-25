using ToolBox.Desktop.Friends.Launch;

namespace ToolBox.Desktop.Tests.Friends.Launch;

public class FriendsIdsTests
{
    [Theory]
    [InlineData("a", true)]
    [InlineData("ada-2", true)]
    [InlineData("0", true)]
    [InlineData("", false)]
    [InlineData(null, false)]
    [InlineData("Ada", false)]
    [InlineData("a_b", false)]
    [InlineData("a b", false)]
    [InlineData("a/b", false)]
    [InlineData("..", false)]
    [InlineData("a;b", false)]
    [InlineData("a'b", false)]
    [InlineData("é", false)]
    [InlineData("a\n", false)]
    public void Rule(string? id, bool valid) => Assert.Equal(valid, FriendsIds.IsValid(id));

    [Fact]
    public void Length_limit_is_64()
    {
        Assert.True(FriendsIds.IsValid(new string('a', 64)));
        Assert.False(FriendsIds.IsValid(new string('a', 65)));
    }
}

public class DotnetHostFinderTests
{
    [Fact]
    public void Process_that_is_the_muxer_wins()
    {
        var env = new FakeLaunchEnvironment { ProcessPath = "/usr/share/dotnet/dotnet" };
        env.Files.Add("/usr/share/dotnet/dotnet");
        env.Env["DOTNET_ROOT"] = "/other";
        env.Files.Add("/other/dotnet");
        Assert.Equal("/usr/share/dotnet/dotnet", FakeLaunchEnvironment.Norm(DotnetHostFinder.Find(env)!));
    }

    [Fact]
    public void An_apphost_process_is_not_the_muxer_so_DOTNET_ROOT_is_next()
    {
        var env = new FakeLaunchEnvironment { ProcessPath = "/Applications/ToolBox/ToolBox.Desktop" };
        env.Files.Add("/Applications/ToolBox/ToolBox.Desktop");
        env.Env["DOTNET_ROOT"] = "/opt/dotnet";
        env.Files.Add("/opt/dotnet/dotnet");
        Assert.Equal("/opt/dotnet/dotnet", FakeLaunchEnvironment.Norm(DotnetHostFinder.Find(env)!));
    }

    [Fact]
    public void DOTNET_ROOT_without_the_file_is_skipped_for_the_runtime_directory()
    {
        var env = new FakeLaunchEnvironment { ProcessPath = "/x/App", RuntimeDirectory = "/usr/local/share/dotnet/shared/Microsoft.NETCore.App/10.0.1/" };
        env.Env["DOTNET_ROOT"] = "/opt/missing";
        env.Files.Add("/usr/local/share/dotnet/dotnet");
        Assert.Equal("/usr/local/share/dotnet/dotnet", FakeLaunchEnvironment.Norm(DotnetHostFinder.Find(env)!));
    }

    [Fact]
    public void Runtime_directory_branch_works_with_no_env_and_no_trailing_slash()
    {
        var env = new FakeLaunchEnvironment { RuntimeDirectory = "/r/shared/Microsoft.NETCore.App/10.0.1" };
        env.Files.Add("/r/dotnet");
        Assert.Equal("/r/dotnet", FakeLaunchEnvironment.Norm(DotnetHostFinder.Find(env)!));
    }

    [Fact]
    public void A_relative_DOTNET_ROOT_is_ignored()
    {
        var env = new FakeLaunchEnvironment();
        env.Env["DOTNET_ROOT"] = "rel";
        env.Files.Add("rel/dotnet");
        Assert.Null(DotnetHostFinder.Find(env));
    }

    [Fact]
    public void All_three_failing_gives_null_never_a_bare_dotnet()
    {
        Assert.Null(DotnetHostFinder.Find(new FakeLaunchEnvironment { ProcessPath = "/x/App" }));
    }

    [Fact]
    public void Windows_looks_for_dotnet_exe()
    {
        var env = new FakeLaunchEnvironment { IsWindows = true, RuntimeDirectory = "/r/shared/Microsoft.NETCore.App/10.0.1/" };
        env.Files.Add("/r/dotnet.exe");
        Assert.Equal("/r/dotnet.exe", FakeLaunchEnvironment.Norm(DotnetHostFinder.Find(env)!));
    }
}

public class ChatToolResolverTests
{
    private static FakeLaunchEnvironment EnvWithDotnet()
    {
        var env = new FakeLaunchEnvironment();
        env.Env["DOTNET_ROOT"] = "/opt/dotnet";
        env.Files.Add("/opt/dotnet/dotnet");
        return env;
    }

    [Fact]
    public void Env_var_wins_over_everything()
    {
        var env = EnvWithDotnet();
        env.Env[ChatToolResolver.EnvVar] = "/custom/toolbox-chat";
        env.Files.Add("/custom/toolbox-chat");
        env.Files.Add("/Applications/ToolBox/toolbox-chat");

        ChatTool tool = ChatToolResolver.Resolve(env);
        Assert.True(tool.Resolved);
        Assert.Equal(["/custom/toolbox-chat"], tool.Argv);
    }

    [Fact]
    public void Env_var_to_a_dll_runs_through_the_dotnet_host()
    {
        var env = EnvWithDotnet();
        env.Env[ChatToolResolver.EnvVar] = "/custom/toolbox-chat.dll";
        env.Files.Add("/custom/toolbox-chat.dll");
        Assert.Equal(["/opt/dotnet/dotnet", "/custom/toolbox-chat.dll"], FakeLaunchEnvironment.Norm(ChatToolResolver.Resolve(env).Argv));
    }

    [Fact]
    public void Env_var_set_to_a_missing_file_is_reported_and_does_not_fall_through()
    {
        var env = EnvWithDotnet();
        env.Env[ChatToolResolver.EnvVar] = "/missing";
        env.Files.Add("/Applications/ToolBox/toolbox-chat");

        ChatTool tool = ChatToolResolver.Resolve(env);
        Assert.False(tool.Resolved);
        Assert.Contains(ChatToolResolver.EnvVar, tool.Note);
        Assert.Equal("dotnet", tool.Argv[0]);
    }

    [Fact]
    public void Relative_env_path_is_refused()
    {
        var env = EnvWithDotnet();
        env.Env[ChatToolResolver.EnvVar] = "toolbox-chat";
        env.Files.Add("toolbox-chat");
        Assert.False(ChatToolResolver.Resolve(env).Resolved);
    }

    [Fact]
    public void Next_to_the_app_is_used_when_no_env_var()
    {
        var env = EnvWithDotnet();
        env.Files.Add("/Applications/ToolBox/toolbox-chat");
        Assert.Equal(["/Applications/ToolBox/toolbox-chat"], ChatToolResolver.Resolve(env).Argv);
    }

    [Fact]
    public void Next_to_the_app_dll_needs_dotnet()
    {
        var env = EnvWithDotnet();
        env.Files.Add("/Applications/ToolBox/toolbox-chat.dll");
        Assert.Equal(["/opt/dotnet/dotnet", "/Applications/ToolBox/toolbox-chat.dll"], FakeLaunchEnvironment.Norm(ChatToolResolver.Resolve(env).Argv));
    }

    [Fact]
    public void Checkout_walk_up_uses_an_absolute_project_path()
    {
        var env = EnvWithDotnet();
        env.AppBaseDirectory = "/home/me/Tool_Box/src/ToolBox.Desktop/bin/Debug/net10.0/";
        env.Files.Add("/home/me/Tool_Box/ToolBox.slnx");
        env.Files.Add("/home/me/Tool_Box/src/ToolBox.Chat/ToolBox.Chat.csproj");

        ChatTool tool = ChatToolResolver.Resolve(env);
        Assert.True(tool.Resolved);
        Assert.Equal(["/opt/dotnet/dotnet", "run", "--project", "/home/me/Tool_Box/src/ToolBox.Chat", "--"], FakeLaunchEnvironment.Norm(tool.Argv));
    }

    [Fact]
    public void A_slnx_without_the_chat_project_is_an_unrelated_repo()
    {
        var env = EnvWithDotnet();
        env.AppBaseDirectory = "/home/me/other/app/";
        env.Files.Add("/home/me/other/ToolBox.slnx");
        ChatTool tool = ChatToolResolver.Resolve(env);
        Assert.False(tool.Resolved);
        Assert.Equal(["dotnet", "run", "--project", "src/ToolBox.Chat", "--"], tool.Argv);
    }

    [Fact]
    public void Checkout_without_a_dotnet_host_is_not_launchable()
    {
        var env = new FakeLaunchEnvironment { AppBaseDirectory = "/c/src/ToolBox.Desktop/bin/" };
        env.Files.Add("/c/ToolBox.slnx");
        env.Files.Add("/c/src/ToolBox.Chat/ToolBox.Chat.csproj");
        ChatTool tool = ChatToolResolver.Resolve(env);
        Assert.False(tool.Resolved);
        Assert.Equal("dotnet", tool.Argv[0]);
        Assert.Contains("dotnet host", tool.Note);
    }

    [Fact]
    public void Nothing_found_shows_the_documented_command_with_a_note()
    {
        ChatTool tool = ChatToolResolver.Resolve(EnvWithDotnet());
        Assert.False(tool.Resolved);
        Assert.Contains("wasn't found", tool.Note);
        Assert.Contains("repository root", tool.Note);
    }
}

public class ChatCommandTests
{
    private static ChatTool Tool(params string[] argv) => new(argv, true, null);

    [Theory]
    [InlineData("Ada", "m")]
    [InlineData("a b", "m")]
    [InlineData("a;rm -rf ~", "m")]
    [InlineData("a", "$(id)")]
    [InlineData("a", "m'x")]
    [InlineData("a", "")]
    [InlineData(null, "m")]
    [InlineData("a", null)]
    public void Invalid_ids_never_build(string? c, string? m) =>
        Assert.Throws<ArgumentException>(() => ChatCommand.Build(Tool("/x/toolbox-chat"), c, m));

    [Fact]
    public void Argv_is_a_list_with_ids_as_single_elements()
    {
        var cmd = ChatCommand.Build(Tool("/x/toolbox-chat"), "ada", "llama-3");
        Assert.Equal(["/x/toolbox-chat", "--character", "ada", "--model", "llama-3"], cmd.Argv);
    }

    [Fact]
    public void Plain_paths_are_not_quoted()
    {
        var cmd = ChatCommand.Build(Tool("/x/toolbox-chat"), "ada", "m1");
        Assert.Equal("/x/toolbox-chat --character ada --model m1", cmd.Render(ShellKind.Posix));
    }

    [Theory]
    [InlineData("/Users/o'brien/Tool Box/x", @"'/Users/o'\''brien/Tool Box/x'")]
    [InlineData("/a b/$HOME/`id`/$(x)", "'/a b/$HOME/`id`/$(x)'")]
    [InlineData("/a\nb", "'/a\nb'")]
    [InlineData("/a\"b\\c", "'/a\"b\\c'")]
    [InlineData("/a;b&c|d>e", "'/a;b&c|d>e'")]
    public void Posix_quoting(string path, string expected) => Assert.Equal(expected, ChatCommand.Quote(path, ShellKind.Posix));

    [Theory]
    [InlineData(@"C:\Program Files\ToolBox\toolbox-chat.exe", @"'C:\Program Files\ToolBox\toolbox-chat.exe'")]
    [InlineData("C:\\it's", "'C:\\it''s'")]
    [InlineData("C:\\a\u2019b", "'C:\\a\u2019\u2019b'")]
    [InlineData("C:\\a$b`c", "'C:\\a$b`c'")]
    public void PowerShell_quoting(string path, string expected) => Assert.Equal(expected, ChatCommand.Quote(path, ShellKind.PowerShell));

    [Fact]
    public void PowerShell_uses_the_call_operator_for_a_quoted_program()
    {
        var cmd = ChatCommand.Build(Tool(@"C:\Program Files\ToolBox\toolbox-chat.exe"), "ada", "m1");
        Assert.Equal(@"& 'C:\Program Files\ToolBox\toolbox-chat.exe' --character ada --model m1", cmd.Render(ShellKind.PowerShell));
    }

    [Fact]
    public void A_NUL_in_a_path_is_refused() =>
        Assert.Throws<ArgumentException>(() => ChatCommand.Build(Tool("/x\0y"), "ada", "m1"));

    [Fact]
    public void Dev_command_renders_the_documented_form()
    {
        var cmd = ChatCommand.Build(new ChatTool(["dotnet", "run", "--project", "src/ToolBox.Chat", "--"], false, null), "ada", "m1");
        Assert.Equal("dotnet run --project src/ToolBox.Chat -- --character ada --model m1", cmd.Render(ShellKind.Posix));
    }
}
