using FluentAssertions;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Shared.Tests.Memory;

public sealed class RentedBufferTests
{
    [Fact]
    public void DefaultRentedBuffer_IsNotAllocated()
    {
        RentedBuffer buffer = default;

        buffer.IsAllocated.Should().BeFalse();
    }

    [Fact]
    public void Memory_ReturnsCorrectSlice()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(512);

        buffer.Memory.Length.Should().Be(512);
        buffer.Memory.Span[0] = 0xAB;
        buffer.Span[0].Should().Be(0xAB);
    }

    [Fact]
    public void Span_ReturnsCorrectSlice()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(256);

        buffer.Span.Length.Should().Be(256);
        buffer.Span.Fill(0xFF);
        buffer.Memory.Span[0].Should().Be(0xFF);
        buffer.Memory.Span[255].Should().Be(0xFF);
    }

    [Fact]
    public void Length_ReturnsCorrectValue()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(4096);

        buffer.Length.Should().Be(4096);
    }

    [Fact]
    public void DoubleDispose_DoesNotCrash()
    {
        var pool = new BufferPool();
        var buffer = pool.Rent(128);

        buffer.Dispose();
        var act = () => buffer.Dispose();

        act.Should().NotThrow();
    }
}
