using FluentAssertions;
using TunnelSharp.Shared.Extensions;

namespace TunnelSharp.Shared.Tests.Extensions;

public sealed class SpanExtensionsTests
{
    [Fact]
    public void ConstantTimeEquals_WithEqualSpans_ReturnsTrue()
    {
        ReadOnlySpan<byte> left = [1, 2, 3, 4, 5];
        ReadOnlySpan<byte> right = [1, 2, 3, 4, 5];

        left.ConstantTimeEquals(right).Should().BeTrue();
    }

    [Fact]
    public void ConstantTimeEquals_WithDifferentSpans_ReturnsFalse()
    {
        ReadOnlySpan<byte> left = [1, 2, 3, 4, 5];
        ReadOnlySpan<byte> right = [1, 2, 3, 4, 6];

        left.ConstantTimeEquals(right).Should().BeFalse();
    }

    [Fact]
    public void ConstantTimeEquals_WithDifferentLengths_ReturnsFalse()
    {
        ReadOnlySpan<byte> left = [1, 2, 3];
        ReadOnlySpan<byte> right = [1, 2];

        left.ConstantTimeEquals(right).Should().BeFalse();
    }

    [Fact]
    public void ConstantTimeEquals_WithEmptySpans_ReturnsTrue()
    {
        ReadOnlySpan<byte> left = [];
        ReadOnlySpan<byte> right = [];

        left.ConstantTimeEquals(right).Should().BeTrue();
    }

    [Fact]
    public void ConstantTimeEquals_WithSingleByteDifference_ReturnsFalse()
    {
        ReadOnlySpan<byte> left = [0x00, 0x00, 0x00, 0x00];
        ReadOnlySpan<byte> right = [0x00, 0x00, 0x01, 0x00];

        left.ConstantTimeEquals(right).Should().BeFalse();
    }

    [Fact]
    public void SliceUnsafe_ReturnsCorrectSubSpan()
    {
        ReadOnlySpan<byte> span = [1, 2, 3, 4, 5];

        var slice = span.SliceUnsafe(1, 3);

        slice.ToArray().Should().BeEquivalentTo([2, 3, 4]);
    }

    [Fact]
    public void SliceUnsafe_WithZeroLength_ReturnsEmptySpan()
    {
        ReadOnlySpan<byte> span = [1, 2, 3, 4, 5];

        var slice = span.SliceUnsafe(2, 0);

        slice.Length.Should().Be(0);
    }

    [Fact]
    public void IndexOfSequence_Found_ReturnsCorrectIndex()
    {
        ReadOnlySpan<byte> span = [1, 2, 3, 4, 5, 1, 2, 3];
        ReadOnlySpan<byte> sequence = [3, 4];

        span.IndexOfSequence(sequence).Should().Be(2);
    }

    [Fact]
    public void IndexOfSequence_NotFound_ReturnsMinusOne()
    {
        ReadOnlySpan<byte> span = [1, 2, 3, 4, 5];
        ReadOnlySpan<byte> sequence = [6, 7];

        span.IndexOfSequence(sequence).Should().Be(-1);
    }

    [Fact]
    public void IndexOfSequence_WithEmptySequence_ReturnsZero()
    {
        ReadOnlySpan<byte> span = [1, 2, 3];
        ReadOnlySpan<byte> sequence = [];

        span.IndexOfSequence(sequence).Should().Be(0);
    }

    [Fact]
    public void IndexOfSequence_SequenceLongerThanSpan_ReturnsMinusOne()
    {
        ReadOnlySpan<byte> span = [1, 2];
        ReadOnlySpan<byte> sequence = [1, 2, 3];

        span.IndexOfSequence(sequence).Should().Be(-1);
    }

    [Fact]
    public void IndexOfSequence_AtBeginning_ReturnsZero()
    {
        ReadOnlySpan<byte> span = [1, 2, 3, 4, 5];
        ReadOnlySpan<byte> sequence = [1, 2];

        span.IndexOfSequence(sequence).Should().Be(0);
    }

    [Fact]
    public void IndexOfSequence_AtEnd_ReturnsCorrectIndex()
    {
        ReadOnlySpan<byte> span = [1, 2, 3, 4, 5];
        ReadOnlySpan<byte> sequence = [4, 5];

        span.IndexOfSequence(sequence).Should().Be(3);
    }

    [Fact]
    public void CopyToUnsafe_CopiesDataCorrectly()
    {
        ReadOnlySpan<byte> source = [1, 2, 3, 4, 5];
        Span<byte> destination = new byte[5];

        source.CopyToUnsafe(destination);

        destination.ToArray().Should().BeEquivalentTo([1, 2, 3, 4, 5]);
    }
}
