using System.Buffers;

namespace TunnelSharp.Shared.Memory;

/// <summary>
/// 自动归还的租用缓冲区，实现 IDisposable 自动归还到 ArrayPool
/// </summary>
public readonly struct RentedBuffer : IDisposable
{
    private readonly byte[] _array;
    private readonly ArrayPool<byte> _pool;
    private readonly int _length;

    /// <summary>
    /// 创建租用缓冲区
    /// </summary>
    /// <param name="array">从池中租用的数组</param>
    /// <param name="pool">所属的 ArrayPool</param>
    /// <param name="length">实际需要的长度</param>
    public RentedBuffer(byte[] array, ArrayPool<byte> pool, int length)
    {
        _array = array;
        _pool = pool;
        _length = length;
    }

    /// <summary>
    /// 获取有效数据的 Memory 视图
    /// </summary>
    public Memory<byte> Memory => _array.AsMemory(0, _length);

    /// <summary>
    /// 获取有效数据的 Span 视图
    /// </summary>
    public Span<byte> Span => _array.AsSpan(0, _length);

    /// <summary>
    /// 实际需要的长度
    /// </summary>
    public int Length => _length;

    /// <summary>
    /// 底层数组（包含可能的额外空间）
    /// </summary>
    public byte[] Array => _array;

    /// <summary>
    /// 是否已初始化（未被 Dispose）
    /// </summary>
    public bool IsAllocated => _array != null;

    /// <summary>
    /// 归还缓冲区到 ArrayPool
    /// </summary>
    public void Dispose()
    {
        _pool?.Return(_array);
    }
}
