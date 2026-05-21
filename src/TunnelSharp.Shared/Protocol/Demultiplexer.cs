using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 服务端侧帧解复用器，将帧路由到对应的虚拟流
/// 服务端使用偶数 StreamId（2, 4, 6, ...）
/// 当收到客户端 SYN 帧时自动创建对应的虚拟流
/// </summary>
public sealed class Demultiplexer : IAsyncDisposable
{
    private readonly ITransport _transport;
    private readonly ConcurrentDictionary<uint, MultiplexedStream> _streams = new();
    private readonly ILogger _logger;
    private int _nextStreamId = 0;
    private bool _disposed;

    /// <summary>
    /// 新流创建事件（当收到 SYN 帧时触发）
    /// </summary>
    public event Func<MultiplexedStream, ValueTask>? OnStreamCreated;

    /// <summary>
    /// 创建帧解复用器
    /// </summary>
    /// <param name="transport">底层传输</param>
    /// <param name="logger">日志记录器，为 null 时使用空日志</param>
    public Demultiplexer(ITransport transport, ILogger<Demultiplexer>? logger = null)
    {
        _transport = transport;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<Demultiplexer>.Instance;
        _transport.OnFrameReceived += OnFrameReceived;
    }

    /// <summary>
    /// 获取活跃流数量
    /// </summary>
    public int ActiveStreamCount => _streams.Count;

    /// <summary>
    /// 打开新的虚拟流（服务端侧，偶数 ID）
    /// 使用 Interlocked.Add 保证线程安全的偶数 ID 分配
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>新创建的虚拟流</returns>
    /// <exception cref="ObjectDisposedException">解复用器已释放</exception>
    public async ValueTask<MultiplexedStream> OpenStreamAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        var streamId = (uint)Interlocked.Add(ref _nextStreamId, 2);
        var stream = new MultiplexedStream(streamId, SendFrameAsync);

        _streams[streamId] = stream;

        var synFrame = new Frame(CommandType.Data, streamId, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);
        await _transport.SendFrameAsync(synFrame, ct);

        _logger.LogDebug("Demultiplexer: stream opened, StreamId={StreamId}, ActiveStreams={ActiveStreamCount}", streamId, _streams.Count);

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

    private async ValueTask OnFrameReceived(Frame frame)
    {
        if (frame.Header.StreamId == 0)
            return;

        if (frame.IsSyn)
        {
            var stream = new MultiplexedStream(frame.Header.StreamId, SendFrameAsync);
            _streams[frame.Header.StreamId] = stream;

            _logger.LogDebug("Demultiplexer: remote stream created, StreamId={StreamId}, ActiveStreams={ActiveStreamCount}",
                frame.Header.StreamId, _streams.Count);

            if (OnStreamCreated != null)
                await OnStreamCreated(stream);

            return;
        }

        if (_streams.TryGetValue(frame.Header.StreamId, out var existingStream))
        {
            await existingStream.ReceiveFrameAsync(frame, CancellationToken.None);

            if (frame.IsFin || frame.IsRst)
            {
                _streams.TryRemove(frame.Header.StreamId, out _);
                _logger.LogDebug("Demultiplexer: stream {StreamId} {Action}, ActiveStreams={ActiveStreamCount}",
                    frame.Header.StreamId, frame.IsRst ? "reset" : "closed", _streams.Count);
            }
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
