using System.Buffers;
using System.IO.Pipelines;
using FluentAssertions;
using TunnelSharp.Shared.Extensions;

namespace TunnelSharp.Shared.Tests.Extensions;

public sealed class PipeExtensionsTests
{
    private static byte[] ToArray(ReadOnlySequence<byte> sequence)
    {
        if (sequence.IsSingleSegment)
            return sequence.FirstSpan.ToArray();

        var array = new byte[sequence.Length];
        sequence.CopyTo(array);
        return array;
    }

    [Fact]
    public async Task WriteMemoryAsync_WritesDataCorrectly()
    {
        var pipe = new Pipe();
        var data = new ReadOnlyMemory<byte>([1, 2, 3, 4, 5]);

        await pipe.Writer.WriteMemoryAsync(data);
        await pipe.Writer.CompleteAsync();

        var result = await pipe.Reader.ReadAsync();
        ToArray(result.Buffer).Should().BeEquivalentTo([1, 2, 3, 4, 5]);

        await pipe.Reader.CompleteAsync();
    }

    [Fact]
    public async Task WriteMemoryAsync_WithEmptyMemory_DoesNotThrow()
    {
        var pipe = new Pipe();
        var data = ReadOnlyMemory<byte>.Empty;

        var act = async () => await pipe.Writer.WriteMemoryAsync(data);

        await act.Should().NotThrowAsync();

        await pipe.Writer.CompleteAsync();
        await pipe.Reader.CompleteAsync();
    }

    [Fact]
    public async Task WriteSequenceAsync_WritesDataCorrectly()
    {
        var pipe = new Pipe();
        var data = new byte[] { 10, 20, 30, 40 };
        var sequence = new ReadOnlySequence<byte>(data);

        await pipe.Writer.WriteSequenceAsync(sequence);
        await pipe.Writer.CompleteAsync();

        var result = await pipe.Reader.ReadAsync();
        ToArray(result.Buffer).Should().BeEquivalentTo([10, 20, 30, 40]);

        await pipe.Reader.CompleteAsync();
    }

    [Fact]
    public async Task ReadAtLeastAsync_ReadsMinimumData()
    {
        var pipe = new Pipe();

        _ = Task.Run(async () =>
        {
            await Task.Delay(50);
            await pipe.Writer.WriteAsync(new byte[] { 1, 2, 3 });
            await pipe.Writer.WriteAsync(new byte[] { 4, 5 });
            await pipe.Writer.CompleteAsync();
        });

        var result = await pipe.Reader.ReadAtLeastAsync(5);

        result.Buffer.Length.Should().BeGreaterOrEqualTo(5);
        ToArray(result.Buffer).Should().BeEquivalentTo([1, 2, 3, 4, 5]);

        await pipe.Reader.CompleteAsync();
    }

    [Fact]
    public async Task ReadAtLeastAsync_WithCompletedPipe_ReturnsPartialData()
    {
        var pipe = new Pipe();

        await pipe.Writer.WriteAsync(new byte[] { 1, 2 });
        await pipe.Writer.CompleteAsync();

        var result = await pipe.Reader.ReadAtLeastAsync(5);

        result.IsCompleted.Should().BeTrue();
        result.Buffer.Length.Should().Be(2);

        await pipe.Reader.CompleteAsync();
    }

    [Fact]
    public async Task WriteMemoryAsync_LargeData_WritesCorrectly()
    {
        var pipe = new Pipe();
        var data = new ReadOnlyMemory<byte>(Enumerable.Range(0, 10000).Select(i => (byte)(i % 256)).ToArray());

        await pipe.Writer.WriteMemoryAsync(data);
        await pipe.Writer.CompleteAsync();

        var result = await pipe.Reader.ReadAsync();
        result.Buffer.Length.Should().Be(10000);

        await pipe.Reader.CompleteAsync();
    }
}
