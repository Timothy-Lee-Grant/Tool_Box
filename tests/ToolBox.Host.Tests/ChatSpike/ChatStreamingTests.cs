using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace ToolBox.Host.Tests.ChatSpike;

/// <summary>
/// F-A spike (#185), test A1: <see cref="IChatClient"/> streams a reply as several updates, and cancelling the
/// consumer stops the model call. Deterministic: every update is released by the test, there are no delays and
/// no wall-clock thresholds.
/// </summary>
public sealed class ChatStreamingTests
{
    private static readonly TimeSpan Overall = TimeSpan.FromSeconds(30);

    private sealed class GatedChatClient(string[] tokens) : IChatClient
    {
        public readonly TaskCompletionSource<bool>[] Gates =
            tokens.Select(_ => new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously)).ToArray();
        public readonly TaskCompletionSource Cancelled = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource Disposed = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Produced;

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            cancellationToken.Register(() => Cancelled.TrySetResult());
            try
            {
                for (int i = 0; i < tokens.Length; i++)
                {
                    await Gates[i].Task.WaitAsync(cancellationToken);
                    Produced++;
                    yield return new ChatResponseUpdate(ChatRole.Assistant, tokens[i]);
                }
            }
            finally { Disposed.TrySetResult(); }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task A_reply_arrives_as_several_updates()
    {
        string[] words = ["Hel", "lo ", "there"];
        var client = new GatedChatClient(words);
        foreach (var g in client.Gates) g.SetResult(true);

        using var cts = new CancellationTokenSource(Overall);
        var received = new List<string>();
        await foreach (var update in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")], null, cts.Token))
            received.Add(update.Text);

        Assert.Equal(words, received);
    }

    [Fact]
    public async Task Cancelling_after_the_second_update_stops_the_model_call()
    {
        var client = new GatedChatClient(["a", "b", "c", "d"]);
        using var cts = new CancellationTokenSource(Overall);
        using var consumer = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
        client.Gates[0].SetResult(true);
        client.Gates[1].SetResult(true);

        var received = new List<string>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync([new(ChatRole.User, "hi")], null, consumer.Token))
            {
                received.Add(update.Text);
                if (received.Count == 2) consumer.Cancel(); // the user pressed stop; update 3 is never released
            }
        });

        await client.Cancelled.Task.WaitAsync(Overall);
        await client.Disposed.Task.WaitAsync(Overall);
        Assert.Equal(["a", "b"], received);
        Assert.Equal(2, client.Produced);
    }
}
