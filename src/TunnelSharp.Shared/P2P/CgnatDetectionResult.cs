using System.Net;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// CGNAT 检测结果，包含是否处于 CGNAT 环境及置信度
/// </summary>
public readonly struct CgnatDetectionResult
{
    /// <summary>是否检测到 CGNAT 环境</summary>
    public bool IsCgnat { get; init; }

    /// <summary>检测置信度，范围 0.0-1.0</summary>
    public float Confidence { get; init; }

    /// <summary>公网 IP 地址</summary>
    public IPAddress? PublicIp { get; init; }

    /// <summary>检测方法描述</summary>
    public string DetectionMethod { get; init; }

    /// <summary>
    /// 创建 CGNAT 检测结果
    /// </summary>
    /// <param name="isCgnat">是否检测到 CGNAT</param>
    /// <param name="confidence">置信度 0.0-1.0</param>
    /// <param name="publicIp">公网 IP 地址</param>
    /// <param name="detectionMethod">检测方法描述</param>
    public CgnatDetectionResult(bool isCgnat, float confidence, IPAddress? publicIp, string detectionMethod)
    {
        IsCgnat = isCgnat;
        Confidence = Math.Clamp(confidence, 0f, 1f);
        PublicIp = publicIp;
        DetectionMethod = detectionMethod ?? string.Empty;
    }

    /// <summary>返回 CGNAT 检测结果的字符串表示</summary>
    public override readonly string ToString() =>
        $"CgnatDetectionResult(IsCgnat={IsCgnat}, Confidence={Confidence:F2}, PublicIp={PublicIp}, Method={DetectionMethod})";
}
