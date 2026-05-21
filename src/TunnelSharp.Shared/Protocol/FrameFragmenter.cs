namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 帧分片器，将大 Payload 分片为多个帧
/// 分片规则：
///   - 第一个分片设置 SYN 标志
///   - 最后一个分片设置 FIN 标志
///   - 中间分片不设置额外标志
///   - 所有分片保持原始帧的 Command 和 StreamId
/// </summary>
public static class FrameFragmenter
{
    /// <summary>
    /// 将帧分片为不超过 maxPayloadSize 的多个帧
    /// </summary>
    /// <param name="frame">原始帧</param>
    /// <param name="maxPayloadSize">单帧最大 Payload 大小</param>
    /// <returns>分片后的帧列表</returns>
    public static List<Frame> Fragment(in Frame frame, int maxPayloadSize)
    {
        if (frame.Payload.Length <= maxPayloadSize)
            return [frame];

        var result = new List<Frame>();
        var offset = 0;
        var remaining = frame.Payload.Length;
        var isFirst = true;

        while (remaining > 0)
        {
            var chunkSize = Math.Min(remaining, maxPayloadSize);
            var chunk = frame.Payload.Slice(offset, chunkSize);
            var flags = frame.Header.Flags;

            if (isFirst)
            {
                flags = (byte)(flags | FrameFlags.Syn);
                isFirst = false;
            }

            if (remaining <= maxPayloadSize)
            {
                flags = (byte)(flags | FrameFlags.Fin);
            }

            result.Add(new Frame(frame.Header.Command, frame.Header.StreamId, chunk, flags));
            offset += chunkSize;
            remaining -= chunkSize;
        }

        return result;
    }

    /// <summary>
    /// 判断帧是否需要分片
    /// </summary>
    /// <param name="frame">待判断的帧</param>
    /// <param name="maxPayloadSize">单帧最大 Payload 大小</param>
    /// <returns>是否需要分片</returns>
    public static bool NeedsFragmentation(in Frame frame, int maxPayloadSize)
    {
        return frame.Payload.Length > maxPayloadSize;
    }
}
