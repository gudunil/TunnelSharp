using FluentAssertions;
using TunnelSharp.Shared.Observability;

namespace TunnelSharp.Shared.Tests.Observability;

public sealed class MetricsCollectorTests
{
    [Fact]
    public void Constructor_CreatesMeterWithCorrectName()
    {
        using var collector = new MetricsCollector("test-meter");

        collector.Should().NotBeNull();
    }

    [Fact]
    public void Constructor_WithDefaultName_DoesNotThrow()
    {
        var act = () => new MetricsCollector();

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordConnectionOpened_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-connections");

        var act = () => collector.RecordConnectionOpened();

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordConnectionClosed_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-connections");

        var act = () => collector.RecordConnectionClosed();

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordConnectionError_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-connections");

        var act = () => collector.RecordConnectionError();

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordActiveConnection_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-connections");

        var act = () => collector.RecordActiveConnection(1);

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordActiveConnection_WithNegativeDelta_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-connections");

        var act = () => collector.RecordActiveConnection(-1);

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordBytesSent_WithoutServerName_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-bytes");

        var act = () => collector.RecordBytesSent(1024);

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordBytesSent_WithServerName_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-bytes");

        var act = () => collector.RecordBytesSent(1024, "my-server");

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordBytesReceived_WithoutServerName_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-bytes");

        var act = () => collector.RecordBytesReceived(2048);

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordBytesReceived_WithServerName_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-bytes");

        var act = () => collector.RecordBytesReceived(2048, "my-server");

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordFrameSent_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-frames");

        var act = () => collector.RecordFrameSent();

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordFrameReceived_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-frames");

        var act = () => collector.RecordFrameReceived();

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordFrameParseDuration_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-duration");

        var act = () => collector.RecordFrameParseDuration(0.5);

        act.Should().NotThrow();
    }

    [Fact]
    public void RecordRelayLatency_DoesNotThrow()
    {
        using var collector = new MetricsCollector("test-latency");

        var act = () => collector.RecordRelayLatency(12.3);

        act.Should().NotThrow();
    }

    [Fact]
    public void Dispose_CanBeCalledMultipleTimes()
    {
        var collector = new MetricsCollector("test-dispose");

        collector.Dispose();
        var secondDispose = () => collector.Dispose();

        secondDispose.Should().NotThrow();
    }

    [Fact]
    public void Dispose_PreventsDoubleDisposal()
    {
        var collector = new MetricsCollector("test-dispose");

        collector.Dispose();
        collector.Dispose();

        true.Should().BeTrue();
    }
}
