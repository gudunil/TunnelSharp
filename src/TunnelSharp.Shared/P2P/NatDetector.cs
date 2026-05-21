using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// NAT 类型检测器，实现 RFC 3489 Classic STUN NAT 检测算法
/// 通过向多个 STUN 服务器发送 Binding Request 来判断 NAT 类型
/// </summary>
public sealed class NatDetector
{
    private readonly ILogger _logger;
    private readonly TimeSpan _timeout;

    /// <summary>
    /// 创建 NAT 类型检测器
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="timeout">单次请求超时时间，默认 3 秒</param>
    public NatDetector(ILogger<NatDetector> logger, TimeSpan? timeout = null)
    {
        _logger = logger;
        _timeout = timeout ?? TimeSpan.FromSeconds(3);
    }

    /// <summary>
    /// 执行 NAT 类型检测，使用 RFC 3489 Classic STUN 算法
    /// 检测流程：
    /// 1. 向主 STUN 服务器发送 Binding Request，获取映射地址
    /// 2. 对比映射地址与本地地址判断是否经过 NAT
    /// 3. 向同一服务器的不同端口发送请求，判断是否为对称 NAT
    /// 4. 请求服务器更换 IP 和端口响应，判断锥形 NAT 的具体类型
    /// </summary>
    /// <param name="primaryServer">主 STUN 服务器端点</param>
    /// <param name="secondaryServer">辅助 STUN 服务器端点（用于对称 NAT 检测），可为 null</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>NAT 检测结果</returns>
    public async Task<NatInfo> DetectAsync(IPEndPoint primaryServer, IPEndPoint? secondaryServer, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Client.ReceiveTimeout = (int)_timeout.TotalMilliseconds;

            var localPort = ((IPEndPoint?)udp.Client.LocalEndPoint)?.Port ?? 0;
            var localAddress = ((IPEndPoint?)udp.Client.LocalEndPoint)?.Address;
            var localEndPoint = new IPEndPoint(localAddress ?? IPAddress.Any, localPort);

            var test1Result = await SendBindingRequestAsync(udp, primaryServer, ct);
            if (test1Result is null)
            {
                _logger.LogWarning("STUN Test I failed: no response from {Server}", primaryServer);
                return new NatInfo(NatType.Unknown, null, 0, localEndPoint);
            }

            var mappedEndpoint = test1Result.GetMappedEndpoint();
            if (mappedEndpoint is null)
            {
                _logger.LogWarning("STUN Test I response missing mapped address");
                return new NatInfo(NatType.Unknown, null, 0, localEndPoint);
            }

            if (IsLocalAddress(mappedEndpoint.Address, localAddress))
            {
                _logger.LogInformation("Open network detected: mapped address {Address} matches local", mappedEndpoint.Address);
                return new NatInfo(NatType.Open, mappedEndpoint.Address, mappedEndpoint.Port, localEndPoint);
            }

            if (secondaryServer is not null)
            {
                var test2Result = await SendBindingRequestAsync(udp, secondaryServer, ct);
                if (test2Result is not null)
                {
                    var mapped2 = test2Result.GetMappedEndpoint();
                    if (mapped2 is not null && !mapped2.Equals(mappedEndpoint))
                    {
                        _logger.LogInformation("Symmetric NAT detected: mapping changed from {First} to {Second}", mappedEndpoint, mapped2);
                        return new NatInfo(NatType.Symmetric, mappedEndpoint.Address, mappedEndpoint.Port, localEndPoint);
                    }
                }
            }

            var test3Result = await SendBindingRequestWithChangeRequestAsync(udp, primaryServer, changeIp: false, changePort: true, ct);
            if (test3Result is not null)
            {
                var test4Result = await SendBindingRequestWithChangeRequestAsync(udp, primaryServer, changeIp: true, changePort: true, ct);
                if (test4Result is not null)
                {
                    _logger.LogInformation("Full Cone NAT detected: received response from changed IP and port");
                    return new NatInfo(NatType.FullCone, mappedEndpoint.Address, mappedEndpoint.Port, localEndPoint);
                }

                _logger.LogInformation("Restricted Cone NAT detected: received response from changed port only");
                return new NatInfo(NatType.RestrictedCone, mappedEndpoint.Address, mappedEndpoint.Port, localEndPoint);
            }

            _logger.LogInformation("Port Restricted Cone NAT detected: no response from changed address");
            return new NatInfo(NatType.PortRestrictedCone, mappedEndpoint.Address, mappedEndpoint.Port, localEndPoint);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("NAT detection cancelled");
            return new NatInfo(NatType.Unknown, null, 0, null);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "NAT detection failed with error");
            return new NatInfo(NatType.Unknown, null, 0, null);
        }
    }

    /// <summary>
    /// 向 STUN 服务器发送 Binding Request 并等待响应
    /// </summary>
    /// <param name="udp">UDP 客户端</param>
    /// <param name="server">STUN 服务器端点</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>响应消息，超时或失败返回 null</returns>
    internal static async Task<StunMessage?> SendBindingRequestAsync(UdpClient udp, IPEndPoint server, CancellationToken ct)
    {
        var request = StunMessage.CreateBindingRequest();
        var data = request.Serialize();

        await udp.SendAsync(data, server);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(3));

        try
        {
            var result = await udp.ReceiveAsync(cts.Token);
            var response = StunMessage.Deserialize(result.Buffer);

            if (response.MessageType != StunMessageType.BindingResponse)
                return null;

            if (!request.TransactionId.AsSpan().SequenceEqual(response.TransactionId.AsSpan()))
                return null;

            return response;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    /// <summary>
    /// 发送带有 CHANGE-REQUEST 属性的 Binding Request
    /// </summary>
    /// <param name="udp">UDP 客户端</param>
    /// <param name="server">STUN 服务器端点</param>
    /// <param name="changeIp">是否请求服务器更换 IP 响应</param>
    /// <param name="changePort">是否请求服务器更换端口响应</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>响应消息，超时或失败返回 null</returns>
    internal static async Task<StunMessage?> SendBindingRequestWithChangeRequestAsync(
        UdpClient udp, IPEndPoint server, bool changeIp, bool changePort, CancellationToken ct)
    {
        var transactionId = new byte[StunMessage.TransactionIdLength];
        Random.Shared.NextBytes(transactionId);

        var changeRequestValue = new byte[4];
        if (changeIp) changeRequestValue[3] |= 0x04;
        if (changePort) changeRequestValue[3] |= 0x02;

        var request = new StunMessage(
            StunMessageType.BindingRequest,
            transactionId,
            [new StunAttribute(0x8032, changeRequestValue)]);

        var data = request.Serialize();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(3));

        try
        {
            await udp.SendAsync(data, server);

            var originalTimeout = udp.Client.ReceiveTimeout;
            udp.Client.ReceiveTimeout = 3000;

            var result = await udp.ReceiveAsync(cts.Token);
            udp.Client.ReceiveTimeout = originalTimeout;

            var response = StunMessage.Deserialize(result.Buffer);

            if (response.MessageType != StunMessageType.BindingResponse)
                return null;

            if (!transactionId.AsSpan().SequenceEqual(response.TransactionId.AsSpan()))
                return null;

            return response;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    private static bool IsLocalAddress(IPAddress mappedAddress, IPAddress? localAddress)
    {
        if (localAddress is null)
            return false;

        if (mappedAddress.Equals(localAddress))
            return true;

        var mappedBytes = mappedAddress.GetAddressBytes();
        if (mappedBytes.Length == 4)
        {
            return mappedBytes[0] == 10 ||
                   (mappedBytes[0] == 172 && mappedBytes[1] >= 16 && mappedBytes[1] <= 31) ||
                   (mappedBytes[0] == 192 && mappedBytes[1] == 168) ||
                   mappedBytes[0] == 127;
        }

        if (mappedBytes.Length == 16)
        {
            return mappedBytes[0] == 0xFE && mappedBytes[1] == 0x80;
        }

        return false;
    }
}
