namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 完整帧结构，包含帧头和有效载荷
/// </summary>
public readonly struct Frame
{
    /// <summary>帧头</summary>
    public readonly FrameHeader Header;

    /// <summary>有效载荷数据</summary>
    public readonly ReadOnlyMemory<byte> Payload;

    /// <summary>最大单帧有效载荷大小 (1MB - 12 bytes header)</summary>
    public const int MaxPayloadSize = 1024 * 1024 - FrameHeader.Size;

    /// <summary>
    /// 创建帧
    /// </summary>
    /// <param name="header">帧头</param>
    /// <param name="payload">有效载荷</param>
    public Frame(FrameHeader header, ReadOnlyMemory<byte> payload)
    {
        Header = header;
        Payload = payload;
    }

    /// <summary>
    /// 创建帧
    /// </summary>
    /// <param name="command">命令类型</param>
    /// <param name="streamId">流标识</param>
    /// <param name="payload">有效载荷</param>
    /// <param name="flags">标志位，默认为 0</param>
    public Frame(CommandType command, uint streamId, ReadOnlyMemory<byte> payload, byte flags = 0)
    {
        Header = new FrameHeader(command, streamId, (uint)payload.Length, flags);
        Payload = payload;
    }

    /// <summary>帧总大小</summary>
    public readonly int TotalSize => FrameHeader.Size + Payload.Length;

    /// <summary>是否为 SYN 帧（新建流）</summary>
    public readonly bool IsSyn => Header.HasFlag(FrameFlags.Syn);

    /// <summary>是否为 FIN 帧（关闭流）</summary>
    public readonly bool IsFin => Header.HasFlag(FrameFlags.Fin);

    /// <summary>是否为 RST 帧（重置流）</summary>
    public readonly bool IsRst => Header.HasFlag(FrameFlags.Rst);

    /// <summary>是否为 ACK 帧</summary>
    public readonly bool IsAck => Header.HasFlag(FrameFlags.Ack);

    /// <summary>返回帧的字符串表示</summary>
    public override readonly string ToString() => $"Frame({Header}, Payload={Payload.Length}B)";
}
