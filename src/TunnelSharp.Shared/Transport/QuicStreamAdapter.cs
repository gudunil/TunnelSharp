using System.IO.Pipelines;
using System.Net.Quic;
using System.Runtime.Versioning;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Transport;

[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macOS")]
[SupportedOSPlatform("windows")]
public sealed class QuicStreamAdapter : IAsyncDisposable
{
    private readonly QuicStream _stream;
    private readonly PipeReader _reader;
    private readonly PipeWriter _writer;
    private bool _disposed;

    public event Func<Frame, ValueTask>? OnFrameReceived;

    public uint StreamId { get; }

    public QuicStreamAdapter(QuicStream stream, uint streamId)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        StreamId = streamId;
        _reader = PipeReader.Create(stream);
        _writer = PipeWriter.Create(stream);
    }

    public async Task RunReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await _reader.ReadAsync(ct);
                var buffer = result.Buffer;

                while (FrameReader.TryParseFrame(ref buffer, out var frame))
                {
                    if (OnFrameReceived != null)
                    {
                        await OnFrameReceived(frame);
                    }
                }

                _reader.AdvanceTo(buffer.Start, buffer.End);

                if (result.IsCompleted)
                    break;
            }
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (QuicException) { } // Expected on connection shutdown
        catch (IOException) { } // Expected on connection shutdown
        finally
        {
            await _reader.CompleteAsync();
        }
    }

    public async ValueTask SendFrameAsync(Frame frame, CancellationToken ct)
    {
        ThrowIfDisposed();

        FrameWriter.WriteFrame(_writer, in frame);
        await _writer.FlushAsync(ct);
    }

    public async ValueTask SendDataAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        ThrowIfDisposed();

        var span = _writer.GetSpan(data.Length);
        data.Span.CopyTo(span);
        _writer.Advance(data.Length);
        await _writer.FlushAsync(ct);
    }

    public async ValueTask CloseWriteAsync()
    {
        await _writer.CompleteAsync();
    }

    public async ValueTask CloseReadAsync()
    {
        await _reader.CompleteAsync();
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            await _reader.CompleteAsync();
            await _writer.CompleteAsync();
        }
        catch { } // Expected on connection shutdown

        await _stream.DisposeAsync();
    }
}
