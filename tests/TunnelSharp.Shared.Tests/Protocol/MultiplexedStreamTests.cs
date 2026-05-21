using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class MultiplexedStreamTests
{
    private readonly List<Frame> _sentFrames = new();
    private readonly Func<Frame, CancellationToken, ValueTask> _sendFrame;

    public MultiplexedStreamTests()
    {
        _sendFrame = (frame, ct) =>
        {
            _sentFrames.Add(frame);
            return ValueTask.CompletedTask;
        };
    }

    [Fact]
    public async Task WriteAsync_SendsDataFrameThroughCallback()
    {
        var stream = new MultiplexedStream(1, _sendFrame);
        var data = new ReadOnlyMemory<byte>([0x01, 0x02, 0x03]);

        await stream.WriteAsync(data, CancellationToken.None);

        _sentFrames.Should().HaveCount(1);
        _sentFrames[0].Header.Command.Should().Be(CommandType.Data);
        _sentFrames[0].Header.StreamId.Should().Be(1u);
        _sentFrames[0].Payload.ToArray().Should().BeEquivalentTo([0x01, 0x02, 0x03]);
        _sentFrames[0].Header.Flags.Should().Be(0);

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task ReceiveFrameAsync_WithDataFrame_WritesToPipe()
    {
        var stream = new MultiplexedStream(1, _sendFrame);
        var data = new ReadOnlyMemory<byte>([0xAA, 0xBB]);
        var frame = new Frame(CommandType.Data, 1, data);

        await stream.ReceiveFrameAsync(frame, CancellationToken.None);

        var buffer = new byte[10];
        var read = await stream.ReadAsync(buffer, CancellationToken.None);

        read.Should().Be(2);
        buffer[..read].Should().BeEquivalentTo([0xAA, 0xBB]);

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task ReceiveFrameAsync_WithFinFrame_CompletesRead()
    {
        var stream = new MultiplexedStream(1, _sendFrame);
        var finFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Fin);

        await stream.ReceiveFrameAsync(finFrame, CancellationToken.None);

        stream.IsReadCompleted.Should().BeTrue();
        stream.IsWriteCompleted.Should().BeFalse();

        var buffer = new byte[10];
        var read = await stream.ReadAsync(buffer, CancellationToken.None);
        read.Should().Be(0);

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task ReceiveFrameAsync_WithRstFrame_CompletesBothReadAndWrite()
    {
        var stream = new MultiplexedStream(1, _sendFrame);
        var rstFrame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Rst);

        await stream.ReceiveFrameAsync(rstFrame, CancellationToken.None);

        stream.IsReadCompleted.Should().BeTrue();
        stream.IsWriteCompleted.Should().BeTrue();

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task CloseWriteAsync_SendsFinFrame()
    {
        var stream = new MultiplexedStream(1, _sendFrame);

        await stream.CloseWriteAsync(CancellationToken.None);

        stream.IsWriteCompleted.Should().BeTrue();
        _sentFrames.Should().HaveCount(1);
        _sentFrames[0].IsFin.Should().BeTrue();
        _sentFrames[0].Header.StreamId.Should().Be(1u);

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task ResetAsync_SendsRstFrame()
    {
        var stream = new MultiplexedStream(1, _sendFrame);

        await stream.ResetAsync(CancellationToken.None);

        stream.IsReadCompleted.Should().BeTrue();
        stream.IsWriteCompleted.Should().BeTrue();
        _sentFrames.Should().HaveCount(1);
        _sentFrames[0].IsRst.Should().BeTrue();
        _sentFrames[0].Header.StreamId.Should().Be(1u);

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task ReadAsync_ReturnsDataWrittenByReceiveFrameAsync()
    {
        var stream = new MultiplexedStream(1, _sendFrame);

        var data1 = new ReadOnlyMemory<byte>([0x01, 0x02]);
        var data2 = new ReadOnlyMemory<byte>([0x03, 0x04, 0x05]);

        await stream.ReceiveFrameAsync(new Frame(CommandType.Data, 1, data1), CancellationToken.None);
        await stream.ReceiveFrameAsync(new Frame(CommandType.Data, 1, data2), CancellationToken.None);

        var buffer = new byte[10];
        var read1 = await stream.ReadAsync(buffer, CancellationToken.None);
        read1.Should().Be(5);
        buffer[..read1].Should().BeEquivalentTo([0x01, 0x02, 0x03, 0x04, 0x05]);

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task ReadAsync_ReturnsZeroAfterFin()
    {
        var stream = new MultiplexedStream(1, _sendFrame);

        var data = new ReadOnlyMemory<byte>([0x01]);
        await stream.ReceiveFrameAsync(new Frame(CommandType.Data, 1, data), CancellationToken.None);
        await stream.ReceiveFrameAsync(new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Fin), CancellationToken.None);

        var buffer = new byte[10];
        var read1 = await stream.ReadAsync(buffer, CancellationToken.None);
        read1.Should().Be(1);
        buffer[0].Should().Be(0x01);

        var read2 = await stream.ReadAsync(buffer, CancellationToken.None);
        read2.Should().Be(0);

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task DisposeAsync_CanBeCalledMultipleTimes()
    {
        var stream = new MultiplexedStream(1, _sendFrame);

        await stream.DisposeAsync();
        var act = async () => await stream.DisposeAsync();
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task WriteAsync_AfterWriteCompleted_ThrowsInvalidOperationException()
    {
        var stream = new MultiplexedStream(1, _sendFrame);
        await stream.CloseWriteAsync(CancellationToken.None);

        var act = async () => await stream.WriteAsync(new byte[1], CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Stream is write-completed");

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task WriteAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var stream = new MultiplexedStream(1, _sendFrame);
        await stream.DisposeAsync();

        var act = async () => await stream.WriteAsync(new byte[1], CancellationToken.None);

        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public void StreamId_ReturnsCorrectValue()
    {
        var stream = new MultiplexedStream(42, _sendFrame);
        stream.StreamId.Should().Be(42u);
    }

    [Fact]
    public async Task CloseWriteAsync_CalledTwice_OnlySendsOneFinFrame()
    {
        var stream = new MultiplexedStream(1, _sendFrame);

        await stream.CloseWriteAsync(CancellationToken.None);
        await stream.CloseWriteAsync(CancellationToken.None);

        _sentFrames.Should().HaveCount(1);
        _sentFrames[0].IsFin.Should().BeTrue();

        await stream.DisposeAsync();
    }

    [Fact]
    public async Task ReceiveFrameAsync_MultipleDataFrames_BufferedInPipe()
    {
        var stream = new MultiplexedStream(1, _sendFrame);

        for (int i = 0; i < 5; i++)
        {
            var data = new ReadOnlyMemory<byte>([(byte)i]);
            await stream.ReceiveFrameAsync(new Frame(CommandType.Data, 1, data), CancellationToken.None);
        }

        var buffer = new byte[10];
        var totalRead = 0;
        var result = new List<byte>();

        while (totalRead < 5)
        {
            var read = await stream.ReadAsync(buffer, CancellationToken.None);
            if (read == 0) break;
            result.AddRange(buffer[..read].ToArray());
            totalRead += read;
        }

        result.Should().BeEquivalentTo([0, 1, 2, 3, 4]);

        await stream.DisposeAsync();
    }
}
