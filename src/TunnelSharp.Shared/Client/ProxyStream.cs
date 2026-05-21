using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Client;

/// <summary>
/// 代理流，封装多路复用虚拟流
/// </summary>
public sealed class ProxyStream : IAsyncDisposable
{
    private readonly MultiplexedStream _stream;
    private bool _disposed;

    /// <summary>
    /// 流 ID
    /// </summary>
    public uint StreamId => _stream.StreamId;

    /// <summary>
    /// 创建代理流
    /// </summary>
    public ProxyStream(MultiplexedStream stream)
    {
        _stream = stream;
    }

    /// <summary>
    /// 获取底层虚拟流
    /// </summary>
    public MultiplexedStream Stream => _stream;

    /// <summary>
    /// 写入数据
    /// </summary>
    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        return _stream.WriteAsync(data, ct);
    }

    /// <summary>
    /// 读取数据
    /// </summary>
    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        return _stream.ReadAsync(buffer, ct);
    }

    /// <summary>
    /// 关闭写入端
    /// </summary>
    public ValueTask CloseWriteAsync(CancellationToken ct)
    {
        return _stream.CloseWriteAsync(ct);
    }

    /// <summary>
    /// 重置流
    /// </summary>
    public ValueTask ResetAsync(CancellationToken ct)
    {
        return _stream.ResetAsync(ct);
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _stream.DisposeAsync();
    }
}
