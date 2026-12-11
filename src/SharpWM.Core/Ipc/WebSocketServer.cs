using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;

namespace SharpWM.Core.Ipc;

/// <summary>A connected IPC client. <see cref="Send"/> is thread-safe and never blocks.</summary>
public interface IIpcClient
{
    void Send(string message);
}

/// <summary>
/// Minimal websocket server bound to the loopback interface only.
/// Callbacks are raised on thread-pool threads: marshal them to the WM thread.
/// </summary>
public sealed class WebSocketServer : IDisposable
{
    private const string WebSocketGuid = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
    private const int MaxHeaderBytes = 16 * 1024;
    private const int MaxMessageBytes = 1024 * 1024;

    private readonly int _port;
    private readonly Action<IIpcClient, string> _onMessage;
    private readonly Action<IIpcClient> _onClosed;
    private readonly Action<string> _log;
    private readonly CancellationTokenSource _cts = new();
    private readonly List<TcpListener> _listeners = [];
    private readonly List<Connection> _connections = [];

    public WebSocketServer(int port, Action<IIpcClient, string> onMessage, Action<IIpcClient> onClosed,
        Action<string>? log = null)
    {
        _port = port;
        _onMessage = onMessage;
        _onClosed = onClosed;
        _log = log ?? (_ => { });
    }

    /// <summary>Port actually bound (useful with port 0 in tests).</summary>
    public int Port { get; private set; }

    /// <summary>Starts listening on 127.0.0.1 (required) and ::1 (best effort).</summary>
    public void Start()
    {
        var v4 = new TcpListener(IPAddress.Loopback, _port);
        v4.Start();
        _listeners.Add(v4);
        Port = ((IPEndPoint)v4.LocalEndpoint).Port;

        // "localhost" may resolve to ::1 first.
        if (Socket.OSSupportsIPv6)
        {
            try
            {
                var v6 = new TcpListener(IPAddress.IPv6Loopback, Port);
                v6.Start();
                _listeners.Add(v6);
            }
            catch (SocketException) { /* IPv6 unavailable: IPv4 only */ }
        }

        foreach (var listener in _listeners)
            _ = AcceptLoop(listener);
    }

    private async Task AcceptLoop(TcpListener listener)
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient tcp;
            try { tcp = await listener.AcceptTcpClientAsync(_cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }

            _ = HandleClient(tcp);
        }
    }

    private async Task HandleClient(TcpClient tcp)
    {
        Connection? connection = null;
        try
        {
            tcp.NoDelay = true;
            var stream = tcp.GetStream();
            if (!await Handshake(stream)) return;

            var socket = WebSocket.CreateFromStream(stream, new WebSocketCreationOptions
            {
                IsServer = true,
                KeepAliveInterval = TimeSpan.FromSeconds(30),
            });
            connection = new Connection(socket);
            lock (_connections) _connections.Add(connection);

            var sender = connection.RunSender(_cts.Token);
            await ReceiveLoop(connection);
            connection.Complete();
            await sender;
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Client went away.
        }
        catch (Exception ex)
        {
            _log($"IPC client error: {ex.Message}");
        }
        finally
        {
            if (connection is not null)
            {
                connection.Complete();
                lock (_connections) _connections.Remove(connection);
                _onClosed(connection);
                connection.Socket.Dispose();
            }
            tcp.Dispose();
        }
    }

    private async Task ReceiveLoop(Connection connection)
    {
        var socket = connection.Socket;
        var buffer = new byte[8192];
        using var message = new MemoryStream();
        while (socket.State == WebSocketState.Open && !_cts.IsCancellationRequested)
        {
            var result = await socket.ReceiveAsync(buffer, _cts.Token);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                return;
            }

            message.Write(buffer, 0, result.Count);
            if (message.Length > MaxMessageBytes)
            {
                await socket.CloseOutputAsync(WebSocketCloseStatus.MessageTooBig, null, CancellationToken.None);
                return;
            }
            if (!result.EndOfMessage) continue;

            if (result.MessageType == WebSocketMessageType.Text)
                _onMessage(connection, Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length));
            message.SetLength(0);
        }
    }

    /// <summary>Reads the HTTP upgrade request and answers it. Returns false (after replying) when refused.</summary>
    private async Task<bool> Handshake(NetworkStream stream)
    {
        var header = new StringBuilder();
        var one = new byte[1];
        while (!header.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            if (await stream.ReadAsync(one, _cts.Token) == 0) return false;
            header.Append((char)one[0]);
            if (header.Length > MaxHeaderBytes) return false;
        }

        var lines = header.ToString().Split("\r\n");
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            int colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        string? error = null;
        if (!lines[0].StartsWith("GET ", StringComparison.Ordinal))
            error = "405 Method Not Allowed";
        else if (!headers.TryGetValue("Upgrade", out var upgrade) || !upgrade.Equals("websocket", StringComparison.OrdinalIgnoreCase)
                 || !headers.TryGetValue("Sec-WebSocket-Key", out _))
            error = "426 Upgrade Required";
        else if (headers.TryGetValue("Origin", out var origin) && !IsAllowedOrigin(origin))
            error = "403 Forbidden"; // a web page must not be able to drive the WM

        if (error is not null)
        {
            var refusal = Encoding.ASCII.GetBytes($"HTTP/1.1 {error}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n");
            await stream.WriteAsync(refusal, _cts.Token);
            return false;
        }

        var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(headers["Sec-WebSocket-Key"] + WebSocketGuid)));
        var response = Encoding.ASCII.GetBytes(
            "HTTP/1.1 101 Switching Protocols\r\n" +
            "Upgrade: websocket\r\n" +
            "Connection: Upgrade\r\n" +
            $"Sec-WebSocket-Accept: {accept}\r\n\r\n");
        await stream.WriteAsync(response, _cts.Token);
        return true;
    }

    /// <summary>
    /// Native clients send no Origin. Browsers always do: only local pages and
    /// desktop webviews (Zebar runs in a Tauri webview) are accepted, so a random
    /// web site cannot send commands such as <c>shell-exec</c>.
    /// </summary>
    public static bool IsAllowedOrigin(string origin)
    {
        if (origin.Equals("null", StringComparison.OrdinalIgnoreCase)) return false;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme is "tauri" or "file") return true;
        var host = uri.Host.TrimEnd('.');
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || uri.IsLoopback;
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var listener in _listeners)
        {
            try { listener.Stop(); } catch (SocketException) { }
        }
        lock (_connections)
        {
            foreach (var c in _connections) c.Complete();
        }
    }

    private sealed class Connection(WebSocket socket) : IIpcClient
    {
        private readonly Channel<string> _outgoing = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });

        public WebSocket Socket { get; } = socket;

        public void Send(string message) => _outgoing.Writer.TryWrite(message);

        public void Complete() => _outgoing.Writer.TryComplete();

        public async Task RunSender(CancellationToken ct)
        {
            try
            {
                await foreach (var message in _outgoing.Reader.ReadAllAsync(ct))
                {
                    if (Socket.State != WebSocketState.Open) break;
                    await Socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, ct);
                }
            }
            catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException or ObjectDisposedException)
            {
                // Connection closed.
            }
        }
    }
}
