using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// CGNAT 回退策略决策器，根据 NAT 类型和 CGNAT 检测结果自动选择最优 P2P 连接策略
/// 决策逻辑：
/// - 非 CGNAT + Cone NAT → 直接打洞
/// - CGNAT + UPnP 可用 → UPnP 端口映射
/// - 对称 NAT + 端口可预测 → 端口预测打洞
/// - 其他情况 → TURN 中继
/// </summary>
public sealed class CgnatFallbackStrategy
{
    private readonly ILogger _logger;
    private readonly UpnpClient? _upnpClient;

    /// <summary>
    /// 创建 CGNAT 回退策略决策器
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="upnpClient">UPnP 客户端实例（可选），提供时将检测 UPnP 可用性</param>
    /// <exception cref="ArgumentNullException">logger 为 null 时抛出</exception>
    public CgnatFallbackStrategy(ILogger<CgnatFallbackStrategy> logger, UpnpClient? upnpClient = null)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _upnpClient = upnpClient;
    }

    /// <summary>
    /// 根据 NAT 和 CGNAT 检测结果确定最优 P2P 连接策略
    /// </summary>
    /// <param name="natInfo">NAT 检测结果</param>
    /// <param name="cgnatResult">CGNAT 检测结果</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>推荐的 P2P 连接策略</returns>
    public async Task<P2pStrategy> DetermineStrategyAsync(NatInfo natInfo, CgnatDetectionResult cgnatResult, CancellationToken ct)
    {
        _logger.LogInformation(
            "Determining P2P strategy: NatType={NatType}, IsCgnat={IsCgnat}, CgnatConfidence={Confidence:F2}",
            natInfo.Type, cgnatResult.IsCgnat, cgnatResult.Confidence);

        if (!cgnatResult.IsCgnat && IsConeNat(natInfo))
        {
            _logger.LogInformation("Strategy: DirectHolePunch (Cone NAT without CGNAT)");
            return P2pStrategy.DirectHolePunch;
        }

        if (cgnatResult.IsCgnat && _upnpClient is not null)
        {
            var gateway = await _upnpClient.DiscoverGatewayAsync(ct);
            if (gateway is not null)
            {
                _logger.LogInformation("Strategy: UpnpMapping (CGNAT with UPnP gateway available)");
                return P2pStrategy.UpnpMapping;
            }
        }

        if (natInfo.IsSymmetric)
        {
            var predictor = new PortPredictor(
                new StunClient([new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 3478)], 
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<StunClient>.Instance),
                Microsoft.Extensions.Logging.Abstractions.NullLogger<PortPredictor>.Instance);

            var prediction = predictor.GetPredictionConfidence();
            if (prediction > 0.5f)
            {
                _logger.LogInformation("Strategy: PortPredictionPunch (Symmetric NAT with predictable ports)");
                return P2pStrategy.PortPredictionPunch;
            }
        }

        _logger.LogInformation("Strategy: TurnRelay (no direct connection possible)");
        return P2pStrategy.TurnRelay;
    }

    /// <summary>
    /// 同步版本的策略决策，不检查 UPnP 可用性
    /// </summary>
    /// <param name="natInfo">NAT 检测结果</param>
    /// <param name="cgnatResult">CGNAT 检测结果</param>
    /// <param name="portPredictionConfidence">端口预测置信度，0 表示未预测</param>
    /// <returns>推荐的 P2P 连接策略</returns>
    public P2pStrategy DetermineStrategy(NatInfo natInfo, CgnatDetectionResult cgnatResult, float portPredictionConfidence = 0f)
    {
        if (!cgnatResult.IsCgnat && IsConeNat(natInfo))
        {
            _logger.LogInformation("Strategy: DirectHolePunch (Cone NAT without CGNAT)");
            return P2pStrategy.DirectHolePunch;
        }

        if (cgnatResult.IsCgnat && _upnpClient is not null)
        {
            _logger.LogInformation("Strategy: UpnpMapping (CGNAT with UPnP client available, needs async check)");
            return P2pStrategy.UpnpMapping;
        }

        if (natInfo.IsSymmetric && portPredictionConfidence > 0.5f)
        {
            _logger.LogInformation("Strategy: PortPredictionPunch (Symmetric NAT with predictable ports, confidence={Confidence:F2})",
                portPredictionConfidence);
            return P2pStrategy.PortPredictionPunch;
        }

        _logger.LogInformation("Strategy: TurnRelay (no direct connection possible)");
        return P2pStrategy.TurnRelay;
    }

    private static bool IsConeNat(NatInfo natInfo)
    {
        return natInfo.Type is NatType.FullCone or NatType.RestrictedCone or NatType.PortRestrictedCone or NatType.Open;
    }
}
