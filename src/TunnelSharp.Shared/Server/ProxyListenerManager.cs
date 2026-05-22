using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Server;

/// <summary>
/// 代理监听条目，记录单个监听端口的元信息
/// </summary>
public sealed class ProxyListenerEntry
{
    public int Port { get; init; }
    public string BindAddr { get; init; } = "0.0.0.0";
    public string ServiceName { get; init; } = string.Empty;
    public string ClientId { get; init; } = string.Empty;
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    private int _activeConnections;
    public int ActiveConnections => Volatile.Read(ref _activeConnections);

    public void IncrementConnections() => Interlocked.Increment(ref _activeConnections);
    public void DecrementConnections() => Interlocked.Decrement(ref _activeConnections);
}

/// <summary>
/// 代理监听操作结果，包含成功/失败状态和端口信息
/// </summary>
public readonly struct ProxyListenerResult
{
    public bool Success { get; init; }
    public int Port { get; init; }
    public string? ErrorMessage { get; init; }
    public ErrorCode ErrorCode { get; init; }

    public static ProxyListenerResult Ok(int port) => new()
    {
        Success = true,
        Port = port
    };

    public static ProxyListenerResult Fail(ErrorCode errorCode, string message) => new()
    {
        Success = false,
        ErrorCode = errorCode,
        ErrorMessage = message
    };
}

/// <summary>
/// 代理监听管理器，管理所有代理端口的监听 Socket 和连接回调
/// 支持动态创建/删除监听端口，自动接受入站连接
/// </summary>
public sealed class ProxyListenerManager : IAsyncDisposable
{
    private readonly ConcurrentDictionary<int, ProxyListenerEntry> _listeners = new();
    private readonly ConcurrentDictionary<int, Socket> _listenSockets = new();
    private readonly ConcurrentDictionary<int, CancellationTokenSource> _listenerCts = new();
    private readonly ILogger _logger;
    private bool _disposed;

    public ProxyListenerManager(ILogger<ProxyListenerManager>? logger = null)
    {
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ProxyListenerManager>.Instance;
    }

    public ValueTask<ProxyListenerResult> CreateListenerAsync(
        int port,
        string bindAddr,
        string serviceName,
        string clientId,
        Func<Socket, ValueTask> onConnection,
        CancellationToken ct)
    {
        ThrowIfDisposed();

        if (IsPortInUse(port) && port != 0)
        {
            _logger.LogWarning("Port {Port} is already in use, cannot create listener for service {ServiceName}", port, serviceName);
            return ValueTask.FromResult(ProxyListenerResult.Fail(ErrorCode.PortConflict, $"Port {port} is already in use"));
        }

        try
        {
            var address = IPAddress.Parse(bindAddr);
            var endPoint = new IPEndPoint(address, port);
            var listenSocket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            listenSocket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            listenSocket.Bind(endPoint);
            listenSocket.Listen(1024);

            var actualPort = ((IPEndPoint)listenSocket.LocalEndPoint!).Port;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            var entry = new ProxyListenerEntry
            {
                Port = actualPort,
                BindAddr = bindAddr,
                ServiceName = serviceName,
                ClientId = clientId
            };

            if (!_listeners.TryAdd(actualPort, entry))
            {
                listenSocket.Dispose();
                cts.Dispose();
                return ValueTask.FromResult(ProxyListenerResult.Fail(ErrorCode.PortConflict, $"Port {actualPort} is already registered"));
            }

            _listenSockets[actualPort] = listenSocket;
            _listenerCts[actualPort] = cts;

            _ = AcceptLoopAsync(actualPort, listenSocket, entry, onConnection, cts.Token);

            _logger.LogInformation("Proxy listener created: port={Port}, service={ServiceName}, client={ClientId}", actualPort, serviceName, clientId);

            return ValueTask.FromResult(ProxyListenerResult.Ok(actualPort));
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            _logger.LogWarning("Port {Port} bind failed: address already in use", port);
            return ValueTask.FromResult(ProxyListenerResult.Fail(ErrorCode.PortConflict, $"Port {port} is already in use"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to create proxy listener on port {Port} for service {ServiceName}", port, serviceName);
            return ValueTask.FromResult(ProxyListenerResult.Fail(ErrorCode.ListenerCreateFailed, $"Failed to create listener: {ex.Message}"));
        }
    }

    public async ValueTask RemoveListenerAsync(int port, CancellationToken ct)
    {
        ThrowIfDisposed();

        if (_listeners.TryRemove(port, out var entry))
        {
            if (_listenerCts.TryRemove(port, out var cts))
            {
                await cts.CancelAsync();
                cts.Dispose();
            }

            if (_listenSockets.TryRemove(port, out var socket))
            {
                socket.Dispose();
            }

            _logger.LogInformation("Proxy listener removed: port={Port}, service={ServiceName}", port, entry.ServiceName);
        }
    }

    public async ValueTask RemoveAllListenersForClientAsync(string clientId, CancellationToken ct)
    {
        ThrowIfDisposed();

        var toRemove = _listeners.Values.Where(e => e.ClientId == clientId).ToList();

        foreach (var entry in toRemove)
        {
            if (_listeners.TryRemove(entry.Port, out _))
            {
                if (_listenerCts.TryRemove(entry.Port, out var cts))
                {
                    await cts.CancelAsync();
                    cts.Dispose();
                }

                if (_listenSockets.TryRemove(entry.Port, out var socket))
                {
                    socket.Dispose();
                }

                _logger.LogInformation("Proxy listener removed for disconnected client: port={Port}, service={ServiceName}, client={ClientId}",
                    entry.Port, entry.ServiceName, clientId);
            }
        }
    }

    public bool IsPortInUse(int port) => _listeners.ContainsKey(port);

    public IReadOnlyList<ProxyListenerEntry> GetAllListeners() => _listeners.Values.ToList();

    public ProxyListenerEntry? GetListener(int port) =>
        _listeners.TryGetValue(port, out var entry) ? entry : null;

    public int ListenerCount => _listeners.Count;

    private async Task AcceptLoopAsync(int port, Socket listenSocket, ProxyListenerEntry entry, Func<Socket, ValueTask> onConnection, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    var socket = await listenSocket.AcceptAsync(ct);
                    entry.IncrementConnections();

                    _ = HandleConnectionAsync(socket, entry, onConnection, ct);
                }
                catch (OperationCanceledException) { break; }
                catch (SocketException) { continue; }
            }
        }
        catch (OperationCanceledException) { } // Expected on connection cleanup
        catch (Exception ex)
        {
            _logger.LogError(ex, "Accept loop failed for port {Port}", port);
        }
    }

    private async Task HandleConnectionAsync(Socket socket, ProxyListenerEntry entry, Func<Socket, ValueTask> onConnection, CancellationToken ct)
    {
        try
        {
            await onConnection(socket);
        }
        catch (OperationCanceledException) { } // Expected on connection cleanup
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling proxy connection on port {Port}", entry.Port);
        }
        finally
        {
            entry.DecrementConnections();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var cts in _listenerCts.Values)
        {
            await cts.CancelAsync();
            cts.Dispose();
        }
        _listenerCts.Clear();

        foreach (var socket in _listenSockets.Values)
        {
            socket.Dispose();
        }
        _listenSockets.Clear();

        _listeners.Clear();

        await ValueTask.CompletedTask;
    }
}
