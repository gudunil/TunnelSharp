using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class MultiplexerTests
{
    [Fact]
    public async Task OpenStreamAsync_CreatesStreamWithOddId()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var stream = await mux.OpenStreamAsync(CancellationToken.None);

        stream.StreamId.Should().Be(1u);
        (stream.StreamId % 2).Should().Be(1u, "client stream IDs must be odd");

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OpenStreamAsync_SendsSynFrame()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        await mux.OpenStreamAsync(CancellationToken.None);

        var synFrames = transport.GetSentFramesWithFlag(FrameFlags.Syn);
        synFrames.Should().HaveCount(1);
        synFrames[0].Header.StreamId.Should().Be(1u);
        synFrames[0].Header.Command.Should().Be(CommandType.Data);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OpenStreamAsync_IncrementsStreamIdsByTwo()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var stream1 = await mux.OpenStreamAsync(CancellationToken.None);
        var stream2 = await mux.OpenStreamAsync(CancellationToken.None);
        var stream3 = await mux.OpenStreamAsync(CancellationToken.None);

        stream1.StreamId.Should().Be(1u);
        stream2.StreamId.Should().Be(3u);
        stream3.StreamId.Should().Be(5u);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task GetStream_ReturnsExistingStream()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var stream = await mux.OpenStreamAsync(CancellationToken.None);

        var found = mux.GetStream(stream.StreamId);
        found.Should().NotBeNull();
        found!.StreamId.Should().Be(stream.StreamId);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task GetStream_ReturnsNullForNonExistentStream()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var found = mux.GetStream(999);
        found.Should().BeNull();

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_RoutesFramesToCorrectStream()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var stream = await mux.OpenStreamAsync(CancellationToken.None);

        var data = new ReadOnlyMemory<byte>([0x01, 0x02]);
        var dataFrame = new Frame(CommandType.Data, stream.StreamId, data);

        await transport.SimulateReceiveAsync(dataFrame);

        var buffer = new byte[10];
        var read = await stream.ReadAsync(buffer, CancellationToken.None);
        read.Should().Be(2);
        buffer[..read].Should().BeEquivalentTo([0x01, 0x02]);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_RemovesStreamOnFin()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var stream = await mux.OpenStreamAsync(CancellationToken.None);
        mux.ActiveStreamCount.Should().Be(1);

        var finFrame = new Frame(CommandType.Data, stream.StreamId, ReadOnlyMemory<byte>.Empty, FrameFlags.Fin);
        await transport.SimulateReceiveAsync(finFrame);

        mux.GetStream(stream.StreamId).Should().BeNull();
        mux.ActiveStreamCount.Should().Be(0);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_RemovesStreamOnRst()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var stream = await mux.OpenStreamAsync(CancellationToken.None);
        mux.ActiveStreamCount.Should().Be(1);

        var rstFrame = new Frame(CommandType.Data, stream.StreamId, ReadOnlyMemory<byte>.Empty, FrameFlags.Rst);
        await transport.SimulateReceiveAsync(rstFrame);

        mux.GetStream(stream.StreamId).Should().BeNull();
        mux.ActiveStreamCount.Should().Be(0);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task ActiveStreamCount_IsCorrect()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        mux.ActiveStreamCount.Should().Be(0);

        await mux.OpenStreamAsync(CancellationToken.None);
        mux.ActiveStreamCount.Should().Be(1);

        await mux.OpenStreamAsync(CancellationToken.None);
        mux.ActiveStreamCount.Should().Be(2);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_CleansUpAllStreams()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        await mux.OpenStreamAsync(CancellationToken.None);
        await mux.OpenStreamAsync(CancellationToken.None);
        await mux.OpenStreamAsync(CancellationToken.None);

        mux.ActiveStreamCount.Should().Be(3);

        await mux.DisposeAsync();

        mux.ActiveStreamCount.Should().Be(0);
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_IgnoresControlFrames()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var controlFrame = new Frame(CommandType.Ping, 0, ReadOnlyMemory<byte>.Empty);
        await transport.SimulateReceiveAsync(controlFrame);

        mux.ActiveStreamCount.Should().Be(0);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnFrameReceived_IgnoresUnknownStreamId()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var dataFrame = new Frame(CommandType.Data, 999, new ReadOnlyMemory<byte>([0x01]));
        await transport.SimulateReceiveAsync(dataFrame);

        mux.ActiveStreamCount.Should().Be(0);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OnStreamCreated_FiresWhenStreamOpened()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        MultiplexedStream? createdStream = null;
        mux.OnStreamCreated += stream =>
        {
            createdStream = stream;
            return ValueTask.CompletedTask;
        };

        var stream = await mux.OpenStreamAsync(CancellationToken.None);

        createdStream.Should().NotBeNull();
        createdStream!.StreamId.Should().Be(stream.StreamId);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task GetAllStreams_ReturnsAllActiveStreams()
    {
        var transport = new MockTransport();
        await using var mux = new Multiplexer(transport);

        var s1 = await mux.OpenStreamAsync(CancellationToken.None);
        var s2 = await mux.OpenStreamAsync(CancellationToken.None);

        var all = mux.GetAllStreams();
        all.Should().HaveCount(2);
        all.Select(s => s.StreamId).Should().BeEquivalentTo([s1.StreamId, s2.StreamId]);

        await mux.DisposeAsync();
        await transport.DisposeAsync();
    }

    [Fact]
    public async Task OpenStreamAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var transport = new MockTransport();
        var mux = new Multiplexer(transport);
        await mux.DisposeAsync();

        var act = async () => await mux.OpenStreamAsync(CancellationToken.None);

        await act.Should().ThrowAsync<ObjectDisposedException>();
        await transport.DisposeAsync();
    }
}
