using System.Buffers;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Benchmarks;

[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
public class BufferPoolBenchmark
{
    private BufferPool _bufferPool = null!;

    [Params(100, 1000, 4096, 10000, 65536, 100000)]
    public int BufferSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _bufferPool = new BufferPool();
    }

    [Benchmark(Description = "租用缓冲区")]
    public RentedBuffer RentBuffer()
    {
        return _bufferPool.Rent(BufferSize);
    }

    [Benchmark(Description = "租用并归还缓冲区")]
    public void RentAndReturnBuffer()
    {
        var buffer = _bufferPool.Rent(BufferSize);
        buffer.Dispose();
    }

    [Benchmark(Description = "ArrayPool.Shared 租用")]
    public byte[]? ArrayPoolRent()
    {
        return ArrayPool<byte>.Shared.Rent(BufferSize);
    }

    [Benchmark(Description = "ArrayPool.Shared 租用并归还")]
    public void ArrayPoolRentAndReturn()
    {
        var buffer = ArrayPool<byte>.Shared.Rent(BufferSize);
        ArrayPool<byte>.Shared.Return(buffer);
    }

    [Benchmark(Description = "new byte[] 分配")]
    public byte[] NewByteArray()
    {
        return new byte[BufferSize];
    }
}
