using FluentAssertions;
using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.Protocol;
using Xunit;

namespace TunnelSharp.Server.Tests.Server;

public sealed class ServiceMappingTests
{
    private sealed class StubControlConnection { }

    [Fact]
    public void TryAdd_AndGetByServiceName_Works()
    {
        var table = new ServiceMappingTable();
        var mapping = CreateMapping("web", "client1", 8080);

        table.TryAdd(mapping).Should().BeTrue();
        table.GetByServiceName("web").Should().BeSameAs(mapping);
    }

    [Fact]
    public void TryAdd_AndGetByPort_Works()
    {
        var table = new ServiceMappingTable();
        var mapping = CreateMapping("web", "client1", 8080);

        table.TryAdd(mapping).Should().BeTrue();
        table.GetByPort(8080).Should().BeSameAs(mapping);
    }

    [Fact]
    public void TryAdd_DuplicateServiceName_ReturnsFalse()
    {
        var table = new ServiceMappingTable();
        var mapping1 = CreateMapping("web", "client1", 8080);
        var mapping2 = CreateMapping("web", "client2", 9090);

        table.TryAdd(mapping1).Should().BeTrue();
        table.TryAdd(mapping2).Should().BeFalse();
    }

    [Fact]
    public void TryAdd_DuplicatePort_ReturnsFalse()
    {
        var table = new ServiceMappingTable();
        var mapping1 = CreateMapping("web", "client1", 8080);
        var mapping2 = CreateMapping("api", "client2", 8080);

        table.TryAdd(mapping1).Should().BeTrue();
        table.TryAdd(mapping2).Should().BeFalse();
    }

    [Fact]
    public void TryRemoveByServiceName_RemovesBothIndexes()
    {
        var table = new ServiceMappingTable();
        var mapping = CreateMapping("web", "client1", 8080);
        table.TryAdd(mapping);

        table.TryRemoveByServiceName("web", out var removed).Should().BeTrue();
        removed.Should().BeSameAs(mapping);
        table.GetByServiceName("web").Should().BeNull();
        table.GetByPort(8080).Should().BeNull();
    }

    [Fact]
    public void TryRemoveByPort_RemovesBothIndexes()
    {
        var table = new ServiceMappingTable();
        var mapping = CreateMapping("web", "client1", 8080);
        table.TryAdd(mapping);

        table.TryRemoveByPort(8080, out var removed).Should().BeTrue();
        removed.Should().BeSameAs(mapping);
        table.GetByServiceName("web").Should().BeNull();
        table.GetByPort(8080).Should().BeNull();
    }

    [Fact]
    public void RemoveAllForClient_RemovesOnlyClientMappings()
    {
        var table = new ServiceMappingTable();
        table.TryAdd(CreateMapping("web", "client1", 8080));
        table.TryAdd(CreateMapping("api", "client1", 9090));
        table.TryAdd(CreateMapping("ssh", "client2", 2222));

        var removed = table.RemoveAllForClient("client1");

        removed.Should().Be(2);
        table.Count.Should().Be(1);
        table.GetByServiceName("ssh").Should().NotBeNull();
    }

    [Fact]
    public void GetAll_ReturnsAllMappings()
    {
        var table = new ServiceMappingTable();
        table.TryAdd(CreateMapping("web", "client1", 8080));
        table.TryAdd(CreateMapping("api", "client2", 9090));

        var all = table.GetAll();
        all.Should().HaveCount(2);
    }

    [Fact]
    public void Count_ReflectsCurrentState()
    {
        var table = new ServiceMappingTable();
        table.Count.Should().Be(0);

        table.TryAdd(CreateMapping("web", "client1", 8080));
        table.Count.Should().Be(1);

        table.TryRemoveByServiceName("web", out _);
        table.Count.Should().Be(0);
    }

    private static ServiceMapping CreateMapping(string serviceName, string clientId, int port)
    {
        return new ServiceMapping(serviceName, clientId, port, "0.0.0.0", "tcp");
    }
}
