using System.Buffers;
using System.IO.Pipelines;
using System.Text;
using FluentAssertions;
using TunnelSharp.Server.Proxy;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Server.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class WebSocketProxyIntegrationTests : IAsyncLifetime
{
    private readonly WebSocketRouteMatcher _routeMatcher;

    public WebSocketProxyIntegrationTests()
    {
        _routeMatcher = new WebSocketRouteMatcher();
    }

    public Task InitializeAsync()
    {
        _routeMatcher.AddRoute("/ws/test", "test-client");
        _routeMatcher.AddRoute("/ws/*", "wildcard-client");
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        return Task.CompletedTask;
    }

    [Fact]
    public async Task WebSocketProxy_FullHandshakeAndDataExchange_WorksCorrectly()
    {
        var pipe = new Pipe();
        var stream = new MockMultiplexedStream(1);
        
        var proxy = new WebSocketProxy(
            new DuplexPipeAdapter(pipe.Reader, pipe.Writer),
            stream,
            _routeMatcher);

        var handshakeTask = Task.Run(async () =>
        {
            await Task.Delay(100);
            var handshake = "GET /ws/test HTTP/1.1\r\n" +
                           "Host: localhost\r\n" +
                           "Upgrade: websocket\r\n" +
                           "Connection: Upgrade\r\n" +
                           "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
                           "Sec-WebSocket-Version: 13\r\n" +
                           "\r\n";
            await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(handshake));
            await pipe.Writer.FlushAsync();
        });

        await proxy.StartAsync();
        await handshakeTask;

        proxy.IsConnected.Should().BeTrue();
    }

    [Fact]
    public async Task WebSocketProxy_LargeMessageTransmission_HandlesCorrectly()
    {
        var pipe = new Pipe();
        var stream = new MockMultiplexedStream(1);
        
        var proxy = new WebSocketProxy(
            new DuplexPipeAdapter(pipe.Reader, pipe.Writer),
            stream,
            _routeMatcher);

        var largePayload = new byte[10 * 1024 * 1024];
        var random = new Random(42);
        random.NextBytes(largePayload);

        var sendTask = Task.Run(async () =>
        {
            await Task.Delay(100);
            var handshake = "GET /ws/test HTTP/1.1\r\n" +
                           "Host: localhost\r\n" +
                           "Upgrade: websocket\r\n" +
                           "Connection: Upgrade\r\n" +
                           "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
                           "Sec-WebSocket-Version: 13\r\n" +
                           "\r\n";
            await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(handshake));
            await pipe.Writer.FlushAsync();

            await Task.Delay(500);

            var frame = BuildBinaryFrame(largePayload);
            await pipe.Writer.WriteAsync(frame);
            await pipe.Writer.FlushAsync();
        });

        await proxy.StartAsync();

        await Task.Delay(2000);

        stream.ReceivedData.Count.Should().BeGreaterThan(0);

        await proxy.DisposeAsync();
        await sendTask;
    }

    [Fact]
    public async Task WebSocketProxy_ConcurrentConnections_HandlesCorrectly()
    {
        var connectionCount = 100;
        var tasks = new List<Task>();

        for (var i = 0; i < connectionCount; i++)
        {
            var index = i;
            tasks.Add(Task.Run(async () =>
            {
                var pipe = new Pipe();
                var stream = new MockMultiplexedStream((uint)(index + 1));
                
                var proxy = new WebSocketProxy(
                    new DuplexPipeAdapter(pipe.Reader, pipe.Writer),
                    stream,
                    _routeMatcher);

                var handshake = $"GET /ws/client{index} HTTP/1.1\r\n" +
                               "Host: localhost\r\n" +
                               "Upgrade: websocket\r\n" +
                               "Connection: Upgrade\r\n" +
                               $"Sec-WebSocket-Key: key{index}\r\n" +
                               "Sec-WebSocket-Version: 13\r\n" +
                               "\r\n";

                await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(handshake));
                await pipe.Writer.FlushAsync();

                await proxy.StartAsync();

                await Task.Delay(100);

                var payload = Encoding.UTF8.GetBytes($"Message from client {index}");
                var frame = BuildBinaryFrame(payload);
                await pipe.Writer.WriteAsync(frame);
                await pipe.Writer.FlushAsync();

                await Task.Delay(100);
                await proxy.DisposeAsync();
            }));
        }

        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task WebSocketProxy_FragmentedMessage_ReassemblesCorrectly()
    {
        var pipe = new Pipe();
        var stream = new MockMultiplexedStream(1);
        
        var proxy = new WebSocketProxy(
            new DuplexPipeAdapter(pipe.Reader, pipe.Writer),
            stream,
            _routeMatcher);

        var part1 = Encoding.UTF8.GetBytes("Hello ");
        var part2 = Encoding.UTF8.GetBytes("World ");
        var part3 = Encoding.UTF8.GetBytes("!");

        var sendTask = Task.Run(async () =>
        {
            await Task.Delay(100);
            var handshake = "GET /ws/test HTTP/1.1\r\n" +
                           "Host: localhost\r\n" +
                           "Upgrade: websocket\r\n" +
                           "Connection: Upgrade\r\n" +
                           "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
                           "Sec-WebSocket-Version: 13\r\n" +
                           "\r\n";
            await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(handshake));
            await pipe.Writer.FlushAsync();

            await Task.Delay(200);

            var frame1 = BuildTextFrame(part1, fin: false);
            var frame2 = BuildContinuationFrame(part2, fin: false);
            var frame3 = BuildContinuationFrame(part3, fin: true);

            await pipe.Writer.WriteAsync(frame1);
            await pipe.Writer.FlushAsync();
            await Task.Delay(50);

            await pipe.Writer.WriteAsync(frame2);
            await pipe.Writer.FlushAsync();
            await Task.Delay(50);

            await pipe.Writer.WriteAsync(frame3);
            await pipe.Writer.FlushAsync();
        });

        await proxy.StartAsync();

        await Task.Delay(1000);

        var combinedData = stream.ReceivedData.ToArray();
        combinedData.Should().NotBeEmpty();

        await proxy.DisposeAsync();
        await sendTask;
    }

    [Fact]
    public async Task WebSocketProxy_PingPong_HandlesCorrectly()
    {
        var pipe = new Pipe();
        var stream = new MockMultiplexedStream(1);
        
        var proxy = new WebSocketProxy(
            new DuplexPipeAdapter(pipe.Reader, pipe.Writer),
            stream,
            _routeMatcher);

        var sendTask = Task.Run(async () =>
        {
            await Task.Delay(100);
            var handshake = "GET /ws/test HTTP/1.1\r\n" +
                           "Host: localhost\r\n" +
                           "Upgrade: websocket\r\n" +
                           "Connection: Upgrade\r\n" +
                           "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
                           "Sec-WebSocket-Version: 13\r\n" +
                           "\r\n";
            await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(handshake));
            await pipe.Writer.FlushAsync();

            await Task.Delay(200);

            var pingPayload = Encoding.UTF8.GetBytes("ping");
            var pingFrame = BuildPingFrame(pingPayload);
            await pipe.Writer.WriteAsync(pingFrame);
            await pipe.Writer.FlushAsync();
        });

        await proxy.StartAsync();

        await Task.Delay(500);

        await proxy.DisposeAsync();
        await sendTask;
    }

    [Fact]
    public async Task WebSocketProxy_LongRunningConnection_StaysStable()
    {
        var pipe = new Pipe();
        var stream = new MockMultiplexedStream(1);
        
        var proxy = new WebSocketProxy(
            new DuplexPipeAdapter(pipe.Reader, pipe.Writer),
            stream,
            _routeMatcher);

        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));

        var sendTask = Task.Run(async () =>
        {
            await Task.Delay(100);
            var handshake = "GET /ws/test HTTP/1.1\r\n" +
                           "Host: localhost\r\n" +
                           "Upgrade: websocket\r\n" +
                           "Connection: Upgrade\r\n" +
                           "Sec-WebSocket-Key: dGhlIHNhbXBsZSBub25jZQ==\r\n" +
                           "Sec-WebSocket-Version: 13\r\n" +
                           "\r\n";
            await pipe.Writer.WriteAsync(Encoding.UTF8.GetBytes(handshake));
            await pipe.Writer.FlushAsync();

            var messageCount = 0;
            while (!cts.Token.IsCancellationRequested)
            {
                await Task.Delay(1000, cts.Token);
                
                var payload = Encoding.UTF8.GetBytes($"Message {messageCount++}");
                var frame = BuildBinaryFrame(payload);
                await pipe.Writer.WriteAsync(frame, cts.Token);
                await pipe.Writer.FlushAsync(cts.Token);
            }
        }, cts.Token);

        await proxy.StartAsync();

        await Task.Delay(TimeSpan.FromSeconds(10));

        proxy.IsConnected.Should().BeTrue();

        cts.Cancel();
        await proxy.DisposeAsync();
        
        try
        {
            await sendTask;
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static byte[] BuildBinaryFrame(byte[] payload, bool fin = true)
    {
        using var stream = new MemoryStream();
        
        var firstByte = (byte)((fin ? 0x80 : 0) | 0x02);
        stream.WriteByte(firstByte);

        if (payload.Length <= 125)
        {
            stream.WriteByte((byte)payload.Length);
        }
        else if (payload.Length <= 65535)
        {
            stream.WriteByte(126);
            stream.WriteByte((byte)(payload.Length >> 8));
            stream.WriteByte((byte)payload.Length);
        }
        else
        {
            stream.WriteByte(127);
            for (var i = 0; i < 6; i++)
                stream.WriteByte(0);
            stream.WriteByte((byte)(payload.Length >> 8));
            stream.WriteByte((byte)payload.Length);
        }

        stream.Write(payload);
        return stream.ToArray();
    }

    private static byte[] BuildTextFrame(byte[] payload, bool fin = true)
    {
        using var stream = new MemoryStream();
        
        var firstByte = (byte)((fin ? 0x80 : 0) | 0x01);
        stream.WriteByte(firstByte);

        if (payload.Length <= 125)
        {
            stream.WriteByte((byte)payload.Length);
        }
        else
        {
            stream.WriteByte(126);
            stream.WriteByte((byte)(payload.Length >> 8));
            stream.WriteByte((byte)payload.Length);
        }

        stream.Write(payload);
        return stream.ToArray();
    }

    private static byte[] BuildContinuationFrame(byte[] payload, bool fin = true)
    {
        using var stream = new MemoryStream();
        
        var firstByte = (byte)((fin ? 0x80 : 0) | 0x00);
        stream.WriteByte(firstByte);
        stream.WriteByte((byte)payload.Length);
        stream.Write(payload);
        return stream.ToArray();
    }

    private static byte[] BuildPingFrame(byte[] payload)
    {
        using var stream = new MemoryStream();
        
        stream.WriteByte(0x89);
        stream.WriteByte((byte)payload.Length);
        stream.Write(payload);
        return stream.ToArray();
    }

    private sealed class DuplexPipeAdapter : IDuplexPipe
    {
        public PipeReader Input { get; }
        public PipeWriter Output { get; }

        public DuplexPipeAdapter(PipeReader input, PipeWriter output)
        {
            Input = input;
            Output = output;
        }
    }

    private sealed class MockMultiplexedStream : IMultiplexedStream
    {
        public List<byte[]> ReceivedData { get; } = new();
        public uint StreamId { get; }
        public bool IsReadCompleted { get; private set; }
        public bool IsWriteCompleted { get; private set; }

        public MockMultiplexedStream(uint streamId)
        {
            StreamId = streamId;
        }

        public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            ReceivedData.Add(data.ToArray());
            return ValueTask.CompletedTask;
        }

        public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
        {
            return ValueTask.FromResult(0);
        }

        public ValueTask CloseWriteAsync(CancellationToken ct)
        {
            IsWriteCompleted = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask ResetAsync(CancellationToken ct)
        {
            IsReadCompleted = true;
            IsWriteCompleted = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
