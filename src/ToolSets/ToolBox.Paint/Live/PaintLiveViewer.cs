using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using ToolBox.Core.Health;
using ToolBox.Core.Ports;

namespace ToolBox.Paint.Live;

/// <summary>
/// The Paint live viewer (#168, ADR-041): a small web server that serves ONE page and pushes the painting to browsers
/// over a WebSocket. Same shape as the Voxel viewer (ADR-010/016): a plain class driven by <see cref="PaintLifecycle"/>
/// (Start binds, Stop releases, Stop never touches the canvas), loopback by default, and a taken port degrades
/// visibly (<c>components.paintViewer</c>) instead of failing the toolset.
///
/// SECURITY: this is a network listener, so it lives under Live/, which CODEOWNERS names. It answers only GET on a fixed
/// route table (no file system), refuses a Host header that is not this machine or the bound address (DNS rebinding),
/// refuses a browser Origin that is not this page's own origin (cross-site pages), caps the number of clients, and
/// sends a strict Content-Security-Policy.
///
/// BACK-PRESSURE: <see cref="PaintCanvas.Changed"/> only sets a flag and writes one signal; one loop does the diffing and
/// fills each client's BOUNDED queue. A client that cannot keep up is dropped and its page reconnects for a fresh snapshot.
/// </summary>
public sealed class PaintLiveViewer(
    PaintCanvas canvas,
    PaintLimits limits,
    IConfiguration configuration,
    ComponentStatusRegistry status,
    ILogger<PaintLiveViewer> logger)
{
    public const string PortKey = "Ports:PaintViewer:Port";
    public const string AddressKey = "Ports:PaintViewer:Address";
    /// <summary>The name this component reports under in <c>/health</c> and the admin status.</summary>
    public const string ComponentName = "paintViewer";

    public const int MaxClients = 8;
    public const int ClientQueueCapacity = 32;
    public static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);

    private static readonly Dictionary<string, (string Resource, string ContentType)> Pages = new(StringComparer.Ordinal)
    {
        ["/"] = ("PaintViewer.index.html", "text/html; charset=utf-8"),
        ["/app.js"] = ("PaintViewer.app.js", "text/javascript; charset=utf-8"),
        ["/draw.mjs"] = ("PaintViewer.draw.mjs", "text/javascript; charset=utf-8"),
        ["/replay.mjs"] = ("PaintViewer.replay.mjs", "text/javascript; charset=utf-8"),
    };

    private const string ContentSecurityPolicy =
        "default-src 'self'; connect-src 'self' ws://localhost:* ws://127.0.0.1:* ws://[::1]:*; " +
        "style-src 'self' 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    // One item per client queue. Items reference the immutable snapshot; the client's writer expands them into chunks.
    private abstract record Item;
    private sealed record FullItem(PaintSnapshot Snapshot) : Item;
    private sealed record DeltaItem(PaintSnapshot Snapshot, int FromIndex) : Item;

    private sealed class Client(WebSocket socket)
    {
        public WebSocket Socket { get; } = socket;
        public Channel<Item> Queue { get; } = Channel.CreateBounded<Item>(new BoundedChannelOptions(ClientQueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = true,
        });
        public CancellationTokenSource Cts { get; } = new();
        public int Dropped;
    }

    private readonly Lock _lock = new();
    private readonly List<Client> _clients = [];
    private int _changePending;
    private Channel<Client?>? _signals;
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private IPAddress? _address;

    /// <summary>How many browsers are connected right now.</summary>
    public int ClientCount { get { lock (_lock) return _clients.Count; } }

    /// <summary>The port actually bound, or null when stopped or when the bind failed (see the component status).</summary>
    public int? Port { get; private set; }

    /// <summary>Where a human opens the viewer, or null while it is not running. A wildcard bind is shown as 127.0.0.1.</summary>
    public string? Url
    {
        get
        {
            if (Port is not int port || _address is not { } a) return null;
            IPAddress shown = a.Equals(IPAddress.Any) ? IPAddress.Loopback : a.Equals(IPAddress.IPv6Any) ? IPAddress.IPv6Loopback : a;
            string host = shown.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{shown}]" : shown.ToString();
            return $"http://{host}:{port}/";
        }
    }

    /// <summary>
    /// Binds the port and starts serving. Never throws: every failure degrades visibly (one clear warning line naming the
    /// port, <c>components.paintViewer</c> = unavailable) and the Paint tools keep working. A second call while running does nothing.
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_loop is not null) return Task.CompletedTask;
        HttpListener? listener;
        try { listener = StartListener(); }
        catch (Exception ex) { listener = Degrade($"unavailable: {ex.GetType().Name}", ex.Message); }
        if (listener is null) return Task.CompletedTask;

        _signals = Channel.CreateUnbounded<Client?>(new UnboundedChannelOptions { SingleReader = true });
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var signals = _signals;
        int boundPort = Port!.Value;
        _loop = Task.Run(() => RunAsync(listener, signals, boundPort, token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>Stops serving, drops the clients and releases the port. Safe when never started. Leaves the canvas untouched.</summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        var cts = _cts;
        var loop = _loop;
        _cts = null; _loop = null; Port = null;
        if (cts is not null)
        {
            try
            {
                await cts.CancelAsync();
                await (loop ?? Task.CompletedTask).WaitAsync(cancellationToken);
            }
            finally { cts.Dispose(); }
        }
        status.Remove(ComponentName);
    }

    private HttpListener? StartListener()
    {
        // The setting wins over the port table (ADR-041); the address only comes from configuration.
        int? fromSetting = limits.Current.ViewerPort;
        string source = fromSetting is null ? PortKey : "Paint setting viewerPort";
        if ((fromSetting is null && !int.TryParse(configuration[PortKey], out _)) ||
            !IPAddress.TryParse(configuration[AddressKey], out var address))
            return Degrade($"unavailable: {PortKey}/{AddressKey} not configured", $"{PortKey} or {AddressKey} is missing or invalid");
        int port = fromSetting ?? int.Parse(configuration[PortKey]!);
        if (port is < 0 or > 65535)
            return Degrade($"unavailable: port {port} is not valid", $"port {port} (from {source}) is not 0 to 65535");

        try
        {
            if (port == 0) port = PortProbe.FindFreePort(address); // "OS picks": tests only
            PortProbe.Check(address, port, "Paint viewer", PortKey);
        }
        catch (PortConflictException)
        {
            return Degrade($"unavailable: port {port} in use",
                $"port {port} on {address} (from {source}) is already in use by another program or service. Free it, or set a different port in {PortKey} or the Paint setting viewerPort, then switch Paint off and on");
        }

        var listener = new HttpListener();
        foreach (string prefix in BuildPrefixes(address, port)) listener.Prefixes.Add(prefix);
        try { listener.Start(); }
        catch (HttpListenerException ex)
        {
            listener.Close();
            return PortConflictException.IsAddressInUse(ex)
                ? Degrade($"unavailable: port {port} in use", $"port {port} on {address} (from {source}) was taken just before binding. Free it or choose another port, then switch Paint off and on")
                : Degrade($"unavailable: {ex.Message}", ex.Message);
        }

        _address = address;
        Port = port;
        status.Set(ComponentName, "ok");
        logger.LogInformation("Paint live viewer listening on {Address}:{Port}", address, port);
        return listener;
    }

    private HttpListener? Degrade(string statusText, string why)
    {
        status.Set(ComponentName, statusText);
        logger.LogWarning("Paint live viewer disabled: {Why}. The Paint tools still work.", why);
        return null;
    }

    /// <summary>A wildcard bind uses the strong wildcard (needed behind Docker's port publishing); a loopback bind also answers "localhost".</summary>
    public static IReadOnlyList<string> BuildPrefixes(IPAddress address, int port)
    {
        if (address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any)) return [$"http://+:{port}/"];
        string host = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        var prefixes = new List<string> { $"http://{host}:{port}/" };
        if (IPAddress.IsLoopback(address)) prefixes.Add($"http://localhost:{port}/");
        return prefixes;
    }

    // ---- request checks (security) ----

    /// <summary>
    /// Is <paramref name="authority"/> ("host" or "host:port", as in a Host header or an Origin) this server? Allowed: localhost,
    /// any loopback IP, or the bound address, and always with the bound port. Anything else is refused: that is how a
    /// DNS-rebinding page (evil.example resolving to 127.0.0.1) is stopped.
    /// </summary>
    public static bool IsOwnAuthority(string? authority, IPAddress bound, int port)
    {
        if (string.IsNullOrWhiteSpace(authority) || !Uri.TryCreate("http://" + authority, UriKind.Absolute, out var uri)) return false;
        if (uri.Port != port || uri.UserInfo.Length > 0) return false;
        string host = uri.Host.Trim('[', ']');
        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase)) return true;
        if (!IPAddress.TryParse(host, out var ip)) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        // A wildcard bind (0.0.0.0 or ::) means "every interface", not "this host name": it is never an own authority,
        // otherwise "Host: 0.0.0.0:8096" would pass. On a wildcard bind only localhost and loopback IPs are accepted.
        if (bound.Equals(IPAddress.Any) || bound.Equals(IPAddress.IPv6Any)) return false;
        return ip.Equals(bound);
    }

    /// <summary>An Origin header is optional (non-browser clients send none) but, when present, must be this page's own origin.</summary>
    public static bool IsOwnOrigin(string? origin, IPAddress bound, int port)
    {
        if (origin is null) return true;
        return Uri.TryCreate(origin, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttp &&
               uri.AbsolutePath == "/" && IsOwnAuthority(uri.Authority, bound, port);
    }

    // ---- the server ----

    private async Task RunAsync(HttpListener listener, Channel<Client?> signals, int boundPort, CancellationToken stop)
    {
        using var registration = stop.Register(() => listener.Stop());
        canvas.Changed += OnCanvasChanged;
        var pump = Task.Run(() => PumpAsync(signals, stop), CancellationToken.None);
        try
        {
            while (!stop.IsCancellationRequested)
            {
                HttpListenerContext context;
                try { context = await listener.GetContextAsync(); }
                catch (Exception) when (stop.IsCancellationRequested) { break; }
                catch (Exception ex)
                {
                    logger.LogWarning("Paint live viewer listener failed and has stopped: {Message}", ex.Message);
                    break;
                }
                _ = Task.Run(() => HandleAsync(context, signals, boundPort, stop), CancellationToken.None);
            }
        }
        finally
        {
            canvas.Changed -= OnCanvasChanged;
            signals.Writer.TryComplete();
            try { await pump; } catch { /* the pump logs its own failures */ }
            CloseAllClients();
            listener.Close();
        }
    }

    /// <summary>Runs on the tool call's thread: sets a flag and writes one signal. No diffing, no I/O, no locks held.</summary>
    private void OnCanvasChanged()
    {
        if (Interlocked.Exchange(ref _changePending, 1) == 0) _signals?.Writer.TryWrite(null);
    }

    private async Task HandleAsync(HttpListenerContext context, Channel<Client?> signals, int boundPort, CancellationToken stop)
    {
        var request = context.Request;
        var response = context.Response;
        try
        {
            var bound = _address ?? IPAddress.Loopback;
            response.Headers["X-Content-Type-Options"] = "nosniff";
            response.Headers["Referrer-Policy"] = "no-referrer";
            response.Headers["Cache-Control"] = "no-store";

            if (!IsOwnAuthority(request.Headers["Host"], bound, boundPort)) { Refuse(response, 403, "unexpected Host header"); return; }
            if (!IsOwnOrigin(request.Headers["Origin"], bound, boundPort)) { Refuse(response, 403, "cross-origin request refused"); return; }
            if (request.HttpMethod != "GET") { Refuse(response, 405, "GET only"); return; }

            string path = request.Url?.AbsolutePath ?? "/";
            if (path == "/ws")
            {
                if (!request.IsWebSocketRequest) { Refuse(response, 400, "WebSocket upgrade expected"); return; }
                await AcceptAsync(context, signals, stop);
                return;
            }
            if (Pages.TryGetValue(path, out var page))
            {
                byte[] body = ReadResource(page.Resource);
                response.StatusCode = 200;
                response.ContentType = page.ContentType;
                response.Headers["Content-Security-Policy"] = ContentSecurityPolicy;
                response.ContentLength64 = body.Length;
                await response.OutputStream.WriteAsync(body, stop);
                response.Close();
                return;
            }
            Refuse(response, 404, "not found");
        }
        catch (Exception ex)
        {
            logger.LogDebug("Paint live viewer request failed: {Message}", ex.Message);
            try { response.Abort(); } catch { /* already gone */ }
        }
    }

    private static void Refuse(HttpListenerResponse response, int code, string reason)
    {
        response.StatusCode = code;
        response.ContentType = "text/plain; charset=utf-8";
        byte[] body = Encoding.UTF8.GetBytes(reason);
        response.ContentLength64 = body.Length;
        response.OutputStream.Write(body);
        response.Close();
    }

    private static readonly Dictionary<string, byte[]> ResourceCache = new(StringComparer.Ordinal);

    private static byte[] ReadResource(string name)
    {
        lock (ResourceCache)
        {
            if (ResourceCache.TryGetValue(name, out var cached)) return cached;
            using var stream = typeof(PaintLiveViewer).Assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"embedded resource '{name}' is missing");
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            return ResourceCache[name] = ms.ToArray();
        }
    }

    private async Task AcceptAsync(HttpListenerContext context, Channel<Client?> signals, CancellationToken stop)
    {
        lock (_lock)
        {
            if (_clients.Count >= MaxClients) { Refuse(context.Response, 503, "too many viewers"); return; }
        }
        WebSocket socket;
        try { socket = (await context.AcceptWebSocketAsync(subProtocol: null)).WebSocket; }
        catch (Exception ex) { logger.LogDebug("Paint live viewer upgrade failed: {Message}", ex.Message); return; }

        var client = new Client(socket);
        // The loop adds the client and queues its first snapshot, so a join cannot race a change.
        if (!signals.Writer.TryWrite(client)) { socket.Dispose(); return; }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, client.Cts.Token);
        var writer = Task.Run(() => WriteLoopAsync(client, linked.Token), CancellationToken.None);
        await ReadUntilClosedAsync(socket, linked.Token);
        Drop(client);
        try { await writer; } catch { /* already handled */ }
    }

    /// <summary>The page never sends anything meaningful; we read only to notice that it closed.</summary>
    private static async Task ReadUntilClosedAsync(WebSocket socket, CancellationToken token)
    {
        var buffer = new byte[256];
        try
        {
            while (socket.State == WebSocketState.Open && !token.IsCancellationRequested)
            {
                var r = await socket.ReceiveAsync(buffer, token);
                if (r.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch { /* a failed receive means the connection is gone */ }
    }

    // ---- the loop: the only writer of client queues ----

    private async Task PumpAsync(Channel<Client?> signals, CancellationToken stop)
    {
        PaintSnapshot last = canvas.Snapshot();
        try
        {
            await foreach (var signal in signals.Reader.ReadAllAsync(stop))
            {
                if (signal is null) Interlocked.Exchange(ref _changePending, 0); // re-arm BEFORE reading, so a change during the diff signals again
                var current = canvas.Snapshot();
                if (current.Revision != last.Revision)
                {
                    Item? item = PaintWire.IsAppendOnly(last, current)
                        ? (current.Strokes.Count == last.Strokes.Count ? null : new DeltaItem(current, last.Strokes.Count))
                        : new FullItem(current);
                    last = current;
                    if (item is not null) Broadcast(item);
                }
                if (signal is not null)
                {
                    lock (_lock)
                    {
                        // A client that already closed must not be left in the list.
                        if (Volatile.Read(ref signal.Dropped) == 0) _clients.Add(signal);
                    }
                    Enqueue(signal, new FullItem(last));
                }
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
        catch (Exception ex) { logger.LogWarning("Paint live viewer update loop stopped: {Message}", ex.Message); }
    }

    private void Broadcast(Item item)
    {
        Client[] targets;
        lock (_lock) targets = [.. _clients];
        foreach (var c in targets) Enqueue(c, item);
    }

    /// <summary>Never waits: a full queue means the client cannot keep up, so it is dropped and its page reconnects for a fresh snapshot.</summary>
    private void Enqueue(Client client, Item item)
    {
        if (!client.Queue.Writer.TryWrite(item))
        {
            logger.LogDebug("Paint live viewer dropped a client that fell behind.");
            Drop(client);
        }
    }

    private async Task WriteLoopAsync(Client client, CancellationToken token)
    {
        try
        {
            await foreach (var item in client.Queue.Reader.ReadAllAsync(token))
            {
                var (snapshot, from) = item switch
                {
                    FullItem f => (f.Snapshot, 0),
                    DeltaItem d => (d.Snapshot, d.FromIndex),
                    _ => throw new InvalidOperationException(),
                };
                if (item is FullItem) await SendAsync(client, PaintWire.Reset(snapshot), token);
                foreach (var (a, b) in PaintWire.Chunks(snapshot.Strokes, from))
                    await SendAsync(client, PaintWire.Strokes(snapshot.Strokes, a, b, snapshot.Revision), token);
            }
        }
        catch { /* send timeout, closed socket or stop: the client is dropped below */ }
        Drop(client);
    }

    private static async Task SendAsync(Client client, string message, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(SendTimeout);
        await client.Socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, timeout.Token);
    }

    private void Drop(Client client)
    {
        if (Interlocked.Exchange(ref client.Dropped, 1) == 1) return;
        lock (_lock) _clients.Remove(client);
        client.Queue.Writer.TryComplete();
        try { client.Cts.Cancel(); } catch { /* disposed */ }
        try { client.Socket.Abort(); client.Socket.Dispose(); } catch { /* already closed */ }
    }

    private void CloseAllClients()
    {
        Client[] all;
        lock (_lock) all = [.. _clients];
        foreach (var c in all) Drop(c);
    }
}
