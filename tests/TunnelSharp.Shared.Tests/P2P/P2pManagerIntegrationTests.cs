using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Shared.Tests.P2P;

[Trait("Category", "Integration")]
public sealed class P2pManagerIntegrationTests
{
    private static P2pManager CreateManagerWithLoopback()
    {
        var stunServers = new[] { new IPEndPoint(IPAddress.Loopback, 3478) };
        var stunClient = new StunClient(stunServers, Substitute.For<ILogger<StunClient>>());
        var holePuncher = new HolePuncher(Substitute.For<ILogger<HolePuncher>>());
        var cgnatDetector = new CgnatDetector(stunClient, Substitute.For<ILogger<CgnatDetector>>());
        var loggerFactory = Substitute.For<ILoggerFactory>();
        var logger = Substitute.For<ILogger<P2pManager>>();

        return new P2pManager(stunClient, null, holePuncher, cgnatDetector, loggerFactory, logger);
    }

    [Fact]
    public async Task ConnectAsync_WithUnreachableStun_FailsGracefully()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var result = await manager.ConnectAsync("remote-client", cts.Token);

        result.State.Should().Be(P2pConnectionState.Failed);
        result.RemoteClientId.Should().Be("remote-client");
        result.Method.Should().BeEmpty();
        result.ConnectedAt.Should().BeNull();
    }

    [Fact]
    public async Task ConnectAsync_CreatesAndTracksConnection()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var result = await manager.ConnectAsync("remote-client", cts.Token);

        result.Should().NotBeNull();
        result.ConnectionId.Should().NotBeEmpty();

        var retrieved = manager.GetConnection(result.ConnectionId);
        retrieved.Should().NotBeNull();
        retrieved!.RemoteClientId.Should().Be("remote-client");
    }

    [Fact]
    public async Task ConnectAsync_MultipleConnections_AllTracked()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await manager.ConnectAsync("remote-1", cts.Token);
        await manager.ConnectAsync("remote-2", cts.Token);

        var allConnections = manager.GetAllConnections();
        allConnections.Should().HaveCount(2);
        allConnections.Select(c => c.RemoteClientId).Should().Contain(new[] { "remote-1", "remote-2" });
    }

    [Fact]
    public async Task ConnectAsync_PublishesStateTransitionEvents()
    {
        await using var manager = CreateManagerWithLoopback();
        var events = new List<P2pConnectionEvent>();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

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

        await manager.ConnectAsync("remote-client", cts.Token);

        try
        {
            await subscribeTask;
        }
        catch (OperationCanceledException)
        {
        }

        events.Should().NotBeEmpty();
        events.Should().Contain(e => e.NewState == P2pConnectionState.Discovering);
    }

    [Fact]
    public async Task DisconnectAsync_RemovesFromActiveConnections()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var result = await manager.ConnectAsync("remote-client", cts.Token);
        manager.GetAllConnections().Should().ContainSingle();

        await manager.DisconnectAsync(result.ConnectionId, CancellationToken.None);

        manager.GetConnection(result.ConnectionId).Should().BeNull();
        manager.GetAllConnections().Should().BeEmpty();
    }

    [Fact]
    public async Task GetStatistics_AfterFailedConnection_RecordsAttempt()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await manager.ConnectAsync("remote-client", cts.Token);

        var stats = manager.GetStatistics();
        stats.HolePunchAttemptCount.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ConnectAsync_Cancelled_ThrowsOperationCanceledException()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource();

        cts.Cancel();

        var act = async () => await manager.ConnectAsync("remote-client", cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task ConnectAsync_ConnectionInfoHasCorrectStateTransitions()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        var result = await manager.ConnectAsync("remote-client", cts.Token);

        var connection = manager.GetConnection(result.ConnectionId);
        connection.Should().NotBeNull();
        connection!.State.Should().BeOneOf(P2pConnectionState.Failed, P2pConnectionState.Connected, P2pConnectionState.Relaying);
    }

    [Fact]
    public async Task DisposeAsync_CleansUpAllConnections()
    {
        var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await manager.ConnectAsync("remote-1", cts.Token);
        await manager.ConnectAsync("remote-2", cts.Token);

        await manager.DisposeAsync();

        manager.GetAllConnections().Should().BeEmpty();
    }

    [Fact]
    public async Task ConnectAsync_ThenGetStatistics_ReflectsConnectionState()
    {
        await using var manager = CreateManagerWithLoopback();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));

        await manager.ConnectAsync("remote-client", cts.Token);

        var stats = manager.GetStatistics();
        stats.TotalConnections.Should().BeGreaterThan(0);
    }
}
