using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class DemultiplexerTests
{
    [Fact]
    public async Task OpenStreamAsync_CreatesStreamWithEvenId()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var stream = await demux.OpenStreamAsync(CancellationToken.None);

        stream.StreamId.Should().Be(2u);
        (stream.StreamId % 2).Should().Be(0u, "server stream IDs must be even");

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_WithSyn_CreatesNewStream()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var synFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);
        await transport.SimulateReceiveAsync(synFrame);

        demux.ActiveStreamCount.Should().Be(1);
        var stream = demux.GetStream(1);
        stream.Should().NotBeNull();
        stream!.StreamId.Should().Be(1u);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnStreamCreated_FiresOnSyn()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        MultiplexedStream? createdStream = null;
        demux.OnStreamCreated += stream =>
        {
            createdStream = stream;
            return ValueTask.CompletedTask;
        };

        var synFrame = new Frame(CommandType.Data, 3, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);
        await transport.SimulateReceiveAsync(synFrame);

        createdStream.Should().NotBeNull();
        createdStream!.StreamId.Should().Be(3u);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_RoutesDataFramesToCorrectStream()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var synFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);
        await transport.SimulateReceiveAsync(synFrame);

        var data = new ReadOnlyMemory<byte>([0xAA, 0xBB]);
        var dataFrame = new Frame(CommandType.Data, 1, data);
        await transport.SimulateReceiveAsync(dataFrame);

        var stream = demux.GetStream(1);
        stream.Should().NotBeNull();

        var buffer = new byte[10];
        var read = await stream!.ReadAsync(buffer, CancellationToken.None);
        read.Should().Be(2);
        buffer[..read].Should().BeEquivalentTo([0xAA, 0xBB]);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_RemovesStreamOnFin()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var synFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);
        await transport.SimulateReceiveAsync(synFrame);
        demux.ActiveStreamCount.Should().Be(1);

        var finFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Fin);
        await transport.SimulateReceiveAsync(finFrame);

        demux.GetStream(1).Should().BeNull();
        demux.ActiveStreamCount.Should().Be(0);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task ActiveStreamCount_IsCorrect()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        demux.ActiveStreamCount.Should().Be(0);

        await transport.SimulateReceiveAsync(new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn));
        demux.ActiveStreamCount.Should().Be(1);

        await transport.SimulateReceiveAsync(new Frame(CommandType.Data, 3, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn));
        demux.ActiveStreamCount.Should().Be(2);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_CleansUpAllStreams()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        await transport.SimulateReceiveAsync(new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn));
        await transport.SimulateReceiveAsync(new Frame(CommandType.Data, 3, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn));

        demux.ActiveStreamCount.Should().Be(2);

        await demux.DisposeAsync();

        demux.ActiveStreamCount.Should().Be(0);
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_IgnoresControlFrames()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var controlFrame = new Frame(CommandType.Ping, 0, ReadOnlyMemory<byte>.Empty);
        await transport.SimulateReceiveAsync(controlFrame);

        demux.ActiveStreamCount.Should().Be(0);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OpenStreamAsync_IncrementsStreamIdsByTwo()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var stream1 = await demux.OpenStreamAsync(CancellationToken.None);
        var stream2 = await demux.OpenStreamAsync(CancellationToken.None);

        stream1.StreamId.Should().Be(2u);
        stream2.StreamId.Should().Be(4u);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OpenStreamAsync_SendsSynFrame()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        await demux.OpenStreamAsync(CancellationToken.None);

        var synFrames = transport.GetSentFramesWithFlag(FrameFlags.Syn);
        synFrames.Should().HaveCount(1);
        synFrames[0].Header.StreamId.Should().Be(2u);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_IgnoresDataForUnknownStream()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var dataFrame = new Frame(CommandType.Data, 999, new ReadOnlyMemory<byte>([0x01]));
        await transport.SimulateReceiveAsync(dataFrame);

        demux.ActiveStreamCount.Should().Be(0);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_RemovesStreamOnRst()
    {
        var transport = new MockTransport();
        await using var demux = new Demultiplexer(transport);

        var synFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);
        await transport.SimulateReceiveAsync(synFrame);
        demux.ActiveStreamCount.Should().Be(1);

        var rstFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Rst);
        await transport.SimulateReceiveAsync(rstFrame);

        demux.GetStream(1).Should().BeNull();
        demux.ActiveStreamCount.Should().Be(0);

        await demux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OpenStreamAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var transport = new MockTransport();
        var demux = new Demultiplexer(transport);
        await demux.DisposeAsync();

        var act = async () => await demux.OpenStreamAsync(CancellationToken.None);

        await act.Should().ThrowAsync<ObjectDisposedException>();
        await transport.DisposeAsync();
    }
}
