using System.Net;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// NAT 类型枚举，定义 RFC 3489 中描述的各种 NAT 类型
/// </summary>
public enum NatType
{
    /// <summary>完全锥形 NAT：任何外部主机都可以通过映射地址访问内部主机</summary>
    FullCone,

    /// <summary>受限锥形 NAT：只有内部主机曾发送过数据的外部 IP 才能访问</summary>
    RestrictedCone,

    /// <summary>端口受限锥形 NAT：只有内部主机曾发送过数据的外部 IP:Port 才能访问</summary>
    PortRestrictedCone,

    /// <summary>对称 NAT：同一内部主机对不同目标地址会分配不同的映射端口</summary>
    Symmetric,

    /// <summary>开放网络：无 NAT，公网 IP 直接可达</summary>
    Open,

    /// <summary>未知类型：无法检测或检测失败</summary>
    Unknown
}

/// <summary>
/// NAT 检测结果，包含 NAT 类型和公网地址信息
/// </summary>
public readonly struct NatInfo
{
    /// <summary>检测到的 NAT 类型</summary>
    public NatType Type { get; init; }

    /// <summary>公网 IP 地址，检测失败时为 null</summary>
    public IPAddress? PublicAddress { get; init; }

    /// <summary>公网端口号，检测失败时为 0</summary>
    public int PublicPort { get; init; }

    /// <summary>本地终结点，用于对比判断是否经过 NAT</summary>
    public IPEndPoint? LocalEndPoint { get; init; }

    /// <summary>是否检测到 NAT（非 Open 且非 Unknown）</summary>
    public readonly bool IsNat => Type is not NatType.Open and not NatType.Unknown;

    /// <summary>是否为对称 NAT（P2P 打洞难度最高）</summary>
    public readonly bool IsSymmetric => Type == NatType.Symmetric;

    /// <summary>
    /// 创建 NAT 检测结果
    /// </summary>
    /// <param name="type">NAT 类型</param>
    /// <param name="publicAddress">公网 IP 地址</param>
    /// <param name="publicPort">公网端口号</param>
    /// <param name="localEndPoint">本地终结点</param>
    public NatInfo(NatType type, IPAddress? publicAddress, int publicPort, IPEndPoint? localEndPoint)
    {
        Type = type;
        PublicAddress = publicAddress;
        PublicPort = publicPort;
        LocalEndPoint = localEndPoint;
    }

    /// <summary>返回 NAT 信息的字符串表示</summary>
    public override readonly string ToString() =>
        $"NatInfo(Type={Type}, Public={PublicAddress}:{PublicPort}, Local={LocalEndPoint})";
}
