using System.IO.Pipelines;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// MultiplexedStream 的扩展方法
/// </summary>
public static class MultiplexedStreamExtensions
{
    /// <summary>
    /// 将 MultiplexedStream 转换为 Stream，用于 PipeReader/PipeWriter
    /// </summary>
    /// <param name="stream">多路复用流</param>
    /// <returns>包装的 Stream</returns>
    public static Stream AsStream(this MultiplexedStream stream)
    {
        return new MultiplexedStreamWrapper(stream);
    }

    /// <summary>
    /// 将 MultiplexedStream 转换为 PipeReader
    /// </summary>
    /// <param name="stream">多路复用流</param>
    /// <returns>PipeReader</returns>
    public static PipeReader AsPipeReader(this MultiplexedStream stream)
    {
        return PipeReader.Create(stream.AsStream());
    }

    /// <summary>
    /// 将 MultiplexedStream 转换为 PipeWriter
    /// </summary>
    /// <param name="stream">多路复用流</param>
    /// <returns>PipeWriter</returns>
    public static PipeWriter AsPipeWriter(this MultiplexedStream stream)
    {
        return PipeWriter.Create(stream.AsStream());
    }
}

/// <summary>
/// MultiplexedStream 的 Stream 包装器
/// </summary>
internal sealed class MultiplexedStreamWrapper : Stream
{
    private readonly MultiplexedStream _stream;

    /// <summary>
    /// 创建包装器
    /// </summary>
    public MultiplexedStreamWrapper(MultiplexedStream stream)
    {
        _stream = stream;
    }

    /// <inheritdoc/>
    public override bool CanRead => !_stream.IsReadCompleted;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => !_stream.IsWriteCompleted;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush() { }

    /// <inheritdoc/>
    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException("Use ReadAsync instead");
    }

    /// <inheritdoc/>
    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        return await _stream.ReadAsync(buffer, cancellationToken);
    }

    /// <inheritdoc/>
    public override async Task<int> ReadAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        return await _stream.ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void SetLength(long value)
    {
        throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        throw new NotSupportedException("Use WriteAsync instead");
    }

    /// <inheritdoc/>
    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        await _stream.WriteAsync(buffer, cancellationToken);
    }

    /// <inheritdoc/>
    public override async Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        await _stream.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
    }

    /// <inheritdoc/>
    public override void Close()
    {
        base.Close();
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
    }

    /// <inheritdoc/>
    public override ValueTask DisposeAsync()
    {
        return _stream.DisposeAsync();
    }
}
