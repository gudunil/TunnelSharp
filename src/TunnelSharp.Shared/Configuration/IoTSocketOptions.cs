using System.Net.Sockets;

namespace TunnelSharp.Shared.Configuration;

/// <summary>
/// IoT Socket 优化配置
/// 针对物联网设备场景优化，目标：单连接内存占用 &lt; 10KB
/// </summary>
public sealed class IoTSocketOptions
{
    /// <summary>
    /// 发送缓冲区大小（字节）
    /// 默认值：2048（2KB，IoT 设备数据包通常很小）
    /// 优化原因：极小缓冲区降低内存占用，IoT 设备通常发送小包
    /// 取值范围：512 - 8192（512B - 8KB）
    /// </summary>
    public int SendBufferSize { get; set; } = 2048;

    /// <summary>
    /// 接收缓冲区大小（字节）
    /// 默认值：2048（2KB，IoT 设备数据包通常很小）
    /// 优化原因：极小缓冲区降低内存占用，IoT 设备通常接收小包
    /// 取值范围：512 - 8192（512B - 8KB）
    /// </summary>
    public int ReceiveBufferSize { get; set; } = 2048;

    /// <summary>
    /// 是否启用 KeepAlive
    /// 默认值：true（IoT 设备需要保持长连接）
    /// 优化原因：IoT 设备通常需要保持连接以接收指令
    /// </summary>
    public bool EnableKeepAlive { get; set; } = true;

    /// <summary>
    /// KeepAlive 空闲时间（秒）
    /// 默认值：300（5 分钟，IoT 设备通常通信频率较低）
    /// 优化原因：较长间隔减少心跳包，节省带宽和电量
    /// 取值范围：60 - 1800（1 分钟 - 30 分钟）
    /// </summary>
    public int KeepAliveIdle { get; set; } = 300;

    /// <summary>
    /// KeepAlive 间隔时间（秒）
    /// 默认值：60（1 分钟）
    /// 优化原因：较长间隔减少心跳包，节省带宽和电量
    /// 取值范围：10 - 300（10 秒 - 5 分钟）
    /// </summary>
    public int KeepAliveInterval { get; set; } = 60;

    /// <summary>
    /// KeepAlive 重试次数
    /// 默认值：3
    /// 优化原因：少量重试即可判断连接状态
    /// 取值范围：1 - 10
    /// </summary>
    public int KeepAliveCount { get; set; } = 3;

    /// <summary>
    /// Socket 优先级
    /// 默认值：Low（IoT 设备通常不需要高优先级）
    /// 优化原因：降低系统资源占用，避免影响其他应用
    /// 取值范围：Low, Normal, High, Highest
    /// </summary>
    public SocketPriority Priority { get; set; } = SocketPriority.Low;

    /// <summary>
    /// 是否禁用 Nagle 算法
    /// 默认值：false（IoT 设备可以容忍小延迟以换取带宽效率）
    /// 优化原因：IoT 设备通常发送频率低，启用 Nagle 可减少小包数量
    /// </summary>
    public bool NoDelay { get; set; } = false;

    /// <summary>
    /// 创建 IoT 场景默认配置
    /// </summary>
    /// <returns>IoT Socket 优化配置实例</returns>
    public static IoTSocketOptions CreateDefault() => new();

    /// <summary>
    /// 创建极低内存配置（极致优化内存占用）
    /// </summary>
    /// <returns>极低内存 Socket 优化配置实例</returns>
    public static IoTSocketOptions CreateMinimalMemory() => new()
    {
        SendBufferSize = 1024,
        ReceiveBufferSize = 1024,
        EnableKeepAlive = true,
        KeepAliveIdle = 600,
        KeepAliveInterval = 120,
        KeepAliveCount = 2,
        Priority = SocketPriority.Low,
        NoDelay = false
    };

    /// <summary>
    /// 创建高频通信配置（IoT 设备需要频繁通信）
    /// </summary>
    /// <returns>高频通信 Socket 优化配置实例</returns>
    public static IoTSocketOptions CreateHighFrequency() => new()
    {
        SendBufferSize = 4096,
        ReceiveBufferSize = 4096,
        EnableKeepAlive = true,
        KeepAliveIdle = 120,
        KeepAliveInterval = 30,
        KeepAliveCount = 5,
        Priority = SocketPriority.Normal,
        NoDelay = true
    };
}
