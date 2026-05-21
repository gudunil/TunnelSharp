using System.Buffers;
using System.IO.Pipelines;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Benchmarks;

[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class FrameReaderBenchmark
{
    private byte[] _frameData = null!;
    private ReadOnlySequence<byte> _sequence;

    [Params(64, 256, 1024, 4096, 16384)]
    public int PayloadSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var header = new FrameHeader(CommandType.Data, 1, (uint)PayloadSize);
        _frameData = new byte[FrameHeader.Size + PayloadSize];
        header.WriteTo(_frameData);
        Random.Shared.NextBytes(_frameData.AsSpan(FrameHeader.Size));
        _sequence = new ReadOnlySequence<byte>(_frameData);
    }

    [Benchmark(Description = "帧解析")]
    public bool ParseFrame()
    {
        var buffer = _sequence;
        return FrameReader.TryParseFrame(ref buffer, out _);
    }

    [Benchmark(Description = "帧解析并复制Payload")]
    public bool ParseFrameAndCopyPayload()
    {
        var buffer = _sequence;
        if (FrameReader.TryParseFrame(ref buffer, out var frame))
        {
            var payload = frame.Payload.ToArray();
            return payload.Length > 0;
        }
        return false;
    }
}
