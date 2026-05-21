using FluentAssertions;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Shared.Tests.ServerManagement;

public sealed class ServerEndpointTests
{
    [Fact]
    public void ServerEndpoint_DefaultValues_AreCorrect()
    {
        var endpoint = new ServerEndpoint();

        endpoint.Name.Should().BeEmpty();
        endpoint.Addr.Should().BeEmpty();
        endpoint.Port.Should().Be(7000);
        endpoint.Priority.Should().Be(1);
        endpoint.AutoConnect.Should().BeTrue();
        endpoint.TransportType.Should().Be("tcp");
        endpoint.TlsInsecure.Should().BeFalse();
        endpoint.NoisePattern.Should().Be("Noise_XX_25519_ChaChaPoly_SHA256");
        endpoint.NoiseRemotePublicKey.Should().BeEmpty();
        endpoint.Token.Should().BeEmpty();
        endpoint.Password.Should().BeEmpty();
    }

    [Fact]
    public void ServerEndpoint_CustomValues_CanBeSet()
    {
        var endpoint = new ServerEndpoint
        {
            Name = "primary-server",
            Addr = "10.0.0.1",
            Port = 8000,
            Priority = 2,
            AutoConnect = false,
            TransportType = "quic",
            TlsInsecure = true,
            NoisePattern = "Noise_XK_25519_ChaChaPoly_SHA256",
            NoiseRemotePublicKey = "base64key==",
            Token = "test-token",
            Password = "test-password"
        };

        endpoint.Name.Should().Be("primary-server");
        endpoint.Addr.Should().Be("10.0.0.1");
        endpoint.Port.Should().Be(8000);
        endpoint.Priority.Should().Be(2);
        endpoint.AutoConnect.Should().BeFalse();
        endpoint.TransportType.Should().Be("quic");
        endpoint.TlsInsecure.Should().BeTrue();
        endpoint.NoisePattern.Should().Be("Noise_XK_25519_ChaChaPoly_SHA256");
        endpoint.NoiseRemotePublicKey.Should().Be("base64key==");
        endpoint.Token.Should().Be("test-token");
        endpoint.Password.Should().Be("test-password");
    }

    [Fact]
    public void GetFullAddress_ReturnsCorrectFormat()
    {
        var endpoint = new ServerEndpoint
        {
            Addr = "my-server.com",
            Port = 7000
        };

        endpoint.GetFullAddress().Should().Be("my-server.com:7000");
    }

    [Fact]
    public void ToString_ContainsKeyInfo()
    {
        var endpoint = new ServerEndpoint
        {
            Name = "test",
            Addr = "192.168.1.1",
            Port = 9000,
            TransportType = "tls",
            Priority = 5
        };

        var str = endpoint.ToString();
        str.Should().Contain("test");
        str.Should().Contain("192.168.1.1:9000");
        str.Should().Contain("tls");
        str.Should().Contain("5");
    }
}

