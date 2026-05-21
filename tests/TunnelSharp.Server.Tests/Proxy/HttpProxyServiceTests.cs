using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TunnelSharp.Server.Proxy;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;
using Xunit;

namespace TunnelSharp.Server.Tests.Proxy;

/// <summary>
/// HttpProxyService 单元测试
/// </summary>
public class HttpProxyServiceTests
{
    private readonly IRouteRegistry _routeRegistry;
    private readonly IClientConnectionManager _connectionManager;
    private readonly HttpProxyService _service;

    public HttpProxyServiceTests()
    {
        _routeRegistry = new RouteRegistry();
        _connectionManager = Substitute.For<IClientConnectionManager>();
        var loggerFactory = NullLoggerFactory.Instance;
        _service = new HttpProxyService(
            _routeRegistry,
            _connectionManager,
            loggerFactory,
            "127.0.0.1",
            8080);
    }

    [Fact]
    public void Constructor_ShouldInitializeCorrectly()
    {
        _service.Should().NotBeNull();
        _service.IsRunning.Should().BeFalse();
        _service.BindAddr.Should().Be("127.0.0.1");
        _service.BindPort.Should().Be(8080);
    }

    [Fact]
    public void AddRoute_ShouldAddRouteToRegistry()
    {
        var result = _service.AddRoute(
            routeId: "route-1",
            host: "example.com",
            clientId: "client-1",
            localAddr: "127.0.0.1",
            localPort: 3000);

        result.Should().BeTrue();
        _routeRegistry.RouteCount.Should().Be(1);
    }

    [Fact]
    public void AddRoute_WithSameId_ShouldReturnFalse()
    {
        _service.AddRoute("route-1", "example.com", "client-1");

        var result = _service.AddRoute("route-1", "another.com", "client-2");

        result.Should().BeFalse();
        _routeRegistry.RouteCount.Should().Be(1);
    }

    [Fact]
    public void RemoveRoute_ShouldRemoveRouteFromRegistry()
    {
        _service.AddRoute("route-1", "example.com", "client-1");

        var result = _service.RemoveRoute("route-1");

        result.Should().BeTrue();
        _routeRegistry.RouteCount.Should().Be(0);
    }

    [Fact]
    public void RemoveRoute_WithNonExistentId_ShouldReturnFalse()
    {
        var result = _service.RemoveRoute("non-existent");

        result.Should().BeFalse();
    }

    [Fact]
    public void GetRoutes_ShouldReturnAllRoutes()
    {
        _service.AddRoute("route-1", "example.com", "client-1");
        _service.AddRoute("route-2", "another.com", "client-2");

        var routes = _service.GetRoutes();

        routes.Should().HaveCount(2);
        routes.Should().Contain(r => r.RouteId == "route-1");
        routes.Should().Contain(r => r.RouteId == "route-2");
    }

    [Fact]
    public void FindRoute_ShouldReturnCorrectRoute()
    {
        _service.AddRoute("route-1", "example.com", "client-1");

        var route = _service.FindRoute("example.com");

        route.Should().NotBeNull();
        route!.RouteId.Should().Be("route-1");
        route.ClientId.Should().Be("client-1");
    }

    [Fact]
    public void FindRoute_WithNonExistentHost_ShouldReturnNull()
    {
        var route = _service.FindRoute("non-existent.com");

        route.Should().BeNull();
    }

    [Fact]
    public void EnableRoute_ShouldEnableRoute()
    {
        _service.AddRoute("route-1", "example.com", "client-1");
        _service.DisableRoute("route-1");

        var result = _service.EnableRoute("route-1");

        result.Should().BeTrue();
        var route = _service.FindRoute("example.com");
        route!.IsEnabled.Should().BeTrue();
    }

    [Fact]
    public void DisableRoute_ShouldDisableRoute()
    {
        _service.AddRoute("route-1", "example.com", "client-1");

        var result = _service.DisableRoute("route-1");

        result.Should().BeTrue();
        var route = _routeRegistry.GetRoute("route-1");
        route!.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public void FindRoute_DisabledRoute_ShouldReturnNull()
    {
        _service.AddRoute("route-1", "example.com", "client-1");
        _service.DisableRoute("route-1");

        var route = _service.FindRoute("example.com");

        route.Should().BeNull();
    }
}

/// <summary>
/// RouteRegistry 单元测试
/// </summary>
public class RouteRegistryTests
{
    private readonly RouteRegistry _registry;

    public RouteRegistryTests()
    {
        _registry = new RouteRegistry();
    }

    [Fact]
    public void AddRoute_ShouldIncreaseCount()
    {
        var entry = new RouteEntry
        {
            RouteId = "route-1",
            Host = "example.com",
            ClientId = "client-1"
        };

        var result = _registry.AddRoute(entry);

        result.Should().BeTrue();
        _registry.RouteCount.Should().Be(1);
    }

    [Fact]
    public void AddRoute_WithNullEntry_ShouldReturnFalse()
    {
        var result = _registry.AddRoute(null!);

        result.Should().BeFalse();
    }

    [Fact]
    public void AddRoute_WithEmptyRouteId_ShouldReturnFalse()
    {
        var entry = new RouteEntry
        {
            RouteId = "",
            Host = "example.com",
            ClientId = "client-1"
        };

        var result = _registry.AddRoute(entry);

        result.Should().BeFalse();
    }

