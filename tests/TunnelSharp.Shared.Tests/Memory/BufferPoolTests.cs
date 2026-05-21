using FluentAssertions;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Shared.Tests.Memory;

public sealed class BufferPoolTests
{
    [Fact]
    public void Rent_SmallSize_ReturnsValidBuffer()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(1024);

        buffer.IsAllocated.Should().BeTrue();
        buffer.Length.Should().Be(1024);
        buffer.Array.Length.Should().BeGreaterOrEqualTo(1024);
    }

    [Fact]
    public void Rent_MediumSize_ReturnsValidBuffer()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(32768);

        buffer.IsAllocated.Should().BeTrue();
        buffer.Length.Should().Be(32768);
        buffer.Array.Length.Should().BeGreaterOrEqualTo(32768);
    }

    [Fact]
    public void Rent_LargeSize_ReturnsValidBuffer()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(512 * 1024);

        buffer.IsAllocated.Should().BeTrue();
        buffer.Length.Should().Be(512 * 1024);
        buffer.Array.Length.Should().BeGreaterOrEqualTo(512 * 1024);
    }

    [Fact]
    public void Rent_SizeZero_ThrowsArgumentOutOfRangeException()
    {
        var pool = new BufferPool();
        var act = () => pool.Rent(0);

        act.Should().Throw<ArgumentOutOfRangeException>()
           .WithParameterName("size");
    }

    [Fact]
    public void Rent_NegativeSize_ThrowsArgumentOutOfRangeException()
    {
        var pool = new BufferPool();
        var act = () => pool.Rent(-1);

        act.Should().Throw<ArgumentOutOfRangeException>()
           .WithParameterName("size");
    }

    [Fact]
    public void Rent_DisposeReturnsBuffer_CanRentAgain()
    {
        var pool = new BufferPool();
        byte[] firstArray;
        using (var buffer = pool.Rent(256))
        {
            firstArray = buffer.Array;
        }

        using var secondBuffer = pool.Rent(256);
        secondBuffer.Array.Should().BeSameAs(firstArray);
    }

    [Fact]
    public void RentedBuffer_Memory_ReturnsCorrectLength()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(2048);

        buffer.Memory.Length.Should().Be(2048);
    }

    [Fact]
    public void RentedBuffer_Span_ReturnsCorrectLength()
    {
        var pool = new BufferPool();
        using var buffer = pool.Rent(2048);

        buffer.Span.Length.Should().Be(2048);
    }

    [Fact]
    public void RentedBuffer_IsAllocated_ReturnsTrueWhenActive()
    {
        var pool = new BufferPool();
        var buffer = pool.Rent(100);

        buffer.IsAllocated.Should().BeTrue();
    }

    [Fact]
    public void Rent_ConcurrentRentDispose_WorksCorrectly()
    {
        var pool = new BufferPool();
        var exceptions = new System.Collections.Concurrent.ConcurrentQueue<Exception>();
        var barrier = new Barrier(4);

        Parallel.For(0, 4, i =>
        {
            barrier.SignalAndWait();
            for (int j = 0; j < 1000; j++)
            {
                try
                {
                    using var buffer = pool.Rent(1024);
                    buffer.Span[0] = (byte)i;
                }
                catch (Exception ex)
                {
                    exceptions.Enqueue(ex);
                }
            }
        });

        exceptions.Should().BeEmpty();
    }
}
