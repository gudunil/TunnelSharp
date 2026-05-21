using FluentAssertions;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Config.History;

namespace TunnelSharp.Shared.Tests.Config.History;

public sealed class ConfigHistoryTests : IAsyncDisposable
{
    private readonly string _testDir;
    private readonly ConfigHistoryService _service;

    public ConfigHistoryTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"TunnelSharpHistory_{Guid.NewGuid():N}");
        _service = new ConfigHistoryService(_testDir);
    }

    public async ValueTask DisposeAsync()
    {
        if (Directory.Exists(_testDir))
        {
            try
            {
                Directory.Delete(_testDir, true);
            }
            catch (IOException)
            {
                // 测试结束后清理失败可以忽略
            }
        }
    }

    [Fact]
    public async Task RecordAsync_ShouldCreateSnapshotFile()
    {
        var before = CreateServerConfig(7000);
        var after = CreateServerConfig(8000);

        await _service.RecordAsync("Update", before, after, "Changed port from 7000 to 8000");

        var files = Directory.GetFiles(_testDir, "*.json");
        files.Should().HaveCount(1);
        files[0].Should().EndWith(".json");

        var content = await File.ReadAllTextAsync(files[0]);
        content.Should().Contain("Update");
        content.Should().Contain("Changed port from 7000 to 8000");
    }

    [Fact]
    public async Task RecordAsync_ShouldSerializeBeforeAndAfter()
    {
        var before = CreateServerConfig(7000);
        var after = CreateServerConfig(8000);

        await _service.RecordAsync("Update", before, after);

        var snapshots = await _service.GetHistoryAsync();
        snapshots.Should().HaveCount(1);

        var snapshot = snapshots[0];
        snapshot.Before.Should().Contain("7000");
        snapshot.After.Should().Contain("8000");
        snapshot.Action.Should().Be("Update");
        snapshot.Id.Should().NotBeNullOrEmpty();
        snapshot.Timestamp.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task GetHistoryAsync_ShouldReturnSnapshotsInReverseChronologicalOrder()
    {
        var config1 = CreateServerConfig(7000);
        var config2 = CreateServerConfig(8000);
        var config3 = CreateServerConfig(9000);

        await _service.RecordAsync("Create", new object(), config1);
        await Task.Delay(10);
        await _service.RecordAsync("Update", config1, config2);
        await Task.Delay(10);
        await _service.RecordAsync("Update", config2, config3);

        var snapshots = await _service.GetHistoryAsync();

        snapshots.Should().HaveCount(3);
        snapshots[0].Action.Should().Be("Update");
        snapshots[0].After.Should().Contain("9000");
        snapshots[1].Action.Should().Be("Update");
        snapshots[1].After.Should().Contain("8000");
        snapshots[2].Action.Should().Be("Create");
        snapshots[2].After.Should().Contain("7000");
    }

    [Fact]
    public async Task GetHistoryAsync_ShouldRespectCountLimit()
    {
        for (int i = 0; i < 10; i++)
        {
            var config = CreateServerConfig(7000 + i);
            await _service.RecordAsync("Update", new object(), config);
            await Task.Delay(5);
        }

        var snapshots = await _service.GetHistoryAsync(3);

        snapshots.Should().HaveCount(3);
    }

    [Fact]
    public async Task RollbackAsync_ShouldReturnBeforeConfig()
    {
        var before = CreateServerConfig(7000);
        var after = CreateServerConfig(8000);

        await _service.RecordAsync("Update", before, after);

        var snapshots = await _service.GetHistoryAsync();
        var snapshotId = snapshots[0].Id;

        var result = await _service.RollbackAsync<ServerConfig>(snapshotId);

        result.Should().NotBeNull();
        result!.Server.BindPort.Should().Be(7000);
    }

    [Fact]
    public async Task RollbackAsync_WithInvalidId_ShouldThrowKeyNotFoundException()
    {
        await _service.RecordAsync("Update", new object(), CreateServerConfig(7000));

        await Assert.ThrowsAsync<KeyNotFoundException>(() =>
            _service.RollbackAsync<ServerConfig>("nonexistent-id"));
    }

    [Fact]
    public void ComputeHash_ShouldReturnConsistentHashForSameObject()
    {
        var config = CreateServerConfig(7000);

        var hash1 = ConfigHistoryService.ComputeHash(config);
        var hash2 = ConfigHistoryService.ComputeHash(config);

        hash1.Should().Be(hash2);
        hash1.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public void ComputeHash_ShouldReturnDifferentHashForDifferentObjects()
    {
        var config1 = CreateServerConfig(7000);
        var config2 = CreateServerConfig(8000);

        var hash1 = ConfigHistoryService.ComputeHash(config1);
        var hash2 = ConfigHistoryService.ComputeHash(config2);

        hash1.Should().NotBe(hash2);
    }

    [Fact]
    public void ComputeDiff_ShouldProduceMeaningfulDiffForChangedObject()
    {
        var before = CreateServerConfig(7000);
        var after = CreateServerConfig(8000);

        var diff = ConfigHistoryService.ComputeDiff(before, after);

        diff.Should().NotBeNullOrEmpty();
        diff.Should().Contain("bindPort", because: "JSON uses camelCase");
        diff.Should().Contain("7000");
        diff.Should().Contain("8000");
    }

    [Fact]
    public void ComputeDiff_ShouldReturnNoChangesForIdenticalObjects()
    {
        var config = CreateServerConfig(7000);

        var diff = ConfigHistoryService.ComputeDiff(config, config);

        diff.Should().Be("No changes detected");
    }

    [Fact]
    public void ComputeDiff_ShouldDetectNestedPropertyChanges()
    {
        var before = CreateServerConfig(7000);
        before.Server.Auth.Method = "token";

        var after = CreateServerConfig(7000);
        after.Server.Auth.Method = "dual";

        var diff = ConfigHistoryService.ComputeDiff(before, after);

        diff.Should().Contain("auth", because: "JSON uses camelCase");
        diff.Should().Contain("method", because: "JSON uses camelCase");
        diff.Should().Contain("token");
        diff.Should().Contain("dual");
    }

    [Fact]
    public void ComputeDiff_ShouldDetectAddedRemovedProperties()
    {
        var before = new { Name = "test" };
        var after = new { Name = "test", Extra = "value" };

        var diff = ConfigHistoryService.ComputeDiff(before, after);

        diff.Should().Contain("Added");
        diff.Should().Contain("extra", because: "JSON uses camelCase property names");
    }

    [Fact]
    public async Task RecordAsync_WithNullDescription_ShouldSucceed()
    {
        var before = new object();
        var after = CreateServerConfig(7000);

        await _service.RecordAsync("Create", before, after, description: null);

        var snapshots = await _service.GetHistoryAsync();
        snapshots.Should().HaveCount(1);
        snapshots[0].Description.Should().BeNull();
    }

    [Fact]
    public void Constructor_WithNullDirectory_ShouldThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => new ConfigHistoryService(null!));
    }

    [Fact]
    public async Task RecordAsync_WithNullAction_ShouldThrowArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _service.RecordAsync(null!, new object(), CreateServerConfig(7000)));
    }

    [Fact]
    public async Task RecordAsync_WithNullBefore_ShouldThrowArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _service.RecordAsync("Update", null!, CreateServerConfig(7000)));
    }

    [Fact]
    public async Task RecordAsync_WithNullAfter_ShouldThrowArgumentNullException()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            _service.RecordAsync("Update", CreateServerConfig(7000), null!));
    }

    [Fact]
    public void ComputeHash_WithNullConfig_ShouldThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ConfigHistoryService.ComputeHash(null!));
    }

    [Fact]
    public void ComputeDiff_WithNullBefore_ShouldThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ConfigHistoryService.ComputeDiff(null!, new object()));
    }

    [Fact]
    public void ComputeDiff_WithNullAfter_ShouldThrowArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => ConfigHistoryService.ComputeDiff(new object(), null!));
    }

    [Fact]
    public async Task MultipleRecords_ShouldCreateUniqueSnapshots()
    {
        var ids = new HashSet<string>();
        for (int i = 0; i < 5; i++)
        {
            var config = CreateServerConfig(7000 + i);
            await _service.RecordAsync("Update", new object(), config);

            var snapshots = await _service.GetHistoryAsync(1);
            ids.Add(snapshots[0].Id);
            await Task.Delay(5);
        }

        ids.Should().HaveCount(5);
    }

    [Fact]
    public async Task GetHistoryAsync_WithZeroCount_ShouldThrowArgumentOutOfRangeException()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _service.GetHistoryAsync(0));
    }

    private static ServerConfig CreateServerConfig(int port)
    {
        return new ServerConfig
        {
            Server = new ServerSection
            {
                BindAddr = "0.0.0.0",
                BindPort = port,
                DashboardAddr = "0.0.0.0",
                DashboardPort = 7500,
                Auth = new AuthConfig
                {
                    Method = "dual",
                    Token = "test-token",
                    PasswordHash = "$2a$10$testhash",
                },
                Metrics = new MetricsConfig
                {
                    BindPort = 9090,
                },
                Services = new List<ServiceConfig>
                {
                    new()
                    {
                        Name = "test-service",
                        BindPort = 8080,
                        LocalPort = 3000,
                    },
                },
            },
        };
    }
}
