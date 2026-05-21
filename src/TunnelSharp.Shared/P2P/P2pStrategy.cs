namespace TunnelSharp.Shared.P2P;

/// <summary>
/// P2P 连接策略，根据 NAT/CGNAT 环境自动选择最优策略
/// </summary>
public enum P2pStrategy
{
    /// <summary>直接打洞：适用于 Cone NAT 环境，成功率最高</summary>
    DirectHolePunch,

    /// <summary>端口预测打洞：适用于对称 NAT 但端口分配有规律的环境</summary>
    PortPredictionPunch,

    /// <summary>UPnP 端口映射：适用于支持 UPnP IGD 的网关环境</summary>
    UpnpMapping,

    /// <summary>TURN 中继：所有打洞方式均失败时的回退策略，通过中继服务器转发</summary>
    TurnRelay
}
