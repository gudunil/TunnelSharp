using System.Net;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// TURN 分配结果，包含中继地址和分配生命周期信息
/// </summary>
public readonly struct TurnAllocation
{
    /// <summary>分配唯一标识</summary>
    public Guid AllocationId { get; init; }

    /// <summary>中继服务器分配的公网地址，对端通过此地址发送数据</summary>
    public IPEndPoint RelayAddress { get; init; }

    /// <summary>分配生命周期（秒），默认 600 秒（10 分钟）</summary>
    public uint Lifetime { get; init; }

    /// <summary>分配过期时间（UTC）</summary>
    public DateTime ExpiresAt { get; init; }

    /// <summary>分配是否已过期</summary>
    public readonly bool IsExpired => DateTime.UtcNow >= ExpiresAt;

    /// <summary>
    /// 创建 TURN 分配
    /// </summary>
    /// <param name="allocationId">分配唯一标识</param>
    /// <param name="relayAddress">中继地址</param>
    /// <param name="lifetime">生命周期（秒）</param>
    public TurnAllocation(Guid allocationId, IPEndPoint relayAddress, uint lifetime)
    {
        AllocationId = allocationId;
        RelayAddress = relayAddress;
        Lifetime = lifetime;
        ExpiresAt = DateTime.UtcNow.AddSeconds(lifetime);
    }

    /// <summary>返回分配的字符串表示</summary>
    public override readonly string ToString() =>
        $"TurnAllocation(Id={AllocationId:N8}, Relay={RelayAddress}, Lifetime={Lifetime}s, Expires={ExpiresAt:HH:mm:ss})";
}
