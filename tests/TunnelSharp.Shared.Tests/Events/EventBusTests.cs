using FluentAssertions;
using TunnelSharp.Shared.Events;

namespace TunnelSharp.Shared.Tests.Events;

public sealed class EventBusTests
{
    [Fact]
    public async Task Subscribe_And_Publish_DeliversEventToHandler()
    {
        await using var bus = new EventBus();
        ServerConnectedEvent? received = null;

        bus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            received = evt;
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        var evt = new ServerConnectedEvent("primary");
        await bus.PublishAsync(evt);

        await Task.Delay(50);
        cts.Cancel();

        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        received.Should().NotBeNull();
        received!.ServerName.Should().Be("primary");
    }

    [Fact]
    public async Task MultipleSubscribers_AllReceiveSameEvent()
    {
        await using var bus = new EventBus();
        var results = new List<string>();

        bus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            results.Add($"sub1:{evt.ServerName}");
            return ValueTask.CompletedTask;
        });

        bus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            results.Add($"sub2:{evt.ServerName}");
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerConnectedEvent("server-a"));

        await Task.Delay(50);
        cts.Cancel();

        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        results.Should().Contain("sub1:server-a");
        results.Should().Contain("sub2:server-a");
        results.Should().HaveCount(2);
    }

    [Fact]
    public async Task Events_ProcessedInPublishOrder()
    {
        await using var bus = new EventBus();
        var order = new List<int>();

        bus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            order.Add(int.Parse(evt.ServerName));
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerConnectedEvent("1"));
        await bus.PublishAsync(new ServerConnectedEvent("2"));
        await bus.PublishAsync(new ServerConnectedEvent("3"));

        await Task.Delay(50);
        cts.Cancel();

        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        order.Should().Equal(1, 2, 3);
    }

    [Fact]
    public async Task Dispose_CompletesChannel_StopsProcessing()
    {
        var bus = new EventBus();
        var processCompleted = false;

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(async () =>
        {
            await bus.ProcessAsync(cts.Token);
            processCompleted = true;
        });

        await Task.Delay(50);
        bus.Dispose();

        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        processCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task Unsubscribe_HandlerNoLongerReceivesEvents()
    {
        await using var bus = new EventBus();
        var count = 0;

        var unsubscribe = bus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            count++;
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerConnectedEvent("s1"));
        await Task.Delay(30);

        unsubscribe();

        await bus.PublishAsync(new ServerConnectedEvent("s2"));
        await Task.Delay(30);

        cts.Cancel();
        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        count.Should().Be(1);
    }

    [Fact]
    public async Task DifferentEventTypes_OnlyMatchingSubscribersReceive()
    {
        await using var bus = new EventBus();
        var connectedCount = 0;
        var failedCount = 0;

        bus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            connectedCount++;
            return ValueTask.CompletedTask;
        });

        bus.Subscribe<ServerConnectionFailedEvent>((evt, ct) =>
        {
            failedCount++;
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerConnectedEvent("s1"));
        await bus.PublishAsync(new ServerConnectionFailedEvent("s2"));
        await bus.PublishAsync(new ServerConnectedEvent("s3"));

        await Task.Delay(50);
        cts.Cancel();

        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        connectedCount.Should().Be(2);
        failedCount.Should().Be(1);
    }

    [Fact]
    public async Task ServerFailoverEvent_BothFieldsAccessible()
    {
        await using var bus = new EventBus();
        string? failed = null;
        string? next = null;

        bus.Subscribe<ServerFailoverEvent>((evt, ct) =>
        {
            failed = evt.FailedServer;
            next = evt.NewServer;
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerFailoverEvent("primary", "secondary"));

        await Task.Delay(50);
        cts.Cancel();
        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        failed.Should().Be("primary");
        next.Should().Be("secondary");
    }

    [Fact]
    public async Task ServerHealthChangedEvent_StatusTransitionCaptured()
    {
        await using var bus = new EventBus();
        HealthStatus? oldStatus = null;
        HealthStatus? newStatus = null;

        bus.Subscribe<ServerHealthChangedEvent>((evt, ct) =>
        {
            oldStatus = evt.OldStatus;
            newStatus = evt.NewStatus;
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerHealthChangedEvent("s1", HealthStatus.Unhealthy, HealthStatus.Healthy));

        await Task.Delay(50);
        cts.Cancel();
        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        oldStatus.Should().Be(HealthStatus.Healthy);
        newStatus.Should().Be(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task PublishAsync_WithCancellation_ThrowsOperationCanceled()
    {
        await using var bus = new EventBus();
        var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await bus.PublishAsync(new ServerConnectedEvent("s1"), cts.Token));
    }

    [Fact]
    public async Task PublishAsync_AfterDispose_ThrowsObjectDisposed()
    {
        var bus = new EventBus();
        bus.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await bus.PublishAsync(new ServerConnectedEvent("s1")));
    }

    [Fact]
    public async Task PublishAsync_NullEvent_ThrowsArgumentNullException()
    {
        await using var bus = new EventBus();

        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await bus.PublishAsync<ServerConnectedEvent>(null!));
    }

    [Fact]
    public async Task Subscribe_NullHandler_ThrowsArgumentNullException()
    {
        await using var bus = new EventBus();

        Assert.Throws<ArgumentNullException>(() =>
            bus.Subscribe<ServerConnectedEvent>(null!));
    }

    [Fact]
    public async Task NoSubscribers_EventProcessedWithoutError()
    {
        await using var bus = new EventBus();
        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerDisconnectedEvent("ghost"));

        await Task.Delay(30);
        cts.Cancel();

        var act = () => processTask.WaitAsync(TimeSpan.FromSeconds(5));
        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task HandlerException_DoesNotInterruptEventLoop()
    {
        await using var bus = new EventBus();
        var secondReceived = false;

        bus.Subscribe<ServerConnectedEvent>((evt, ct) =>
        {
            throw new InvalidOperationException("handler error");
        });

        bus.Subscribe<ServerDisconnectedEvent>((evt, ct) =>
        {
            secondReceived = true;
            return ValueTask.CompletedTask;
        });

        var cts = new CancellationTokenSource();
        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerConnectedEvent("s1"));
        await bus.PublishAsync(new ServerDisconnectedEvent("s2"));

        await Task.Delay(50);
        cts.Cancel();

        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        secondReceived.Should().BeTrue();
    }

    [Fact]
    public async Task BoundedChannel_ApplyBackpressure()
    {
        var bus = new EventBus(capacity: 2);
        var processed = 0;

        var cts = new CancellationTokenSource();

        bus.Subscribe<ServerConnectedEvent>(async (evt, ct) =>
        {
            await Task.Delay(50, ct);
            processed++;
        });

        var processTask = Task.Run(() => bus.ProcessAsync(cts.Token));

        await bus.PublishAsync(new ServerConnectedEvent("s1"));
        await bus.PublishAsync(new ServerConnectedEvent("s2"));

        await Task.Delay(150);
        bus.Dispose();

        await processTask.WaitAsync(TimeSpan.FromSeconds(5));

        processed.Should().Be(2);
    }
}
