using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Shared.Client;

/// <summary>
/// 本地代理监听器，接受本地连接并转发到隧道
/// </summary>
public sealed class LocalProxyListener : IAsyncDisposable
{
    private readonly int _localPort;
    private readonly ClientControlConnection _controlConnection;
    private readonly string _serviceName;
    private readonly BufferPool _bufferPool;
    private readonly Socket _listenSocket;
    private readonly ConcurrentDictionary<uint, LocalProxyConnection> _connections = new();
    private bool _disposed;
    private CancellationTokenSource? _cts;

    /// <summary>
    /// 本地端口
    /// </summary>
    public int LocalPort => _localPort;

    /// <summary>
    /// 服务名称
    /// </summary>
    public string ServiceName => _serviceName;

    /// <summary>
    /// 活跃连接数
    /// </summary>
    public int ActiveConnectionCount => _connections.Count;

    /// <summary>
    /// 创建本地代理监听器
    /// </summary>
    public LocalProxyListener(int localPort, ClientControlConnection controlConnection, string serviceName, BufferPool bufferPool)
    {
        _localPort = localPort;
        _controlConnection = controlConnection;
        _serviceName = serviceName;
        _bufferPool = bufferPool;
        _listenSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
    }

    /// <summary>
    /// 启动监听
    /// </summary>
    public async Task StartAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        _listenSocket.Bind(new IPEndPoint(IPAddress.Loopback, _localPort));
        _listenSocket.Listen(1024);

        _ = AcceptLoopAsync(_cts.Token);
        await Task.CompletedTask;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var socket = await _listenSocket.AcceptAsync(ct);
                var proxyStream = await _controlConnection.OpenProxyStreamAsync(ct);
                var connection = new LocalProxyConnection(socket, proxyStream, _bufferPool);
                _connections[proxyStream.StreamId] = connection;

                _ = connection.RunAsync(ct).ContinueWith(async _ =>
                {
                    _connections.TryRemove(proxyStream.StreamId, out var _);
                    await connection.DisposeAsync();
                }, TaskScheduler.Default);
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _cts?.Cancel();
        _cts?.Dispose();

        foreach (var conn in _connections.Values)
        {
            await conn.DisposeAsync();
        }
        _connections.Clear();

        _listenSocket.Dispose();
    }
}
