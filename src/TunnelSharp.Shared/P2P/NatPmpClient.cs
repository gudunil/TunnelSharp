using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// NAT-PMP 客户端，实现 RFC 6886 NAT Port Mapping Protocol
/// 通过 UDP 与网关 5351 端口通信，获取外部地址和创建端口映射
/// </summary>
public sealed class NatPmpClient : IDisposable
{
    private readonly IPAddress _gatewayAddress;
    private readonly ILogger _logger;
    private UdpClient? _udp;
    private int _disposed;

    private const int NatPmpPort = 5351;
    private const byte Version = 0;
    private const byte OpGetExternalAddress = 0;
    private const byte OpMapUdp = 1;
    private const byte OpMapTcp = 2;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(3);

    /// <summary>
    /// 创建 NAT-PMP 客户端
    /// </summary>
    /// <param name="gatewayAddress">网关 IP 地址</param>
    /// <param name="logger">日志记录器</param>
    /// <exception cref="ArgumentNullException">gatewayAddress 或 logger 为 null 时抛出</exception>
    public NatPmpClient(IPAddress gatewayAddress, ILogger<NatPmpClient> logger)
    {
        _gatewayAddress = gatewayAddress ?? throw new ArgumentNullException(nameof(gatewayAddress));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// 获取网关的外部 IP 地址
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>外部 IP 地址，获取失败时返回 null</returns>
    public async Task<IPAddress?> GetExternalAddressAsync(CancellationToken ct)
    {
        EnsureNotDisposed();

        _udp ??= new UdpClient();
        _udp.Client.ReceiveTimeout = (int)DefaultTimeout.TotalMilliseconds;

        var request = BuildGetExternalAddressRequest();
        var endpoint = new IPEndPoint(_gatewayAddress, NatPmpPort);

        _logger.LogDebug("Sending NAT-PMP GetExternalAddress to {Gateway}", _gatewayAddress);

        await _udp.SendAsync(request, request.Length, endpoint);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(DefaultTimeout);

        try
        {
            var result = await _udp.ReceiveAsync(cts.Token);
            return ParseExternalAddressResponse(result.Buffer);
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("NAT-PMP GetExternalAddress timed out");
            return null;
        }
        catch (SocketException ex)
        {
            _logger.LogWarning(ex, "NAT-PMP GetExternalAddress socket error");
            return null;
        }
    }

    /// <summary>
    /// 创建端口映射
    /// </summary>
    /// <param name="internalPort">内部端口号</param>
    /// <param name="externalPort">请求的外部端口号，0 表示由网关自动分配</param>
    /// <param name="protocol">协议类型 ("TCP" 或 "UDP")</param>
    /// <param name="lifetime">映射生存时间（秒），0 表示删除映射</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>映射的外部端口号，失败时返回 0</returns>
    /// <exception cref="ArgumentOutOfRangeException">端口号超出有效范围时抛出</exception>
    /// <exception cref="ArgumentException">协议类型无效时抛出</exception>
    public async Task<int> MapPortAsync(int internalPort, int externalPort, string protocol, int lifetime, CancellationToken ct)
    {
        EnsureNotDisposed();

        if (internalPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(internalPort), "Port must be between 1 and 65535");
        if (externalPort is < 0 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(externalPort), "Port must be between 0 and 65535");
        if (protocol is not ("TCP" or "UDP"))
            throw new ArgumentException("Protocol must be TCP or UDP", nameof(protocol));

        _udp ??= new UdpClient();
        _udp.Client.ReceiveTimeout = (int)DefaultTimeout.TotalMilliseconds;

        var op = protocol == "TCP" ? OpMapTcp : OpMapUdp;
        var request = BuildMapPortRequest(op, internalPort, externalPort, lifetime);
        var endpoint = new IPEndPoint(_gatewayAddress, NatPmpPort);

        _logger.LogDebug(
            "Sending NAT-PMP MapPort: {Protocol} Internal={InternalPort} External={ExternalPort} Lifetime={Lifetime}",
            protocol, internalPort, externalPort, lifetime);

        await _udp.SendAsync(request, request.Length, endpoint);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(DefaultTimeout);

        try
        {
            var result = await _udp.ReceiveAsync(cts.Token);
            return ParseMapPortResponse(result.Buffer, op);
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("NAT-PMP MapPort timed out");
            return 0;
        }
        catch (SocketException ex)
        {
            _logger.LogWarning(ex, "NAT-PMP MapPort socket error");
            return 0;
        }
    }

    /// <summary>
    /// 删除端口映射（将 lifetime 设为 0）
    /// </summary>
    /// <param name="internalPort">内部端口号</param>
    /// <param name="protocol">协议类型 ("TCP" 或 "UDP")</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否删除成功</returns>
    /// <exception cref="ArgumentOutOfRangeException">端口号超出有效范围时抛出</exception>
    /// <exception cref="ArgumentException">协议类型无效时抛出</exception>
    public async Task<bool> UnmapPortAsync(int internalPort, string protocol, CancellationToken ct)
    {
        var result = await MapPortAsync(internalPort, 0, protocol, 0, ct);
        return result >= 0;
    }

    /// <summary>
    /// 构建 GetExternalAddress 请求消息（用于测试）
    /// </summary>
    /// <returns>NAT-PMP 请求字节数组</returns>
    internal static byte[] BuildGetExternalAddressRequest()
    {
        return [Version, OpGetExternalAddress, 0, 0];
    }

    /// <summary>
    /// 构建端口映射请求消息（用于测试）
    /// </summary>
    /// <param name="op">操作码：1=MapUDP, 2=MapTCP</param>
    /// <param name="internalPort">内部端口号</param>
    /// <param name="externalPort">外部端口号</param>
    /// <param name="lifetime">映射生存时间（秒）</param>
    /// <returns>NAT-PMP 请求字节数组</returns>
    internal static byte[] BuildMapPortRequest(byte op, int internalPort, int externalPort, int lifetime)
    {
        var request = new byte[12];
        request[0] = Version;
        request[1] = op;
        request[2] = 0;
        request[3] = 0;
        request[4] = (byte)((internalPort >> 8) & 0xFF);
        request[5] = (byte)(internalPort & 0xFF);
        request[6] = (byte)((externalPort >> 8) & 0xFF);
        request[7] = (byte)(externalPort & 0xFF);
        request[8] = (byte)((lifetime >> 24) & 0xFF);
        request[9] = (byte)((lifetime >> 16) & 0xFF);
        request[10] = (byte)((lifetime >> 8) & 0xFF);
        request[11] = (byte)(lifetime & 0xFF);
        return request;
    }

    /// <summary>
    /// 解析 GetExternalAddress 响应消息（用于测试）
    /// </summary>
    /// <param name="response">响应字节数组</param>
    /// <returns>外部 IP 地址，解析失败时返回 null</returns>
    internal static IPAddress? ParseExternalAddressResponse(byte[] response)
    {
        if (response.Length < 12)
            return null;

        if (response[0] != Version)
            return null;

        if (response[1] != (0x80 | OpGetExternalAddress))
            return null;

        var resultCode = (response[2] << 8) | response[3];
        if (resultCode != 0)
            return null;

        var ipBytes = new byte[4];
        ipBytes[0] = response[8];
        ipBytes[1] = response[9];
        ipBytes[2] = response[10];
        ipBytes[3] = response[11];

        return new IPAddress(ipBytes);
    }

    /// <summary>
    /// 解析端口映射响应消息（用于测试）
    /// </summary>
    /// <param name="response">响应字节数组</param>
    /// <param name="op">操作码</param>
    /// <returns>映射的外部端口号，失败时返回 0</returns>
    internal static int ParseMapPortResponse(byte[] response, byte op)
    {
        if (response.Length < 16)
            return 0;

        if (response[0] != Version)
            return 0;

        if (response[1] != (0x80 | op))
            return 0;

        var resultCode = (response[2] << 8) | response[3];
        if (resultCode != 0)
            return 0;

        var internalPort = (response[8] << 8) | response[9];
        var externalPort = (response[10] << 8) | response[11];

        return externalPort;
    }

    private void EnsureNotDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(NatPmpClient));
    }

    /// <summary>
    /// 释放 NAT-PMP 客户端资源
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _udp?.Dispose();
    }
}
