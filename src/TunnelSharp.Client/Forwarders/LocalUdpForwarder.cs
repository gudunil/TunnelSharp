using System.Buffers;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Configuration;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Client.Forwarders;

/// <summary>
/// 本地 UDP 转发器，从多路复用流接收帧并转发到本地 UDP 服务
/// 同时接收本地 UDP 服务的响应并写回多路复用流
/// </summary>
public sealed class LocalUdpForwarder : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly MultiplexedStream _stream;
    private readonly UdpOptimizationSelector? _optimizationSelector;
    private readonly UdpOptimizationMode _optimizationMode;
    private readonly ILogger<LocalUdpForwarder>? _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _receiveFromStreamTask;
    private readonly Task _receiveFromSocketTask;
    private bool _disposed;

    /// <summary>
    /// 默认缓冲区大小：65536 字节
    /// </summary>
    public const int DefaultBufferSize = 65536;

    /// <summary>
    /// 获取流 ID
    /// </summary>
    public uint StreamId => _stream.StreamId;

    /// <summary>
    /// 获取是否正在运行
    /// </summary>
    public bool IsRunning => !_cts.Token.IsCancellationRequested && !_disposed;

    /// <summary>
    /// 获取优化模式
    /// </summary>
    public UdpOptimizationMode OptimizationMode => _optimizationMode;

    /// <summary>
    /// 创建本地 UDP 转发器
    /// </summary>
    /// <param name="stream">多路复用流</param>
    /// <param name="optimizationMode">UDP 优化模式</param>
    /// <param name="optimizationSelector">优化选择器（可选）</param>
    /// <param name="logger">日志记录器</param>
    public LocalUdpForwarder(
        MultiplexedStream stream,
        UdpOptimizationMode optimizationMode = UdpOptimizationMode.Default,
        UdpOptimizationSelector? optimizationSelector = null,
        ILogger<LocalUdpForwarder>? logger = null)
    {
        _stream = stream;
        _optimizationMode = optimizationMode;
        _optimizationSelector = optimizationSelector;
        _logger = logger;

        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

        if (_optimizationSelector != null)
        {
            _optimizationSelector.ApplyOptimization(_socket, _optimizationMode);
            _logger?.LogInformation("Local UDP forwarder created with {Mode} optimization mode", _optimizationMode);
        }

        _receiveFromStreamTask = ReceiveFromStreamLoopAsync(_cts.Token);
        _receiveFromSocketTask = ReceiveFromSocketLoopAsync(_cts.Token);
    }

    /// <summary>
    /// 从多路复用流接收数据的循环
    /// 解析帧载荷并转发到本地 UDP 服务
    /// </summary>
    private async Task ReceiveFromStreamLoopAsync(CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(DefaultBufferSize);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var bytesRead = await _stream.ReadAsync(buffer, ct);
                if (bytesRead == 0)
                {
                    _logger?.LogDebug("Stream {StreamId} closed", _stream.StreamId);
                    break;
                }

                var payload = buffer.AsMemory(0, bytesRead);
                await ProcessStreamPayloadAsync(payload, ct);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error receiving from stream {StreamId}", _stream.StreamId);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 处理从流接收到的载荷
    /// 解析目标端点和数据，然后发送到本地 UDP 服务
    /// </summary>
    private async Task ProcessStreamPayloadAsync(ReadOnlyMemory<byte> payload, CancellationToken ct)
    {
        try
        {
            var (targetEndpoint, data) = ParseUdpFramePayload(payload);

            _logger?.LogDebug(
                "Forwarding UDP packet to {TargetEndpoint}, {Bytes} bytes",
                targetEndpoint,
                data.Length);

            await _socket.SendToAsync(data, SocketFlags.None, targetEndpoint, ct);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error processing stream payload");
        }
    }

    /// <summary>
    /// 从本地 Socket 接收响应的循环
    /// 将响应数据写回多路复用流
    /// </summary>
    private async Task ReceiveFromSocketLoopAsync(CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(DefaultBufferSize);

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await _socket.ReceiveFromAsync(buffer, SocketFlags.None, new IPEndPoint(IPAddress.Any, 0), ct);
                var remoteEndpoint = (IPEndPoint)result.RemoteEndPoint!;
                var receivedBytes = result.ReceivedBytes;

                if (receivedBytes == 0)
                    continue;

                var data = buffer.AsMemory(0, receivedBytes);
                var responsePayload = BuildUdpFramePayload(data, remoteEndpoint);

                await _stream.WriteAsync(responsePayload, ct);

                _logger?.LogDebug(
                    "UDP response received from {RemoteEndpoint}, {Bytes} bytes, forwarding to stream",
                    remoteEndpoint,
                    receivedBytes);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException ex) when (ex.SocketErrorCode == SocketError.OperationAborted)
        {
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error receiving from local socket");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 解析 UDP 帧载荷
    /// 格式: [AddressType:1][AddressLength:1][Address:Variable][Port:2][Data:Variable]
    /// AddressType: 0x01 = IPv4, 0x02 = IPv6
    /// </summary>
    private static (IPEndPoint Endpoint, ReadOnlyMemory<byte> Data) ParseUdpFramePayload(ReadOnlyMemory<byte> payload)
    {
        var span = payload.Span;
        var offset = 0;

        var addressType = span[offset++];
        var addressLength = span[offset++];

        var addressBytes = span.Slice(offset, addressLength).ToArray();
        offset += addressLength;

        var port = (ushort)((span[offset] << 8) | span[offset + 1]);
        offset += 2;

        IPAddress address = addressType switch
        {
            0x01 => new IPAddress(addressBytes),
            0x02 => new IPAddress(addressBytes),
            _ => throw new ArgumentException($"Unknown address type: {addressType}")
        };

        var data = payload.Slice(offset);

        return (new IPEndPoint(address, port), data);
    }

    /// <summary>
    /// 构建 UDP 帧载荷
    /// 格式: [AddressType:1][AddressLength:1][Address:Variable][Port:2][Data:Variable]
    /// </summary>
    private static ReadOnlyMemory<byte> BuildUdpFramePayload(ReadOnlyMemory<byte> data, IPEndPoint endpoint)
    {
        var addressBytes = endpoint.Address.GetAddressBytes();
        var addressType = endpoint.Address.AddressFamily == AddressFamily.InterNetwork ? (byte)0x01 : (byte)0x02;
        var portBytes = BitConverter.GetBytes((ushort)endpoint.Port);
        if (BitConverter.IsLittleEndian)
        {
            portBytes = [portBytes[1], portBytes[0]];
        }

        var totalLength = 1 + 1 + addressBytes.Length + 2 + data.Length;
        var buffer = ArrayPool<byte>.Shared.Rent(totalLength);
        var span = buffer.AsSpan(0, totalLength);

        var offset = 0;
        span[offset++] = addressType;
        span[offset++] = (byte)addressBytes.Length;
        addressBytes.CopyTo(span.Slice(offset, addressBytes.Length));
        offset += addressBytes.Length;
        span[offset++] = portBytes[0];
        span[offset++] = portBytes[1];
        data.Span.CopyTo(span.Slice(offset, data.Length));

        return buffer.AsMemory(0, totalLength);
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await _cts.CancelAsync();

        try
        {
            await Task.WhenAll(_receiveFromStreamTask, _receiveFromSocketTask).WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
        }
        catch (OperationCanceledException)
        {
        }
        catch (AggregateException)
        {
        }

        await _stream.DisposeAsync();
        _socket.Dispose();
        _cts.Dispose();
    }
}
