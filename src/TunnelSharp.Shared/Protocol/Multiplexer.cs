using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 客户端侧多路复用器，管理 StreamId 分配（奇数 ID）
/// 将多个虚拟流的数据帧多路复用到单个传输连接
/// StreamId 分配规则：客户端使用奇数 ID（1, 3, 5, ...）
/// </summary>
public sealed class Multiplexer : IAsyncDisposable
{
    private readonly ITransport _transport;
    private readonly ConcurrentDictionary<uint, MultiplexedStream> _streams = new();
    private readonly ILogger _logger;
    private int _nextStreamId = -1;
    private bool _disposed;

    /// <summary>
    /// 新流创建事件
    /// </summary>
    public event Func<MultiplexedStream, ValueTask>? OnStreamCreated;

    /// <summary>
    /// 创建多路复用器
    /// </summary>
    /// <param name="transport">底层传输</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public Multiplexer(ITransport transport, ILogger<Multiplexer>? logger = null)
    {
        _transport = transport;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<Multiplexer>.Instance;
        _transport.OnFrameReceived += OnFrameReceived;
    }

    /// <summary>
    /// 获取活跃流数量
    /// </summary>
    public int ActiveStreamCount => _streams.Count;

    /// <summary>
    /// 打开新的虚拟流
    /// 使用 Interlocked.Add 保证线程安全的奇数 ID 分配
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>新创建的虚拟流</returns>
    /// <exception cref="ObjectDisposedException">多路复用器已释放</exception>
    public async ValueTask<MultiplexedStream> OpenStreamAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        var streamId = (uint)Interlocked.Add(ref _nextStreamId, 2);
        var stream = new MultiplexedStream(streamId, SendFrameAsync);

        _streams[streamId] = stream;

        var synFrame = new Frame(CommandType.Data, streamId, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);
        await _transport.SendFrameAsync(synFrame, ct);

        _logger.LogDebug("Multiplexer: stream opened, StreamId={StreamId}, ActiveStreams={ActiveStreamCount}", streamId, _streams.Count);

        if (OnStreamCreated != null)
            await OnStreamCreated(stream);

        return stream;
    }

    /// <summary>
    /// 获取指定流
    /// </summary>
    /// <param name="streamId">流 ID</param>
    /// <returns>对应的虚拟流，不存在则返回 null</returns>
    public MultiplexedStream? GetStream(uint streamId)
    {
        return _streams.TryGetValue(streamId, out var stream) ? stream : null;
    }

    /// <summary>
    /// 获取所有活跃流
    /// </summary>
    /// <returns>活跃流列表的快照</returns>
    public IReadOnlyList<MultiplexedStream> GetAllStreams() => _streams.Values.ToList();

    private async ValueTask OnFrameReceived(Frame frame)
    {
        if (frame.Header.StreamId == 0)
            return;

        if (_streams.TryGetValue(frame.Header.StreamId, out var stream))
        {
            await stream.ReceiveFrameAsync(frame, CancellationToken.None);

            if (frame.IsFin || frame.IsRst)
            {
                _streams.TryRemove(frame.Header.StreamId, out _);
                _logger.LogDebug("Multiplexer: stream {StreamId} {Action}, ActiveStreams={ActiveStreamCount}",
                    frame.Header.StreamId, frame.IsRst ? "reset" : "closed", _streams.Count);
            }
            return;
        }

        if (frame.IsSyn && !frame.IsFin)
        {
            var newStream = new MultiplexedStream(frame.Header.StreamId, SendFrameAsync);
            _streams[frame.Header.StreamId] = newStream;

            _logger.LogDebug("Multiplexer: remote stream created, StreamId={StreamId}, ActiveStreams={ActiveStreamCount}",
                frame.Header.StreamId, _streams.Count);

            await newStream.ReceiveFrameAsync(frame, CancellationToken.None);

            if (OnStreamCreated != null)
                await OnStreamCreated(newStream);
        }
    }

    private ValueTask SendFrameAsync(Frame frame, CancellationToken ct)
    {
        return _transport.SendFrameAsync(frame, ct);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放资源，关闭所有虚拟流
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        foreach (var stream in _streams.Values)
        {
            await stream.DisposeAsync();
        }
        _streams.Clear();
    }
}
