using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using TunnelSharp.Server.Relay;
using TunnelSharp.Shared.Config;

namespace TunnelSharp.Server.Tests.Relay;

public sealed class RelayAllocatorTests
{
    private static RelayConfig CreateConfig() => new()
    {
        Enabled = true,
        BindAddr = "0.0.0.0",
        BindPort = 3478,
        MaxRelayBandwidth = 100 * 1024 * 1024,
        MaxAllocationsPerClient = 3,
        DefaultLifetime = 600,
        MaxLifetime = 3600
    };

    [Fact]
    public async Task TryAllocate_ReturnsSuccess()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Record.Should().NotBeNull();
        result.Record!.ClientId.Should().Be("client1");
        result.Record!.Lifetime.Should().Be(600);
        result.Record!.IsExpired.Should().BeFalse();
    }

    [Fact]
    public async Task TryAllocate_WithRequestedPort_ReturnsSuccess()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 50000, CancellationToken.None);

        result.Success.Should().BeTrue();
        result.Record!.RelayAddress.Port.Should().Be(50000);
    }

    [Fact]
    public async Task TryAllocate_ExceedsMaxAllocations_ReturnsFailure()
    {
        var config = CreateConfig();
        config.MaxAllocationsPerClient = 2;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        allocator.TryAllocate("client1", 0, CancellationToken.None);
        allocator.TryAllocate("client1", 0, CancellationToken.None);
        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);

        result.Success.Should().BeFalse();
        result.ErrorMessage.Should().Contain("Max allocations");
    }

    [Fact]
    public async Task TryAllocate_DifferentClients_EachGetsAllocation()
    {
        var config = CreateConfig();
        config.MaxAllocationsPerClient = 1;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var r1 = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var r2 = allocator.TryAllocate("client2", 0, CancellationToken.None);

        r1.Success.Should().BeTrue();
        r2.Success.Should().BeTrue();
    }

    [Fact]
    public async Task Release_RemovesAllocation()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;

        var released = allocator.Release(allocationId);

        released.Should().BeTrue();
        allocator.GetAllocation(allocationId).Should().BeNull();
    }

    [Fact]
    public async Task Release_NonExistent_ReturnsFalse()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var released = allocator.Release(Guid.NewGuid());

        released.Should().BeFalse();
    }

    [Fact]
    public async Task Refresh_ExtendsLifetime()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;

        var newLifetime = allocator.Refresh(allocationId, 1200);

        newLifetime.Should().Be(1200);
        var record = allocator.GetAllocation(allocationId);
        record!.Lifetime.Should().Be(1200);
    }

    [Fact]
    public async Task Refresh_CapsAtMaxLifetime()
    {
        var config = CreateConfig();
        config.MaxLifetime = 1800;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;

        var newLifetime = allocator.Refresh(allocationId, 7200);

        newLifetime.Should().Be(1800);
    }

    [Fact]
    public async Task Refresh_NonExistent_ReturnsZero()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var newLifetime = allocator.Refresh(Guid.NewGuid(), 600);

        newLifetime.Should().Be(0);
    }

    [Fact]
    public async Task AddPermission_AndHasPermission()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;
        var peer = new IPEndPoint(IPAddress.Parse("10.0.0.1"), 12345);

        allocator.HasPermission(allocationId, peer).Should().BeFalse();

        allocator.AddPermission(allocationId, peer);
        allocator.HasPermission(allocationId, peer).Should().BeTrue();
    }

    [Fact]
    public async Task AddChannelBinding_AndGetChannelPeer()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;
        var peer = new IPEndPoint(IPAddress.Parse("10.0.0.1"), 12345);

        allocator.AddChannelBinding(allocationId, 0x4001, peer);

        var foundPeer = allocator.GetChannelPeer(allocationId, 0x4001);
        foundPeer.Should().Be(peer);
    }

    [Fact]
    public async Task AddChannelBinding_InvalidChannelNumber_ReturnsFalse()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;
        var peer = new IPEndPoint(IPAddress.Parse("10.0.0.1"), 12345);

        allocator.AddChannelBinding(allocationId, 0x3FFF, peer).Should().BeFalse();
        allocator.AddChannelBinding(allocationId, 0x8000, peer).Should().BeFalse();
    }

    [Fact]
    public async Task RecordBandwidthUsage_TracksUsage()
    {
        var config = CreateConfig();
        config.MaxRelayBandwidth = 1000;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var allocationId = result.Record!.AllocationId;

        allocator.RecordBandwidthUsage(allocationId, 500).Should().BeTrue();
        allocator.RecordBandwidthUsage(allocationId, 400).Should().BeTrue();
        allocator.RecordBandwidthUsage(allocationId, 200).Should().BeFalse();
    }

    [Fact]
    public async Task GetAllocationByRelayAddress_FindsCorrectAllocation()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var result = allocator.TryAllocate("client1", 50000, CancellationToken.None);
        var relayAddress = result.Record!.RelayAddress;

        var found = allocator.GetAllocationByRelayAddress(relayAddress);

        found.Should().NotBeNull();
        found!.AllocationId.Should().Be(result.Record.AllocationId);
    }

    [Fact]
    public async Task ActiveAllocationCount_TracksCorrectly()
    {
        var config = CreateConfig();
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        allocator.ActiveAllocationCount.Should().Be(0);

        var r1 = allocator.TryAllocate("client1", 0, CancellationToken.None);
        allocator.ActiveAllocationCount.Should().Be(1);

        var r2 = allocator.TryAllocate("client2", 0, CancellationToken.None);
        allocator.ActiveAllocationCount.Should().Be(2);

        allocator.Release(r1.Record!.AllocationId);
        allocator.ActiveAllocationCount.Should().Be(1);

        allocator.Release(r2.Record!.AllocationId);
        allocator.ActiveAllocationCount.Should().Be(0);
    }

    [Fact]
    public async Task Release_DecrementsClientAllocationCount()
    {
        var config = CreateConfig();
        config.MaxAllocationsPerClient = 2;
        await using var allocator = new RelayAllocator(config, NullLogger<RelayAllocator>.Instance);

        var r1 = allocator.TryAllocate("client1", 0, CancellationToken.None);
        var r2 = allocator.TryAllocate("client1", 0, CancellationToken.None);

        allocator.Release(r1.Record!.AllocationId);

        var r3 = allocator.TryAllocate("client1", 0, CancellationToken.None);
        r3.Success.Should().BeTrue();
    }
}
