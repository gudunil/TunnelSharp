using System.Collections.Concurrent;
using FluentAssertions;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Shared.Tests.ServerManagement;

public sealed class ManualStrategyTests
{
    [Fact]
    public void SelectBest_SelectsLowestPriority()
    {
        var strategy = new ManualStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("server1", priority: 5),
            CreateManagedServer("server2", priority: 2),
            CreateManagedServer("server3", priority: 8)
        };

        var result = strategy.SelectBest(servers);

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("server2");
        result.Endpoint.Priority.Should().Be(2);
    }

    [Fact]
    public void SelectBest_WithEqualPriorities_SelectsFirst()
    {
        var strategy = new ManualStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("first", priority: 3),
            CreateManagedServer("second", priority: 3),
            CreateManagedServer("third", priority: 3)
        };

        var result = strategy.SelectBest(servers);

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("first");
    }

    [Fact]
    public void SelectBest_WithEmptyList_ReturnsNull()
    {
        var strategy = new ManualStrategy();
        var servers = new List<ManagedServer>();

        var result = strategy.SelectBest(servers);

        result.Should().BeNull();
    }

    [Fact]
    public void SelectBest_WithSingleServer_ReturnsThatServer()
    {
        var strategy = new ManualStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("only", priority: 1)
        };

        var result = strategy.SelectBest(servers);

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("only");
    }

    private static ManagedServer CreateManagedServer(string name, int priority)
    {
        var endpoint = new ServerEndpoint
        {
            Name = name,
            Addr = "127.0.0.1",
            Port = 7000,
            Priority = priority
        };
        return new ManagedServer(endpoint);
    }
}

public sealed class LatencyStrategyTests
{
    [Fact]
    public void SelectBest_SelectsLowestLatency()
    {
        var strategy = new LatencyStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("slow", latencyMs: 150.0),
            CreateManagedServer("fast", latencyMs: 20.0),
            CreateManagedServer("medium", latencyMs: 80.0)
        };

        var result = strategy.SelectBest(servers);

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("fast");
        result.Health.LatencyMs.Should().Be(20.0);
    }

    [Fact]
    public void SelectBest_FiltersUnhealthyServers()
    {
        var strategy = new LatencyStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("unhealthy", latencyMs: 10.0, status: HealthStatus.Unhealthy),
            CreateManagedServer("warning", latencyMs: 15.0, status: HealthStatus.Warning),
            CreateManagedServer("healthy", latencyMs: 50.0, status: HealthStatus.Healthy)
        };

        var result = strategy.SelectBest(servers);

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("warning");
        result.Health.LatencyMs.Should().Be(15.0);
    }

    [Fact]
    public void SelectBest_WithAllUnhealthy_ReturnsNull()
    {
        var strategy = new LatencyStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("bad1", latencyMs: 10.0, status: HealthStatus.Unhealthy),
            CreateManagedServer("bad2", latencyMs: 20.0, status: HealthStatus.Unhealthy),
            CreateManagedServer("bad3", latencyMs: 30.0, status: HealthStatus.Unhealthy)
        };

        var result = strategy.SelectBest(servers);

        result.Should().BeNull();
    }

    [Fact]
    public void SelectBest_WithEmptyList_ReturnsNull()
    {
        var strategy = new LatencyStrategy();
        var servers = new List<ManagedServer>();

        var result = strategy.SelectBest(servers);

        result.Should().BeNull();
    }

    [Fact]
    public void SelectBest_IncludesWarningButFiltersAbove()
    {
        var strategy = new LatencyStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("degraded", latencyMs: 10.0, status: HealthStatus.Degraded),
            CreateManagedServer("critical", latencyMs: 5.0, status: HealthStatus.Critical),
            CreateManagedServer("warning", latencyMs: 25.0, status: HealthStatus.Warning)
        };

        var result = strategy.SelectBest(servers);

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("warning");
        result.Health.LatencyMs.Should().Be(25.0);
    }

    [Fact]
    public void SelectBest_WithEqualLatencies_SelectsFirst()
    {
        var strategy = new LatencyStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("first", latencyMs: 50.0),
            CreateManagedServer("second", latencyMs: 50.0),
            CreateManagedServer("third", latencyMs: 50.0)
        };

        var result = strategy.SelectBest(servers);

        result.Should().NotBeNull();
        result!.Endpoint.Name.Should().Be("first");
    }

    private static ManagedServer CreateManagedServer(string name, double latencyMs, HealthStatus status = HealthStatus.Healthy)
    {
        var endpoint = new ServerEndpoint
        {
            Name = name,
            Addr = "127.0.0.1",
            Port = 7000
        };
        var server = new ManagedServer(endpoint);
        server.Health = server.Health with { LatencyMs = latencyMs, Status = status };
        return server;
    }
}

