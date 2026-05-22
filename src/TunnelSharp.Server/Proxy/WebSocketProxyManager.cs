using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Pipelines;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Server.Proxy;

public sealed class WebSocketProxyManager : IAsyncDisposable
{
    private readonly WebSocketRouteMatcher _routeMatcher;
    private readonly ConcurrentDictionary<string, WebSocketProxy> _proxies;
    private readonly ConcurrentDictionary<string, IMultiplexedStream> _clientStreams;
    private bool _disposed;

    public event Func<string, ValueTask>? OnClientConnected;
    public event Func<string, ValueTask>? OnClientDisconnected;
    public event Func<string, Exception, ValueTask>? OnClientError;

    public int ActiveConnectionCount => _proxies.Count;

    public WebSocketProxyManager()
    {
        _routeMatcher = new WebSocketRouteMatcher();
        _proxies = new ConcurrentDictionary<string, WebSocketProxy>();
        _clientStreams = new ConcurrentDictionary<string, IMultiplexedStream>();
    }

    public void RegisterRoute(string pattern, string clientId)
    {
        _routeMatcher.AddRoute(pattern, clientId);
    }

    public void UnregisterRoute(string pattern)
    {
        _routeMatcher.RemoveRoute(pattern);
    }

    public void RegisterClientStream(string clientId, IMultiplexedStream stream)
    {
        _clientStreams[clientId] = stream;
    }

    public void UnregisterClientStream(string clientId)
    {
        _clientStreams.TryRemove(clientId, out _);
    }

    public async ValueTask<WebSocketProxy?> AcceptConnectionAsync(Stream connection, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var duplexPipe = CreateDuplexPipe(connection);
        
        var routeMatch = await TryMatchRouteAsync(duplexPipe, ct);
        if (routeMatch == null)
            return null;

        if (!_clientStreams.TryGetValue(routeMatch.Value.ClientId, out var stream))
            return null;

        var proxy = new WebSocketProxy(duplexPipe, stream, _routeMatcher);
        
        var connectionId = Guid.NewGuid().ToString("N");
        _proxies[connectionId] = proxy;

        proxy.OnConnected += async (clientId) =>
        {
            if (OnClientConnected != null)
                await OnClientConnected(clientId);
        };

        proxy.OnDisconnected += async (clientId) =>
        {
            _proxies.TryRemove(connectionId, out _);
            if (OnClientDisconnected != null)
                await OnClientDisconnected(clientId);
        };

        proxy.OnError += async (clientId, ex) =>
        {
            if (OnClientError != null)
                await OnClientError(clientId, ex);
        };

        var started = await proxy.StartAsync(ct);
        if (!started)
        {
            _proxies.TryRemove(connectionId, out _);
            await proxy.DisposeAsync();
            return null;
        }

        return proxy;
    }

    private async ValueTask<RouteMatchResult?> TryMatchRouteAsync(IDuplexPipe pipe, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var readResult = await pipe.Input.ReadAsync(ct);
        
        if (readResult.Buffer.Length == 0)
            return null;

        var path = ExtractPathFromBuffer(readResult.Buffer);
        if (path == null)
            return null;

        return _routeMatcher.Match(path);
    }

    private string? ExtractPathFromBuffer(ReadOnlySequence<byte> buffer)
    {
        var reader = new SequenceReader<byte>(buffer);
        
        if (!reader.TryReadTo(out ReadOnlySequence<byte> requestLine, "\r\n"u8))
            return null;

        var parts = System.Text.Encoding.UTF8.GetString(requestLine.ToArray()).Split(' ');
        if (parts.Length < 2)
            return null;

        return parts[1];
    }

    private static IDuplexPipe CreateDuplexPipe(Stream stream)
    {
        var reader = PipeReader.Create(stream);
        var writer = PipeWriter.Create(stream);
        return new DuplexPipe(reader, writer);
    }

    public IReadOnlyList<WebSocketProxy> GetAllProxies()
    {
        return _proxies.Values.ToList();
    }

    public WebSocketProxy? GetProxy(string connectionId)
    {
        return _proxies.TryGetValue(connectionId, out var proxy) ? proxy : null;
    }

    public async ValueTask CloseAllAsync(ushort code = 1001, string reason = "Server shutting down")
    {
        foreach (var proxy in _proxies.Values)
        {
            try
            {
                await proxy.CloseAsync(code, reason);
            }
            catch
            {
                // Expected on proxy connection shutdown
            }
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await CloseAllAsync();

        foreach (var proxy in _proxies.Values)
        {
            await proxy.DisposeAsync();
        }

        _proxies.Clear();
        _clientStreams.Clear();
        _routeMatcher.Clear();
    }

    private sealed class DuplexPipe : IDuplexPipe
    {
        public PipeReader Input { get; }
        public PipeWriter Output { get; }

        public DuplexPipe(PipeReader input, PipeWriter output)
        {
            Input = input;
            Output = output;
        }
    }
}
