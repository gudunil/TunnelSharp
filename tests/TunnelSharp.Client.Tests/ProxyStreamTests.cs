using FluentAssertions;
using TunnelSharp.Shared.Client;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Client.Tests;

public sealed class ProxyStreamTests
{
    [Fact]
    public void Constructor_WithValidStream_SetsStreamId()
    {
        var multiplexedStream = new MultiplexedStream(1, (_, _) => ValueTask.CompletedTask);
        var proxyStream = new ProxyStream(multiplexedStream);

        proxyStream.StreamId.Should().Be(1u);
    }

    [Fact]
    public void Stream_ReturnsUnderlyingStream()
    {
        var multiplexedStream = new MultiplexedStream(42, (_, _) => ValueTask.CompletedTask);
        var proxyStream = new ProxyStream(multiplexedStream);

        proxyStream.Stream.Should().NotBeNull();
        proxyStream.Stream.StreamId.Should().Be(42u);
    }
}
