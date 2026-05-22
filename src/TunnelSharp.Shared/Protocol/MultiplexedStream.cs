using System.Buffers;
using System.IO.Pipelines;
using System.Threading.Channels;

namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 多路复用虚拟流，基于 Channel&lt;Frame&gt; 支持读写
/// 每个虚拟流对应一个 StreamId，通过内部 Pipe 实现高效数据缓冲
/// </summary>
public sealed class MultiplexedStream : IMultiplexedStream
{
    private readonly uint _streamId;
    private readonly Channel<Frame> _incomingFrames;
    private readonly Func<Frame, CancellationToken, ValueTask> _sendFrame;
    private readonly Pipe _readPipe;
    private bool _readCompleted;
    private bool _writeCompleted;
    private bool _disposed;
    private int _receiveWindow;

    /// <summary>
    /// 默认接收窗口大小（65536 字节）
    /// </summary>
    public const int DefaultWindowSize = 65536;

    /// <summary>
    /// 流 ID
    /// </summary>
    public uint StreamId => _streamId;

    /// <summary>
    /// 是否读完成
    /// </summary>
    public bool IsReadCompleted => _readCompleted;

    /// <summary>
    /// 是否写完成
    /// </summary>
    public bool IsWriteCompleted => _writeCompleted;

    /// <summary>
    /// 创建多路复用虚拟流
    /// </summary>
    /// <param name="streamId">流 ID</param>
    /// <param name="sendFrame">发送帧的回调</param>
    /// <param name="windowSize">初始窗口大小，默认 65536</param>
    public MultiplexedStream(uint streamId, Func<Frame, CancellationToken, ValueTask> sendFrame, int windowSize = DefaultWindowSize)
    {
        _streamId = streamId;
        _sendFrame = sendFrame;
        _receiveWindow = windowSize;
        _incomingFrames = Channel.CreateBounded<Frame>(new BoundedChannelOptions(256)
        {
            SingleWriter = false,
            SingleReader = true,
            AllowSynchronousContinuations = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        _readPipe = new Pipe(new PipeOptions(
            pool: MemoryPool<byte>.Shared,
            minimumSegmentSize: 8192
        ));
    }

    /// <summary>
    /// 向流写入数据，将数据封装为 DATA 帧发送
    /// </summary>
    /// <param name="data">要写入的数据</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">流已释放</exception>
    /// <exception cref="InvalidOperationException">流已关闭写入</exception>
    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        ThrowIfDisposed();
        if (_writeCompleted)
            throw new InvalidOperationException("Stream is write-completed");

        var frame = new Frame(CommandType.Data, _streamId, data);
        await _sendFrame(frame, ct);
    }

    /// <summary>
    /// 从流读取数据，从内部 Pipe 中获取已缓冲的数据
    /// </summary>
    /// <param name="buffer">目标缓冲区</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>读取的字节数，0 表示流结束</returns>
    /// <exception cref="ObjectDisposedException">流已释放</exception>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        ThrowIfDisposed();

        var readResult = await _readPipe.Reader.ReadAsync(ct);
        var readable = readResult.Buffer;

        if (readable.IsEmpty && readResult.IsCompleted)
        {
            _readPipe.Reader.AdvanceTo(readable.End);
            return 0;
        }

        var toCopy = (int)Math.Min(buffer.Length, readable.Length);
        readable.Slice(0, toCopy).CopyTo(buffer.Span);
        _readPipe.Reader.AdvanceTo(readable.GetPosition(toCopy));

        return toCopy;
    }

    /// <summary>
    /// 接收帧并写入内部管道
    /// DATA 帧的 Payload 写入 Pipe 供 ReadAsync 消费
    /// FIN 帧关闭读取端，RST 帧同时关闭读写端
    /// </summary>
    /// <param name="frame">接收到的帧</param>
    /// <param name="ct">取消令牌</param>
    internal async ValueTask ReceiveFrameAsync(Frame frame, CancellationToken ct)
    {
        if (frame.IsFin)
        {
            _readCompleted = true;
            _incomingFrames.Writer.TryComplete();
            await _readPipe.Writer.CompleteAsync();
            return;
        }

        if (frame.IsRst)
        {
            _readCompleted = true;
            _writeCompleted = true;
            _incomingFrames.Writer.TryComplete();
            await _readPipe.Writer.CompleteAsync();
            return;
        }

        if (frame.Payload.Length > 0)
        {
            var span = _readPipe.Writer.GetSpan(frame.Payload.Length);
            frame.Payload.Span.CopyTo(span);
            _readPipe.Writer.Advance(frame.Payload.Length);
            await _readPipe.Writer.FlushAsync(ct);
        }
    }

    /// <summary>
    /// 关闭写入端（发送 FIN 帧）
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">流已释放</exception>
    public async ValueTask CloseWriteAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        if (_writeCompleted) return;
        _writeCompleted = true;

        var finFrame = new Frame(CommandType.Data, _streamId, ReadOnlyMemory<byte>.Empty, FrameFlags.Fin);
        await _sendFrame(finFrame, ct);
    }

    /// <summary>
    /// 重置流（发送 RST 帧），同时关闭读写端
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">流已释放</exception>
    public async ValueTask ResetAsync(CancellationToken ct)
    {
        ThrowIfDisposed();
        _readCompleted = true;
        _writeCompleted = true;

        var rstFrame = new Frame(CommandType.Data, _streamId, ReadOnlyMemory<byte>.Empty, FrameFlags.Rst);
        await _sendFrame(rstFrame, ct);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放资源，完成内部 Pipe 和 Channel
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        _incomingFrames.Writer.TryComplete();

        try
        {
            if (!_readCompleted)
                await _readPipe.Writer.CompleteAsync();
            await _readPipe.Reader.CompleteAsync();
        }
        catch { } // Expected on stream shutdown
    }
}
