using System.Collections.Concurrent;
using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Shared.Tests.ServerManagement;

public sealed class ServerConnectionManagerTests
{
    private readonly EventBus _eventBus;
    private readonly ConnectionPolicy _policy;
    private readonly ILogger<ServerConnectionManager> _logger;
    private readonly TestableServerConnectionManager _manager;

    public ServerConnectionManagerTests()
    {
        _eventBus = new EventBus();
        _policy = new ConnectionPolicy();
        _logger = Substitute.For<ILogger<ServerConnectionManager>>();
        _manager = new TestableServerConnectionManager(_eventBus, _policy, _logger);
    }

    [Fact]
    public async Task AddServerAsync_WithAutoConnect_ConnectsAutomatically()
    {
        var cts = new CancellationTokenSource();
        var endpoint = new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true
        };

        await _manager.AddServerAsync(endpoint, cts.Token);

        var server = _manager.GetActiveServer("primary");
        server.Should().NotBeNull();
        server!.State.Current.Should().Be(ServerConnectionState.Connected);
    }

    [Fact]
    public async Task AddServerAsync_WithoutAutoConnect_RemainsDisconnected()
    {
        var cts = new CancellationTokenSource();
        var endpoint = new ServerEndpoint
        {
            Name = "secondary",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = false
        };

        await _manager.AddServerAsync(endpoint, cts.Token);

        var statuses = _manager.GetAllStatuses();
        statuses.Should().HaveCount(1);
        statuses[0].State.Should().Be(ServerConnectionState.Disconnected);
    }

    [Fact]
    public async Task AddServerAsync_DuplicateName_ThrowsArgumentException()
    {
        var cts = new CancellationTokenSource();
        var endpoint = new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = false
        };

        await _manager.AddServerAsync(endpoint, cts.Token);

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await _manager.AddServerAsync(endpoint, cts.Token));
    }

    [Fact]
    public async Task RemoveServerAsync_RemovesAndDisconnects()
    {
        var cts = new CancellationTokenSource();
        var endpoint = new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true
        };

        await _manager.AddServerAsync(endpoint, cts.Token);
        var result = await _manager.RemoveServerAsync("primary", cts.Token);

        result.Should().BeTrue();
        _manager.GetAllStatuses().Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveServerAsync_NonExistent_ReturnsFalse()
    {
        var cts = new CancellationTokenSource();
        var result = await _manager.RemoveServerAsync("ghost", cts.Token);

        result.Should().BeFalse();
    }

    [Fact]
    public async Task ConnectAsync_TransitionsToConnectedAndPublishesEvent()
    {
        var cts = new CancellationTokenSource();
        var endpoint = new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = false
        };

        await _manager.AddServerAsync(endpoint, cts.Token);

        ServerConnectedEvent? receivedEvent = null;
        _eventBus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            receivedEvent = evt;
            return ValueTask.CompletedTask;
        });

        await StartEventProcessing();

        await _manager.ConnectAsync("primary", cts.Token);

        var server = _manager.GetActiveServer("primary");
        server.Should().NotBeNull();
        server!.State.Current.Should().Be(ServerConnectionState.Connected);
        server.FailureCount.Should().Be(0);

        await StopEventProcessing();
        await Task.Delay(50);
        receivedEvent.Should().NotBeNull();
        receivedEvent!.ServerName.Should().Be("primary");
    }

    [Fact]
    public async Task ConnectAsync_NonExistentServer_ThrowsArgumentException()
    {
        var cts = new CancellationTokenSource();

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await _manager.ConnectAsync("ghost", cts.Token));
    }

    [Fact]
    public async Task ConnectAsync_ConnectionFailure_TransitionsToFailedAndPublishesEvent()
    {
        var cts = new CancellationTokenSource();
        var endpoint = new ServerEndpoint
        {
            Name = "unstable",
            Addr = "127.0.0.1",
            Port = 9999,
            AutoConnect = false
        };

        await _manager.AddServerAsync(endpoint, cts.Token);
        _manager.SetShouldFailConnection("unstable", true);

        ServerConnectionFailedEvent? receivedEvent = null;
        _eventBus.Subscribe<ServerConnectionFailedEvent>((evt, ct) =>
        {
            receivedEvent = evt;
            return ValueTask.CompletedTask;
        });

        await StartEventProcessing();

        await _manager.ConnectAsync("unstable", cts.Token);

        var statuses = _manager.GetAllStatuses();
        var status = statuses.First(s => s.Name == "unstable");
        status.State.Should().Be(ServerConnectionState.Failed);

        var managed = _manager.Servers["unstable"];
        managed.FailureCount.Should().Be(1);

        await StopEventProcessing();
        await Task.Delay(50);
        receivedEvent.Should().NotBeNull();
        receivedEvent!.ServerName.Should().Be("unstable");
    }

    [Fact]
    public async Task DisconnectAsync_TransitionsToDisconnectedAndPublishesEvent()
    {
        var cts = new CancellationTokenSource();
        var endpoint = new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true
        };

        await _manager.AddServerAsync(endpoint, cts.Token);

        ServerDisconnectedEvent? receivedEvent = null;
        _eventBus.Subscribe<ServerDisconnectedEvent>((evt, ct) =>
        {
            receivedEvent = evt;
            return ValueTask.CompletedTask;
        });

        await StartEventProcessing();

        await _manager.DisconnectAsync("primary", cts.Token);

        var statuses = _manager.GetAllStatuses();
        var status = statuses.First(s => s.Name == "primary");
        status.State.Should().Be(ServerConnectionState.Disconnected);

        await StopEventProcessing();
        await Task.Delay(50);
        receivedEvent.Should().NotBeNull();
        receivedEvent!.ServerName.Should().Be("primary");
    }

    [Fact]
    public async Task DisconnectAsync_NonExistentServer_ThrowsArgumentException()
    {
        var cts = new CancellationTokenSource();

        await Assert.ThrowsAsync<ArgumentException>(async () =>
            await _manager.DisconnectAsync("ghost", cts.Token));
    }

    [Fact]
    public async Task GetActiveServer_WithPreferredName_ReturnsPreferredWhenConnected()
    {
        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true,
            Priority = 1
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "backup",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = true,
            Priority = 2
        }, cts.Token);

        var result = _manager.GetActiveServer("backup");

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("backup");
    }

    [Fact]
    public async Task GetActiveServer_WithPreferredName_ReturnsBestWhenPreferredNotConnected()
    {
        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = false,
            Priority = 1
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "backup",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = true,
            Priority = 2
        }, cts.Token);

        var result = _manager.GetActiveServer("primary");

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("backup");
    }

    [Fact]
    public async Task GetActiveServer_SelectsByPriority()
    {
        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "low_priority",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true,
            Priority = 10
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "high_priority",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = true,
            Priority = 1
        }, cts.Token);

        var result = _manager.GetActiveServer();

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("high_priority");
    }

    [Fact]
    public async Task GetActiveServer_TieBreaksByLatency()
    {
        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "slow",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true,
            Priority = 5
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "fast",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = true,
            Priority = 5
        }, cts.Token);

        var fastServer = _manager.GetActiveServer("fast");
        fastServer!.Health.LatencyMs = 10;

        var slowServer = _manager.GetActiveServer("slow");
        slowServer!.Health.LatencyMs = 100;

        var result = _manager.GetActiveServer();

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("fast");
    }

    [Fact]
    public async Task GetAllStatuses_ReturnsAllServerStatuses()
    {
        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true,
            Priority = 1
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "backup",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = false,
            Priority = 2
        }, cts.Token);

        var statuses = _manager.GetAllStatuses();

        statuses.Should().HaveCount(2);

        var primary = statuses.First(s => s.Name == "primary");
        primary.Address.Should().Be("127.0.0.1");
        primary.Port.Should().Be(7000);
        primary.State.Should().Be(ServerConnectionState.Connected);
        primary.Priority.Should().Be(1);

        var backup = statuses.First(s => s.Name == "backup");
        backup.State.Should().Be(ServerConnectionState.Disconnected);
    }

    [Fact]
    public async Task TryFailoverAsync_ConnectsToBackup()
    {
        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = false,
            Priority = 1
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "backup",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = false,
            Priority = 2
        }, cts.Token);

        _manager.SetShouldFailConnection("primary", true);

        await _manager.ConnectAsync("primary", cts.Token);

        ServerFailoverEvent? receivedEvent = null;
        _eventBus.Subscribe<ServerFailoverEvent>((evt, ct) =>
        {
            receivedEvent = evt;
            return ValueTask.CompletedTask;
        });

        await StartEventProcessing();

        await _manager.TryFailoverAsync("primary", cts.Token);

        var backup = _manager.GetActiveServer("backup");
        backup.Should().NotBeNull();
        backup!.State.Current.Should().Be(ServerConnectionState.Connected);

        await StopEventProcessing();
        await Task.Delay(50);
        receivedEvent.Should().NotBeNull();
        receivedEvent!.FailedServer.Should().Be("primary");
        receivedEvent.NewServer.Should().Be("backup");
    }

    [Fact]
    public async Task TryFailoverAsync_NoCandidates_LogsError()
    {
        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "only",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = true,
            Priority = 1
        }, cts.Token);

        await _manager.TryFailoverAsync("only", cts.Token);

        _logger.Received(1).Log(
            LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("No suitable failover candidate")),
            Arg.Any<Exception>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public void GetServerHealth_ExistingServer_ReturnsHealth()
    {
        var endpoint = new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000
        };

        var managed = new ManagedServer(endpoint);
        _manager.Servers.TryAdd("primary", managed);

        var health = _manager.GetServerHealth("primary");

        health.Should().NotBeNull();
        health.Should().Be(managed.Health);
    }

    [Fact]
    public void GetServerHealth_NonExistentServer_ReturnsNull()
    {
        var health = _manager.GetServerHealth("ghost");

        health.Should().BeNull();
    }

    [Fact]
    public async Task ConnectAsync_TriggersFailover_WhenThresholdReached()
    {
        _policy.FailoverEnabled = true;
        _policy.FailoverThreshold = 1;

        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = false,
            Priority = 1
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "backup",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = false,
            Priority = 2
        }, cts.Token);

        _manager.SetShouldFailConnection("primary", true);

        await _manager.ConnectAsync("primary", cts.Token);

        var backup = _manager.GetActiveServer("backup");
        backup.Should().NotBeNull();
        backup!.State.Current.Should().Be(ServerConnectionState.Connected);
    }

    [Fact]
    public async Task ConnectAsync_FailoverDisabled_DoesNotAttemptFailover()
    {
        _policy.FailoverEnabled = false;
        _policy.FailoverThreshold = 1;

        var cts = new CancellationTokenSource();

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "primary",
            Addr = "127.0.0.1",
            Port = 7000,
            AutoConnect = false,
            Priority = 1
        }, cts.Token);

        await _manager.AddServerAsync(new ServerEndpoint
        {
            Name = "backup",
            Addr = "127.0.0.1",
            Port = 7001,
            AutoConnect = false,
            Priority = 2
        }, cts.Token);

        _manager.SetShouldFailConnection("primary", true);

        await _manager.ConnectAsync("primary", cts.Token);

        var backup = _manager.GetActiveServer("backup");
        backup.Should().BeNull();
    }

    private Task _eventProcessingTask = Task.CompletedTask;
    private CancellationTokenSource _eventCts = new();

    private Task StartEventProcessing()
    {
        _eventCts = new CancellationTokenSource();
        _eventProcessingTask = Task.Run(() => _eventBus.ProcessAsync(_eventCts.Token));
        return Task.Delay(20);
    }

    private async Task StopEventProcessing()
    {
        _eventCts.Cancel();
        try
        {
            await _eventProcessingTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (OperationCanceledException)
        {
        }
    }
}

/// <summary>
/// 可测试的 ServerConnectionManager 子类，允许模拟连接行为
/// </summary>
public sealed class TestableServerConnectionManager : ServerConnectionManager
{
    private readonly Dictionary<string, bool> _shouldFail = new();

    public ConcurrentDictionary<string, ManagedServer> Servers =>
        typeof(ServerConnectionManager)
            .GetField("_servers", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .GetValue(this) as ConcurrentDictionary<string, ManagedServer>
        ?? throw new InvalidOperationException("Failed to get _servers field");

    public TestableServerConnectionManager(
        EventBus eventBus,
        ConnectionPolicy policy,
        ILogger<ServerConnectionManager> logger)
        : base(eventBus, policy, logger)
    {
    }

    public void SetShouldFailConnection(string serverName, bool shouldFail)
    {
        _shouldFail[serverName] = shouldFail;
    }

    protected override async ValueTask ConnectToServerAsync(string name, ServerEndpoint endpoint, CancellationToken ct)
    {
        if (_shouldFail.TryGetValue(name, out var shouldFail) && shouldFail)
        {
            throw new InvalidOperationException($"Simulated connection failure for server '{name}'");
        }

        await Task.Delay(10, ct).ConfigureAwait(false);
    }
}
