using FluentAssertions;
using TunnelSharp.Shared.Collections;

namespace TunnelSharp.Shared.Tests.Collections;

public sealed class CircularBufferTests
{
    [Fact]
    public void Add_WithinCapacity_StoresAllItems()
    {
        var buffer = new CircularBuffer<int>(5);

        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);

        buffer.Count.Should().Be(3);
        buffer.Capacity.Should().Be(5);
    }

    [Fact]
    public void Add_BeyondCapacity_OverwritesOldest()
    {
        var buffer = new CircularBuffer<int>(3);

        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);
        buffer.Add(4);
        buffer.Add(5);

        buffer.Count.Should().Be(3);

        buffer[0].Should().Be(3);
        buffer[1].Should().Be(4);
        buffer[2].Should().Be(5);
    }

    [Fact]
    public void Count_ReturnsCorrectValue()
    {
        var buffer = new CircularBuffer<string>(10);

        buffer.Count.Should().Be(0);

        buffer.Add("a");
        buffer.Add("b");

        buffer.Count.Should().Be(2);
    }

    [Fact]
    public void Capacity_ReturnsConstructorCapacity()
    {
        var buffer = new CircularBuffer<double>(50);
        buffer.Capacity.Should().Be(50);
    }

    [Fact]
    public void Average_CalculatesCorrectly()
    {
        var buffer = new CircularBuffer<double>(5);

        buffer.Add(10.0);
        buffer.Add(20.0);
        buffer.Add(30.0);

        buffer.Average().Should().Be(20.0);
    }

    [Fact]
    public void Average_EmptyBuffer_ReturnsZero()
    {
        var buffer = new CircularBuffer<double>(5);
        buffer.Average().Should().Be(0.0);
    }

    [Fact]
    public void Average_AfterOverwrapping_CalculatesCorrectly()
    {
        var buffer = new CircularBuffer<double>(3);

        buffer.Add(1.0);
        buffer.Add(2.0);
        buffer.Add(3.0);
        buffer.Add(4.0);

        buffer.Average().Should().Be(3.0);
    }

    [Fact]
    public void Average_NonNumericType_ThrowsInvalidOperationException()
    {
        var buffer = new CircularBuffer<string>(5);
        buffer.Add("test");

        buffer.Invoking(b => b.Average())
            .Should().Throw<InvalidOperationException>()
            .WithMessage("Average() is only supported for CircularBuffer<double>.");
    }

    [Fact]
    public void Indexer_ReturnsItemsInOrder()
    {
        var buffer = new CircularBuffer<int>(10);

        buffer.Add(100);
        buffer.Add(200);
        buffer.Add(300);

        buffer[0].Should().Be(100);
        buffer[1].Should().Be(200);
        buffer[2].Should().Be(300);
    }

    [Fact]
    public void Indexer_OutOfRange_ThrowsArgumentOutOfRangeException()
    {
        var buffer = new CircularBuffer<int>(3);

        buffer.Invoking(b => b[-1]).Should().Throw<ArgumentOutOfRangeException>();
        buffer.Invoking(b => b[0]).Should().Throw<ArgumentOutOfRangeException>();

        buffer.Add(1);
        buffer.Invoking(b => b[1]).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void GetEnumerator_ReturnsItemsInOrder()
    {
        var buffer = new CircularBuffer<string>(5);

        buffer.Add("a");
        buffer.Add("b");
        buffer.Add("c");

        var items = buffer.ToList();

        items.Should().HaveCount(3);
        items[0].Should().Be("a");
        items[1].Should().Be("b");
        items[2].Should().Be("c");
    }

    [Fact]
    public void GetEnumerator_AfterOverwrapping_ReturnsCorrectItems()
    {
        var buffer = new CircularBuffer<int>(3);

        buffer.Add(1);
        buffer.Add(2);
        buffer.Add(3);
        buffer.Add(4);
        buffer.Add(5);

        var items = buffer.ToList();

        items.Should().Equal(3, 4, 5);
    }

    [Fact]
    public void Constructor_NonPositiveCapacity_ThrowsArgumentOutOfRangeException()
    {
        FluentActions.Invoking(() => new CircularBuffer<int>(0)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Constructor_ZeroCapacity_ThrowsArgumentOutOfRangeException()
    {
        FluentActions.Invoking(() => new CircularBuffer<int>(0)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void Constructor_NegativeCapacity_ThrowsArgumentOutOfRangeException()
    {
        FluentActions.Invoking(() => new CircularBuffer<int>(-5)).Should().Throw<ArgumentOutOfRangeException>();
    }
}
