using System.Buffers;
using System.IO.Pipelines;

namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 帧读取器，从 ReadOnlySequence&lt;byte&gt; 解析帧
/// 基于 PipeReader，支持跨段帧解析
/// </summary>
public sealed class FrameReader
{
    /// <summary>
    /// 尝试从缓冲区解析一个完整的帧
    /// 当缓冲区跨多个内存段时，使用 ArrayPool 租用临时缓冲区进行帧头解析
    /// </summary>
    /// <param name="buffer">输入缓冲区，解析成功后会向前推进</param>
    /// <param name="frame">解析出的帧</param>
    /// <returns>是否成功解析</returns>
    public static bool TryParseFrame(ref ReadOnlySequence<byte> buffer, out Frame frame)
    {
        frame = default;

        if (buffer.Length < FrameHeader.Size)
            return false;

        FrameHeader header;
        byte[]? rented = null;

        var firstSpan = buffer.FirstSpan;
        if (firstSpan.Length >= FrameHeader.Size)
        {
            header = FrameHeader.Parse(firstSpan.Slice(0, FrameHeader.Size));
        }
        else
        {
            rented = ArrayPool<byte>.Shared.Rent(FrameHeader.Size);
            buffer.Slice(0, FrameHeader.Size).CopyTo(rented.AsSpan(0, FrameHeader.Size));
            header = FrameHeader.Parse(rented.AsSpan(0, FrameHeader.Size));
        }

        var totalFrameSize = FrameHeader.Size + (int)header.Length;
        if (buffer.Length < totalFrameSize)
        {
            if (rented is not null)
                ArrayPool<byte>.Shared.Return(rented);
            return false;
        }

        var payloadSlice = buffer.Slice(FrameHeader.Size, (int)header.Length);
        var payloadBytes = payloadSlice.ToArray();

        frame = new Frame(header, payloadBytes);

        buffer = buffer.Slice(totalFrameSize);

        if (rented is not null)
            ArrayPool<byte>.Shared.Return(rented);

        return true;
    }

    /// <summary>
    /// 从 PipeReader 异步读取帧
    /// 循环读取直到获得完整帧或流结束
    /// </summary>
    /// <param name="reader">PipeReader 实例</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>读取的帧，或 null 表示流结束</returns>
    public static async ValueTask<Frame?> ReadFrameAsync(PipeReader reader, CancellationToken ct)
    {
        while (true)
        {
            var result = await reader.ReadAsync(ct);
            var buffer = result.Buffer;

            if (TryParseFrame(ref buffer, out var frame))
            {
                reader.AdvanceTo(buffer.Start);
                return frame;
            }

            if (result.IsCompleted)
            {
                reader.AdvanceTo(buffer.Start, buffer.End);
                return null;
            }

            reader.AdvanceTo(buffer.Start, buffer.End);
        }
    }
}
