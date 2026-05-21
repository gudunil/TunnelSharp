using System.IO.Pipelines;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Benchmarks;

[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class FrameWriterBenchmark
{
    private Pipe _pipe = null!;
    private Frame _frame;

    [Params(64, 256, 1024, 4096, 16384)]
    public int PayloadSize { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _pipe = new Pipe(new PipeOptions(pauseWriterThreshold: int.MaxValue));
        var payload = new byte[PayloadSize];
        Random.Shared.NextBytes(payload);
        _frame = new Frame(CommandType.Data, 1, payload);
    }

    [IterationSetup]
    public void IterationSetup()
    {
        _pipe.Reset();
    }

    [Benchmark(Description = "帧写入")]
    public void WriteFrame()
    {
        FrameWriter.WriteFrame(_pipe.Writer, in _frame);
    }

    [Benchmark(Description = "帧写入并刷新")]
    public async ValueTask WriteFrameAndFlush()
    {
        FrameWriter.WriteFrame(_pipe.Writer, in _frame);
        await _pipe.Writer.FlushAsync();
    }

    [Benchmark(Description = "空帧写入")]
    public void WriteEmptyFrame()
    {
        FrameWriter.WriteEmptyFrame(_pipe.Writer, CommandType.Ping, 1);
    }
}