public sealed class LoadBalancedStrategyTests
{
    [Fact]
    public void SelectBest_RoundRobinBehavior()
    {
        var strategy = new LoadBalancedStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("server1"),
            CreateManagedServer("server2"),
            CreateManagedServer("server3")
        };

        var results = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            var result = strategy.SelectBest(servers);
            result.Should().NotBeNull();
            results.Add(result!.Endpoint.Name);
        }

        results.Should().Equal("server2", "server3", "server1", "server2", "server3", "server1");
    }

    [Fact]
    public void SelectBest_ThreadSafety_ConcurrentCalls()
    {
        var strategy = new LoadBalancedStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("server1"),
            CreateManagedServer("server2"),
            CreateManagedServer("server3")
        };

        const int threadCount = 10;
        const int iterationsPerThread = 100;
        var results = new ConcurrentBag<string>();
        var tasks = new Task[threadCount];

        for (int i = 0; i < threadCount; i++)
        {
            tasks[i] = Task.Run(() =>
            {
                for (int j = 0; j < iterationsPerThread; j++)
                {
                    var result = strategy.SelectBest(servers);
                    result.Should().NotBeNull();
                    results.Add(result!.Endpoint.Name);
                }
            });
        }

        Task.WaitAll(tasks);

        results.Should().HaveCount(threadCount * iterationsPerThread);
        
        var distinctServers = results.Distinct().OrderBy(x => x).ToList();
        distinctServers.Should().BeEquivalentTo(new[] { "server1", "server2", "server3" });
    }

    [Fact]
    public void SelectBest_FiltersUnhealthyServers()
    {
        var strategy = new LoadBalancedStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("unhealthy", status: HealthStatus.Unhealthy),
            CreateManagedServer("healthy1", status: HealthStatus.Healthy),
            CreateManagedServer("healthy2", status: HealthStatus.Healthy),
            CreateManagedServer("unhealthy2", status: HealthStatus.Critical)
        };

        var results = new List<string>();
        for (int i = 0; i < 4; i++)
        {
            var result = strategy.SelectBest(servers);
            result.Should().NotBeNull();
            results.Add(result!.Endpoint.Name);
        }

        results.Should().OnlyContain(name => name.StartsWith("healthy"));
        results.Distinct().Should().HaveCount(2);
    }

    [Fact]
    public void SelectBest_WithAllUnhealthy_ReturnsNull()
    {
        var strategy = new LoadBalancedStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("bad1", status: HealthStatus.Unhealthy),
            CreateManagedServer("bad2", status: HealthStatus.Unhealthy),
            CreateManagedServer("bad3", status: HealthStatus.Critical)
        };

        var result = strategy.SelectBest(servers);

        result.Should().BeNull();
    }

    [Fact]
    public void SelectBest_WithEmptyList_ReturnsNull()
    {
        var strategy = new LoadBalancedStrategy();
        var servers = new List<ManagedServer>();

        var result = strategy.SelectBest(servers);

        result.Should().BeNull();
    }

    [Fact]
    public void SelectBest_WithSingleHealthyServer_AlwaysReturnsSame()
    {
        var strategy = new LoadBalancedStrategy();
        var servers = new List<ManagedServer>
        {
            CreateManagedServer("only", status: HealthStatus.Healthy)
        };

        var results = new List<string>();
        for (int i = 0; i < 5; i++)
        {
            var result = strategy.SelectBest(servers);
            result.Should().NotBeNull();
            results.Add(result!.Endpoint.Name);
        }

        results.Should().AllBeEquivalentTo("only");
    }

    private static ManagedServer CreateManagedServer(string name, HealthStatus status = HealthStatus.Healthy)
    {
        var endpoint = new ServerEndpoint
        {
            Name = name,
            Addr = "127.0.0.1",
            Port = 7000
        };
        var server = new ManagedServer(endpoint);
        server.Health = server.Health with { Status = status, LatencyMs = 50.0 };
        return server;
    }
}
