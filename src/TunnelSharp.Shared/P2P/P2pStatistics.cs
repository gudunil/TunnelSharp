namespace TunnelSharp.Shared.P2P;

/// <summary>
/// P2P 连接统计信息，汇总所有 P2P 连接的运行指标
/// </summary>
public sealed class P2pStatistics
{
    /// <summary>当前总连接数</summary>
    public int TotalConnections { get; init; }

    /// <summary>直接 P2P 连接数（打洞成功）</summary>
    public int DirectConnections { get; init; }

    /// <summary>TURN 中继连接数</summary>
    public int RelayConnections { get; init; }

    /// <summary>
    /// 直接连接占比（0.0-1.0），衡量 P2P 穿透效率
    /// 值越高表示更多连接通过直接打洞建立，减少中继开销
    /// </summary>
    public double DirectRate { get; init; }

    /// <summary>打洞成功次数</summary>
    public int HolePunchSuccessCount { get; init; }

    /// <summary>打洞尝试总次数</summary>
    public int HolePunchAttemptCount { get; init; }

    /// <summary>
    /// 打洞成功率（0.0-1.0），衡量 NAT 穿透能力
    /// 低成功率可能意味着网络环境受限，需要更多中继资源
    /// </summary>
    public double HolePunchSuccessRate { get; init; }

    /// <summary>
    /// 平均连接建立耗时，从 NAT 发现阶段开始到连接建立的总时间
    /// </summary>
    public TimeSpan AverageConnectionTime { get; init; }

    /// <summary>返回统计信息的字符串表示</summary>
    public override string ToString() =>
        $"P2pStatistics(Total={TotalConnections}, Direct={DirectConnections}, Relay={RelayConnections}, " +
        $"DirectRate={DirectRate:P1}, PunchSuccess={HolePunchSuccessCount}/{HolePunchAttemptCount}={HolePunchSuccessRate:P1}, " +
        $"AvgTime={AverageConnectionTime.TotalMilliseconds:F0}ms)";
}
