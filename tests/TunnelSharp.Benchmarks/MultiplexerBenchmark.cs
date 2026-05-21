using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Benchmarks;

[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
[ThreadingDiagnoser]
public class MultiplexerBenchmark
{
    private MockTransport _transport = null!;
    private Multiplexer _multiplexer = null!;

    [Params(10, 100, 1000)]
    public int StreamCount { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _transport = new MockTransport();
        _multiplexer = new Multiplexer(_transport);
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        await _multiplexer.DisposeAsync();
    }

    [Benchmark(Description = "打开多个流")]
    public async Task OpenMultipleStreams()
    {
        var streams = new List<MultiplexedStream>();
        for (int i = 0; i < StreamCount; i++)
        {
            streams.Add(await _multiplexer.OpenStreamAsync(CancellationToken.None));
        }
    }

    [Benchmark(Description = "打开并关闭流")]
    public async Task OpenAndCloseStreams()
    {
        for (int i = 0; i < StreamCount; i++)
        {
            var stream = await _multiplexer.OpenStreamAsync(CancellationToken.None);
            await stream.DisposeAsync();
        }
    }
}

internal sealed class MockTransport : ITransport
{
    public bool IsConnected => true;
    public string? RemoteEndPoint => "mock://localhost";
    public bool IsEncrypted => false;
    public EncryptionType EncryptionType => EncryptionType.None;

#pragma warning disable CS0067
    public event Func<Frame, ValueTask>? OnFrameReceived;
    public event Func<ValueTask>? OnClosed;
#pragma warning restore CS0067

    public Task ConnectAsync(CancellationToken ct) => Task.CompletedTask;
    public Task RunAsync(CancellationToken ct) => Task.Delay(Timeout.Infinite, ct);

    public ValueTask SendFrameAsync(Frame frame, CancellationToken ct)
    {
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
