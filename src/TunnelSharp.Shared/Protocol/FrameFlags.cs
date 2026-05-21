namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 帧标志位定义
/// </summary>
public static class FrameFlags
{
    /// <summary>新建流标志</summary>
    public const byte Syn = 0x01;
    /// <summary>关闭流标志</summary>
    public const byte Fin = 0x02;
    /// <summary>重置流标志</summary>
    public const byte Rst = 0x04;
    /// <summary>确认标志</summary>
    public const byte Ack = 0x08;
}
