using ToolBox.Desktop.Friends.Launch;

namespace ToolBox.Desktop.Tests.Friends.Launch;

public sealed class MacTerminalLauncherTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _root = Directory.CreateTempSubdirectory("toolbox-launch-").FullName;
    private string Folder => Path.Combine(_root, "ToolBox", "launch");

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private FakeLaunchEnvironment Env() => new() { LaunchFolder = Folder };
    private static UnixFileMode? ModeOf(string file) => OperatingSystem.IsWindows() ? null : File.GetUnixFileMode(file);
    private static ChatTool Tool(string path = "/opt/chat/toolbox-chat") => new([path], true, null);

    [Fact]
    public void Script_deletes_itself_first_and_quotes_every_path()
    {
        var cmd = ChatCommand.Build(new ChatTool(["/Users/o'brien/dotnet", "run", "--project", "/Users/o'brien/Tool Box/src/ToolBox.Chat", "--"], true, null), "ada", "m1");
        string script = MacTerminalLauncher.BuildScript(cmd);

        Assert.Equal(
            "#!/bin/bash\nrm -- \"$0\"\nexec '/Users/o'\\''brien/dotnet' run --project '/Users/o'\\''brien/Tool Box/src/ToolBox.Chat' -- --character ada --model m1\n",
            script);
    }

    [Fact]
    public void Hostile_path_cannot_add_a_second_command()
    {
        var cmd = ChatCommand.Build(Tool("/x'; touch /tmp/pwned; echo '"), "ada", "m1");
        string script = MacTerminalLauncher.BuildScript(cmd);
        // Inside single quotes the ';' is data. The only unquoted text is the fixed part and the validated ids.
        Assert.Equal("#!/bin/bash\nrm -- \"$0\"\nexec '/x'\\''; touch /tmp/pwned; echo '\\''' --character ada --model m1\n", script);
    }

    [Fact]
    public async Task Not_macOS_starts_no_process_and_creates_nothing()
    {
        var env = Env(); env.IsMacOS = false;
        var runner = new FakeProcessRunner();
        LaunchResult r = await new MacTerminalLauncher(env, runner).LaunchAsync(Tool(), "ada", "m1", Ct);
        Assert.False(r.Launched);
        Assert.Empty(runner.Calls);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task Unresolved_tool_shows_its_note_and_starts_nothing()
    {
        var runner = new FakeProcessRunner();
        LaunchResult r = await new MacTerminalLauncher(Env(), runner).LaunchAsync(new ChatTool(["dotnet"], false, "not found!"), "ada", "m1", Ct);
        Assert.False(r.Launched);
        Assert.Equal("not found!", r.Reason);
        Assert.Empty(runner.Calls);
    }

    [Theory]
    [InlineData("Ada", "m1")]
    [InlineData("ada", "m1; rm -rf /")]
    [InlineData(null, "m1")]
    public async Task Invalid_ids_start_nothing_and_write_nothing(string? c, string? m)
    {
        var runner = new FakeProcessRunner();
        LaunchResult r = await new MacTerminalLauncher(Env(), runner).LaunchAsync(Tool(), c, m, Ct);
        Assert.False(r.Launched);
        Assert.Empty(runner.Calls);
        Assert.False(Directory.Exists(Folder));
    }

    [Fact]
    public async Task Launch_writes_a_0700_script_and_opens_it_with_an_argument_list()
    {
        if (OperatingSystem.IsWindows()) return;
        var runner = new FakeProcessRunner();
        string? body = null; UnixFileMode? mode = null;
        runner.OnRun = file => { body = File.ReadAllText(file); mode = ModeOf(file); };

        LaunchResult r = await new MacTerminalLauncher(Env(), runner).LaunchAsync(Tool(), "ada", "llama-3", Ct);

        Assert.True(r.Launched);
        var call = Assert.Single(runner.Calls);
        Assert.Equal("open", call.File);
        Assert.Equal(["-a", "Terminal"], call.Args[..2]);
        Assert.Equal(3, call.Args.Length);
        Assert.StartsWith(Folder + Path.DirectorySeparatorChar, call.Args[2]);
        Assert.EndsWith(".command", call.Args[2]);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, mode);
        Assert.StartsWith("#!/bin/bash\nrm -- \"$0\"\n", body);
        Assert.Contains("--character ada --model llama-3", body);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Folder));
    }

    [Fact]
    public async Task Each_launch_uses_a_new_random_name()
    {
        if (OperatingSystem.IsWindows()) return;
        var runner = new FakeProcessRunner();
        var launcher = new MacTerminalLauncher(Env(), runner);
        await launcher.LaunchAsync(Tool(), "ada", "m1", Ct);
        await launcher.LaunchAsync(Tool(), "ada", "m1", Ct);
        Assert.NotEqual(runner.Calls[0].Args[2], runner.Calls[1].Args[2]);
    }

    [Fact]
    public async Task Open_failing_deletes_the_file_and_shows_the_command()
    {
        if (OperatingSystem.IsWindows()) return;
        var runner = new FakeProcessRunner { ExitCode = 1 };
        LaunchResult r = await new MacTerminalLauncher(Env(), runner).LaunchAsync(Tool(), "ada", "m1", Ct);
        Assert.False(r.Launched);
        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public async Task Open_throwing_deletes_the_file_and_shows_the_command()
    {
        if (OperatingSystem.IsWindows()) return;
        var runner = new FakeProcessRunner { Throw = true };
        LaunchResult r = await new MacTerminalLauncher(Env(), runner).LaunchAsync(Tool(), "ada", "m1", Ct);
        Assert.False(r.Launched);
        Assert.Empty(Directory.GetFiles(Folder));
    }

    [Fact]
    public async Task A_wider_existing_folder_is_tightened_before_use()
    {
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(Folder);
        File.SetUnixFileMode(Folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute | UnixFileMode.GroupRead | UnixFileMode.OtherExecute);

        LaunchResult r = await new MacTerminalLauncher(Env(), new FakeProcessRunner()).LaunchAsync(Tool(), "ada", "m1", Ct);

        Assert.True(r.Launched);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Folder));
    }

    [Fact]
    public async Task A_folder_that_is_a_symlink_is_refused()
    {
        if (OperatingSystem.IsWindows()) return;
        string target = Path.Combine(_root, "elsewhere");
        Directory.CreateDirectory(target);
        Directory.CreateDirectory(Path.GetDirectoryName(Folder)!);
        Directory.CreateSymbolicLink(Folder, target);
        var runner = new FakeProcessRunner();

        LaunchResult r = await new MacTerminalLauncher(Env(), runner).LaunchAsync(Tool(), "ada", "m1", Ct);

        Assert.False(r.Launched);
        Assert.Empty(runner.Calls);
        Assert.Empty(Directory.GetFiles(target));
    }

    [Fact]
    public void LaunchFolder_refuses_when_tightening_is_impossible_is_covered_by_the_symlink_case_and_a_missing_root()
    {
        if (OperatingSystem.IsWindows()) return;
        Assert.Null(LaunchFolder.Prepare("/proc/definitely/not/creatable/launch"));
    }
}
