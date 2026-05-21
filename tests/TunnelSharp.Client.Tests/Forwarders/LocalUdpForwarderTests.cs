using FluentAssertions;
using System.Net;
using TunnelSharp.Client.Forwarders;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Client.Tests.Forwarders;

public sealed class LocalUdpForwarderTests
{
    [Fact]
    public async Task LocalUdpForwarder_Create_SetsStreamId()
    {
        var stream = new MultiplexedStream(1, (_, _) => ValueTask.CompletedTask);
        await using var forwarder = new LocalUdpForwarder(stream);

        forwarder.StreamId.Should().Be(1u);
        forwarder.IsRunning.Should().BeTrue();

        await forwarder.DisposeAsync();
        await stream.DisposeAsync();
    }

    [Fact]
    public async Task LocalUdpForwarder_Dispose_StopsRunning()
    {
        var stream = new MultiplexedStream(1, (_, _) => ValueTask.CompletedTask);
        var forwarder = new LocalUdpForwarder(stream);

        forwarder.IsRunning.Should().BeTrue();

        await forwarder.DisposeAsync();

        forwarder.IsRunning.Should().BeFalse();
        await stream.DisposeAsync();
    }

    [Fact]
    public async Task LocalUdpForwarder_DisposeAsync_DisposesStream()
    {
        var stream = new MultiplexedStream(1, (_, _) => ValueTask.CompletedTask);
        var forwarder = new LocalUdpForwarder(stream);

        await forwarder.DisposeAsync();

        stream.IsReadCompleted.Should().BeTrue();
    }
}
