using System.Buffers;
using System.IO.Pipelines;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class FrameReaderTests
{
    private static byte[] BuildFrameBytes(CommandType command, uint streamId, byte[] payload, byte flags = 0)
    {
        var header = new FrameHeader(command, streamId, (uint)payload.Length, flags);
        var bytes = new byte[FrameHeader.Size + payload.Length];
        header.WriteTo(bytes);
        payload.CopyTo(bytes, FrameHeader.Size);
        return bytes;
    }

    [Fact]
    public void TryParseFrame_CompleteFrame_ReturnsTrueAndParsesCorrectly()
    {
        var payload = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var frameBytes = BuildFrameBytes(CommandType.Data, 42, payload, FrameFlags.Syn);
        var buffer = new ReadOnlySequence<byte>(frameBytes);

        var result = FrameReader.TryParseFrame(ref buffer, out var frame);

        result.Should().BeTrue();
        frame.Header.Command.Should().Be(CommandType.Data);
        frame.Header.StreamId.Should().Be(42u);
        frame.Header.Length.Should().Be((uint)payload.Length);
        frame.Header.Flags.Should().Be(FrameFlags.Syn);
        frame.Payload.ToArray().Should().BeEquivalentTo(payload);
        buffer.Length.Should().Be(0);
    }

    [Fact]
    public void TryParseFrame_InsufficientDataForHeader_ReturnsFalse()
    {
        var data = new byte[FrameHeader.Size - 1];
        var buffer = new ReadOnlySequence<byte>(data);

        var result = FrameReader.TryParseFrame(ref buffer, out var frame);

        result.Should().BeFalse();
        frame.Should().Be(default(Frame));
        buffer.Length.Should().Be(FrameHeader.Size - 1);
    }

    [Fact]
    public void TryParseFrame_InsufficientDataForPayload_ReturnsFalse()
    {
        var payload = new byte[] { 0x01, 0x02, 0x03, 0x04 };
        var frameBytes = BuildFrameBytes(CommandType.Data, 42, payload);
        var truncated = frameBytes[..(FrameHeader.Size + 2)];
        var buffer = new ReadOnlySequence<byte>(truncated);

        var result = FrameReader.TryParseFrame(ref buffer, out var frame);

        result.Should().BeFalse();
        frame.Should().Be(default(Frame));
    }

    [Fact]
    public void TryParseFrame_CrossSegmentFrame_ParsesCorrectly()
    {
        var payload = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD, 0xEE, 0xFF };
        var frameBytes = BuildFrameBytes(CommandType.Connect, 7, payload, FrameFlags.Syn);

        var seg1 = frameBytes[..6];
        var seg2 = frameBytes[6..12];
        var seg3 = frameBytes[12..];

        var segment1 = new TestSegment(seg1, 0);
        var segment2 = new TestSegment(seg2, seg1.Length);
        var segment3 = new TestSegment(seg3, seg1.Length + seg2.Length);

        segment1.SetNext(segment2);
        segment2.SetNext(segment3);

        var buffer = new ReadOnlySequence<byte>(segment1, 0, segment3, segment3.Memory.Length);

        var result = FrameReader.TryParseFrame(ref buffer, out var frame);

        result.Should().BeTrue();
        frame.Header.Command.Should().Be(CommandType.Connect);
        frame.Header.StreamId.Should().Be(7u);
        frame.Header.Length.Should().Be((uint)payload.Length);
        frame.Header.Flags.Should().Be(FrameFlags.Syn);
        frame.Payload.ToArray().Should().BeEquivalentTo(payload);
    }

    [Fact]
    public void TryParseFrame_ZeroLengthPayload_ReturnsTrue()
    {
        var frameBytes = BuildFrameBytes(CommandType.Ping, 1, []);
        var buffer = new ReadOnlySequence<byte>(frameBytes);

        var result = FrameReader.TryParseFrame(ref buffer, out var frame);

        result.Should().BeTrue();
        frame.Header.Command.Should().Be(CommandType.Ping);
        frame.Header.Length.Should().Be(0u);
        frame.Payload.Length.Should().Be(0);
    }

    [Fact]
    public void TryParseFrame_MultipleFrames_ParsesSequentially()
    {
        var payload1 = new byte[] { 0x01 };
        var payload2 = new byte[] { 0x02, 0x03 };
        var bytes1 = BuildFrameBytes(CommandType.Data, 1, payload1);
        var bytes2 = BuildFrameBytes(CommandType.Window, 2, payload2);
        var combined = bytes1.Concat(bytes2).ToArray();
        var buffer = new ReadOnlySequence<byte>(combined);

        var result1 = FrameReader.TryParseFrame(ref buffer, out var frame1);
        result1.Should().BeTrue();
        frame1.Header.Command.Should().Be(CommandType.Data);
        frame1.Header.StreamId.Should().Be(1u);
        frame1.Payload.ToArray().Should().BeEquivalentTo(payload1);

        var result2 = FrameReader.TryParseFrame(ref buffer, out var frame2);
        result2.Should().BeTrue();
        frame2.Header.Command.Should().Be(CommandType.Window);
        frame2.Header.StreamId.Should().Be(2u);
        frame2.Payload.ToArray().Should().BeEquivalentTo(payload2);

        buffer.Length.Should().Be(0);
    }

    [Fact]
    public async Task ReadFrameAsync_CompleteData_ReturnsFrame()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0xDE, 0xAD, 0xBE, 0xEF };
        var frameBytes = BuildFrameBytes(CommandType.Auth, 99, payload, FrameFlags.Ack);

        await pipe.Writer.WriteAsync(frameBytes);
        await pipe.Writer.CompleteAsync();

        var frame = await FrameReader.ReadFrameAsync(pipe.Reader, CancellationToken.None);

        frame.Should().NotBeNull();
        frame!.Value.Header.Command.Should().Be(CommandType.Auth);
        frame.Value.Header.StreamId.Should().Be(99u);
        frame.Value.Header.Flags.Should().Be(FrameFlags.Ack);
        frame.Value.Payload.ToArray().Should().BeEquivalentTo(payload);
    }

    [Fact]
    public async Task ReadFrameAsync_DataArrivingInChunks_ReturnsFrame()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0x01, 0x02, 0x03 };
        var frameBytes = BuildFrameBytes(CommandType.Data, 5, payload);

        var writeTask = Task.Run(async () =>
        {
            await pipe.Writer.WriteAsync(frameBytes[..4]);
            await Task.Delay(50);
            await pipe.Writer.WriteAsync(frameBytes[4..]);
            await pipe.Writer.CompleteAsync();
        });

        var frame = await FrameReader.ReadFrameAsync(pipe.Reader, CancellationToken.None);

        frame.Should().NotBeNull();
        frame!.Value.Header.Command.Should().Be(CommandType.Data);
        frame.Value.Header.StreamId.Should().Be(5u);
        frame.Value.Payload.ToArray().Should().BeEquivalentTo(payload);

        await writeTask;
    }

    [Fact]
    public async Task ReadFrameAsync_StreamCompletesWithNoData_ReturnsNull()
    {
        var pipe = new Pipe();
        await pipe.Writer.CompleteAsync();

        var frame = await FrameReader.ReadFrameAsync(pipe.Reader, CancellationToken.None);

        frame.Should().BeNull();
    }

    [Fact]
    public async Task ReadFrameAsync_StreamCompletesWithPartialHeader_ReturnsNull()
    {
        var pipe = new Pipe();
        var partialHeader = new byte[FrameHeader.Size - 1];

        await pipe.Writer.WriteAsync(partialHeader);
        await pipe.Writer.CompleteAsync();

        var frame = await FrameReader.ReadFrameAsync(pipe.Reader, CancellationToken.None);

        frame.Should().BeNull();
    }

    private sealed class TestSegment : ReadOnlySequenceSegment<byte>
    {
        public TestSegment(byte[] data, long runningIndex)
        {
            Memory = new ReadOnlyMemory<byte>(data);
            RunningIndex = runningIndex;
        }

        public void SetNext(ReadOnlySequenceSegment<byte> next)
        {
            Next = next;
        }
    }
}
