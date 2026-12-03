using System.IO.Pipes;
using ToolBox.Desktop.Tray;

namespace ToolBox.Desktop.Tests.Tray;

/// <summary>Layer 1: the single-instance guard, no UI. Every test gets its own pipe name and lock folder.</summary>
public sealed class SingleInstanceTests : IDisposable
{
    // Short on purpose: on macOS a named pipe is a Unix socket under $TMPDIR, and the path is capped at 104 chars.
    private readonly string _name = "ToolBoxTest." + Guid.NewGuid().ToString("N")[..8];
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "toolbox-si-" + Guid.NewGuid().ToString("N"));
    private readonly List<SingleInstance> _owned = [];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SingleInstance? Claim()
    {
        var i = SingleInstance.TryClaim(_name, _dir);
        if (i is not null) lock (_owned) _owned.Add(i);
        return i;
    }

    public void Dispose()
    {
        foreach (var i in _owned) i.Dispose();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static async Task<bool> WaitAsync(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++) await Task.Delay(50, Ct);
        return condition();
    }

    [Fact]
    public async Task Two_simultaneous_launches_exactly_one_wins_and_the_other_signals_it()
    {
        const int launches = 4;
        int activations = 0;
        var winners = new List<SingleInstance>();
        var start = new TaskCompletionSource();

        Task<bool>[] runs = Enumerable.Range(0, launches).Select(_ => Task.Run(async () =>
        {
            await start.Task;
            SingleInstance? me = Claim();
            if (me is null) return await SingleInstance.SignalAsync(_name, TimeSpan.FromSeconds(5), Ct);
            lock (winners) winners.Add(me);
            me.SetActivatedHandler(() => Interlocked.Increment(ref activations));
            return true;
        }, Ct)).ToArray();
        start.SetResult();
        bool[] results = await Task.WhenAll(runs);

        Assert.Single(winners);
        Assert.All(results, Assert.True);
        Assert.True(await WaitAsync(() => Volatile.Read(ref activations) >= 1));
    }

    [Fact]
    public async Task A_signal_sent_before_the_handler_exists_runs_when_it_is_set()
    {
        using var first = Claim();
        Assert.NotNull(first);
        Assert.True(await SingleInstance.SignalAsync(_name, TimeSpan.FromSeconds(5), Ct));
        await Task.Delay(200, Ct);

        int fired = 0;
        first!.SetActivatedHandler(() => Interlocked.Increment(ref fired));

        Assert.True(await WaitAsync(() => Volatile.Read(ref fired) == 1));
    }

    [Fact]
    public async Task A_second_claim_while_the_first_lives_is_refused()
    {
        Assert.NotNull(Claim());
        Assert.Null(Claim());
        await Task.CompletedTask;
    }

    [Fact]
    public void A_stale_lock_file_does_not_block_a_new_instance()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, _name + ".lock"), "left behind by a crashed instance");

        Assert.NotNull(Claim());
    }

    [Fact]
    public void After_the_first_instance_exits_a_new_one_can_claim()
    {
        Claim()!.Dispose();
        Assert.NotNull(Claim());
    }

    [Theory]
    [InlineData("")]
    [InlineData("Activate")]
    [InlineData("activate\n")]
    [InlineData("activateactivateactivate")]
    [InlineData("rm -rf /")]
    public async Task Junk_empty_and_oversized_messages_never_raise_activated(string payload)
    {
        using var first = Claim();
        int fired = 0;
        first!.SetActivatedHandler(() => Interlocked.Increment(ref fired));

        await SendRawAsync(System.Text.Encoding.UTF8.GetBytes(payload));
        await SendRawAsync(new byte[10_000]);
        // A real activation afterwards proves the listener survived the junk and is still live.
        Assert.True(await SingleInstance.SignalAsync(_name, TimeSpan.FromSeconds(5), Ct));

        Assert.True(await WaitAsync(() => Volatile.Read(ref fired) >= 1));
        await Task.Delay(200, Ct);
        Assert.Equal(1, Volatile.Read(ref fired));
    }

    [Fact]
    public async Task A_client_that_connects_and_says_nothing_does_not_block_the_next_one()
    {
        using var first = Claim();
        int fired = 0;
        first!.SetActivatedHandler(() => Interlocked.Increment(ref fired));

        using var silent = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        await silent.ConnectAsync(5000, Ct);
        Assert.True(await SingleInstance.SignalAsync(_name, TimeSpan.FromSeconds(8), Ct));

        Assert.True(await WaitAsync(() => Volatile.Read(ref fired) == 1));
    }

    [Fact]
    public async Task Signalling_with_nobody_listening_gives_up_at_the_deadline()
    {
        Assert.False(await SingleInstance.SignalAsync(_name, TimeSpan.FromMilliseconds(300), Ct));
    }

    private async Task SendRawAsync(byte[] bytes)
    {
        using var client = new NamedPipeClientStream(".", _name, PipeDirection.Out, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
        await client.ConnectAsync(5000, Ct);
        try { if (bytes.Length > 0) await client.WriteAsync(bytes, Ct); } catch (IOException) { }
    }
}
