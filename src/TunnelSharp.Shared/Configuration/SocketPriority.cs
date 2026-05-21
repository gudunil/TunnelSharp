namespace TunnelSharp.Shared.Configuration;

/// <summary>
/// Socket 优先级
/// 用于控制 Socket 在系统网络栈中的处理优先级
/// 注意：仅在 Windows 平台有效，Linux/macOS 可能忽略此设置
/// </summary>
public enum SocketPriority
{
    /// <summary>
    /// 低优先级
    /// 适用于后台任务、IoT 设备等对延迟不敏感的场景
    /// </summary>
    Low = 0,

    /// <summary>
    /// 普通优先级（默认）
    /// 适用于一般网络应用
    /// </summary>
    Normal = 1,

    /// <summary>
    /// 高优先级
    /// 适用于实时应用、游戏等对延迟敏感的场景
    /// </summary>
    High = 2,

    /// <summary>
    /// 最高优先级
    /// 适用于关键任务、实时控制系统等
    /// </summary>
    Highest = 3
}
