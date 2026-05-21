using System.Runtime.InteropServices;

namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 帧头结构定义，12字节固定大小
/// 二进制格式:
///   Byte 0: [Ver:4|Flags:4]
///   Byte 1: Cmd (CommandType)
///   Byte 2-3: Reserved (保留，必须为 0)
///   Byte 4-7: Stream ID (uint32, big-endian)
///   Byte 8-11: Length (uint32, big-endian)
/// </summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
public struct FrameHeader
{
    /// <summary>协议版本与标志位组合字段</summary>
    public byte VersionFlags;

    /// <summary>命令类型</summary>
    public CommandType Command;

    /// <summary>保留字段，必须为 0，用于未来协议扩展</summary>
    public ushort Reserved;

    /// <summary>流标识（客户端奇数，服务端偶数）</summary>
    public uint StreamId;

    /// <summary>Payload 长度</summary>
    public uint Length;

    /// <summary>帧头固定大小 = 12 字节</summary>
    public const int Size = 12;

    /// <summary>当前协议版本</summary>
    public const byte CurrentVersion = 1;

    /// <summary>获取协议版本</summary>
    public readonly byte Version => (byte)(VersionFlags >> 4);

    /// <summary>获取标志位</summary>
    public readonly byte Flags => (byte)(VersionFlags & 0x0F);

    /// <summary>
    /// 创建新的帧头
    /// </summary>
    /// <param name="command">命令类型</param>
    /// <param name="streamId">流标识</param>
    /// <param name="length">Payload 长度</param>
    /// <param name="flags">标志位，默认为 0</param>
    /// <param name="version">协议版本，默认为当前版本</param>
    public FrameHeader(CommandType command, uint streamId, uint length, byte flags = 0, byte version = CurrentVersion)
    {
        VersionFlags = (byte)((version << 4) | (flags & 0x0F));
        Command = command;
        StreamId = streamId;
        Length = length;
    }

    /// <summary>
    /// 零拷贝解析帧头，使用 MemoryMarshal.AsRef&lt;T&gt; 实现
    /// </summary>
    /// <param name="span">包含帧头数据的 Span，长度至少为 Size</param>
    /// <returns>帧头的只读引用</returns>
    /// <exception cref="ArgumentException">Span 长度不足</exception>
    public static ref readonly FrameHeader Parse(ReadOnlySpan<byte> span)
    {
        if (span.Length < Size)
            throw new ArgumentException($"Span length must be at least {Size} bytes, got {span.Length}", nameof(span));
        return ref MemoryMarshal.AsRef<FrameHeader>(span);
    }

    /// <summary>
    /// 零拷贝写入帧头到目标 Span
    /// </summary>
    /// <param name="span">目标 Span，长度至少为 Size</param>
    /// <exception cref="ArgumentException">Span 长度不足</exception>
    public readonly void WriteTo(Span<byte> span)
    {
        if (span.Length < Size)
            throw new ArgumentException($"Span length must be at least {Size} bytes, got {span.Length}", nameof(span));
        ref var dst = ref MemoryMarshal.AsRef<FrameHeader>(span);
        dst = this;
    }

    /// <summary>
    /// 检查是否包含指定标志
    /// </summary>
    /// <param name="flag">要检查的标志位</param>
    /// <returns>是否包含该标志</returns>
    public readonly bool HasFlag(byte flag) => (Flags & flag) != 0;

    /// <summary>
    /// 设置标志位
    /// </summary>
    /// <param name="flag">要设置的标志位</param>
    public void SetFlag(byte flag) => VersionFlags = (byte)((VersionFlags & 0xF0) | ((Flags | flag) & 0x0F));

    /// <summary>返回帧头的字符串表示</summary>
    public override readonly string ToString() => $"FrameHeader(V={Version},F=0x{Flags:X},Cmd={Command},Sid={StreamId},Len={Length})";
}
