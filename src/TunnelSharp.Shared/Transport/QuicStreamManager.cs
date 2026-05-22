using System.Collections.Concurrent;
using System.Net.Quic;
using System.Runtime.Versioning;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Transport;

[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macOS")]
[SupportedOSPlatform("windows")]
public sealed class QuicStreamManager : IAsyncDisposable
{
    private readonly QuicConnection _connection;
    private readonly ConcurrentDictionary<uint, QuicStreamAdapter> _streams = new();
    private int _nextStreamId;
    private bool _disposed;

    public event Func<QuicStreamAdapter, ValueTask>? OnStreamCreated;

    public int ActiveStreamCount => _streams.Count;

    public QuicStreamManager(QuicConnection connection)
    {
        _connection = connection ?? throw new ArgumentNullException(nameof(connection));
        _nextStreamId = 1;
    }

    public async Task<QuicStreamAdapter> OpenStreamAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        var stream = await _connection.OpenOutboundStreamAsync(QuicStreamType.Bidirectional, ct);
        var streamId = (uint)Interlocked.Add(ref _nextStreamId, 2);

        var adapter = new QuicStreamAdapter(stream, streamId);
        _streams[streamId] = adapter;

        if (OnStreamCreated != null)
        {
            await OnStreamCreated(adapter);
        }

        return adapter;
    }

    public async Task AcceptStreamsAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        try
        {
            var streamId = 0u;

            while (!ct.IsCancellationRequested)
            {
                var stream = await _connection.AcceptInboundStreamAsync(ct);
                streamId += 2;
                var adapter = new QuicStreamAdapter(stream, streamId);
                _streams[streamId] = adapter;

                if (OnStreamCreated != null)
                {
                    await OnStreamCreated(adapter);
                }
            }
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (QuicException) { } // Expected on connection shutdown
    }

    public bool TryGetStream(uint streamId, out QuicStreamAdapter? stream)
    {
        return _streams.TryGetValue(streamId, out stream);
    }

    public async ValueTask CloseStreamAsync(uint streamId)
    {
        if (_streams.TryRemove(streamId, out var stream))
        {
            await stream.DisposeAsync();
        }
    }

    public async ValueTask CloseAllStreamsAsync()
    {
        foreach (var stream in _streams.Values)
        {
            await stream.DisposeAsync();
        }
        _streams.Clear();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await CloseAllStreamsAsync();
    }
}
