using System.IO.Pipelines;

namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 帧写入器，零拷贝写入帧到 PipeWriter
/// 使用 PipeWriter.GetSpan 直接获取写入缓冲区，避免中间拷贝
/// </summary>
public sealed class FrameWriter
{
    /// <summary>
    /// 将帧写入 PipeWriter（不刷新）
    /// 零拷贝：直接通过 GetSpan 获取缓冲区写入帧头和 Payload
    /// </summary>
    /// <param name="writer">PipeWriter 实例</param>
    /// <param name="frame">要写入的帧</param>
    public static void WriteFrame(PipeWriter writer, in Frame frame)
    {
        var totalSize = FrameHeader.Size + frame.Payload.Length;
        var span = writer.GetSpan(totalSize);

        frame.Header.WriteTo(span);
        frame.Payload.Span.CopyTo(span.Slice(FrameHeader.Size));

        writer.Advance(totalSize);
    }

    /// <summary>
    /// 将帧写入 PipeWriter 并立即刷新
    /// </summary>
    /// <param name="writer">PipeWriter 实例</param>
    /// <param name="frame">要写入的帧</param>
    /// <param name="ct">取消令牌</param>
    public static async ValueTask WriteAndFlushAsync(PipeWriter writer, Frame frame, CancellationToken ct)
    {
        WriteFrame(writer, in frame);
        await writer.FlushAsync(ct);
    }

    /// <summary>
    /// 将多个帧批量写入 PipeWriter 并刷新
    /// 批量写入减少刷新次数，提升吞吐量
    /// </summary>
    /// <param name="writer">PipeWriter 实例</param>
    /// <param name="frames">要写入的帧列表</param>
    /// <param name="ct">取消令牌</param>
    public static async ValueTask WriteBatchAndFlushAsync(PipeWriter writer, IReadOnlyList<Frame> frames, CancellationToken ct)
    {
        foreach (var frame in frames)
        {
            WriteFrame(writer, in frame);
        }
        await writer.FlushAsync(ct);
    }

    /// <summary>
    /// 写入一个空帧（仅帧头，无 Payload）
    /// 适用于心跳、窗口更新等无载荷命令
    /// </summary>
    /// <param name="writer">PipeWriter 实例</param>
    /// <param name="command">命令类型</param>
    /// <param name="streamId">流 ID</param>
    /// <param name="flags">标志位，默认为 0</param>
    public static void WriteEmptyFrame(PipeWriter writer, CommandType command, uint streamId, byte flags = 0)
    {
        var header = new FrameHeader(command, streamId, 0, flags);
        var span = writer.GetSpan(FrameHeader.Size);
        header.WriteTo(span);
        writer.Advance(FrameHeader.Size);
    }
}
