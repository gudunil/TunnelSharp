using System.Net;
using System.Net.Sockets;
using TunnelSharp.Shared.Extensions;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// TCP 传输层监听器，服务端使用
/// </summary>
public sealed class TcpTransportListener : IAsyncDisposable
{
    private readonly Socket _listenSocket;
    private readonly ConnectionObjectPool _objectPool;
    private bool _disposed;

    /// <summary>
    /// 新连接事件
    /// </summary>
    public event Func<TcpTransport, ValueTask>? OnConnectionAccepted;

    /// <summary>
    /// 监听端点（Bind 后的实际地址，支持端口 0 动态分配）
    /// </summary>
    public IPEndPoint LocalEndPoint => (IPEndPoint)_listenSocket.LocalEndPoint!;

    /// <summary>
    /// 创建 TCP 监听器
    /// </summary>
    /// <param name="endPoint">监听端点</param>
    /// <param name="objectPool">连接对象池</param>
    public TcpTransportListener(IPEndPoint endPoint, ConnectionObjectPool? objectPool = null)
    {
        _objectPool = objectPool ?? new ConnectionObjectPool(new BufferPool());
        _listenSocket = new Socket(endPoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        _listenSocket.ConfigureAsServer();
        _listenSocket.Bind(endPoint);
        _listenSocket.Listen(1024);
    }

    /// <summary>
    /// 开始接受连接
    /// 循环接受新连接并通过事件通知上层
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var socket = await _listenSocket.AcceptAsync(ct);
                var transport = new TcpTransport(socket, _objectPool);

                if (OnConnectionAccepted != null)
                {
                    await OnConnectionAccepted(transport);
                }
            }
            catch (OperationCanceledException) { break; }
            catch (SocketException) { continue; }
        }
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _listenSocket.Dispose();
        return ValueTask.CompletedTask;
    }
}
