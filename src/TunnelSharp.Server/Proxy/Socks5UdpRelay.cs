using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// SOCKS5 UDP 中继实现。
/// </summary>
/// <remarks>
/// 实现 SOCKS5 UDP ASSOCIATE 命令（RFC 1928 第 7 节）。
/// UDP 数据包格式：
/// <list type="bullet">
///   <item><description>2 字节：保留（必须为 0）</description></item>
///   <item><description>1 字节：分片号（0 表示未分片）</description></item>
///   <item><description>1 字节：地址类型（ATYP）</description></item>
///   <item><description>可变长度：目标地址</description></item>
///   <item><description>2 字节：目标端口</description></item>
///   <item><description>可变长度：数据负载</description></item>
/// </list>
/// 使用 <see cref="ArrayPool{T}.Shared"/> 分配缓冲区以减少 GC 压力。
/// </remarks>
public sealed class Socks5UdpRelay : IAsyncDisposable
{
    private readonly Socket _udpSocket;
    private readonly Func<string, ushort, CancellationToken, ValueTask<Stream?>> _createUpstreamStream;
    private readonly ILogger? _logger;
    private readonly CancellationTokenSource _cts = new();
    private readonly Dictionary<IPEndPoint, UdpTunnel> _tunnels = new();
    private bool _disposed;
    private Task? _receiveTask;

    /// <summary>
    /// 获取 UDP 中继监听的本地端口。
    /// </summary>
    public int LocalPort { get; private set; }

    /// <summary>
    /// 初始化 <see cref="Socks5UdpRelay"/> 的新实例。
    /// </summary>
    /// <param name="createUpstreamStream">
    /// 创建上游流的委托。接收目标主机、端口和取消令牌，返回到目标的流。
    /// </param>
    /// <param name="logger">可选的日志记录器。</param>
    public Socks5UdpRelay(
        Func<string, ushort, CancellationToken, ValueTask<Stream?>> createUpstreamStream,
        ILogger? logger = null)
    {
        _createUpstreamStream = createUpstreamStream;
        _logger = logger;
        _udpSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
    }

    /// <summary>
    /// 启动 UDP 中继。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    /// <returns>中继监听的端口号。</returns>
    public async Task<int> StartAsync(CancellationToken ct)
    {
        _udpSocket.Bind(new IPEndPoint(IPAddress.Any, 0));
        LocalPort = ((IPEndPoint)_udpSocket.LocalEndPoint!).Port;

        _receiveTask = ReceiveLoopAsync(_cts.Token);

        return LocalPort;
    }

