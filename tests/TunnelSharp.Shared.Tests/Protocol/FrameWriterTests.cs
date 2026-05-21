using System.Buffers;
using System.IO.Pipelines;
using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class FrameWriterTests
{
    private static byte[] SequenceToArray(ReadOnlySequence<byte> sequence)
    {
        var data = new byte[sequence.Length];
        sequence.CopyTo(data);
        return data;
    }

    private static async Task<byte[]> ReadAllPipeBytesAsync(PipeReader reader)
    {
        var readResult = await reader.ReadAsync();
        var data = SequenceToArray(readResult.Buffer);
        reader.AdvanceTo(readResult.Buffer.End);
        return data;
    }

    [Fact]
    public async Task WriteFrame_WritesCorrectHeaderAndPayload()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0x01, 0x02, 0x03, 0x04, 0x05 };
        var frame = new Frame(CommandType.Data, 42, payload, FrameFlags.Syn);

        FrameWriter.WriteFrame(pipe.Writer, in frame);
        await pipe.Writer.FlushAsync();

        var data = await ReadAllPipeBytesAsync(pipe.Reader);

        data.Length.Should().Be(FrameHeader.Size + payload.Length);

        ref readonly var header = ref FrameHeader.Parse(data);
        header.Command.Should().Be(CommandType.Data);
        header.StreamId.Should().Be(42u);
        header.Length.Should().Be((uint)payload.Length);
        header.Flags.Should().Be(FrameFlags.Syn);

        data[FrameHeader.Size..].Should().BeEquivalentTo(payload);
    }

    [Fact]
    public async Task WriteFrame_ZeroLengthPayload_WritesOnlyHeader()
    {
        var pipe = new Pipe();
        var frame = new Frame(CommandType.Ping, 1, ReadOnlyMemory<byte>.Empty);

        FrameWriter.WriteFrame(pipe.Writer, in frame);
        await pipe.Writer.FlushAsync();

        var data = await ReadAllPipeBytesAsync(pipe.Reader);

        data.Length.Should().Be(FrameHeader.Size);

        ref readonly var header = ref FrameHeader.Parse(data);
        header.Command.Should().Be(CommandType.Ping);
        header.StreamId.Should().Be(1u);
        header.Length.Should().Be(0u);
    }

    [Fact]
    public async Task WriteAndFlushAsync_WritesAndFlushes()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0xAA, 0xBB };
        var frame = new Frame(CommandType.Auth, 10, payload, FrameFlags.Syn);

        await FrameWriter.WriteAndFlushAsync(pipe.Writer, frame, CancellationToken.None);

        var data = await ReadAllPipeBytesAsync(pipe.Reader);

        data.Length.Should().Be(FrameHeader.Size + payload.Length);

        ref readonly var header = ref FrameHeader.Parse(data);
        header.Command.Should().Be(CommandType.Auth);
        header.StreamId.Should().Be(10u);
        header.Flags.Should().Be(FrameFlags.Syn);
        data[FrameHeader.Size..].Should().BeEquivalentTo(payload);
    }

    [Fact]
    public async Task WriteEmptyFrame_WritesOnlyHeaderWithZeroLength()
    {
        var pipe = new Pipe();

        FrameWriter.WriteEmptyFrame(pipe.Writer, CommandType.Ping, 5, FrameFlags.Ack);
        await pipe.Writer.FlushAsync();

        var data = await ReadAllPipeBytesAsync(pipe.Reader);

        data.Length.Should().Be(FrameHeader.Size);

        ref readonly var header = ref FrameHeader.Parse(data);
        header.Command.Should().Be(CommandType.Ping);
        header.StreamId.Should().Be(5u);
        header.Length.Should().Be(0u);
        header.Flags.Should().Be(FrameFlags.Ack);
    }

    [Fact]
    public async Task WriteBatchAndFlushAsync_WritesMultipleFrames()
    {
        var pipe = new Pipe();
        var frames = new List<Frame>
        {
            new(CommandType.Data, 1, new byte[] { 0x01 }),
            new(CommandType.Data, 2, new byte[] { 0x02, 0x03 }),
            new(CommandType.Window, 3, ReadOnlyMemory<byte>.Empty, FrameFlags.Ack),
        };

        await FrameWriter.WriteBatchAndFlushAsync(pipe.Writer, frames, CancellationToken.None);

        var readResult = await pipe.Reader.ReadAsync();
        var buffer = readResult.Buffer;
        var data = SequenceToArray(buffer);
        pipe.Reader.AdvanceTo(buffer.End);

        var offset = 0;

        ref readonly var header1 = ref FrameHeader.Parse(data.AsSpan(offset, FrameHeader.Size));
        header1.Command.Should().Be(CommandType.Data);
        header1.StreamId.Should().Be(1u);
        header1.Length.Should().Be(1u);
        data[offset + FrameHeader.Size].Should().Be(0x01);
        offset += FrameHeader.Size + 1;

        ref readonly var header2 = ref FrameHeader.Parse(data.AsSpan(offset, FrameHeader.Size));
        header2.Command.Should().Be(CommandType.Data);
        header2.StreamId.Should().Be(2u);
        header2.Length.Should().Be(2u);
        data[(offset + FrameHeader.Size)..(offset + FrameHeader.Size + 2)].Should().BeEquivalentTo([0x02, 0x03]);
        offset += FrameHeader.Size + 2;

        ref readonly var header3 = ref FrameHeader.Parse(data.AsSpan(offset, FrameHeader.Size));
        header3.Command.Should().Be(CommandType.Window);
        header3.StreamId.Should().Be(3u);
        header3.Length.Should().Be(0u);
        header3.Flags.Should().Be(FrameFlags.Ack);
    }

    [Fact]
    public async Task WriteFrame_PreservesAllHeaderFields()
    {
        var pipe = new Pipe();
        var payload = new byte[] { 0xFF };
        var frame = new Frame(CommandType.Metrics, 0xDEAD, payload, FrameFlags.Rst);

        FrameWriter.WriteFrame(pipe.Writer, in frame);
        await pipe.Writer.FlushAsync();

        var data = await ReadAllPipeBytesAsync(pipe.Reader);

        ref readonly var header = ref FrameHeader.Parse(data);
        header.Version.Should().Be(FrameHeader.CurrentVersion);
        header.Command.Should().Be(CommandType.Metrics);
        header.StreamId.Should().Be(0xDEADu);
        header.Length.Should().Be(1u);
        header.Flags.Should().Be(FrameFlags.Rst);
    }
}
