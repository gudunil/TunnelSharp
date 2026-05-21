using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Collections;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Shared.Tests.ServerManagement;

public sealed class ServerHealthMonitorTests
{
    private readonly ServerConnectionManager _manager;
    private readonly ConnectionPolicy _policy;
    private readonly EventBus _eventBus;
    private readonly ILogger<ServerHealthMonitor> _logger;
    private readonly TestableServerConnectionManager _testableManager;

    public ServerHealthMonitorTests()
    {
        _eventBus = new EventBus();
        _policy = new ConnectionPolicy { HealthCheckInterval = "1s" };
        _logger = Substitute.For<ILogger<ServerHealthMonitor>>();
        _testableManager = new TestableServerConnectionManager(_eventBus, _policy, Substitute.For<ILogger<ServerConnectionManager>>());
        _manager = _testableManager;
    }

    [Fact]
    public void DetermineHealthStatus_LowLatencyNoPacketLoss_ReturnsHealthy()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 50);
        monitor.RecordPingResult(true, 60);
        monitor.RecordPingResult(true, 55);

        var health = monitor.Health;

        health.Status.Should().Be(HealthStatus.Healthy);
        health.LatencyMs.Should().BeApproximately(55, 0.1);
        health.PacketLoss.Should().Be(0);
    }

    [Fact]
    public void DetermineHealthStatus_PacketLossAtFivePercent_ReturnsWarning()
    {
        var monitor = CreateMonitor();

        for (int i = 0; i < 19; i++)
        {
            monitor.RecordPingResult(true, 50);
        }

        monitor.RecordPingResult(false, 0);

        var health = monitor.Health;

        health.Status.Should().Be(HealthStatus.Warning);
        health.PacketLoss.Should().BeApproximately(0.05, 0.01);
    }

    [Fact]
    public void DetermineHealthStatus_PacketLossAboveFivePercent_ReturnsWarning()
    {
        var monitor = CreateMonitor();

        for (int i = 0; i < 19; i++)
        {
            monitor.RecordPingResult(true, 50);
        }

        monitor.RecordPingResult(false, 0);

        var health = monitor.Health;

        health.Status.Should().Be(HealthStatus.Warning);
    }

    [Fact]
    public void DetermineHealthStatus_LatencyAbove200_ReturnsWarning()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 250);

        var health = monitor.Health;

        health.Status.Should().Be(HealthStatus.Warning);
    }

    [Fact]
    public void DetermineHealthStatus_PacketLossAboveTwentyPercent_ReturnsDegraded()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 50);
        monitor.RecordPingResult(false, 0);

        var health = monitor.Health;

        health.Status.Should().Be(HealthStatus.Degraded);
    }

    [Fact]
    public void DetermineHealthStatus_LatencyAbove500_ReturnsDegraded()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 600);

        var health = monitor.Health;

        health.Status.Should().Be(HealthStatus.Degraded);
    }

    [Fact]
    public void DetermineHealthStatus_PacketLossAboveFiftyPercent_ReturnsCritical()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(false, 0);
        monitor.RecordPingResult(false, 0);
        monitor.RecordPingResult(true, 50);

        var health = monitor.Health;

        health.Status.Should().Be(HealthStatus.Critical);
    }

    [Fact]
    public void RecordPingResult_Success_UpdatesLatencyHistory()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 100);
        monitor.RecordPingResult(true, 200);
        monitor.RecordPingResult(true, 300);

        monitor.Health.LastCheckTime.Should().NotBeNull();

        var latency = monitor.Health.LatencyMs;

        latency.Should().BeApproximately(200, 0.1);
    }

    [Fact]
    public void RecordPingResult_Failure_DoesNotUpdateLatency()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 100);
        monitor.RecordPingResult(false, 0);

        var latency = monitor.Health.LatencyMs;

        latency.Should().Be(100);
    }

    [Fact]
    public void RecordPingResult_UpdatesPacketLoss()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 50);
        monitor.RecordPingResult(false, 0);
        monitor.RecordPingResult(true, 50);

        var health = monitor.Health;

        health.PacketLoss.Should().BeApproximately(1.0 / 3.0, 0.01);
    }

    [Fact]
    public void RecordPingResult_AllSuccess_PacketLossIsZero()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 50);
        monitor.RecordPingResult(true, 60);
        monitor.RecordPingResult(true, 70);

        monitor.Health.PacketLoss.Should().Be(0);
    }

    [Fact]
    public void RecordPingResult_AllFailure_PacketLossIsOne()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(false, 0);
        monitor.RecordPingResult(false, 0);
        monitor.RecordPingResult(false, 0);

        monitor.Health.PacketLoss.Should().Be(1.0);
    }

    [Fact]
    public void UpdateHealth_CalculatesCorrectAverageLatency()
    {
        var monitor = CreateMonitor();

        monitor.RecordPingResult(true, 10);
        monitor.RecordPingResult(true, 20);
        monitor.RecordPingResult(true, 30);
        monitor.RecordPingResult(true, 40);

        var health = monitor.Health;

        health.LatencyMs.Should().BeApproximately(25, 0.1);
    }

    [Fact]
    public void UpdateHealth_CalculatesCorrectPacketLoss()
    {
        var monitor = CreateMonitor();

        for (int i = 0; i < 7; i++)
        {
            monitor.RecordPingResult(true, 50);
        }

        for (int i = 0; i < 3; i++)
        {
            monitor.RecordPingResult(false, 0);
        }

        var health = monitor.Health;

        health.PacketLoss.Should().BeApproximately(0.3, 0.01);
    }

    [Fact]
    public void Health_ReturnsCurrentHealth()
    {
        var monitor = CreateMonitor();

        var health1 = monitor.Health;

        monitor.RecordPingResult(true, 100);

        var health2 = monitor.Health;

        health1.Should().BeSameAs(health2);
        health2.LatencyMs.Should().Be(100);
    }

    [Fact]
    public void Health_InitialState_IsUnknown()
    {
        var monitor = CreateMonitor();

        monitor.Health.Status.Should().Be(HealthStatus.Unknown);
        monitor.Health.LatencyMs.Should().Be(double.PositiveInfinity);
        monitor.Health.PacketLoss.Should().Be(1.0);
    }

    [Fact]
    public void RecordPingResult_LatencyHistoryCapsAt100()
    {
        var monitor = CreateMonitor();

        for (int i = 0; i < 150; i++)
        {
            monitor.RecordPingResult(true, i);
        }

        monitor.Health.LatencyMs.Should().BeApproximately(99.5, 0.5);
    }

    [Fact]
    public void RecordPingResult_PingResultsCapAt50()
    {
        var monitor = CreateMonitor();

        for (int i = 0; i < 60; i++)
        {
            monitor.RecordPingResult(i % 2 == 0, 50);
        }

        var health = monitor.Health;

        health.PacketLoss.Should().BeApproximately(0.5, 0.02);
    }

    [Fact]
    public void DetermineHealthStatus_Boundary_HealthyAtZeroPercentLoss()
    {
        var monitor = CreateMonitor();

        for (int i = 0; i < 10; i++)
        {
            monitor.RecordPingResult(true, 100);
        }

        monitor.Health.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task MonitorAsync_RunsHealthCheckPeriodically()
    {
        _policy.HealthCheckInterval = "100ms";

        var endpoint = new ServerEndpoint
        {
            Name = "test",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = false
        };

        await _manager.AddServerAsync(endpoint, CancellationToken.None);

        var monitor = new ServerHealthMonitor("test", _manager, _policy, _eventBus, _logger);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var monitorTask = monitor.MonitorAsync(cts.Token);

        await monitorTask;

        monitor.Health.LastCheckTime.Should().NotBeNull();
    }

    [Fact]
    public async Task MonitorAsync_ServerUnavailable_RecordsFailure()
    {
        _policy.HealthCheckInterval = "100ms";

        var monitor = new ServerHealthMonitor("nonexistent", _manager, _policy, _eventBus, _logger);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        var monitorTask = monitor.MonitorAsync(cts.Token);

        await monitorTask;

        monitor.Health.PacketLoss.Should().Be(1.0);
        monitor.Health.Status.Should().Be(HealthStatus.Critical);
    }

    [Fact]
    public async Task DisposeAsync_StopsMonitoring()
    {
        var monitor = CreateMonitor();

        await monitor.DisposeAsync();

        var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        var monitorTask = monitor.MonitorAsync(cts.Token);

        await monitorTask;

        monitor.Health.LastCheckTime.Should().BeNull();
    }

    private ServerHealthMonitor CreateMonitor()
    {
        return new ServerHealthMonitor("test", _manager, _policy, _eventBus, _logger);
    }
}
