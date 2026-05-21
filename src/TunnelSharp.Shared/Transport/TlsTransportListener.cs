using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using TunnelSharp.Shared.Extensions;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// TLS 传输层监听器，服务端使用
/// 接受 TCP 连接后自动包装为 TLS 传输
/// </summary>
public sealed class TlsTransportListener : IAsyncDisposable
{
    private readonly Socket _listenSocket;
    private readonly X509Certificate2 _serverCert;
    private readonly bool _requireClientCert;
    private bool _disposed;

    /// <summary>
    /// 新连接事件
    /// </summary>
    public event Func<TlsTransport, ValueTask>? OnConnectionAccepted;

    /// <summary>
    /// 监听端点（Bind 后的实际地址，支持端口 0 动态分配）
    /// </summary>
    public IPEndPoint LocalEndPoint => (IPEndPoint)_listenSocket.LocalEndPoint!;

    /// <summary>
    /// 创建 TLS 监听器
    /// </summary>
    /// <param name="endPoint">监听端点</param>
    /// <param name="serverCert">服务端 TLS 证书</param>
    /// <param name="requireClientCert">是否要求客户端证书（mTLS），默认 false</param>
    public TlsTransportListener(
        IPEndPoint endPoint,
        X509Certificate2 serverCert,
        bool requireClientCert = false)
    {
        _serverCert = serverCert ?? throw new ArgumentNullException(nameof(serverCert));
        _requireClientCert = requireClientCert;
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
                var transport = new TlsTransport(socket, _serverCert, _requireClientCert);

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