    [Fact]
    public void RemoveRoute_ShouldDecreaseCount()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "example.com", ClientId = "client-1" });

        var result = _registry.RemoveRoute("route-1");

        result.Should().BeTrue();
        _registry.RouteCount.Should().Be(0);
    }

    [Fact]
    public void FindRouteByHost_ShouldMatchExactHost()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "example.com", ClientId = "client-1" });

        var route = _registry.FindRouteByHost("example.com");

        route.Should().NotBeNull();
        route!.RouteId.Should().Be("route-1");
    }

    [Fact]
    public void FindRouteByHost_ShouldMatchHostWithPort()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "example.com", ClientId = "client-1" });

        var route = _registry.FindRouteByHost("example.com:8080");

        route.Should().NotBeNull();
        route!.RouteId.Should().Be("route-1");
    }

    [Fact]
    public void FindRouteByHost_ShouldMatchWildcard()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "*.example.com", ClientId = "client-1" });

        var route = _registry.FindRouteByHost("api.example.com");

        route.Should().NotBeNull();
        route!.RouteId.Should().Be("route-1");
    }

    [Fact]
    public void FindRouteByHost_ShouldMatchMultipleWildcards()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "*.example.com", ClientId = "client-1" });

        var route = _registry.FindRouteByHost("api.v1.example.com");

        route.Should().NotBeNull();
    }

    [Fact]
    public void FindRouteByHost_ShouldNotMatchInvalidWildcard()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "*.example.com", ClientId = "client-1" });

        var route = _registry.FindRouteByHost("example.com");

        route.Should().BeNull();
    }

    [Fact]
    public void GetRoutesByClient_ShouldReturnClientRoutes()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "a.example.com", ClientId = "client-1" });
        _registry.AddRoute(new RouteEntry { RouteId = "route-2", Host = "b.example.com", ClientId = "client-1" });
        _registry.AddRoute(new RouteEntry { RouteId = "route-3", Host = "c.example.com", ClientId = "client-2" });

        var routes = _registry.GetRoutesByClient("client-1");

        routes.Should().HaveCount(2);
        routes.Should().AllSatisfy(r => r.ClientId.Should().Be("client-1"));
    }

    [Fact]
    public void Clear_ShouldRemoveAllRoutes()
    {
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "a.example.com", ClientId = "client-1" });
        _registry.AddRoute(new RouteEntry { RouteId = "route-2", Host = "b.example.com", ClientId = "client-2" });

        _registry.Clear();

        _registry.RouteCount.Should().Be(0);
    }

    [Fact]
    public void OnRouteAdded_ShouldFireWhenRouteAdded()
    {
        RouteEntry? addedRoute = null;
        _registry.OnRouteAdded += route => addedRoute = route;

        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "example.com", ClientId = "client-1" });

        addedRoute.Should().NotBeNull();
        addedRoute!.RouteId.Should().Be("route-1");
    }

    [Fact]
    public void OnRouteRemoved_ShouldFireWhenRouteRemoved()
    {
        string? removedId = null;
        _registry.OnRouteRemoved += id => removedId = id;
        _registry.AddRoute(new RouteEntry { RouteId = "route-1", Host = "example.com", ClientId = "client-1" });

        _registry.RemoveRoute("route-1");

        removedId.Should().Be("route-1");
    }
}

/// <summary>
/// ClientConnectionManager 单元测试
/// </summary>
public class ClientConnectionManagerTests
{
    private readonly ClientConnectionManager _manager;

    public ClientConnectionManagerTests()
    {
        _manager = new ClientConnectionManager();
    }

    [Fact]
    public void RegisterClient_ShouldAddClient()
    {
        var connection = Substitute.For<ServerControlConnection>();

        _manager.RegisterClient("client-1", connection);

        _manager.ConnectedClientCount.Should().Be(1);
        _manager.GetControlConnection("client-1").Should().NotBeNull();
    }

    [Fact]
    public void UnregisterClient_ShouldRemoveClient()
    {
        var connection = Substitute.For<ServerControlConnection>();
        _manager.RegisterClient("client-1", connection);

        _manager.UnregisterClient("client-1");

        _manager.ConnectedClientCount.Should().Be(0);
        _manager.GetControlConnection("client-1").Should().BeNull();
    }

    [Fact]
    public void GetConnectedClientIds_ShouldReturnAllClientIds()
    {
        _manager.RegisterClient("client-1", Substitute.For<ServerControlConnection>());
        _manager.RegisterClient("client-2", Substitute.For<ServerControlConnection>());

        var ids = _manager.GetConnectedClientIds();

        ids.Should().HaveCount(2);
        ids.Should().Contain("client-1");
        ids.Should().Contain("client-2");
    }

    [Fact]
    public void OnClientConnected_ShouldFireWhenClientRegistered()
    {
        string? connectedId = null;
        _manager.OnClientConnected += id => { connectedId = id; return ValueTask.CompletedTask; };

        _manager.RegisterClient("client-1", Substitute.For<ServerControlConnection>());

        connectedId.Should().Be("client-1");
    }

    [Fact]
    public void OnClientDisconnected_ShouldFireWhenClientUnregistered()
    {
        string? disconnectedId = null;
        _manager.OnClientDisconnected += id => { disconnectedId = id; return ValueTask.CompletedTask; };
        _manager.RegisterClient("client-1", Substitute.For<ServerControlConnection>());

        _manager.UnregisterClient("client-1");

        disconnectedId.Should().Be("client-1");
    }

    [Fact]
    public async Task OpenStreamAsync_WithUnconnectedClient_ShouldThrow()
    {
        var act = async () => await _manager.OpenStreamAsync("non-existent", CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*non-existent*not connected*");
    }
}
