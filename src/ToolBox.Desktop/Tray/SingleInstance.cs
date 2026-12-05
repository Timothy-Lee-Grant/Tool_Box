using System.IO.Pipes;
using System.Text;

namespace ToolBox.Desktop.Tray;

/// <summary>
/// One GUI per user (ADR-030). The first launch takes an exclusive lock file and listens on a named pipe; a later
/// launch fails to get the lock, sends the fixed message <c>activate</c> and exits.
/// <para>
/// Security shape: the pipe is <see cref="PipeOptions.CurrentUserOnly"/> on every OS, it accepts exactly the 8 bytes
/// <c>activate</c> and nothing else, reads are capped and time-limited, and a message only ever raises
/// <see cref="Activated"/>. Message content is never parsed or acted on.
/// </para>
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string Message = "activate";
    private const int MaxRead = 16; // the cap: anything longer than the fixed message is junk
    private static readonly byte[] Expected = Encoding.ASCII.GetBytes(Message);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(2);

    private readonly FileStream _lock;
    private readonly string _pipeName;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private NamedPipeServerStream? _next;
    private Action? _handler;
    private bool _pending;
    private int _disposed;
    private Task _loop = Task.CompletedTask;

    private SingleInstance(FileStream lockFile, string pipeName)
    {
        _lock = lockFile;
        _pipeName = pipeName;
    }

    /// <summary>Per-user name, so two logged-in users never collide.</summary>
    public static string DefaultName() => "ToolBox.Desktop." + Sanitize(Environment.UserName);

    public static string DefaultLockDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolBox");

    /// <summary>
    /// Try to become the one instance. Null means another instance holds the lock (or it just won a race with us).
    /// The listener is created before this returns, so a signal sent right after is never refused.
    /// </summary>
    public static SingleInstance? TryClaim(string name, string lockDir)
    {
        Directory.CreateDirectory(lockDir);
        FileStream file;
        try
        {
            // FileShare.None is the atomic claim: exactly one process gets it, and the OS releases it if we crash,
            // so a stale lock file never blocks a new instance.
            file = new FileStream(Path.Combine(lockDir, Sanitize(name) + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }

        var instance = new SingleInstance(file, Sanitize(name));
        try
        {
            instance._next = instance.CreateServer();
        }
        catch
        {
            instance.Dispose();
            throw;
        }
        instance._loop = Task.Run(instance.ListenAsync);
        return instance;
    }

    /// <summary>Tell the running instance to come to the front. False if it could not be reached in time.</summary>
    public static async Task<bool> SignalAsync(string name, TimeSpan timeout, CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        while (!cts.IsCancellationRequested)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", Sanitize(name), PipeDirection.Out, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                await client.ConnectAsync(250, cts.Token);
                await client.WriteAsync(Expected, cts.Token);
                await client.FlushAsync(cts.Token);
                return true;
            }
            catch (Exception ex) when (ex is TimeoutException or IOException)
            {
                // The server is between two pipe instances (or still starting). Try again until the deadline.
                try { await Task.Delay(50, cts.Token); } catch (OperationCanceledException) { }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        return false;
    }

    /// <summary>
    /// Set what happens on a valid <c>activate</c>. An activation that arrived before a handler existed (the second
    /// launch can win the race against our own window) runs as soon as the handler is set. It may run on any thread.
    /// </summary>
    public void SetActivatedHandler(Action handler)
    {
        bool fire;
        lock (_gate)
        {
            _handler = handler;
            fire = _pending;
            _pending = false;
        }
        if (fire) handler();
    }

    private NamedPipeServerStream CreateServer() =>
        new(_pipeName, PipeDirection.In, 2, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);

    private async Task ListenAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            NamedPipeServerStream? server = _next;
            _next = null;
            try
            {
                server ??= CreateServer();
                await server.WaitForConnectionAsync(_stop.Token);
                // Re-arm before handling, so a listener always exists. If the only listener were closed while a
                // client was already queued behind it, that client's message would be dropped silently.
                _next = CreateServer();
                using var read = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                read.CancelAfter(ReadTimeout);
                if (await IsActivateAsync(server, read.Token)) Raise();
            }
            catch (OperationCanceledException) { }
            catch (IOException) { await SafeDelay(); }
            finally
            {
                server?.Dispose();
            }
        }
    }

    private static async Task<bool> IsActivateAsync(Stream s, CancellationToken ct)
    {
        var buf = new byte[MaxRead];
        int total = 0;
        while (total < MaxRead)
        {
            int n = await s.ReadAsync(buf.AsMemory(total), ct);
            if (n == 0) break; // EOF: the sender is done
            total += n;
        }
        return total == Expected.Length && buf.AsSpan(0, total).SequenceEqual(Expected);
    }

    private void Raise()
    {
        Action? handler;
        lock (_gate)
        {
            handler = _handler;
            if (handler is null) _pending = true;
        }
        handler?.Invoke();
    }

    private async Task SafeDelay()
    {
        try { await Task.Delay(50, _stop.Token); } catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        _stop.Cancel();
        try { _loop.Wait(TimeSpan.FromSeconds(1)); } catch (AggregateException) { }
        _next?.Dispose();
        _lock.Dispose();
        _stop.Dispose();
    }

    private static string Sanitize(string s) =>
        new(s.Select(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray());
}
