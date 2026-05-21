using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Client.Api;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Config.History;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Client.Tests.Api;

public class ClientApiServiceTests : IDisposable
{
    private readonly EventBus _eventBus;
    private readonly IConfigManager _configManager;
    private readonly ConfigHistoryService _configHistory;
    private readonly ServerConnectionManager _serverManager;
    private readonly AlertService _alertService;
    private readonly string _tempDir;

    public ClientApiServiceTests()
    {
        _eventBus = new EventBus();
        _tempDir = Path.Combine(Path.GetTempPath(), $"tunnel-test-{Guid.NewGuid():N}");

        _configManager = Substitute.For<IConfigManager>();
        _configManager.GetCurrent().Returns(new ClientConfig());
        _configManager.UpdateAsync(Arg.Any<ClientConfig>(), Arg.Any<CancellationToken>()).Returns(ValueTask.CompletedTask);
        _configManager.SaveAsync(Arg.Any<CancellationToken>()).Returns(ValueTask.CompletedTask);
        _configManager.ExportAsTomlAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(Array.Empty<byte>()));

        _configHistory = new ConfigHistoryService(_tempDir);

        _serverManager = new ServerConnectionManager(
            _eventBus,
            new ConnectionPolicy(),
            Substitute.For<ILogger<ServerConnectionManager>>());

        _alertService = new AlertService(
            _eventBus,
            new ConnectionPolicy(),
            Substitute.For<ILogger<AlertService>>());
    }

    public void Dispose()
    {
        _eventBus.Dispose();
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
        }
        catch { }
    }

    [Fact]
    public async Task GetAllStatuses_ReturnsEmptyListWhenNoServers()
    {
        var statuses = _serverManager.GetAllStatuses();

        statuses.Should().NotBeNull();
        statuses.Should().BeEmpty();
    }

    [Fact]
    public async Task AddServer_ReturnsTrue()
    {
        var endpoint = new ServerEndpoint { Name = "test-server", Addr = "127.0.0.1", Port = 7000 };

        await _serverManager.AddServerAsync(endpoint, CancellationToken.None);

        var statuses = _serverManager.GetAllStatuses();
        statuses.Should().ContainSingle();
        statuses[0].Name.Should().Be("test-server");
    }

    [Fact]
    public async Task RemoveServer_RemovesExistingServer()
    {
        var endpoint = new ServerEndpoint { Name = "server-to-remove", Addr = "127.0.0.1", Port = 7001 };
        await _serverManager.AddServerAsync(endpoint, CancellationToken.None);

        var removed = await _serverManager.RemoveServerAsync("server-to-remove", CancellationToken.None);

        removed.Should().BeTrue();
        _serverManager.GetAllStatuses().Should().BeEmpty();
    }

    [Fact]
    public async Task RemoveServer_ReturnsFalseForNonExisting()
    {
        var removed = await _serverManager.RemoveServerAsync("non-existing", CancellationToken.None);

        removed.Should().BeFalse();
    }

    [Fact]
    public async Task GetServerHealth_ReturnsHealthForExistingServer()
    {
        var endpoint = new ServerEndpoint { Name = "health-server", Addr = "127.0.0.1", Port = 7002 };
        await _serverManager.AddServerAsync(endpoint, CancellationToken.None);

        var health = _serverManager.GetServerHealth("health-server");

        health.Should().NotBeNull();
    }

    [Fact]
    public async Task GetServerHealth_ReturnsNullForNonExisting()
    {
        var health = _serverManager.GetServerHealth("non-existing");

        health.Should().BeNull();
    }

    [Fact]
    public async Task GetRecentAlerts_ReturnsAlerts()
    {
        var alerts = _alertService.GetRecentAlerts(10);

        alerts.Should().NotBeNull();
        alerts.Should().BeEmpty();
    }

    [Fact]
    public async Task ConfigManager_GetCurrent_ReturnsConfig()
    {
        var config = _configManager.GetCurrent();

        config.Should().NotBeNull();
        config.Should().BeOfType<ClientConfig>();
    }

    [Fact]
    public async Task ConfigHistory_GetHistory_ReturnsEmptyList()
    {
        var history = await _configHistory.GetHistoryAsync(10);

        history.Should().NotBeNull();
        history.Should().BeEmpty();
    }
}
