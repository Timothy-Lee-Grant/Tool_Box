using System.Net;
using Microsoft.AspNetCore.Http;
using ToolBox.Core.Admin;

namespace ToolBox.Chat.Tests;

public sealed class ChatSessionTests : IAsyncDisposable
{
    private readonly FakeFriendsHost _host = new();
    private readonly FakeConsole _console = new();
    private readonly string _tokenFile = Path.Combine(Directory.CreateTempSubdirectory("toolbox-chat-session-").FullName, "admin-token");
    private readonly List<int> _exits = [];

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        try { Directory.Delete(Path.GetDirectoryName(_tokenFile)!, true); } catch (IOException) { }
    }

    private async Task<Task<int>> StartSession(ChatOptions? options = null)
    {
        await _host.StartAsync();
        File.WriteAllText(_tokenFile, FakeFriendsHost.Token);
        var api = new FriendsApi(_host.Url, new AdminTokenStore(_tokenFile));
        var session = new ChatSession(api, _console, _exits.Add);
        return Task.Run(() => session.RunAsync(options ?? new ChatOptions("juniper", null, null, false)));
    }

    private async Task<int> Finish(Task<int> run)
    {
        _console.EndInput();
        int code = await run.WaitAsync(TimeSpan.FromSeconds(20));
        Assert.DoesNotContain(FakeFriendsHost.Token, _console.Output);
        return code;
    }

    [Fact]
    public async Task Tokens_are_shown_as_they_arrive_not_at_the_end()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "state", """{"value":"thinking"}""");
            await FakeFriendsHost.Frame(c, "token", """{"text":"Bon"}""");
            await release.Task;
            await FakeFriendsHost.Frame(c, "token", """{"text":"jour"}""");
            await FakeFriendsHost.Frame(c, "done", """{"messageId":"m9","finish":"stop","interrupted":false}""");
            await FakeFriendsHost.Frame(c, "state", """{"value":"idle"}""");
        };
        var run = await StartSession();
        _console.Type("hi");

        await _console.WaitForAsync("Juniper: Bon");
        Assert.DoesNotContain("Bonjour", _console.Output);   // the rest has not been sent yet
        release.SetResult();
        await _console.WaitForAsync("Bonjour");

        Assert.Equal(0, await Finish(run));
        Assert.Contains("Hello there", _console.Output);   // the greeting shown at creation
    }

    [Fact]
    public async Task First_ctrl_c_calls_cancel_keeps_reading_and_reports_the_saved_partial()
    {
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "token", """{"text":"part"}""");
            await _host.CancelSignal.Task;   // the stream is still open while /cancel arrives
            await FakeFriendsHost.Frame(c, "done", """{"messageId":"m9","finish":"stop","interrupted":true}""");
        };
        var run = await StartSession();
        _console.Type("hi");
        await _console.WaitForAsync("part");

        _console.CtrlC();
        await _console.WaitForAsync("stopped; the part above was saved");

        Assert.Equal(1, _host.CancelCalls);
        Assert.Empty(_exits);   // one press does not quit
        Assert.Equal(0, await Finish(run));
    }

    [Fact]
    public async Task If_cancel_fails_the_stream_is_cancelled_locally()
    {
        _host.Cancel = c => FakeFriendsHost.Problem(c, 500, "boom");
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "token", """{"text":"part"}""");
            try { await Task.Delay(Timeout.Infinite, c.RequestAborted); }
            catch (OperationCanceledException) { _host.SendAborted.TrySetResult(true); }
        };
        var run = await StartSession();
        _console.Type("hi");
        await _console.WaitForAsync("part");

        _console.CtrlC();

        Assert.True(await _host.SendAborted.Task.WaitAsync(TimeSpan.FromSeconds(15)));
        await _console.WaitForAsync("cancelled");
        _console.EndInput();
        await run.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Second_ctrl_c_quits_and_closes_the_stream()
    {
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "token", """{"text":"part"}""");
            try { await Task.Delay(Timeout.Infinite, c.RequestAborted); }
            catch (OperationCanceledException) { _host.SendAborted.TrySetResult(true); }
        };
        var run = await StartSession();
        _console.Type("hi");
        await _console.WaitForAsync("part");

        _console.CtrlC();
        _console.CtrlC();

        Assert.True(await _host.SendAborted.Task.WaitAsync(TimeSpan.FromSeconds(15)));
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal([0], _exits);
    }

    [Fact]
    public async Task Ctrl_c_at_the_prompt_quits_at_once()
    {
        var run = await StartSession();
        await _console.WaitForAsync("Type /help");

        _console.CtrlC();

        Assert.Equal([0], _exits);
        await Finish(run);
    }

    [Fact]
    public async Task A_partial_error_marks_the_shown_text_as_not_saved()
    {
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "token", """{"text":"half a sent"}""");
            await FakeFriendsHost.Frame(c, "error", """{"code":"model-error","message":"it broke","partial":true}""");
        };
        var run = await StartSession();
        _console.Type("hi");

        await _console.WaitForAsync("[not saved]");
        Assert.Contains("The model failed: it broke", _console.Output);
        Assert.Equal(0, await Finish(run));
    }

    [Fact]
    public async Task An_error_before_any_token_is_not_marked_not_saved()
    {
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "error", """{"code":"model-not-pulled","message":"Model x is not installed. Run: ollama pull x","partial":false}""");
        };
        var run = await StartSession();
        _console.Type("hi");

        await _console.WaitForAsync("ollama pull x");
        Assert.DoesNotContain("[not saved]", _console.Output);
        await Finish(run);
    }

    [Fact]
    public async Task Idle_without_done_means_cancelled_and_nothing_saved()
    {
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "state", """{"value":"thinking"}""");
            await FakeFriendsHost.Frame(c, "state", """{"value":"idle"}""");
        };
        var run = await StartSession();
        _console.Type("hi");

        await _console.WaitForAsync("nothing saved");
        await Finish(run);
    }

    [Fact]
    public async Task A_stream_that_just_ends_triggers_the_saved_check_and_a_non_zero_exit_when_not_interactive()
    {
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "token", """{"text":"lost"}""");
        };
        _host.GetConversation = c => FakeFriendsHost.Json(c, 200, FakeFriendsHost.Page(
            [FakeFriendsHost.Msg("g1", "assistant", "Hello there"), FakeFriendsHost.Msg("u1", "user", "hi"), FakeFriendsHost.Msg("a2", "assistant", "lost it", interrupted: true)]));
        var run = await StartSession();
        _console.Type("hi");

        await _console.WaitForAsync("checking whether it was saved");
        await _console.WaitForAsync("saved, marked as interrupted");
        Assert.Equal(ExitCodes.HostUnreachable, await run.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task A_dropped_reply_does_not_make_a_normal_quit_exit_non_zero_in_a_terminal()
    {
        _console.IsInputRedirected = false;
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "token", """{"text":"lost"}""");
        };
        _host.GetConversation = c => FakeFriendsHost.Json(c, 200, FakeFriendsHost.Page(
            [FakeFriendsHost.Msg("g1", "assistant", "Hello there"), FakeFriendsHost.Msg("u1", "user", "hi"), FakeFriendsHost.Msg("a2", "assistant", "lost it", interrupted: true)]));
        var run = await StartSession();
        _console.Type("hi");
        await _console.WaitForAsync("saved, marked as interrupted");

        _console.Type("/quit");

        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task A_dropped_stream_whose_reply_is_not_in_the_history_says_so()
    {
        _host.Send = async c =>
        {
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "token", """{"text":"lost"}""");
        };
        _host.GetConversation = c => FakeFriendsHost.Json(c, 200, FakeFriendsHost.Page(
            [FakeFriendsHost.Msg("g1", "assistant", "Hello there"), FakeFriendsHost.Msg("u1", "user", "hi")]));
        var run = await StartSession();
        _console.Type("hi");

        await _console.WaitForAsync("The reply is not in the history");
        await run.WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task Problems_known_before_the_stream_print_a_plain_message_and_the_session_continues()
    {
        _host.Send = c => FakeFriendsHost.Problem(c, 409, "busy");
        var run = await StartSession();
        _console.Type("hi");

        await _console.WaitForAsync("still generating a reply");
        _console.Type("/quit");
        Assert.Equal(0, await run.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    [Fact]
    public async Task Toolset_off_at_startup_is_exit_3()
    {
        _host.Status = c => FakeFriendsHost.Problem(c, 409, "toolset-off");
        var run = await StartSession();

        var ex = await Assert.ThrowsAsync<ChatExitException>(() => run.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(ExitCodes.FriendsOff, ex.Code);
        Assert.Contains("AI Friends is off", ex.Message);
    }

    [Fact]
    public async Task Ollama_unavailable_is_only_a_warning()
    {
        _host.Status = c => FakeFriendsHost.Json(c, 200, """{"llm":"unavailable: cannot connect"}""");
        var run = await StartSession();

        await _console.WaitForAsync("friends.llm: unavailable: cannot connect");
        await _console.WaitForAsync("New conversation with Juniper");
        await Finish(run);
    }

    [Fact]
    public async Task No_arguments_and_no_terminal_is_exit_4()
    {
        var run = await StartSession(new ChatOptions(null, null, null, false));
        var ex = await Assert.ThrowsAsync<ChatExitException>(() => run.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Equal(ExitCodes.InvalidArguments, ex.Code);
        Assert.Contains("--character", ex.Message);
    }

    [Fact]
    public async Task Resume_shows_history_and_history_command_pages_back_by_the_oldest_id()
    {
        _host.GetConversation = c => c.Request.Query.ContainsKey("before")
            ? FakeFriendsHost.Json(c, 200, """{"messages":[""" + FakeFriendsHost.Msg("o1", "user", "ancient one") + """],"hasMore":false}""")
            : FakeFriendsHost.Json(c, 200, FakeFriendsHost.Page(
                [FakeFriendsHost.Msg("n1", "user", "newer"), FakeFriendsHost.Msg("n2", "assistant", "cut short", interrupted: true), FakeFriendsHost.Msg("n3", "system-note", "a note")], hasMore: true));
        var run = await StartSession(new ChatOptions(null, null, "c1", false));

        await _console.WaitForAsync("type /history to load more");
        Assert.Contains("You: newer", _console.Output);
        Assert.Contains("Juniper: cut short (interrupted)", _console.Output);
        Assert.Contains("[a note]", _console.Output);

        _console.Type("/history");
        await _console.WaitForAsync("ancient one");
        Assert.Contains(_host.Requests, r => r.Contains("before=n1") && r.Contains("limit=20"));
        _console.Type("/history");
        await _console.WaitForAsync("No earlier messages");
        await Finish(run);
    }

    [Fact]
    public async Task Conversation_with_model_patches_the_model_and_says_so()
    {
        var run = await StartSession(new ChatOptions(null, "m", "c1", false));
        await _console.WaitForAsync("Switched this conversation to model profile 'm'");
        Assert.Contains("PATCH /api/v1/friends/conversations/c1", _host.Requests);
        await Finish(run);
    }

    [Fact]
    public async Task A_message_starting_with_two_slashes_is_sent_with_one()
    {
        string? sent = null;
        _host.Send = async c =>
        {
            using var reader = new StreamReader(c.Request.Body);
            sent = await reader.ReadToEndAsync();
            await FakeFriendsHost.StartSse(c);
            await FakeFriendsHost.Frame(c, "done", """{"messageId":"m1","finish":"stop","interrupted":false}""");
        };
        var run = await StartSession();
        _console.Type("//etc is a folder");

        await Task.Run(async () => { while (sent is null) await Task.Delay(10); }).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Contains("\"/etc is a folder\"", sent);
        await Finish(run);
    }

    [Fact]
    public async Task A_rotated_token_is_re_read_once_after_a_401()
    {
        await _host.StartAsync();
        File.WriteAllText(_tokenFile, "stale");
        using var api = new FriendsApi(_host.Url, new AdminTokenStore(_tokenFile));
        File.WriteAllText(_tokenFile, FakeFriendsHost.Token);   // rotated after the client read it

        Assert.Equal("ok", await api.GetLlmStatusAsync());
    }

    [Fact]
    public async Task A_token_that_stays_wrong_is_unauthorized()
    {
        await _host.StartAsync();
        File.WriteAllText(_tokenFile, "wrong");
        using var api = new FriendsApi(_host.Url, new AdminTokenStore(_tokenFile));

        var ex = await Assert.ThrowsAsync<ApiException>(() => api.GetLlmStatusAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (HttpStatusCode)ex.Status);
        Assert.Equal(FriendsApi.Unauthorized, ex.Code);
        Assert.DoesNotContain("wrong", ex.Message);
    }
}
