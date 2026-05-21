using System.Net.Sockets;

namespace TunnelSharp.Shared.Configuration;

/// <summary>
/// 游戏 Socket 优化配置
/// 针对实时游戏场景优化，目标：往返延迟 &lt; 1ms
/// </summary>
public sealed class GameSocketOptions
{
    /// <summary>
    /// 是否禁用 Nagle 算法
    /// 默认值：true（游戏场景需要立即发送小包，不能等待缓冲区填满）
    /// 优化原因：减少小包延迟，避免 40ms Nagle 延迟
    /// </summary>
    public bool NoDelay { get; set; } = true;

    /// <summary>
    /// 是否禁用 IP 分片
    /// 默认值：true（游戏包通常较小，禁用分片可避免分片重组延迟）
    /// 优化原因：避免分片丢失导致整个数据报丢失，降低延迟抖动
    /// 注意：要求应用层控制包大小不超过 MTU（通常 1400-1500 字节）
    /// </summary>
    public bool DontFragment { get; set; } = true;

    /// <summary>
    /// Socket 优先级（仅 Windows 平台有效）
    /// 默认值：High（提高游戏包的处理优先级）
    /// 优化原因：在系统网络栈中获得更高优先级，降低排队延迟
    /// 取值范围：Low, Normal, High, Highest
    /// </summary>
    public SocketPriority Priority { get; set; } = SocketPriority.High;

    /// <summary>
    /// 发送缓冲区大小（字节）
    /// 默认值：65536（64KB，游戏场景使用较小缓冲区）
    /// 优化原因：小缓冲区减少内存占用，同时足够容纳突发流量
    /// 取值范围：8192 - 262144（8KB - 256KB）
    /// </summary>
    public int SendBufferSize { get; set; } = 65536;

    /// <summary>
    /// 接收缓冲区大小（字节）
    /// 默认值：65536（64KB，游戏场景使用较小缓冲区）
    /// 优化原因：小缓冲区减少内存占用，同时足够容纳突发流量
    /// 取值范围：8192 - 262144（8KB - 256KB）
    /// </summary>
    public int ReceiveBufferSize { get; set; } = 65536;

    /// <summary>
    /// 是否启用快速回收
    /// 默认值：true（快速释放 Socket 资源）
    /// 优化原因：游戏场景连接频繁创建销毁，快速回收避免资源泄漏
    /// </summary>
    public bool QuickAck { get; set; } = true;

    /// <summary>
    /// 创建游戏场景默认配置
    /// </summary>
    /// <returns>游戏 Socket 优化配置实例</returns>
    public static GameSocketOptions CreateDefault() => new();

    /// <summary>
    /// 创建低延迟配置（极致优化延迟）
    /// </summary>
    /// <returns>低延迟 Socket 优化配置实例</returns>
    public static GameSocketOptions CreateLowLatency() => new()
    {
        NoDelay = true,
        DontFragment = true,
        Priority = SocketPriority.Highest,
        SendBufferSize = 32768,
        ReceiveBufferSize = 32768,
        QuickAck = true
    };

    /// <summary>
    /// 创建高吞吐配置（平衡延迟和吞吐量）
    /// </summary>
    /// <returns>高吞吐 Socket 优化配置实例</returns>
    public static GameSocketOptions CreateHighThroughput() => new()
    {
        NoDelay = true,
        DontFragment = true,
        Priority = SocketPriority.High,
        SendBufferSize = 131072,
        ReceiveBufferSize = 131072,
        QuickAck = true
    };
}
