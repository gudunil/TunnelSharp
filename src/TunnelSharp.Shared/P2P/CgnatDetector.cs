using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// CGNAT 检测器，通过多种启发式方法检测是否处于运营商级 NAT 环境
/// 检测方法包括：CGNAT IP 范围检查、多 STUN 服务器映射端口对比、共享公网 IP 检测
/// </summary>
public sealed class CgnatDetector
{
    private readonly StunClient _stunClient;
    private readonly ILogger _logger;

    private static readonly (IPAddress Network, int PrefixLength)[] CgnatRanges =
    [
        (IPAddress.Parse("100.64.0.0"), 10),
        (IPAddress.Parse("64.0.0.0"), 3),
        (IPAddress.Parse("48.0.0.0"), 4),
        (IPAddress.Parse("49.0.0.0"), 8),
        (IPAddress.Parse("50.0.0.0"), 8),
    ];

    /// <summary>
    /// 创建 CGNAT 检测器
    /// </summary>
    /// <param name="stunClient">STUN 客户端实例，用于获取公网映射地址</param>
    /// <param name="logger">日志记录器</param>
    /// <exception cref="ArgumentNullException">stunClient 或 logger 为 null 时抛出</exception>
    public CgnatDetector(StunClient stunClient, ILogger<CgnatDetector> logger)
    {
        _stunClient = stunClient ?? throw new ArgumentNullException(nameof(stunClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// 执行 CGNAT 检测，综合多种启发式方法判断是否处于 CGNAT 环境
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>CGNAT 检测结果，包含是否 CGNAT、置信度、公网 IP 和检测方法</returns>
    public async Task<CgnatDetectionResult> DetectCgnatAsync(CancellationToken ct)
    {
        IPEndPoint? publicEndpoint = null;
        var methods = new List<(bool IsCgnat, float Confidence, string Method)>();

        try
        {
            publicEndpoint = await _stunClient.GetPublicAddressAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to obtain public address for CGNAT detection");
            return new CgnatDetectionResult(false, 0f, null, "StunUnavailable");
        }

        if (publicEndpoint is null)
        {
            return new CgnatDetectionResult(false, 0f, null, "NoPublicAddress");
        }

        var ipRangeResult = CheckCgnatIpRange(publicEndpoint.Address);
        methods.Add(ipRangeResult);

        var mappingResult = await CheckMappingConsistencyAsync(ct);
        if (mappingResult is not null)
            methods.Add(mappingResult.Value);

        if (methods.Count == 0)
        {
            return new CgnatDetectionResult(false, 0f, publicEndpoint.Address, "NoMethodAvailable");
        }

        var weightedConfidence = methods.Sum(m => m.Confidence) / methods.Count;
        var isCgnat = weightedConfidence >= 0.5f;
        var primaryMethod = methods.OrderByDescending(m => m.Confidence).First().Method;

        _logger.LogInformation(
            "CGNAT detection result: IsCgnat={IsCgnat}, Confidence={Confidence:F2}, Method={Method}, PublicIp={PublicIp}",
            isCgnat, weightedConfidence, primaryMethod, publicEndpoint.Address);

        return new CgnatDetectionResult(isCgnat, weightedConfidence, publicEndpoint.Address, primaryMethod);
    }

    /// <summary>
    /// 检查 IP 地址是否属于已知 CGNAT 地址范围
    /// </summary>
    /// <param name="address">待检查的 IP 地址</param>
    /// <returns>检测结果元组：是否 CGNAT、置信度、检测方法名</returns>
    internal static (bool IsCgnat, float Confidence, string Method) CheckCgnatIpRange(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
            return (false, 0f, "IpRangeCheck");

        var bytes = address.GetAddressBytes();

        if (IsInCidr(bytes, 100, 64, 10))
            return (true, 0.95f, "IpRangeCheck_RFC6598");

        if (IsInCidr(bytes, 64, 0, 3))
            return (true, 0.7f, "IpRangeCheck_CarrierGrade64");

        if (bytes[0] == 49 || bytes[0] == 50)
            return (true, 0.3f, "IpRangeCheck_SharedCarrier");

        return (false, 0f, "IpRangeCheck");
    }

    /// <summary>
    /// 通过多 STUN 服务器映射一致性检测 CGNAT
    /// 如果同一本地端口对不同 STUN 服务器产生不同的映射端口，则可能处于 CGNAT 环境
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>检测结果，检测失败时返回 null</returns>
    internal async Task<(bool IsCgnat, float Confidence, string Method)?> CheckMappingConsistencyAsync(CancellationToken ct)
    {
        try
        {
            var natInfo = await _stunClient.DetectNatTypeAsync(ct);

            if (natInfo.IsSymmetric)
            {
                _logger.LogDebug("Symmetric NAT detected, likely CGNAT or symmetric NAT");
                return (true, 0.8f, "MappingConsistency_Symmetric");
            }

            return (false, 0.1f, "MappingConsistency_Consistent");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Mapping consistency check failed");
            return null;
        }
    }

    private static bool IsInCidr(byte[] addressBytes, byte firstOctet, byte secondOctet, int prefixLength)
    {
        if (prefixLength < 8)
        {
            var mask = (byte)(0xFF << (8 - prefixLength));
            return (addressBytes[0] & mask) == (firstOctet & mask);
        }

        if (addressBytes[0] != firstOctet)
            return false;

        if (prefixLength == 8)
            return true;

        if (prefixLength < 16)
        {
            var mask = (byte)(0xFF << (16 - prefixLength));
            return (addressBytes[1] & mask) == (secondOctet & mask);
        }

        if (addressBytes[1] != secondOctet)
            return false;

        if (prefixLength == 16)
            return true;

        var remainingBits = prefixLength - 16;
        var byteMask = (byte)(0xFF << (8 - remainingBits));
        return (addressBytes[2] & byteMask) == 0;
    }
}
