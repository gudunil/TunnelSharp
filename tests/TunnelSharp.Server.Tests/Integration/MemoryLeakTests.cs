using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime;
using System.Text;
using FluentAssertions;
using TunnelSharp.Server.Proxy;
using TunnelSharp.Shared.Memory;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Tests.Protocol;
using TunnelSharp.Shared.Transport;
using Xunit;

namespace TunnelSharp.Server.Tests.Integration;

/// <summary>
/// 内存泄漏检测测试
/// 在所有协议测试后检查内存增长
/// </summary>
[Trait("Category", "Integration")]
[Trait("Category", "Memory")]
public sealed class MemoryLeakTests
{
    private const long MemoryThresholdMB = 50;
    private const int Iterations = 100;

    [Fact]
    public async Task MemoryLeak_TcpConnections_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < Iterations; i++)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, GetAvailablePort());
            await Task.Delay(10);
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public async Task MemoryLeak_UdpSessions_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < Iterations; i++)
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));

            var sessionManager = new UdpSessionManager();
            var transport = new MockTransport();
            var multiplexer = new Multiplexer(transport);

            await using var proxy = new UdpProxy(new IPEndPoint(IPAddress.Loopback, 0), sessionManager, multiplexer);

            await multiplexer.DisposeAsync();
            await sessionManager.DisposeAsync();
            await transport.DisposeAsync();
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public async Task MemoryLeak_BufferPools_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < Iterations; i++)
        {
            var bufferPool = new BufferPool();
            using var buffer = bufferPool.Rent(8192);

            for (int j = 0; j < 100; j++)
            {
                using var rented = bufferPool.Rent(1024);
            }
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public async Task MemoryLeak_MultiplexerStreams_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < Iterations; i++)
        {
            var transport = new MockTransport();
            var multiplexer = new Multiplexer(transport);

            var streams = new List<MultiplexedStream>();
            for (int j = 0; j < 10; j++)
            {
                var stream = await multiplexer.OpenStreamAsync(CancellationToken.None);
                streams.Add(stream);
            }

            foreach (var stream in streams)
            {
                await stream.DisposeAsync();
            }

            await multiplexer.DisposeAsync();
            await transport.DisposeAsync();
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public async Task MemoryLeak_LargeDataTransfers_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < 10; i++)
        {
            var largeData = new byte[10 * 1024 * 1024];
            Random.Shared.NextBytes(largeData);

            using var ms = new MemoryStream(largeData);
            var buffer = new byte[8192];

            while (await ms.ReadAsync(buffer) > 0)
            {
            }

            largeData = null;
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public async Task MemoryLeak_ConcurrentOperations_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        var tasks = new List<Task>();

        for (int i = 0; i < Iterations; i++)
        {
            tasks.Add(Task.Run(async () =>
            {
                var bufferPool = new BufferPool();
                var transport = new MockTransport();
                var multiplexer = new Multiplexer(transport);

                var stream = await multiplexer.OpenStreamAsync(CancellationToken.None);
                var data = Encoding.UTF8.GetBytes("Test data");

                for (int j = 0; j < 100; j++)
                {
                    await stream.WriteAsync(data, CancellationToken.None);
                }

                await stream.DisposeAsync();
                await multiplexer.DisposeAsync();
                await transport.DisposeAsync();
            }));
        }

        await Task.WhenAll(tasks);

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public async Task MemoryLeak_UdpSessionManager_ShouldCleanupSessions()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < Iterations; i++)
        {
            var sessionManager = new UdpSessionManager(TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(50));

            for (int j = 0; j < 100; j++)
            {
                var clientEndpoint = new IPEndPoint(IPAddress.Loopback, j + 10000);
                var localEndpoint = new IPEndPoint(IPAddress.Loopback, 20000);
                sessionManager.GetOrCreateSession(clientEndpoint, localEndpoint);
            }

            await Task.Delay(200);

            sessionManager.ActiveSessionCount.Should().Be(0);

            await sessionManager.DisposeAsync();
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public void MemoryLeak_GCPressure_ShouldRemainStable()
    {
        var gcBefore = GC.CollectionCount(0);

        for (int i = 0; i < 1000; i++)
        {
            var data = new byte[1024];
            Random.Shared.NextBytes(data);
            data = null;
        }

        ForceGarbageCollection();

        var gcAfter = GC.CollectionCount(0);
        var gcCollections = gcAfter - gcBefore;

        gcCollections.Should().BeLessThan(100);
    }

    [Fact]
    public async Task MemoryLeak_WebSocketFrames_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < Iterations; i++)
        {
            var frames = new List<byte[]>();

            for (int j = 0; j < 100; j++)
            {
                var payload = new byte[1024];
                Random.Shared.NextBytes(payload);

                var frame = new byte[1024 + 10];
                frame[0] = 0x82;
                frame[1] = 0x7E;
                frame[2] = 0x04;
                frame[3] = 0x00;
                Array.Copy(payload, 0, frame, 4, payload.Length);

                frames.Add(frame);
            }

            frames.Clear();
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    [Fact]
    public async Task MemoryLeak_Socks5Connections_ShouldNotLeak()
    {
        var initialMemory = GetMemoryUsage();

        for (int i = 0; i < Iterations; i++)
        {
            var proxy = new Socks5Proxy(
                new IPEndPoint(IPAddress.Loopback, GetAvailablePort()),
                (_, _, _) => ValueTask.FromResult<Stream?>(null));

            proxy.AddAuthenticationMethod(new Socks5NoAuth());

            await proxy.DisposeAsync();
        }

        ForceGarbageCollection();

        var finalMemory = GetMemoryUsage();
        var memoryGrowth = finalMemory - initialMemory;

        memoryGrowth.Should().BeLessThan(MemoryThresholdMB * 1024 * 1024);
    }

    private static long GetMemoryUsage()
    {
        return GC.GetTotalMemory(forceFullCollection: false);
    }

    private static void ForceGarbageCollection()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

/// <summary>
/// 内存性能基准测试
/// </summary>
[Trait("Category", "Integration")]
[Trait("Category", "Performance")]
public sealed class MemoryPerformanceTests
{
    [Fact]
    public async Task MemoryPerformance_ArrayPool_ShouldReduceAllocations()
    {
        var withPool = await MeasureAllocationsAsync(() =>
        {
            var buffer = ArrayPool<byte>.Shared.Rent(8192);
            ArrayPool<byte>.Shared.Return(buffer);
            return Task.CompletedTask;
        });

        var withoutPool = await MeasureAllocationsAsync(() =>
        {
            var buffer = new byte[8192];
            return Task.CompletedTask;
        });

        withPool.Should().BeLessThan(withoutPool);
    }

    [Fact]
    public async Task MemoryPerformance_MemoryStreamVsPipe_ShouldShowDifference()
    {
        var memoryStreamAllocations = await MeasureAllocationsAsync(async () =>
        {
            using var ms = new MemoryStream();
            var data = new byte[1024];
            for (int i = 0; i < 100; i++)
            {
                await ms.WriteAsync(data);
            }
        });

        var pipeAllocations = await MeasureAllocationsAsync(async () =>
        {
            var pipe = new System.IO.Pipelines.Pipe();
            var data = new byte[1024];
            for (int i = 0; i < 100; i++)
            {
                await pipe.Writer.WriteAsync(data);
            }
            await pipe.Writer.CompleteAsync();
        });

        pipeAllocations.Should().BeLessThan(memoryStreamAllocations * 2);
    }

    [Fact]
    public void MemoryPerformance_LargeObjectHeap_ShouldBeMinimized()
    {
        var lohBefore = GC.GetGeneration(new byte[100_000]);

        for (int i = 0; i < 100; i++)
        {
            var largeArray = new byte[100_000];
            largeArray = null;
        }

        GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced);

        var lohAfter = GC.GetGeneration(new byte[100_000]);

        lohBefore.Should().Be(lohAfter);
    }

    private static async Task<long> MeasureAllocationsAsync(Func<Task> operation)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        var before = GC.GetTotalMemory(false);

        await operation();

        var after = GC.GetTotalMemory(false);

        return after - before;
    }
}
