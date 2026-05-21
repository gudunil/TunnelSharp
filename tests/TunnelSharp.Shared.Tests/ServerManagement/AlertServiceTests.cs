using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Shared.Tests.ServerManagement;

public sealed class AlertServiceTests : IDisposable
{
    private readonly EventBus _eventBus;
    private readonly ConnectionPolicy _policy;
    private readonly ILogger<AlertService> _logger;
    private readonly AlertService _alertService;
    private CancellationTokenSource? _processingCts;
    private Task? _processingTask;

    public AlertServiceTests()
    {
        _eventBus = new EventBus();
        _policy = new ConnectionPolicy
        {
            AlertOnDisconnect = true,
            AlertOnHealthDegrade = true
        };
        _logger = Substitute.For<ILogger<AlertService>>();
        _alertService = new AlertService(_eventBus, _policy, _logger);
    }

    [Fact]
    public async Task ServerConnectionFailedEvent_CreatesErrorAlert()
    {
        var observer = new TestObserver<Alert>();
        _alertService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerConnectionFailedEvent("primary"));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().HaveCount(1);
        observer.Alerts[0].Level.Should().Be(AlertLevel.Error);
        observer.Alerts[0].ServerName.Should().Be("primary");
        observer.Alerts[0].Category.Should().Be(AlertCategory.Connection);
        observer.Alerts[0].Message.Should().Contain("primary");
    }

    [Fact]
    public async Task ServerFailoverEvent_CreatesWarningAlert()
    {
        var observer = new TestObserver<Alert>();
        _alertService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerFailoverEvent("primary", "backup"));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().HaveCount(1);
        observer.Alerts[0].Level.Should().Be(AlertLevel.Warning);
        observer.Alerts[0].ServerName.Should().Be("primary");
        observer.Alerts[0].Category.Should().Be(AlertCategory.Failover);
        observer.Alerts[0].Message.Should().Contain("primary");
        observer.Alerts[0].Message.Should().Contain("backup");
    }

    [Fact]
    public async Task ServerDisconnectedEvent_CreatesAlert_WhenAlertOnDisconnectIsTrue()
    {
        _policy.AlertOnDisconnect = true;
        using var localService = new AlertService(_eventBus, _policy, _logger);
        var observer = new TestObserver<Alert>();
        localService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerDisconnectedEvent("primary"));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().HaveCount(1);
        observer.Alerts[0].Level.Should().Be(AlertLevel.Warning);
        observer.Alerts[0].ServerName.Should().Be("primary");
        observer.Alerts[0].Category.Should().Be(AlertCategory.Connection);
    }

    [Fact]
    public async Task ServerDisconnectedEvent_DoesNotCreateAlert_WhenAlertOnDisconnectIsFalse()
    {
        _policy.AlertOnDisconnect = false;
        using var localService = new AlertService(_eventBus, _policy, _logger);
        var observer = new TestObserver<Alert>();
        localService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerDisconnectedEvent("primary"));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().BeEmpty();
    }

    [Fact]
    public async Task ServerHealthChangedEvent_CreatesWarningAlert_WhenDegraded()
    {
        var observer = new TestObserver<Alert>();
        _alertService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerHealthChangedEvent("primary", HealthStatus.Degraded, HealthStatus.Healthy));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().HaveCount(1);
        observer.Alerts[0].Level.Should().Be(AlertLevel.Warning);
        observer.Alerts[0].ServerName.Should().Be("primary");
        observer.Alerts[0].Category.Should().Be(AlertCategory.Health);
        observer.Alerts[0].Message.Should().Contain("Degraded");
    }

    [Fact]
    public async Task ServerHealthChangedEvent_CreatesCriticalAlert_WhenCritical()
    {
        var observer = new TestObserver<Alert>();
        _alertService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerHealthChangedEvent("primary", HealthStatus.Critical, HealthStatus.Healthy));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().HaveCount(1);
        observer.Alerts[0].Level.Should().Be(AlertLevel.Critical);
        observer.Alerts[0].ServerName.Should().Be("primary");
        observer.Alerts[0].Category.Should().Be(AlertCategory.Health);
        observer.Alerts[0].Message.Should().Contain("Critical");
    }

    [Fact]
    public async Task ServerHealthChangedEvent_DoesNotCreateAlert_WhenHealthy()
    {
        var observer = new TestObserver<Alert>();
        _alertService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerHealthChangedEvent("primary", HealthStatus.Healthy, HealthStatus.Degraded));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().BeEmpty();
    }

    [Fact]
    public async Task ServerHealthChangedEvent_DoesNotCreateAlert_WhenUnknown()
    {
        var observer = new TestObserver<Alert>();
        _alertService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerHealthChangedEvent("primary", HealthStatus.Unknown, HealthStatus.Healthy));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Alerts.Should().BeEmpty();
    }

    [Fact]
    public async Task GetRecentAlerts_ReturnsCorrectCount()
    {
        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerConnectionFailedEvent("server1"));
        await _eventBus.PublishAsync(new ServerConnectionFailedEvent("server2"));
        await _eventBus.PublishAsync(new ServerConnectionFailedEvent("server3"));
        await Task.Delay(100);
        await StopEventProcessing();

        var recentAlerts = _alertService.GetRecentAlerts(count: 2);

        recentAlerts.Should().HaveCount(2);
        recentAlerts[0].ServerName.Should().Be("server3");
        recentAlerts[1].ServerName.Should().Be("server2");
    }

    [Fact]
    public async Task GetRecentAlerts_DefaultCount_Returns100Max()
    {
        for (var i = 0; i < 150; i++)
        {
            await _eventBus.PublishAsync(new ServerConnectionFailedEvent($"server{i}"));
        }

        await StartEventProcessing();
        await Task.Delay(200);
        await StopEventProcessing();

        var recentAlerts = _alertService.GetRecentAlerts();

        recentAlerts.Should().HaveCount(100);
    }

    [Fact]
    public async Task AlertLimit_Max1000_DropsOldest()
    {
        for (var i = 0; i < 1100; i++)
        {
            await _eventBus.PublishAsync(new ServerConnectionFailedEvent($"server{i}"));
        }

        await StartEventProcessing();
        await Task.Delay(200);
        await StopEventProcessing();

        var recentAlerts = _alertService.GetRecentAlerts(1100);

        recentAlerts.Should().HaveCount(1000);
        recentAlerts.Last().ServerName.Should().Be("server100");
        recentAlerts.First().ServerName.Should().Be("server1099");
    }

    [Fact]
    public async Task ObservableSubscription_ReceivesAlerts()
    {
        var observer = Substitute.For<IObserver<Alert>>();
        _alertService.Alerts.Subscribe(observer);

        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerConnectionFailedEvent("primary"));
        await Task.Delay(100);
        await StopEventProcessing();

        observer.Received().OnNext(Arg.Is<Alert>(a =>
            a.ServerName == "primary" &&
            a.Level == AlertLevel.Error));
    }

    [Fact]
    public async Task MultipleEvents_CreateMultipleAlerts()
    {
        await StartEventProcessing();
        await _eventBus.PublishAsync(new ServerConnectionFailedEvent("server1"));
        await _eventBus.PublishAsync(new ServerFailoverEvent("server1", "server2"));
        await _eventBus.PublishAsync(new ServerDisconnectedEvent("server2"));
        await Task.Delay(150);
        await StopEventProcessing();

        var recentAlerts = _alertService.GetRecentAlerts();

        recentAlerts.Should().HaveCount(3);
        recentAlerts[0].Level.Should().Be(AlertLevel.Warning);
        recentAlerts[1].Level.Should().Be(AlertLevel.Warning);
        recentAlerts[2].Level.Should().Be(AlertLevel.Error);
    }

    [Fact]
    public void Dispose_UnsubscribesFromEvents()
    {
        _alertService.Dispose();

        var exception = Record.Exception(() => _alertService.Dispose());
        exception.Should().BeNull();
    }

    private async Task StartEventProcessing()
    {
        _processingCts = new CancellationTokenSource();
        _processingTask = Task.Run(() => _eventBus.ProcessAsync(_processingCts.Token));
        await Task.Delay(50);
    }

    private async Task StopEventProcessing()
    {
        if (_processingCts != null)
        {
            _processingCts.Cancel();
            if (_processingTask != null)
            {
                try
                {
                    await _processingTask.WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (OperationCanceledException)
                {
                }
            }
        }
    }

    public void Dispose()
    {
        _alertService.Dispose();
        _eventBus.Dispose();
    }

    private sealed class TestObserver<T> : IObserver<T>
    {
        private readonly List<T> _alerts = new();

        public IReadOnlyList<T> Alerts => _alerts;

        public void OnNext(T value)
        {
            _alerts.Add(value);
        }

        public void OnError(Exception error)
        {
        }

        public void OnCompleted()
        {
        }
    }
}
