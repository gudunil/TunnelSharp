using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Server;

public sealed class ProxyConnection : IAsyncDisposable
{
    private readonly MultiplexedStream _stream;
    private readonly ProxyMonitor? _monitor;
    private readonly ILogger _logger;
    private bool _disposed;

    public uint StreamId => _stream.StreamId;
    public MultiplexedStream Stream => _stream;

    public ProxyConnection(MultiplexedStream stream, ProxyMonitor? monitor = null, ILogger? logger = null)
    {
        _stream = stream;
        _monitor = monitor;
        _logger = logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger<ProxyConnection>.Instance;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await _stream.DisposeAsync();
    }
}
