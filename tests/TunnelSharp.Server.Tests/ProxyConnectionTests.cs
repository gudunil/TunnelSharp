using FluentAssertions;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;

namespace TunnelSharp.Server.Tests;

public sealed class ProxyConnectionTests
{
    [Fact]
    public void Constructor_WithValidStream_SetsStreamId()
    {
        var stream = new MultiplexedStream(1, (_, _) => ValueTask.CompletedTask);
        var proxyConn = new ProxyConnection(stream);

        proxyConn.StreamId.Should().Be(1u);
    }

    [Fact]
    public void Stream_ReturnsUnderlyingStream()
    {
        var stream = new MultiplexedStream(42, (_, _) => ValueTask.CompletedTask);
        var proxyConn = new ProxyConnection(stream);

        proxyConn.Stream.Should().NotBeNull();
        proxyConn.Stream.StreamId.Should().Be(42u);
    }
}
