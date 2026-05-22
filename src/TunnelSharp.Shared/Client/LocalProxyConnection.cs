using System.Buffers;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Shared.Client;

/// <summary>
/// 本地代理连接，在本地 Socket 和代理流之间双向转发数据
/// 客户端侧使用，将本地服务的流量通过代理流传输到远端
/// </summary>
public sealed class LocalProxyConnection : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly ProxyStream _proxyStream;
    private readonly BufferPool _bufferPool;
    private readonly ILogger _logger;
    private bool _disposed;

    /// <summary>
    /// 创建本地代理连接
    /// </summary>
    /// <param name="socket">本地 Socket</param>
    /// <param name="proxyStream">代理流</param>
    /// <param name="bufferPool">缓冲区池</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public LocalProxyConnection(Socket socket, ProxyStream proxyStream, BufferPool bufferPool, ILogger<LocalProxyConnection>? logger = null)
    {
        _socket = socket;
        _proxyStream = proxyStream;
        _bufferPool = bufferPool;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<LocalProxyConnection>.Instance;
    }

    /// <summary>
    /// 运行双向数据转发，任一方向断开即结束
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task RunAsync(CancellationToken ct)
    {
        var localToRemote = LocalToRemoteAsync(ct);
        var remoteToLocal = RemoteToLocalAsync(ct);

        await Task.WhenAny(localToRemote, remoteToLocal);

        _logger.LogDebug("LocalProxyConnection closed: StreamId={StreamId}", _proxyStream.StreamId);

        try
        {
            _socket.Shutdown(SocketShutdown.Both);
            _socket.Close();
        }
        catch { } // Expected on connection cleanup
    }

    private async Task LocalToRemoteAsync(CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var received = await _socket.ReceiveAsync(buffer, SocketFlags.None, ct);
                if (received == 0) break;

                await _proxyStream.WriteAsync(new ReadOnlyMemory<byte>(buffer, 0, received), ct);
            }
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(ex, "LocalToRemote: socket closed for stream {StreamId}", _proxyStream.StreamId);
        }
        catch (OperationCanceledException) { } // Expected on connection cleanup
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        try
        {
            await _proxyStream.CloseWriteAsync(ct);
        }
        catch { } // Expected on connection cleanup
    }

    private async Task RemoteToLocalAsync(CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var received = await _proxyStream.ReadAsync(buffer, ct);
                if (received == 0) break;

                await _socket.SendAsync(new ReadOnlyMemory<byte>(buffer, 0, received), SocketFlags.None, ct);
            }
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(ex, "RemoteToLocal: socket closed for stream {StreamId}", _proxyStream.StreamId);
        }
        catch (OperationCanceledException) { } // Expected on connection cleanup
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 释放资源，关闭 Socket 和代理流
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            _socket.Shutdown(SocketShutdown.Both);
            _socket.Close();
        }
        catch { } // Expected on connection cleanup

        await _proxyStream.DisposeAsync();
    }
}
