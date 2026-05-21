using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Benchmarks;

[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class FrameHeaderBenchmark
{
    private byte[] _buffer = null!;
    private FrameHeader _header;

    [GlobalSetup]
    public void Setup()
    {
        _buffer = new byte[FrameHeader.Size];
        _header = new FrameHeader(CommandType.Data, 12345, 65536, FrameFlags.Syn);
    }

    [Benchmark(Description = "帧头解析 - 零拷贝")]
    public void ParseFrameHeader()
    {
        ref readonly var parsed = ref FrameHeader.Parse(_buffer);
        _ = parsed;
    }

    [Benchmark(Description = "帧头写入 - 零拷贝")]
    public void WriteFrameHeader()
    {
        _header.WriteTo(_buffer);
    }

    [Benchmark(Description = "帧头创建")]
    public FrameHeader CreateFrameHeader()
    {
        return new FrameHeader(CommandType.Data, 12345, 65536, FrameFlags.Syn);
    }

    [Benchmark(Description = "帧头解析并访问字段")]
    public uint ParseAndAccessFields()
    {
        ref readonly var parsed = ref FrameHeader.Parse(_buffer);
        return parsed.StreamId + parsed.Length;
    }
}
