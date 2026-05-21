namespace TunnelSharp.Shared.P2P;

/// <summary>
/// P2P 连接状态，定义 P2P 连接的完整生命周期
/// 状态转换: Idle → Discovering → Negotiating → Connected/Relaying/Failed
/// </summary>
public enum P2pConnectionState
{
    /// <summary>空闲状态，尚未发起连接</summary>
    Idle,

    /// <summary>NAT 发现阶段，正在检测本地和远端 NAT 类型</summary>
    Discovering,

    /// <summary>ICE 协商阶段，正在收集候选地址并执行连接性检查</summary>
    Negotiating,

    /// <summary>已建立直接 P2P 连接（打洞成功）</summary>
    Connected,

    /// <summary>已通过 TURN 中继建立连接（打洞失败，回退到中继）</summary>
    Relaying,

    /// <summary>连接失败，所有连接方式均不可用</summary>
    Failed
}

/// <summary>
/// P2P 连接信息，记录单个 P2P 连接的完整状态和统计
/// </summary>
public sealed class P2pConnectionInfo
{
    /// <summary>连接唯一标识</summary>
    public string ConnectionId { get; set; } = string.Empty;

    /// <summary>当前连接状态</summary>
    public P2pConnectionState State { get; set; } = P2pConnectionState.Idle;

    /// <summary>远端客户端标识</summary>
    public string RemoteClientId { get; set; } = string.Empty;

    /// <summary>本地候选地址类型，连接建立后填充</summary>
    public IceCandidateType? LocalCandidateType { get; set; }

    /// <summary>远端候选地址类型，连接建立后填充</summary>
    public IceCandidateType? RemoteCandidateType { get; set; }

    /// <summary>连接建立时间，连接成功后填充</summary>
    public DateTime? ConnectedAt { get; set; }

    /// <summary>已发送字节数</summary>
    public long BytesSent { get; set; }

    /// <summary>已接收字节数</summary>
    public long BytesReceived { get; set; }

    /// <summary>
    /// 连接方式："direct" 表示直接 P2P 连接，"relay" 表示 TURN 中继连接
    /// </summary>
    public string Method { get; set; } = string.Empty;

    /// <summary>NAT 发现开始时间，用于计算连接耗时</summary>
    internal DateTime? DiscoveryStartedAt { get; set; }

    /// <summary>ICE 协商开始时间，用于计算协商耗时</summary>
    internal DateTime? NegotiationStartedAt { get; set; }
}
