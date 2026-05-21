using System.Buffers;

namespace TunnelSharp.Shared.Memory;

/// <summary>
/// 分级缓冲区池，按大小分为小/中/大三级
/// 小: ≤4096 字节，中: ≤65536 字节，大: ≤1MB
/// </summary>
public sealed class BufferPool
{
    private readonly ArrayPool<byte> _smallPool;
    private readonly ArrayPool<byte> _mediumPool;
    private readonly ArrayPool<byte> _largePool;

    /// <summary>
    /// 小缓冲区最大大小: 4096 字节
    /// </summary>
    public const int SmallMaxSize = 4096;

    /// <summary>
    /// 中缓冲区最大大小: 65536 字节
    /// </summary>
    public const int MediumMaxSize = 65536;

    /// <summary>
    /// 大缓冲区最大大小: 1MB
    /// </summary>
    public const int LargeMaxSize = 1 << 20;

    /// <summary>
    /// 创建分级缓冲区池
    /// </summary>
    public BufferPool()
    {
        _smallPool = ArrayPool<byte>.Create(SmallMaxSize, 5000);
        _mediumPool = ArrayPool<byte>.Create(MediumMaxSize, 1000);
        _largePool = ArrayPool<byte>.Create(LargeMaxSize, 100);
    }

    /// <summary>
    /// 租用指定大小的缓冲区
    /// </summary>
    /// <param name="size">所需缓冲区大小</param>
    /// <returns>自动归还的租用缓冲区</returns>
    /// <exception cref="ArgumentOutOfRangeException">size 小于等于 0 时抛出</exception>
    public RentedBuffer Rent(int size)
    {
        if (size <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Size must be positive");

        return size switch
        {
            <= SmallMaxSize => new RentedBuffer(_smallPool.Rent(size), _smallPool, size),
            <= MediumMaxSize => new RentedBuffer(_mediumPool.Rent(size), _mediumPool, size),
            _ => new RentedBuffer(_largePool.Rent(size), _largePool, size)
        };
    }
}
