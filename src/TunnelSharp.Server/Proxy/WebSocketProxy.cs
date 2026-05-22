using System.Buffers;
using System.IO.Pipelines;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Server.Proxy;

public sealed class WebSocketProxy : IAsyncDisposable
{
    private readonly IDuplexPipe _connection;
    private readonly IMultiplexedStream _multiplexedStream;
    private readonly WebSocketRouteMatcher _routeMatcher;
    private readonly CancellationTokenSource _cts;
    private readonly Pipe _sendPipe;
    private readonly Pipe _receivePipe;
    private readonly List<byte[]> _fragmentedPayloads;
    private WebSocketOpcode _fragmentedOpcode;
    private bool _isFragmented;
    private bool _disposed;
    private Task? _receiveLoopTask;
    private Task? _sendLoopTask;

    public event Func<string, ReadOnlyMemory<byte>, CancellationToken, ValueTask>? OnMessageReceived;
    public event Func<string, Exception, ValueTask>? OnError;
    public event Func<string, ValueTask>? OnConnected;
    public event Func<string, ValueTask>? OnDisconnected;

    public string ClientId { get; private set; } = string.Empty;
    public string Path { get; private set; } = string.Empty;
    public bool IsConnected { get; private set; }

    public WebSocketProxy(IDuplexPipe connection, IMultiplexedStream multiplexedStream, WebSocketRouteMatcher routeMatcher)
    {
        _connection = connection;
        _multiplexedStream = multiplexedStream;
        _routeMatcher = routeMatcher;
        _cts = new CancellationTokenSource();
        _sendPipe = new Pipe(new PipeOptions(pool: MemoryPool<byte>.Shared, minimumSegmentSize: 8192));
        _receivePipe = new Pipe(new PipeOptions(pool: MemoryPool<byte>.Shared, minimumSegmentSize: 8192));
        _fragmentedPayloads = new List<byte[]>();
        _fragmentedOpcode = WebSocketOpcode.Binary;
        _isFragmented = false;
    }

    public async ValueTask<bool> StartAsync(CancellationToken ct = default)
    {
        try
        {
            var handshakeSuccess = await WebSocketHandshake.TryHandleHandshakeAsync(
                _connection.Input, 
                _connection.Output, 
                ct);

            if (!handshakeSuccess)
                return false;

            var path = ExtractPathFromHandshake();
            if (path == null)
                return false;

            var matchResult = _routeMatcher.Match(path);
            if (matchResult == null)
                return false;

            ClientId = matchResult.Value.ClientId;
            Path = path;
            IsConnected = true;

            _receiveLoopTask = ReceiveLoopAsync(_cts.Token);
            _sendLoopTask = SendLoopAsync(_cts.Token);

            if (OnConnected != null)
                await OnConnected(ClientId);

            return true;
        }
        catch (Exception ex)
        {
            if (OnError != null)
                await OnError(ClientId, ex);
            return false;
        }
    }

    private string? ExtractPathFromHandshake()
    {
        return Path;
    }

