using System.Net;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

public sealed class P2pManagerTests
{
    private static (P2pManager Manager, StunClient StunClient, HolePuncher HolePuncher, CgnatDetector CgnatDetector) CreateManager()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunClient = new StunClient(stunServers, Substitute.For<ILogger<StunClient>>());
        var holePuncher = new HolePuncher(Substitute.For<ILogger<HolePuncher>>());
        var cgnatDetector = new CgnatDetector(stunClient, Substitute.For<ILogger<CgnatDetector>>());
        var loggerFactory = Substitute.For<ILoggerFactory>();
        var logger = Substitute.For<ILogger<P2pManager>>();

        var manager = new P2pManager(stunClient, null, holePuncher, cgnatDetector, loggerFactory, logger);
        return (manager, stunClient, holePuncher, cgnatDetector);
    }

    [Fact]
    public void P2pConnectionInfo_DefaultValues_AreCorrect()
    {
        var info = new P2pConnectionInfo();

        info.ConnectionId.Should().BeEmpty();
        info.State.Should().Be(P2pConnectionState.Idle);
        info.RemoteClientId.Should().BeEmpty();
        info.LocalCandidateType.Should().BeNull();
        info.RemoteCandidateType.Should().BeNull();
        info.ConnectedAt.Should().BeNull();
        info.BytesSent.Should().Be(0);
        info.BytesReceived.Should().Be(0);
        info.Method.Should().BeEmpty();
    }

    [Fact]
    public void P2pConnectionInfo_CanSetProperties()
    {
        var now = DateTime.UtcNow;
        var info = new P2pConnectionInfo
        {
            ConnectionId = "abc123",
            State = P2pConnectionState.Connected,
            RemoteClientId = "remote-client",
            LocalCandidateType = IceCandidateType.Host,
            RemoteCandidateType = IceCandidateType.ServerReflexive,
            ConnectedAt = now,
            BytesSent = 1024,
            BytesReceived = 2048,
            Method = "direct"
        };

        info.ConnectionId.Should().Be("abc123");
        info.State.Should().Be(P2pConnectionState.Connected);
        info.RemoteClientId.Should().Be("remote-client");
        info.LocalCandidateType.Should().Be(IceCandidateType.Host);
        info.RemoteCandidateType.Should().Be(IceCandidateType.ServerReflexive);
        info.ConnectedAt.Should().Be(now);
        info.BytesSent.Should().Be(1024);
        info.BytesReceived.Should().Be(2048);
        info.Method.Should().Be("direct");
    }

    [Fact]
    public void P2pConnectionState_Enum_HasExpectedValues()
    {
        var values = Enum.GetValues<P2pConnectionState>();
        values.Should().Contain(new[]
        {
            P2pConnectionState.Idle,
            P2pConnectionState.Discovering,
            P2pConnectionState.Negotiating,
            P2pConnectionState.Connected,
            P2pConnectionState.Relaying,
            P2pConnectionState.Failed
        });
    }

    [Fact]
    public void P2pConnectionEvent_DefaultValues_AreCorrect()
    {
        var evt = new P2pConnectionEvent();

        evt.ConnectionId.Should().BeEmpty();
        evt.OldState.Should().Be(P2pConnectionState.Idle);
        evt.NewState.Should().Be(P2pConnectionState.Idle);
        evt.RemoteClientId.Should().BeEmpty();
        evt.Timestamp.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1));
    }

    [Fact]
    public void P2pConnectionEvent_ToString_ContainsStateTransition()
    {
        var evt = new P2pConnectionEvent
        {
            ConnectionId = "conn1",
            OldState = P2pConnectionState.Discovering,
            NewState = P2pConnectionState.Negotiating,
            RemoteClientId = "remote"
        };

        evt.ToString().Should().Contain("Discovering");
        evt.ToString().Should().Contain("Negotiating");
        evt.ToString().Should().Contain("conn1");
        evt.ToString().Should().Contain("remote");
    }

    [Fact]
    public void P2pStatistics_DefaultValues_AreCorrect()
    {
        var stats = new P2pStatistics();

        stats.TotalConnections.Should().Be(0);
        stats.DirectConnections.Should().Be(0);
        stats.RelayConnections.Should().Be(0);
        stats.DirectRate.Should().Be(0);
        stats.HolePunchSuccessCount.Should().Be(0);
        stats.HolePunchAttemptCount.Should().Be(0);
        stats.HolePunchSuccessRate.Should().Be(0);
        stats.AverageConnectionTime.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void P2pStatistics_WithValues_CalculatesCorrectly()
    {
        var stats = new P2pStatistics
        {
            TotalConnections = 10,
            DirectConnections = 7,
            RelayConnections = 3,
            DirectRate = 7.0 / 10.0,
            HolePunchSuccessCount = 7,
            HolePunchAttemptCount = 10,
            HolePunchSuccessRate = 0.7,
            AverageConnectionTime = TimeSpan.FromMilliseconds(150)
        };

        stats.TotalConnections.Should().Be(10);
        stats.DirectConnections.Should().Be(7);
        stats.RelayConnections.Should().Be(3);
        stats.DirectRate.Should().BeApproximately(0.7, 0.001);
        stats.HolePunchSuccessRate.Should().BeApproximately(0.7, 0.001);
        stats.AverageConnectionTime.Should().Be(TimeSpan.FromMilliseconds(150));
    }

    [Fact]
    public void P2pStatistics_ToString_ContainsKeyMetrics()
    {
        var stats = new P2pStatistics
        {
            TotalConnections = 5,
            DirectConnections = 3,
            RelayConnections = 2,
            DirectRate = 0.6,
            HolePunchSuccessCount = 3,
            HolePunchAttemptCount = 5,
            HolePunchSuccessRate = 0.6,
            AverageConnectionTime = TimeSpan.FromMilliseconds(200)
        };

        var str = stats.ToString();
        str.Should().Contain("Total=5");
        str.Should().Contain("Direct=3");
        str.Should().Contain("Relay=2");
    }

    [Fact]
    public async Task GetConnection_NonExistent_ReturnsNull()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            manager.GetConnection("nonexistent").Should().BeNull();
        }
    }

    [Fact]
    public async Task GetAllConnections_InitiallyEmpty()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            manager.GetAllConnections().Should().BeEmpty();
        }
    }

    [Fact]
    public async Task GetStatistics_InitiallyZero()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            var stats = manager.GetStatistics();
            stats.TotalConnections.Should().Be(0);
            stats.DirectConnections.Should().Be(0);
            stats.RelayConnections.Should().Be(0);
            stats.HolePunchAttemptCount.Should().Be(0);
            stats.HolePunchSuccessCount.Should().Be(0);
        }
    }

    [Fact]
    public async Task DisposeAsync_CalledTwice_DoesNotThrow()
    {
        var (manager, _, _, _) = CreateManager();
        await manager.DisposeAsync();
        var act = async () => await manager.DisposeAsync();
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ConnectAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var (manager, _, _, _) = CreateManager();
        await manager.DisposeAsync();

        var act = async () => await manager.ConnectAsync("remote", CancellationToken.None);
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task DisconnectAsync_AfterDispose_ThrowsObjectDisposedException()
    {
        var (manager, _, _, _) = CreateManager();
        await manager.DisposeAsync();

        var act = async () => await manager.DisconnectAsync("conn1", CancellationToken.None);
        await act.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Fact]
    public async Task DisconnectAsync_NonExistent_ThrowsKeyNotFoundException()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            var act = async () => await manager.DisconnectAsync("nonexistent", CancellationToken.None);
            await act.Should().ThrowAsync<KeyNotFoundException>();
        }
    }

    [Fact]
    public async Task SubscribeAsync_ReceivesEvents()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            var events = new List<P2pConnectionEvent>();
            var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

            var subscribeTask = Task.Run(async () =>
            {
                await foreach (var evt in manager.SubscribeAsync(cts.Token))
                {
                    events.Add(evt);
                    if (events.Count >= 2)
                        break;
                }
            }, cts.Token);

            await Task.Delay(100, CancellationToken.None);

            try
            {
                using var connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await manager.ConnectAsync("remote-client", connectCts.Token);
            }
            catch
            {
            }

            try
            {
                await subscribeTask;
            }
            catch (OperationCanceledException)
            {
            }

            events.Should().NotBeEmpty();
            events[0].NewState.Should().Be(P2pConnectionState.Discovering);
        }
    }

    [Fact]
    public async Task ConnectAsync_FailedState_WhenStunUnavailable()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var result = await manager.ConnectAsync("remote-client", cts.Token);

            result.State.Should().Be(P2pConnectionState.Failed);
            result.RemoteClientId.Should().Be("remote-client");
            result.Method.Should().BeEmpty();
        }
    }

    [Fact]
    public async Task ConnectAsync_CreatesConnectionInfo()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var result = await manager.ConnectAsync("remote-client", cts.Token);

            result.Should().NotBeNull();
            result.ConnectionId.Should().NotBeEmpty();
            result.RemoteClientId.Should().Be("remote-client");

            var retrieved = manager.GetConnection(result.ConnectionId);
            retrieved.Should().NotBeNull();
            retrieved!.ConnectionId.Should().Be(result.ConnectionId);
        }
    }

    [Fact]
    public async Task DisconnectAsync_RemovesConnection()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var result = await manager.ConnectAsync("remote-client", cts.Token);

            await manager.DisconnectAsync(result.ConnectionId, CancellationToken.None);

            manager.GetConnection(result.ConnectionId).Should().BeNull();
        }
    }

    [Fact]
    public async Task GetAllConnections_ReturnsAllConnections()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await manager.ConnectAsync("remote1", cts.Token);
            await manager.ConnectAsync("remote2", cts.Token);

            var connections = manager.GetAllConnections();
            connections.Should().HaveCount(2);
        }
    }

    [Fact]
    public async Task GetStatistics_AfterFailedConnection_RecordsAttempt()
    {
        var (manager, _, _, _) = CreateManager();
        await using (manager)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await manager.ConnectAsync("remote-client", cts.Token);

            var stats = manager.GetStatistics();
            stats.HolePunchAttemptCount.Should().BeGreaterThan(0);
        }
    }

    [Fact]
    public async Task DisposeAsync_ClosesEventChannel()
    {
        var (manager, _, _, _) = CreateManager();
        await manager.DisposeAsync();

        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        var events = new List<P2pConnectionEvent>();

        try
        {
            await foreach (var evt in manager.SubscribeAsync(cts.Token))
            {
                events.Add(evt);
            }
        }
        catch (ChannelClosedException)
        {
        }
        catch (OperationCanceledException)
        {
        }

        events.Should().BeEmpty();
    }
}
