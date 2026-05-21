using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Models;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Configuration;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// UDP 代理服务端，负责 UDP 包的接收、会话映射和转发到多路复用层
/// 使用 Socket 接收 UDP 数据报，通过会话管理器映射到虚拟流
/// </summary>
public sealed class UdpProxy : IAsyncDisposable
{
    private readonly Socket _socket;
    private readonly UdpSessionManager _sessionManager;
    private readonly Multiplexer _multiplexer;
    private readonly UdpOptimizationSelector? _optimizationSelector;
    private readonly UdpOptimizationMode _optimizationMode;
    private readonly ILogger<UdpProxy>? _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _receiveTask;
    private readonly ConcurrentDictionary<uint, MultiplexedStream> _sessionStreams = new();
    private bool _disposed;

    /// <summary>
    /// 默认 UDP 缓冲区大小：65536 字节（最大 UDP 数据报大小）
    /// </summary>
    public const int DefaultBufferSize = 65536;

    /// <summary>
    /// 获取监听端点
    /// </summary>
    public IPEndPoint LocalEndpoint { get; }

    /// <summary>
    /// 获取是否正在运行
    /// </summary>
    public bool IsRunning => !_cts.Token.IsCancellationRequested && !_disposed;

    /// <summary>
    /// 获取活跃会话数量
    /// </summary>
    public int ActiveSessionCount => _sessionManager.ActiveSessionCount;

    /// <summary>
    /// 获取优化模式
    /// </summary>
    public UdpOptimizationMode OptimizationMode => _optimizationMode;

    /// <summary>
    /// 创建 UDP 代理
    /// </summary>
    /// <param name="listenEndpoint">监听端点</param>
    /// <param name="sessionManager">会话管理器</param>
    /// <param name="multiplexer">多路复用器</param>
    /// <param name="optimizationMode">UDP 优化模式</param>
    /// <param name="optimizationSelector">优化选择器（可选）</param>
    /// <param name="logger">日志记录器</param>
    public UdpProxy(
        IPEndPoint listenEndpoint,
        UdpSessionManager sessionManager,
        Multiplexer multiplexer,
        UdpOptimizationMode optimizationMode = UdpOptimizationMode.Default,
        UdpOptimizationSelector? optimizationSelector = null,
        ILogger<UdpProxy>? logger = null)
    {
        LocalEndpoint = listenEndpoint;
        _sessionManager = sessionManager;
        _multiplexer = multiplexer;
        _optimizationMode = optimizationMode;
        _optimizationSelector = optimizationSelector;
        _logger = logger;

        _socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        _socket.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

        if (_optimizationSelector != null)
        {
            _optimizationSelector.ApplyOptimization(_socket, _optimizationMode);
            _logger?.LogInformation("UDP proxy created with {Mode} optimization mode", _optimizationMode);
        }

        _socket.Bind(listenEndpoint);

        _receiveTask = ReceiveLoopAsync(_cts.Token);
    }

    /// <summary>
    /// UDP 数据报接收循环
    /// 持续接收 UDP 数据报，根据源地址查找或创建会话，并转发到多路复用层
    /// </summary>
    private async Task ReceiveLoopAsync(CancellationToken ct)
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

                await ProcessDatagramAsync(buffer.AsMemory(0, receivedBytes), remoteEndpoint, ct);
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
            _logger?.LogError(ex, "UDP receive loop error");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 处理接收到的 UDP 数据报
    /// </summary>
    /// <param name="data">数据内容</param>
    /// <param name="clientEndpoint">客户端端点</param>
    /// <param name="ct">取消令牌</param>
    private async Task ProcessDatagramAsync(ReadOnlyMemory<byte> data, IPEndPoint clientEndpoint, CancellationToken ct)
    {
        try
        {
            var session = _sessionManager.GetOrCreateSession(clientEndpoint, LocalEndpoint);

            var stream = await GetOrCreateStreamAsync(session, ct);

            var framePayload = BuildUdpFramePayload(data, clientEndpoint);
            var frame = new Frame(CommandType.Data, stream.StreamId, framePayload);
            await stream.WriteAsync(framePayload, ct);

            _logger?.LogDebug(
                "UDP datagram received from {ClientEndpoint}, session {SessionId}, {Bytes} bytes",
                clientEndpoint,
                session.SessionId,
                data.Length);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error processing UDP datagram from {ClientEndpoint}", clientEndpoint);
        }
    }

    /// <summary>
    /// 获取或创建会话对应的多路复用流
    /// </summary>
    private async ValueTask<MultiplexedStream> GetOrCreateStreamAsync(UdpSession session, CancellationToken ct)
    {
        if (_sessionStreams.TryGetValue(session.SessionId, out var existingStream))
        {
            return existingStream;
        }

        var newStream = await _multiplexer.OpenStreamAsync(ct);
        _sessionStreams[session.SessionId] = newStream;

        _logger?.LogDebug(
            "Created new multiplexed stream {StreamId} for UDP session {SessionId}",
            newStream.StreamId,
            session.SessionId);

        return newStream;
    }

    /// <summary>
    /// 构建 UDP 帧载荷
    /// 格式: [AddressType:1][AddressLength:1][Address:Variable][Port:2][Data:Variable]
    /// AddressType: 0x01 = IPv4, 0x02 = IPv6
    /// </summary>
    private ReadOnlyMemory<byte> BuildUdpFramePayload(ReadOnlyMemory<byte> data, IPEndPoint clientEndpoint)
    {
        var addressBytes = clientEndpoint.Address.GetAddressBytes();
        var addressType = clientEndpoint.Address.AddressFamily == AddressFamily.InterNetwork ? (byte)0x01 : (byte)0x02;
        var portBytes = BitConverter.GetBytes((ushort)clientEndpoint.Port);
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

    /// <summary>
    /// 从客户端接收响应数据并转发回 UDP 客户端
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <param name="data">响应数据</param>
    /// <param name="ct">取消令牌</param>
    public async ValueTask SendResponseAsync(uint sessionId, ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        ThrowIfDisposed();

        var session = _sessionManager.FindSession(sessionId);
        if (session == null)
        {
            _logger?.LogWarning("Session {SessionId} not found for response", sessionId);
            return;
        }

        var endpoint = session.Value.ClientEndpoint;
        await _socket.SendToAsync(data, SocketFlags.None, endpoint, ct);

        _sessionManager.TouchSession(sessionId);

        _logger?.LogDebug(
            "UDP response sent to {ClientEndpoint}, session {SessionId}, {Bytes} bytes",
            endpoint,
            sessionId,
            data.Length);
    }

    /// <summary>
    /// 解析 UDP 帧载荷
    /// </summary>
    /// <param name="payload">帧载荷</param>
    /// <returns>解析结果包含目标端点和数据</returns>
    public static (IPEndPoint Endpoint, ReadOnlyMemory<byte> Data) ParseUdpFramePayload(ReadOnlyMemory<byte> payload)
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
            await _receiveTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
        }
        catch (OperationCanceledException)
        {
        }

        foreach (var stream in _sessionStreams.Values)
        {
            await stream.DisposeAsync();
        }
        _sessionStreams.Clear();

        _socket.Dispose();
        _cts.Dispose();
    }
}
