using FluentAssertions;
using TunnelSharp.Shared.Server;
using Xunit;

namespace TunnelSharp.Server.Tests.Server;

public sealed class ProxyMonitorTests
{
    [Fact]
    public void OnConnectionEstablished_IncrementsTotalAndActive()
    {
        var monitor = new ProxyMonitor();

        monitor.OnConnectionEstablished();

        var snapshot = monitor.GetSnapshot();
        snapshot.TotalConnections.Should().Be(1);
        snapshot.ActiveConnections.Should().Be(1);
    }

    [Fact]
    public void OnConnectionClosed_DecrementsActive()
    {
        var monitor = new ProxyMonitor();
        monitor.OnConnectionEstablished();
        monitor.OnConnectionClosed();

        var snapshot = monitor.GetSnapshot();
        snapshot.TotalConnections.Should().Be(1);
        snapshot.ActiveConnections.Should().Be(0);
    }

    [Fact]
    public void OnConnectionFailed_IncrementsFailed()
    {
        var monitor = new ProxyMonitor();
        monitor.OnConnectionFailed();

        var snapshot = monitor.GetSnapshot();
        snapshot.FailedConnections.Should().Be(1);
    }

    [Fact]
    public void OnBytesSent_TracksBytes()
    {
        var monitor = new ProxyMonitor();
        monitor.OnBytesSent(1000);
        monitor.OnBytesSent(500);

        var snapshot = monitor.GetSnapshot();
        snapshot.BytesSent.Should().Be(1500);
    }

    [Fact]
    public void OnBytesReceived_TracksBytes()
    {
        var monitor = new ProxyMonitor();
        monitor.OnBytesReceived(2000);

        var snapshot = monitor.GetSnapshot();
        snapshot.BytesReceived.Should().Be(2000);
    }

    [Fact]
    public void ErrorRate_CalculatedCorrectly()
    {
        var monitor = new ProxyMonitor();
        monitor.OnConnectionEstablished();
        monitor.OnConnectionEstablished();
        monitor.OnConnectionFailed();

        var snapshot = monitor.GetSnapshot();
        snapshot.ErrorRate.Should().BeApproximately(0.5, 0.001);
    }

    [Fact]
    public void ErrorRate_ZeroTotal_ReturnsZero()
    {
        var monitor = new ProxyMonitor();

        var snapshot = monitor.GetSnapshot();
        snapshot.ErrorRate.Should().Be(0);
    }

    [Fact]
    public void PeakConnections_TrackedCorrectly()
    {
        var monitor = new ProxyMonitor();

        monitor.OnConnectionEstablished();
        monitor.OnConnectionEstablished();
        monitor.OnConnectionEstablished();
        monitor.OnConnectionClosed();
        monitor.OnConnectionClosed();

        var snapshot = monitor.GetSnapshot();
        snapshot.PeakConnections.Should().Be(3);
        snapshot.ActiveConnections.Should().Be(1);
    }

    [Fact]
    public async Task ConcurrentOperations_ThreadSafe()
    {
        var monitor = new ProxyMonitor();
        var tasks = new List<Task>();

        for (int i = 0; i < 100; i++)
        {
            tasks.Add(Task.Run(() =>
            {
                monitor.OnConnectionEstablished();
                monitor.OnBytesSent(100);
                monitor.OnBytesReceived(200);
                monitor.OnConnectionClosed();
            }));
        }

        await Task.WhenAll(tasks.ToArray());

        var snapshot = monitor.GetSnapshot();
        snapshot.TotalConnections.Should().Be(100);
        snapshot.ActiveConnections.Should().Be(0);
        snapshot.BytesSent.Should().Be(10000);
        snapshot.BytesReceived.Should().Be(20000);
    }
}
