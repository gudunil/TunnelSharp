using System.Buffers;
using System.IO.Pipelines;

namespace TunnelSharp.Shared.Extensions;

/// <summary>
/// Pipeline 扩展方法
/// </summary>
public static class PipeExtensions
{
    /// <summary>
    /// 从 PipeReader 读取至少指定字节数的数据
    /// </summary>
    /// <param name="reader">管道读取器</param>
    /// <param name="minimumSize">最小读取字节数</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>读取结果</returns>
    public static async ValueTask<ReadResult> ReadAtLeastAsync(
        this PipeReader reader, int minimumSize, CancellationToken ct = default)
    {
        while (true)
        {
            var result = await reader.ReadAsync(ct);
            if (result.Buffer.Length >= minimumSize || result.IsCompleted || result.IsCanceled)
                return result;
            reader.AdvanceTo(result.Buffer.Start, result.Buffer.End);
        }
    }

    /// <summary>
    /// 将 ReadOnlySequence 写入 PipeWriter
    /// </summary>
    /// <param name="writer">管道写入器</param>
    /// <param name="sequence">只读字节序列</param>
    /// <param name="ct">取消令牌</param>
    public static async ValueTask WriteSequenceAsync(
        this PipeWriter writer, ReadOnlySequence<byte> sequence, CancellationToken ct = default)
    {
        foreach (var segment in sequence)
        {
            var span = writer.GetSpan(segment.Length);
            segment.Span.CopyTo(span);
            writer.Advance(segment.Length);
        }
        await writer.FlushAsync(ct);
    }

    /// <summary>
    /// 将 Memory 写入 PipeWriter
    /// </summary>
    /// <param name="writer">管道写入器</param>
    /// <param name="memory">只读内存块</param>
    /// <param name="ct">取消令牌</param>
    public static async ValueTask WriteMemoryAsync(
        this PipeWriter writer, ReadOnlyMemory<byte> memory, CancellationToken ct = default)
    {
        var span = writer.GetSpan(memory.Length);
        memory.Span.CopyTo(span);
        writer.Advance(memory.Length);
        await writer.FlushAsync(ct);
    }
}
