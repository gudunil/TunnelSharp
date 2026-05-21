using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class FrameTests
{
    [Fact]
    public void Create_WithHeaderAndPayload_SetsPropertiesCorrectly()
    {
        var header = new FrameHeader(CommandType.Data, 42, 5);
        var payload = new ReadOnlyMemory<byte>([1, 2, 3, 4, 5]);
        var frame = new Frame(header, payload);

        frame.Header.Should().Be(header);
        frame.Payload.ToArray().Should().BeEquivalentTo([1, 2, 3, 4, 5]);
    }

    [Fact]
    public void Create_WithCommandStreamIdPayload_ConstructsHeaderCorrectly()
    {
        var payload = new ReadOnlyMemory<byte>([0xAA, 0xBB]);
        var frame = new Frame(CommandType.Connect, 7, payload, FrameFlags.Syn);

        frame.Header.Command.Should().Be(CommandType.Connect);
        frame.Header.StreamId.Should().Be(7u);
        frame.Header.Length.Should().Be(2u);
        frame.Header.Flags.Should().Be(FrameFlags.Syn);
        frame.Payload.ToArray().Should().BeEquivalentTo([0xAA, 0xBB]);
    }

    [Fact]
    public void Create_WithCommandStreamIdPayload_DefaultFlagsAreZero()
    {
        var payload = ReadOnlyMemory<byte>.Empty;
        var frame = new Frame(CommandType.Ping, 1, payload);

        frame.Header.Flags.Should().Be(0);
    }

    [Fact]
    public void TotalSize_ReturnsHeaderSizePlusPayloadLength()
    {
        var payload = new ReadOnlyMemory<byte>(new byte[100]);
        var frame = new Frame(CommandType.Data, 1, payload);

        frame.TotalSize.Should().Be(FrameHeader.Size + 100);
    }

    [Fact]
    public void TotalSize_WithEmptyPayload_IsHeaderSize()
    {
        var frame = new Frame(CommandType.Ping, 1, ReadOnlyMemory<byte>.Empty);

        frame.TotalSize.Should().Be(FrameHeader.Size);
    }

    [Fact]
    public void IsSyn_WhenSynFlagSet_ReturnsTrue()
    {
        var frame = new Frame(CommandType.Connect, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn);

        frame.IsSyn.Should().BeTrue();
        frame.IsFin.Should().BeFalse();
        frame.IsRst.Should().BeFalse();
        frame.IsAck.Should().BeFalse();
    }

    [Fact]
    public void IsFin_WhenFinFlagSet_ReturnsTrue()
    {
        var frame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Fin);

        frame.IsFin.Should().BeTrue();
        frame.IsSyn.Should().BeFalse();
    }

    [Fact]
    public void IsRst_WhenRstFlagSet_ReturnsTrue()
    {
        var frame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Rst);

        frame.IsRst.Should().BeTrue();
    }

    [Fact]
    public void IsAck_WhenAckFlagSet_ReturnsTrue()
    {
        var frame = new Frame(CommandType.AuthAck, 0, ReadOnlyMemory<byte>.Empty, FrameFlags.Ack);

        frame.IsAck.Should().BeTrue();
    }

    [Fact]
    public void IsSyn_WhenNoFlagsSet_ReturnsFalse()
    {
        var frame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty);

        frame.IsSyn.Should().BeFalse();
        frame.IsFin.Should().BeFalse();
        frame.IsRst.Should().BeFalse();
        frame.IsAck.Should().BeFalse();
    }

    [Fact]
    public void MultipleFlags_AllPropertiesReturnTrue()
    {
        var frame = new Frame(CommandType.Data, 1, ReadOnlyMemory<byte>.Empty, FrameFlags.Syn | FrameFlags.Ack);

        frame.IsSyn.Should().BeTrue();
        frame.IsAck.Should().BeTrue();
        frame.IsFin.Should().BeFalse();
        frame.IsRst.Should().BeFalse();
    }

    [Fact]
    public void MaxPayloadSize_IsOneMegabyteMinusHeaderSize()
    {
        Frame.MaxPayloadSize.Should().Be(1024 * 1024 - FrameHeader.Size);
    }

    [Fact]
    public void ToString_ContainsHeaderAndPayloadInfo()
    {
        var payload = new ReadOnlyMemory<byte>(new byte[42]);
        var frame = new Frame(CommandType.Data, 1, payload, FrameFlags.Syn);

        var str = frame.ToString();

        str.Should().Contain("Payload=42B");
        str.Should().Contain("Cmd=Data");
    }
}
