namespace TunnelSharp.Shared.Protocol;

public interface IMultiplexedStream : IAsyncDisposable
{
    uint StreamId { get; }
    bool IsReadCompleted { get; }
    bool IsWriteCompleted { get; }
    
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);
    ValueTask CloseWriteAsync(CancellationToken ct);
    ValueTask ResetAsync(CancellationToken ct);
}