public sealed class ManagedServerTests
{
    [Fact]
    public void Constructor_NullEndpoint_ThrowsArgumentNullException()
    {
        var act = () => new ManagedServer(null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Constructor_ValidEndpoint_InitializesCorrectly()
    {
        var endpoint = new ServerEndpoint { Name = "server1", Addr = "localhost", Port = 7000 };
        var server = new ManagedServer(endpoint);

        server.Endpoint.Should().Be(endpoint);
        server.State.Current.Should().Be(ServerConnectionState.Disconnected);
        server.Health.Should().NotBeNull();
        server.FailureCount.Should().Be(0);
        server.ConnectedSince.Should().BeNull();
        server.ActiveStreamCount.Should().Be(0);
    }

    [Fact]
    public void Health_DefaultValues_AreCorrect()
    {
        var endpoint = new ServerEndpoint { Name = "test" };
        var server = new ManagedServer(endpoint);

        server.Health.LatencyMs.Should().Be(double.PositiveInfinity);
        server.Health.PacketLoss.Should().Be(1.0);
        server.Health.Load.Should().Be(0.0);
        server.Health.Status.Should().Be(HealthStatus.Unknown);
        server.Health.LastCheckTime.Should().BeNull();
    }

    [Fact]
    public void IncrementFailureCount_ThreadSafety_WorksCorrectly()
    {
        var endpoint = new ServerEndpoint { Name = "test" };
        var server = new ManagedServer(endpoint);

        server.IncrementFailureCount().Should().Be(1);
        server.IncrementFailureCount().Should().Be(2);
        server.IncrementFailureCount().Should().Be(3);
        server.FailureCount.Should().Be(3);
    }

    [Fact]
    public void IncrementFailureCount_Concurrent_WorksCorrectly()
    {
        var endpoint = new ServerEndpoint { Name = "test" };
        var server = new ManagedServer(endpoint);

        const int threadCount = 10;
        const int incrementsPerThread = 1000;
        var tasks = new Task[threadCount];

        for (int i = 0; i < threadCount; i++)
        {
            tasks[i] = Task.Run(() =>
            {
                for (int j = 0; j < incrementsPerThread; j++)
                {
                    server.IncrementFailureCount();
                }
            });
        }

        Task.WaitAll(tasks);

        server.FailureCount.Should().Be(threadCount * incrementsPerThread);
    }

    [Fact]
    public void ResetFailureCount_SetsToZero()
    {
        var endpoint = new ServerEndpoint { Name = "test" };
        var server = new ManagedServer(endpoint);

        server.IncrementFailureCount();
        server.IncrementFailureCount();
        server.FailureCount.Should().Be(2);

        server.ResetFailureCount();
        server.FailureCount.Should().Be(0);
    }

    [Fact]
    public void ResetFailureCount_Concurrent_WorksCorrectly()
    {
        var endpoint = new ServerEndpoint { Name = "test" };
        var server = new ManagedServer(endpoint);

        var incrementTasks = Enumerable.Range(0, 100)
            .Select(_ => Task.Run(() => server.IncrementFailureCount()))
            .ToArray();

        Task.WaitAll(incrementTasks);
        server.FailureCount.Should().Be(100);

        var resetTasks = Enumerable.Range(0, 10)
            .Select(_ => Task.Run(() => server.ResetFailureCount()))
            .ToArray();

        Task.WaitAll(resetTasks);
        server.FailureCount.Should().Be(0);
    }

    [Fact]
    public void ConnectedSince_CanBeSetAndRead()
    {
        var endpoint = new ServerEndpoint { Name = "test" };
        var server = new ManagedServer(endpoint);

        server.ConnectedSince.Should().BeNull();

        server.MarkConnected();
        server.ConnectedSince.Should().NotBeNull();
        server.ConnectedSince!.Value.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(1));

        server.MarkDisconnected();
        server.ConnectedSince.Should().BeNull();
    }

    [Fact]
    public void ActiveStreamCount_CanBeSetAndRead()
    {
        var endpoint = new ServerEndpoint { Name = "test" };
        var server = new ManagedServer(endpoint);

        server.ActiveStreamCount.Should().Be(0);
        server.ActiveStreamCount = 5;
        server.ActiveStreamCount.Should().Be(5);
    }

    [Fact]
    public void ToString_ContainsKeyInfo()
    {
        var endpoint = new ServerEndpoint { Name = "my-server" };
        var server = new ManagedServer(endpoint);

        server.IncrementFailureCount();

        var str = server.ToString();
        str.Should().Contain("my-server");
        str.Should().Contain("Failures=1");
    }
}

public sealed class ServerStatusTests
{
    [Fact]
    public void ServerStatus_DefaultValues_AreCorrect()
    {
        var status = new ServerStatus();

        status.Name.Should().BeEmpty();
        status.Address.Should().BeEmpty();
        status.Port.Should().Be(0);
        status.State.Should().Be(ServerConnectionState.Disconnected);
        status.Priority.Should().Be(0);
        status.LatencyMs.Should().Be(0.0);
        status.PacketLoss.Should().Be(0.0);
        status.ActiveConnections.Should().Be(0);
        status.Uptime.Should().BeNull();
    }

    [Fact]
    public void FromManagedServer_CreatesCorrectDto()
    {
        var endpoint = new ServerEndpoint
        {
            Name = "production",
            Addr = "prod.example.com",
            Port = 7000,
            Priority = 1
        };

        var server = new ManagedServer(endpoint);
        server.State.TransitionTo(ServerConnectionState.Connecting);
        server.State.TransitionTo(ServerConnectionState.Connected);
        server.Health = server.Health with { LatencyMs = 42.5, PacketLoss = 0.05 };
        server.ActiveStreamCount = 15;
        server.MarkConnected();

        var status = ServerStatus.FromManagedServer(server);

        status.Name.Should().Be("production");
        status.Address.Should().Be("prod.example.com");
        status.Port.Should().Be(7000);
        status.State.Should().Be(ServerConnectionState.Connected);
        status.Priority.Should().Be(1);
        status.LatencyMs.Should().Be(42.5);
        status.PacketLoss.Should().Be(0.05);
        status.ActiveConnections.Should().Be(15);
        status.Uptime.Should().NotBeNull();
        status.Uptime!.Value.TotalSeconds.Should().BeLessThan(60);
    }

    [Fact]
    public void FromManagedServer_NullConnectedSince_ReturnsNullUptime()
    {
        var endpoint = new ServerEndpoint { Name = "unconnected" };
        var server = new ManagedServer(endpoint);

        var status = ServerStatus.FromManagedServer(server);

        status.Uptime.Should().BeNull();
    }

    [Fact]
    public void FromManagedServer_NullServer_ThrowsArgumentNullException()
    {
        var act = () => ServerStatus.FromManagedServer(null!);
        act.Should().Throw<ArgumentNullException>();
    }
}
