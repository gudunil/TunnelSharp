using System.Buffers;
using System.Diagnostics;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Server;

/// <summary>
/// 数据中继器，在 Socket 和多路复用虚拟流之间双向转发数据
/// 使用 ArrayPool 租用缓冲区避免频繁分配，Stopwatch 记录连接持续时间
/// </summary>
public sealed class DataRelayer : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly MultiplexedStream _stream;
    private readonly ProxyMonitor? _monitor;
    private readonly ILogger _logger;
    private readonly Stopwatch _stopwatch = new();
    private long _bytesSent;
    private long _bytesReceived;
    private bool _disposed;

    /// <summary>
    /// 已发送字节数
    /// </summary>
    public long BytesSent => Volatile.Read(ref _bytesSent);

    /// <summary>
    /// 已接收字节数
    /// </summary>
    public long BytesReceived => Volatile.Read(ref _bytesReceived);

    /// <summary>
    /// 连接持续时间
    /// </summary>
    public TimeSpan Duration => _stopwatch.Elapsed;

    /// <summary>
    /// 创建数据中继器
    /// </summary>
    /// <param name="socket">本地 Socket</param>
    /// <param name="stream">多路复用虚拟流</param>
    /// <param name="monitor">代理监控器，为 null 时不收集指标</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public DataRelayer(
        Socket socket,
        MultiplexedStream stream,
        ProxyMonitor? monitor = null,
        ILogger<DataRelayer>? logger = null)
    {
        _socket = socket;
        _stream = stream;
        _monitor = monitor;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<DataRelayer>.Instance;
    }

    /// <summary>
    /// 运行双向数据转发，任一方向断开即结束
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">中继器已释放</exception>
    public async Task RunAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        _stopwatch.Start();

        var socketToStream = SocketToStreamAsync(ct);
        var streamToSocket = StreamToSocketAsync(ct);

        await Task.WhenAny(socketToStream, streamToSocket);

        try { await _stream.CloseWriteAsync(ct); } catch { } // Expected on connection cleanup
        try { _socket.Shutdown(SocketShutdown.Both); _socket.Close(); } catch { } // Expected on connection cleanup

        _monitor?.OnConnectionClosed();
        _stopwatch.Stop();

        _logger.LogInformation("DataRelayer closed: StreamId={StreamId}, Duration={Duration}, Sent={BytesSent}, Received={BytesReceived}",
            _stream.StreamId, _stopwatch.Elapsed, Volatile.Read(ref _bytesSent), Volatile.Read(ref _bytesReceived));
    }

    private async Task SocketToStreamAsync(CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int received;
                try
                {
                    received = await _socket.ReceiveAsync(buffer, SocketFlags.None, ct);
                }
                catch (SocketException ex)
                {
                    _logger.LogDebug(ex, "SocketToStream: socket closed for stream {StreamId}", _stream.StreamId);
                    break;
                }
                catch (OperationCanceledException) { break; }

                if (received == 0) break;

                Interlocked.Add(ref _bytesReceived, received);
                _monitor?.OnBytesReceived(received);

                await _stream.WriteAsync(new ReadOnlyMemory<byte>(buffer, 0, received), ct);
            }
        }
        catch (SocketException ex)
        {
            _logger.LogWarning(ex, "SocketToStream: socket error for stream {StreamId}", _stream.StreamId);
        }
        catch (OperationCanceledException) { } // Expected on connection cleanup
        catch (Exception ex)
        {
            _logger.LogError(ex, "SocketToStream relay error for stream {StreamId}", _stream.StreamId);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private async Task StreamToSocketAsync(CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                int received;
                try
                {
                    received = await _stream.ReadAsync(buffer, ct);
                }
                catch (OperationCanceledException) { break; }

                if (received == 0) break;

                Interlocked.Add(ref _bytesSent, received);
                _monitor?.OnBytesSent(received);

                await _socket.SendAsync(new ReadOnlyMemory<byte>(buffer, 0, received), SocketFlags.None, ct);
            }
        }
        catch (SocketException ex)
        {
            _logger.LogWarning(ex, "StreamToSocket: socket error for stream {StreamId}", _stream.StreamId);
        }
        catch (OperationCanceledException) { } // Expected on connection cleanup
        catch (Exception ex)
        {
            _logger.LogError(ex, "StreamToSocket relay error for stream {StreamId}", _stream.StreamId);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源，关闭 Socket 和虚拟流
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try { _socket.Close(); } catch { } // Expected on connection cleanup
        await _stream.DisposeAsync();
    }
}
