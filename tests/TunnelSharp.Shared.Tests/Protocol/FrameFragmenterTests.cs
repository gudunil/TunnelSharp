using FluentAssertions;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Tests.Protocol;

public sealed class FrameFragmenterTests
{
    [Fact]
    public void Fragment_SmallPayload_NoFragmentationNeeded()
    {
        var payload = new byte[100];
        var frame = new Frame(CommandType.Data, 1, payload);

        var result = FrameFragmenter.Fragment(in frame, 1024);

        result.Should().HaveCount(1);
        result[0].Payload.ToArray().Should().BeEquivalentTo(payload);
        result[0].Header.Command.Should().Be(CommandType.Data);
        result[0].Header.StreamId.Should().Be(1u);
    }

    [Fact]
    public void Fragment_LargePayload_FragmentsCorrectly()
    {
        var payload = new byte[250];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i & 0xFF);
        var frame = new Frame(CommandType.Data, 42, payload);

        var result = FrameFragmenter.Fragment(in frame, 100);

        result.Should().HaveCount(3);
        result[0].Payload.Length.Should().Be(100);
        result[1].Payload.Length.Should().Be(100);
        result[2].Payload.Length.Should().Be(50);
    }

    [Fact]
    public void Fragment_ProducesCorrectNumberOfFragments()
    {
        var payload = new byte[301];
        var frame = new Frame(CommandType.Data, 1, payload);

        var result = FrameFragmenter.Fragment(in frame, 100);

        result.Should().HaveCount(4);
        result[0].Payload.Length.Should().Be(100);
        result[1].Payload.Length.Should().Be(100);
        result[2].Payload.Length.Should().Be(100);
        result[3].Payload.Length.Should().Be(1);
    }

    [Fact]
    public void Fragment_FirstFragmentHasSynFlag()
    {
        var payload = new byte[150];
        var frame = new Frame(CommandType.Data, 1, payload);

        var result = FrameFragmenter.Fragment(in frame, 100);

        result[0].Header.HasFlag(FrameFlags.Syn).Should().BeTrue();
        result[1].Header.HasFlag(FrameFlags.Syn).Should().BeFalse();
    }

    [Fact]
    public void Fragment_LastFragmentHasFinFlag()
    {
        var payload = new byte[150];
        var frame = new Frame(CommandType.Data, 1, payload);

        var result = FrameFragmenter.Fragment(in frame, 100);

        result[^1].Header.HasFlag(FrameFlags.Fin).Should().BeTrue();
        result[0].Header.HasFlag(FrameFlags.Fin).Should().BeFalse();
    }

    [Fact]
    public void Fragment_SingleFragmentWhenExactFit_HasBothFlags()
    {
        var payload = new byte[100];
        var frame = new Frame(CommandType.Data, 1, payload, FrameFlags.Syn);

        var result = FrameFragmenter.Fragment(in frame, 100);

        result.Should().HaveCount(1);
        result[0].Header.HasFlag(FrameFlags.Syn).Should().BeTrue();
    }

    [Fact]
    public void Fragment_AllFragmentsPreserveCommandAndStreamId()
    {
        var payload = new byte[250];
        var frame = new Frame(CommandType.Connect, 99, payload);

        var result = FrameFragmenter.Fragment(in frame, 100);

        foreach (var fragment in result)
        {
            fragment.Header.Command.Should().Be(CommandType.Connect);
            fragment.Header.StreamId.Should().Be(99u);
        }
    }

    [Fact]
    public void Fragment_PayloadDataIsPreserved()
    {
        var payload = new byte[150];
        for (var i = 0; i < payload.Length; i++)
            payload[i] = (byte)(i & 0xFF);
        var frame = new Frame(CommandType.Data, 1, payload);

        var result = FrameFragmenter.Fragment(in frame, 100);

        var reassembled = new List<byte>();
        foreach (var fragment in result)
            reassembled.AddRange(fragment.Payload.ToArray());

        reassembled.ToArray().Should().BeEquivalentTo(payload);
    }

    [Fact]
    public void Fragment_OriginalFlagsPreservedInAllFragments()
    {
        var payload = new byte[250];
        var frame = new Frame(CommandType.Data, 1, payload, FrameFlags.Ack);

        var result = FrameFragmenter.Fragment(in frame, 100);

        foreach (var fragment in result)
        {
            fragment.Header.HasFlag(FrameFlags.Ack).Should().BeTrue();
        }
    }

    [Fact]
    public void NeedsFragmentation_LargePayload_ReturnsTrue()
    {
        var payload = new byte[200];
        var frame = new Frame(CommandType.Data, 1, payload);

        FrameFragmenter.NeedsFragmentation(in frame, 100).Should().BeTrue();
    }

    [Fact]
    public void NeedsFragmentation_SmallPayload_ReturnsFalse()
    {
        var payload = new byte[50];
        var frame = new Frame(CommandType.Data, 1, payload);

        FrameFragmenter.NeedsFragmentation(in frame, 100).Should().BeFalse();
    }

    [Fact]
    public void NeedsFragmentation_ExactSizePayload_ReturnsFalse()
    {
        var payload = new byte[100];
        var frame = new Frame(CommandType.Data, 1, payload);

        FrameFragmenter.NeedsFragmentation(in frame, 100).Should().BeFalse();
    }
}
