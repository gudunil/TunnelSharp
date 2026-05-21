using System.Runtime.CompilerServices;

namespace TunnelSharp.Shared.Extensions;

/// <summary>
/// Span/Memory 零拷贝扩展方法
/// </summary>
public static class SpanExtensions
{
    /// <summary>
    /// 零拷贝切片，返回原始 Span 的子视图
    /// </summary>
    /// <param name="span">源 Span</param>
    /// <param name="start">起始位置</param>
    /// <param name="length">切片长度</param>
    /// <returns>子 Span 视图</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ReadOnlySpan<byte> SliceUnsafe(this ReadOnlySpan<byte> span, int start, int length)
    {
        return span.Slice(start, length);
    }

    /// <summary>
    /// 恒定时间比较两个 Span，防止时序攻击
    /// </summary>
    /// <param name="left">左操作数</param>
    /// <param name="right">右操作数</param>
    /// <returns>是否相等</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static bool ConstantTimeEquals(this ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
            return false;
        int result = 0;
        for (int i = 0; i < left.Length; i++)
        {
            result |= left[i] ^ right[i];
        }
        return result == 0;
    }

    /// <summary>
    /// 在 Span 中查找指定字节序列
    /// </summary>
    /// <param name="span">源 Span</param>
    /// <param name="sequence">要查找的字节序列</param>
    /// <returns>找到的起始索引，未找到返回 -1</returns>
    public static int IndexOfSequence(this ReadOnlySpan<byte> span, ReadOnlySpan<byte> sequence)
    {
        if (sequence.Length == 0)
            return 0;
        if (sequence.Length > span.Length)
            return -1;

        for (int i = 0; i <= span.Length - sequence.Length; i++)
        {
            if (span.Slice(i, sequence.Length).SequenceEqual(sequence))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// 将 Span 写入另一个 Span（不使用 unsafe 代码）
    /// </summary>
    /// <param name="source">源 Span</param>
    /// <param name="destination">目标 Span</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void CopyToUnsafe(this ReadOnlySpan<byte> source, Span<byte> destination)
    {
        source.CopyTo(destination);
    }
}
