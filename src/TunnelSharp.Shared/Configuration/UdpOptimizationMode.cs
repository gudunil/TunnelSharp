namespace TunnelSharp.Shared.Configuration;

/// <summary>
/// UDP 优化模式
/// 根据不同应用场景选择不同的 Socket 优化策略
/// </summary>
public enum UdpOptimizationMode
{
    /// <summary>
    /// 默认模式，使用通用配置
    /// 适用于一般网络应用，平衡延迟、吞吐量和内存占用
    /// </summary>
    Default = 0,

    /// <summary>
    /// 游戏模式，优化延迟
    /// 禁用 Nagle 算法、启用 DontFragment、小缓冲区、高优先级
    /// 目标：往返延迟 &lt; 1ms
    /// </summary>
    Game = 1,

    /// <summary>
    /// IoT 模式，优化内存占用
    /// 极小缓冲区、长 KeepAlive 间隔、低优先级
    /// 目标：单连接内存占用 &lt; 10KB
    /// </summary>
    IoT = 2
}
