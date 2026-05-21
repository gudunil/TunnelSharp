using System.Net;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Server.Relay;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.P2P;

namespace TunnelSharp.Server.Tests.Integration;

[Trait("Category", "Integration")]
public sealed class TurnIntegrationTests
{
    private static RelayConfig CreateRelayConfig(int port) => new()
    {
        Enabled = true,
        BindAddr = "127.0.0.1",
        BindPort = port,
        MaxRelayBandwidth = 100 * 1024 * 1024,
        MaxAllocationsPerClient = 10,
        DefaultLifetime = 600,
        MaxLifetime = 3600
    };

    [Fact]
    public async Task RelayService_StartsAndStopsSuccessfully()
    {
        var port = GetAvailablePort();
        var config = CreateRelayConfig(port);
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);
        await using var service = new RelayService(config, allocator, NullLogger<RelayService>.Instance);

        await service.StartAsync(CancellationToken.None);

        using var udp = new UdpClient();
        var request = StunMessage.CreateBindingRequest();
        var data = request.Serialize();
        await udp.SendAsync(data, new IPEndPoint(IPAddress.Loopback, port));

        await service.StopAsync();
    }

    [Fact]
    public async Task RelayAllocator_FullLifecycle()
    {
        var config = CreateRelayConfig(0);
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var allocateResult = allocator.TryAllocate("test-client", 0, CancellationToken.None);
        allocateResult.Success.Should().BeTrue();

        var record = allocateResult.Record!;
        var allocationId = record.AllocationId;

        var peer = new IPEndPoint(IPAddress.Parse("192.168.1.100"), 5000);
        allocator.AddPermission(allocationId, peer);
        allocator.HasPermission(allocationId, peer).Should().BeTrue();

        allocator.AddChannelBinding(allocationId, 0x4001, peer);
        allocator.GetChannelPeer(allocationId, 0x4001).Should().Be(peer);

        var newLifetime = allocator.Refresh(allocationId, 1200);
        newLifetime.Should().Be(1200);

        allocator.RecordBandwidthUsage(allocationId, 1024).Should().BeTrue();

        allocator.Release(allocationId);
        allocator.GetAllocation(allocationId).Should().BeNull();
    }

    [Fact]
    public async Task RelayAllocator_MultipleClients_ConcurrentAllocation()
    {
        var config = CreateRelayConfig(0);
        config.MaxAllocationsPerClient = 5;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var tasks = Enumerable.Range(0, 10)
            .Select(i => Task.Run(() => allocator.TryAllocate($"client-{i}", 0, CancellationToken.None)))
            .ToArray();

        var results = await Task.WhenAll(tasks);

        foreach (var result in results)
        {
            result.Success.Should().BeTrue();
        }

        allocator.ActiveAllocationCount.Should().Be(10);
    }

    [Fact]
    public async Task RelayAllocator_BandwidthEnforcement()
    {
        var config = CreateRelayConfig(0);
        config.MaxRelayBandwidth = 100;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("bw-client", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;

        allocator.RecordBandwidthUsage(allocationId, 50).Should().BeTrue();
        allocator.RecordBandwidthUsage(allocationId, 40).Should().BeTrue();
        allocator.RecordBandwidthUsage(allocationId, 20).Should().BeFalse();
    }

    [Fact]
    public async Task TurnAuth_FullAuthenticationFlow()
    {
        var auth = new TurnAuth("testuser", "testpass");

        auth.HasAuthParameters.Should().BeFalse();

        var realmAttr = new StunAttribute((ushort)TurnAttributeType.Realm, Encoding.UTF8.GetBytes("tunnelsharp.local"));
        var nonceAttr = new StunAttribute((ushort)TurnAttributeType.Nonce, Encoding.UTF8.GetBytes("server-nonce-123"));
        auth.UpdateFromUnauthorized([realmAttr, nonceAttr]);

        auth.HasAuthParameters.Should().BeTrue();
        auth.Realm.Should().Be("tunnelsharp.local");
        auth.Nonce.Should().Be("server-nonce-123");

        var key = auth.ComputeKey();
        key.Should().HaveCount(16);

        var expectedKey = System.Security.Cryptography.MD5.HashData(
            Encoding.UTF8.GetBytes("testuser:tunnelsharp.local:testpass"));
        key.Should().Equal(expectedKey);

        var messageData = new byte[100];
        Random.Shared.NextBytes(messageData);
        var integrity = auth.ComputeMessageIntegrity(messageData);
        integrity.Should().HaveCount(20);
    }

    [Fact]
    public async Task TurnFallback_RequiresFallback_SymmetricNat()
    {
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("1.2.3.4"), 12345, null);

        TurnFallback.RequiresTurnFallback(natInfo).Should().BeTrue();
    }

    [Fact]
    public async Task TurnFallback_NoFallbackNeeded_OpenNat()
    {
        var natInfo = new NatInfo(NatType.Open, IPAddress.Parse("1.2.3.4"), 12345, null);

        TurnFallback.RequiresTurnFallback(natInfo).Should().BeFalse();
    }

    [Fact]
    public async Task TurnFallback_EmptyServerList_ReturnsFailure()
    {
        var fallback = new TurnFallback(NullLogger<TurnFallback>.Instance);
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("1.2.3.4"), 12345, null);

        var result = await fallback.TryTurnFallbackAsync(natInfo, [], CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("No TURN servers");
    }

    [Fact]
    public async Task TurnFallback_InvalidUrl_ReturnsFailure()
    {
        var fallback = new TurnFallback(NullFallbackLogger());
        var natInfo = new NatInfo(NatType.Symmetric, IPAddress.Parse("1.2.3.4"), 12345, null);
        var config = new TurnServerConfig { Url = "", Username = "user", Credential = "pass" };

        var result = await fallback.TryTurnFallbackAsync(natInfo, config, CancellationToken.None);

        result.Success.Should().BeFalse();
    }

    [Fact]
    public async Task TurnAllocation_LifecycleTracking()
    {
        var id = Guid.NewGuid();
        var relayAddress = new IPEndPoint(IPAddress.Parse("203.0.113.1"), 50000);
        var allocation = new TurnAllocation(id, relayAddress, 600);

        allocation.AllocationId.Should().Be(id);
        allocation.RelayAddress.Should().Be(relayAddress);
        allocation.Lifetime.Should().Be(600);
        allocation.IsExpired.Should().BeFalse();

        var expiredAllocation = new TurnAllocation(id, relayAddress, 0);
        expiredAllocation.IsExpired.Should().BeTrue();
    }

    [Fact]
    public async Task RelayService_Disabled_DoesNotStart()
    {
        var config = CreateRelayConfig(0);
        config.Enabled = false;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);
        await using var service = new RelayService(config, allocator, NullLogger<RelayService>.Instance);

        await service.StartAsync(CancellationToken.None);

        allocator.ActiveAllocationCount.Should().Be(0);
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static ILogger<TurnFallback> NullFallbackLogger() => NullLogger<TurnFallback>.Instance;
}