    public async ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        
        var frame = WebSocketFrameWriter.CreateBinaryFrame(data);
        await WebSocketFrameWriter.WriteAndFlushAsync(_connection.Output, frame, ct);
    }

    public async ValueTask SendTextAsync(ReadOnlyMemory<byte> data, CancellationToken ct = default)
    {
        ThrowIfDisposed();
        
        var frame = WebSocketFrameWriter.CreateTextFrame(data);
        await WebSocketFrameWriter.WriteAndFlushAsync(_connection.Output, frame, ct);
    }

    public async ValueTask CloseAsync(ushort code = 1000, string? reason = null, CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var closeFrame = WebSocketFrameWriter.CreateCloseFrame(code, reason);
        await WebSocketFrameWriter.WriteAndFlushAsync(_connection.Output, closeFrame, ct);
        
        IsConnected = false;
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsConnected)
            {
                var frame = await WebSocketFrameReader.ReadFrameAsync(_connection.Input, ct);
                
                if (frame == null)
                {
                    IsConnected = false;
                    break;
                }

                await ProcessFrameAsync(frame.Value, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (OnError != null)
                await OnError(ClientId, ex);
        }
        finally
        {
            IsConnected = false;
            
            if (OnDisconnected != null)
                await OnDisconnected(ClientId);
        }
    }

    private async ValueTask ProcessFrameAsync(WebSocketFrame frame, CancellationToken ct)
    {
        switch (frame.Opcode)
        {
            case WebSocketOpcode.Text:
            case WebSocketOpcode.Binary:
                if (frame.Fin)
                {
                    await ForwardToMultiplexedStreamAsync(frame.Payload, ct);
                    
                    if (OnMessageReceived != null)
                        await OnMessageReceived(ClientId, frame.Payload, ct);
                }
                else
                {
                    StartFragmentation(frame.Opcode, frame.Payload);
                }
                break;

            case WebSocketOpcode.Continuation:
                if (_isFragmented)
                {
                    _fragmentedPayloads.Add(frame.Payload.ToArray());
                    
                    if (frame.Fin)
                    {
                        var completePayload = CombineFragmentedPayloads();
                        await ForwardToMultiplexedStreamAsync(completePayload, ct);
                        
                        if (OnMessageReceived != null)
                            await OnMessageReceived(ClientId, completePayload, ct);
                        
                        ResetFragmentation();
                    }
                }
                break;

            case WebSocketOpcode.Ping:
                await SendPongAsync(frame.Payload, ct);
                break;

            case WebSocketOpcode.Pong:
                break;

            case WebSocketOpcode.Close:
                await HandleCloseFrameAsync(frame, ct);
                break;
        }
    }

    private void StartFragmentation(WebSocketOpcode opcode, ReadOnlyMemory<byte> payload)
    {
        _isFragmented = true;
        _fragmentedOpcode = opcode;
        _fragmentedPayloads.Clear();
        _fragmentedPayloads.Add(payload.ToArray());
    }

    private void ResetFragmentation()
    {
        _isFragmented = false;
        _fragmentedPayloads.Clear();
    }

    private ReadOnlyMemory<byte> CombineFragmentedPayloads()
    {
        var totalLength = _fragmentedPayloads.Sum(p => p.Length);
        var buffer = ArrayPool<byte>.Shared.Rent(totalLength);
        
        var offset = 0;
        foreach (var payload in _fragmentedPayloads)
        {
            payload.CopyTo(buffer.AsSpan(offset));
            offset += payload.Length;
        }

        var result = buffer.AsMemory(0, totalLength);
        ArrayPool<byte>.Shared.Return(buffer);
        return result;
    }

    private async ValueTask ForwardToMultiplexedStreamAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        const int maxChunkSize = Frame.MaxPayloadSize;
        var offset = 0;

        while (offset < data.Length)
        {
            var chunkSize = Math.Min(maxChunkSize, data.Length - offset);
            var chunk = data.Slice(offset, chunkSize);
            
            await _multiplexedStream.WriteAsync(chunk, ct);
            offset += chunkSize;
        }
    }

    private async ValueTask SendPongAsync(ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        var pongFrame = WebSocketFrameWriter.CreatePongFrame(payload);
        await WebSocketFrameWriter.WriteAndFlushAsync(_connection.Output, pongFrame, ct);
    }

    private async ValueTask HandleCloseFrameAsync(WebSocketFrame frame, CancellationToken ct)
    {
        ushort? closeCode = null;
        string? reason = null;

        if (frame.Payload.Length >= 2)
        {
            closeCode = (ushort)((frame.Payload.Span[0] << 8) | frame.Payload.Span[1]);
            
            if (frame.Payload.Length > 2)
            {
                reason = System.Text.Encoding.UTF8.GetString(frame.Payload.Span.Slice(2));
            }
        }

        var closeFrame = WebSocketFrameWriter.CreateCloseFrame(closeCode, reason);
        await WebSocketFrameWriter.WriteAndFlushAsync(_connection.Output, closeFrame, ct);
        
        IsConnected = false;
    }

    private async Task SendLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsConnected)
            {
                var buffer = new byte[8192];
                var bytesRead = await _multiplexedStream.ReadAsync(buffer, ct);
                
                if (bytesRead == 0)
                    break;

                var data = buffer.AsMemory(0, bytesRead);
                var frame = WebSocketFrameWriter.CreateBinaryFrame(data);
                await WebSocketFrameWriter.WriteAndFlushAsync(_connection.Output, frame, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (OnError != null)
                await OnError(ClientId, ex);
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await _cts.CancelAsync();

        try
        {
            if (_receiveLoopTask != null)
                await _receiveLoopTask.WaitAsync(TimeSpan.FromSeconds(5));
            
            if (_sendLoopTask != null)
                await _sendLoopTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch
        {
        }

        _cts.Dispose();
        await _sendPipe.Reader.CompleteAsync();
        await _sendPipe.Writer.CompleteAsync();
        await _receivePipe.Reader.CompleteAsync();
        await _receivePipe.Writer.CompleteAsync();
    }
}