    /// <summary>
    /// 等待 UDP 中继完成。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    /// <returns>表示异步操作的任务。</returns>
    /// <remarks>
    /// 此方法会阻塞直到取消令牌被触发。
    /// </remarks>
    public Task WaitForCompletionAsync(CancellationToken ct)
    {
        return Task.Delay(Timeout.Infinite, ct);
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        var remoteEndPoint = new IPEndPoint(IPAddress.Any, 0) as EndPoint;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var result = await _udpSocket.ReceiveMessageFromAsync(
                    buffer,
                    SocketFlags.None,
                    remoteEndPoint,
                    ct);

                var sender = (IPEndPoint)result.RemoteEndPoint;
                var bytesRead = result.ReceivedBytes;

                if (bytesRead < 10)
                {
                    _logger?.LogWarning("UDP packet too short from {Sender}", sender);
                    continue;
                }

                try
                {
                    var packet = ParseUdpPacket(buffer.AsSpan(0, bytesRead));
                    if (packet == null)
                    {
                        _logger?.LogWarning("Failed to parse UDP packet from {Sender}", sender);
                        continue;
                    }

                    await HandleUdpPacketAsync(sender, packet, ct);
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Error processing UDP packet from {Sender}", sender);
                }
            }
        }
        catch (OperationCanceledException) { } // Expected on proxy connection shutdown
        catch (SocketException) { } // Expected on proxy connection shutdown
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static Socks5UdpPacket? ParseUdpPacket(ReadOnlySpan<byte> data)
    {
        if (data.Length < 10)
            return null;

        var reserved = (ushort)((data[0] << 8) | data[1]);
        if (reserved != 0)
            return null;

        var fragment = data[2];
        var addressType = data[3];

        string? targetHost;
        int headerLength;

        switch (addressType)
        {
            case 0x01:
                if (data.Length < 10)
                    return null;
                var ipv4 = new IPAddress(data.Slice(4, 4));
                targetHost = ipv4.ToString();
                headerLength = 10;
                break;

            case 0x03:
                var domainLen = data[4];
                if (data.Length < 7 + domainLen)
                    return null;
                targetHost = Encoding.UTF8.GetString(data.Slice(5, domainLen));
                headerLength = 7 + domainLen;
                break;

            case 0x04:
                if (data.Length < 22)
                    return null;
                var ipv6 = new IPAddress(data.Slice(4, 16));
                targetHost = ipv6.ToString();
                headerLength = 22;
                break;

            default:
                return null;
        }

        var port = (ushort)((data[headerLength - 2] << 8) | data[headerLength - 1]);
        var payload = data.Slice(headerLength).ToArray();

        return new Socks5UdpPacket(targetHost, port, payload, fragment);
    }

    private async Task HandleUdpPacketAsync(
        IPEndPoint sender,
        Socks5UdpPacket packet,
        CancellationToken ct)
    {
        if (!_tunnels.TryGetValue(sender, out var tunnel))
        {
            tunnel = new UdpTunnel(sender, _udpSocket, _createUpstreamStream, _logger);
            _tunnels[sender] = tunnel;
            _ = tunnel.RunAsync(ct);
        }

        await tunnel.SendToUpstreamAsync(packet.TargetHost, packet.TargetPort, packet.Payload, ct);
    }

    /// <summary>
    /// 释放 UDP 中继资源。
    /// </summary>
    /// <returns>表示异步操作的任务。</returns>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await _cts.CancelAsync();
        _cts.Dispose();

        try { _udpSocket.Dispose(); } catch { } // Expected on proxy connection shutdown

        foreach (var tunnel in _tunnels.Values)
        {
            await tunnel.DisposeAsync();
        }
        _tunnels.Clear();
    }

    private sealed class UdpTunnel : IAsyncDisposable
    {
        private readonly IPEndPoint _clientEndPoint;
        private readonly Socket _udpSocket;
        private readonly Func<string, ushort, CancellationToken, ValueTask<Stream?>> _createUpstreamStream;
        private readonly ILogger? _logger;
        private Stream? _upstreamStream;
        private readonly CancellationTokenSource _cts = new();
        private bool _disposed;

        public UdpTunnel(
            IPEndPoint clientEndPoint,
            Socket udpSocket,
            Func<string, ushort, CancellationToken, ValueTask<Stream?>> createUpstreamStream,
            ILogger? logger)
        {
            _clientEndPoint = clientEndPoint;
            _udpSocket = udpSocket;
            _createUpstreamStream = createUpstreamStream;
            _logger = logger;
        }

        public async Task RunAsync(CancellationToken ct)
        {
            try
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct, _cts.Token);
                var buffer = ArrayPool<byte>.Shared.Rent(65536);

                try
                {
                    while (!linkedCts.Token.IsCancellationRequested)
                    {
                        if (_upstreamStream == null)
                            break;

                        var bytesRead = await _upstreamStream.ReadAsync(buffer.AsMemory(), linkedCts.Token);
                        if (bytesRead == 0)
                            break;

                        await SendToClientAsync("0.0.0.0", 0, buffer.AsSpan(0, bytesRead).ToArray(), linkedCts.Token);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
            catch (OperationCanceledException) { } // Expected on proxy connection shutdown
            catch (Exception ex)
            {
                _logger?.LogError(ex, "UDP tunnel error for {Client}", _clientEndPoint);
            }
        }

        public async Task SendToUpstreamAsync(string host, ushort port, byte[] data, CancellationToken ct)
        {
            try
            {
                _upstreamStream ??= await _createUpstreamStream(host, port, ct);

                if (_upstreamStream == null)
                {
                    _logger?.LogWarning("Failed to create upstream stream for UDP tunnel to {Host}:{Port}", host, port);
                    return;
                }

                await _upstreamStream.WriteAsync(data, ct);
                await _upstreamStream.FlushAsync(ct);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error sending UDP data upstream to {Host}:{Port}", host, port);
            }
        }

        private async Task SendToClientAsync(string host, ushort port, byte[] data, CancellationToken ct)
        {
            var header = BuildUdpHeader(host, port);
            var packet = new byte[header.Length + data.Length];

            Buffer.BlockCopy(header, 0, packet, 0, header.Length);
            Buffer.BlockCopy(data, 0, packet, header.Length, data.Length);

            await _udpSocket.SendToAsync(packet, _clientEndPoint, ct);
        }

        private static byte[] BuildUdpHeader(string host, ushort port)
        {
            if (IPAddress.TryParse(host, out var ipAddress))
            {
                var addrBytes = ipAddress.GetAddressBytes();
                if (addrBytes.Length == 4)
                {
                    var header = new byte[10];
                    header[0] = 0x00;
                    header[1] = 0x00;
                    header[2] = 0x00;
                    header[3] = 0x01;
                    Buffer.BlockCopy(addrBytes, 0, header, 4, 4);
                    header[8] = (byte)(port >> 8);
                    header[9] = (byte)(port & 0xFF);
                    return header;
                }
                else
                {
                    var header = new byte[22];
                    header[0] = 0x00;
                    header[1] = 0x00;
                    header[2] = 0x00;
                    header[3] = 0x04;
                    Buffer.BlockCopy(addrBytes, 0, header, 4, 16);
                    header[20] = (byte)(port >> 8);
                    header[21] = (byte)(port & 0xFF);
                    return header;
                }
            }
            else
            {
                var domainBytes = Encoding.UTF8.GetBytes(host);
                var header = new byte[7 + domainBytes.Length];
                header[0] = 0x00;
                header[1] = 0x00;
                header[2] = 0x00;
                header[3] = 0x03;
                header[4] = (byte)domainBytes.Length;
                Buffer.BlockCopy(domainBytes, 0, header, 5, domainBytes.Length);
                header[5 + domainBytes.Length] = (byte)(port >> 8);
                header[6 + domainBytes.Length] = (byte)(port & 0xFF);
                return header;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            await _cts.CancelAsync();
            _cts.Dispose();

            if (_upstreamStream != null)
            {
                await _upstreamStream.DisposeAsync();
            }
        }
    }
}

/// <summary>
/// 表示 SOCKS5 UDP 数据包。
/// </summary>
public sealed class Socks5UdpPacket
{
    /// <summary>
    /// 获取目标主机地址。
    /// </summary>
    public string TargetHost { get; }

    /// <summary>
    /// 获取目标端口。
    /// </summary>
    public ushort TargetPort { get; }

    /// <summary>
    /// 获取数据负载。
    /// </summary>
    public byte[] Payload { get; }

    /// <summary>
    /// 获取分片号。
    /// </summary>
    /// <remarks>
    /// 0 表示未分片。SOCKS5 协议支持 UDP 分片，但大多数实现不使用此功能。
    /// </remarks>
    public byte Fragment { get; }

    /// <summary>
    /// 初始化 <see cref="Socks5UdpPacket"/> 的新实例。
    /// </summary>
    /// <param name="targetHost">目标主机地址。</param>
    /// <param name="targetPort">目标端口。</param>
    /// <param name="payload">数据负载。</param>
    /// <param name="fragment">分片号（默认为 0）。</param>
    public Socks5UdpPacket(string targetHost, ushort targetPort, byte[] payload, byte fragment = 0)
    {
        TargetHost = targetHost;
        TargetPort = targetPort;
        Payload = payload;
        Fragment = fragment;
    }
}
