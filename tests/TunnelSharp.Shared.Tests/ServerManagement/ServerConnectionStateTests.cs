using FluentAssertions;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Shared.Tests.ServerManagement;

public sealed class ServerConnectionStateManagerTests
{
    [Fact]
    public void InitialState_IsDisconnected()
    {
        var manager = new ServerConnectionStateManager();
        manager.Current.Should().Be(ServerConnectionState.Disconnected);
    }

    [Theory]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Disconnected)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Disconnected)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Disconnected)]
    public void IsValidTransition_ValidTransitions_ReturnsTrue(ServerConnectionState from, ServerConnectionState to)
    {
        ServerConnectionStateManager.IsValidTransition(from, to).Should().BeTrue();
    }

    [Theory]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Disconnected)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Disconnected)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Failed)]
    public void IsValidTransition_InvalidTransitions_ReturnsFalse(ServerConnectionState from, ServerConnectionState to)
    {
        ServerConnectionStateManager.IsValidTransition(from, to).Should().BeFalse();
    }

    [Theory]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Disconnected)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Disconnected)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Disconnected)]
    public void TransitionTo_ValidTransitions_DoesNotThrow(ServerConnectionState from, ServerConnectionState to)
    {
        var manager = CreateManagerWithState(from);
        var act = () => manager.TransitionTo(to);
        act.Should().NotThrow();
        manager.Current.Should().Be(to);
    }

    [Theory]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Connected)]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Disconnected, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Connecting, ServerConnectionState.Disconnected)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Connected, ServerConnectionState.Failed)]
    [InlineData(ServerConnectionState.Reconnecting, ServerConnectionState.Connecting)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Reconnecting)]
    [InlineData(ServerConnectionState.Failed, ServerConnectionState.Connected)]
    public void TransitionTo_InvalidTransitions_ThrowsInvalidOperationException(ServerConnectionState from, ServerConnectionState to)
    {
        var manager = CreateManagerWithState(from);
        var act = () => manager.TransitionTo(to);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage($"Invalid state transition from {from} to {to}");
        manager.Current.Should().Be(from);
    }

    [Fact]
    public void OnStateChanged_FiresOnValidTransition()
    {
        var manager = new ServerConnectionStateManager();
        ServerConnectionState? oldState = null;
        ServerConnectionState? newState = null;
        var fireCount = 0;

        manager.OnStateChanged += (old, @new) =>
        {
            oldState = old;
            newState = @new;
            fireCount++;
        };

        manager.TransitionTo(ServerConnectionState.Connecting);

        fireCount.Should().Be(1);
        oldState.Should().Be(ServerConnectionState.Disconnected);
        newState.Should().Be(ServerConnectionState.Connecting);
    }

    [Fact]
    public void OnStateChanged_FiresMultipleTimes()
    {
        var manager = new ServerConnectionStateManager();
        var events = new List<(ServerConnectionState Old, ServerConnectionState New)>();

        manager.OnStateChanged += (old, @new) => events.Add((old, @new));

        manager.TransitionTo(ServerConnectionState.Connecting);
        manager.TransitionTo(ServerConnectionState.Connected);
        manager.TransitionTo(ServerConnectionState.Reconnecting);
        manager.TransitionTo(ServerConnectionState.Failed);

        events.Should().HaveCount(4);
        events[0].Should().Be((ServerConnectionState.Disconnected, ServerConnectionState.Connecting));
        events[1].Should().Be((ServerConnectionState.Connecting, ServerConnectionState.Connected));
        events[2].Should().Be((ServerConnectionState.Connected, ServerConnectionState.Reconnecting));
        events[3].Should().Be((ServerConnectionState.Reconnecting, ServerConnectionState.Failed));
    }

    [Fact]
    public void OnStateChanged_DoesNotFireOnInvalidTransition()
    {
        var manager = new ServerConnectionStateManager();
        var fireCount = 0;

        manager.OnStateChanged += (_, _) => fireCount++;

        try
        {
            manager.TransitionTo(ServerConnectionState.Connected);
        }
        catch (InvalidOperationException)
        {
        }

        fireCount.Should().Be(0);
    }

    [Fact]
    public void TransitionTo_ThreadSafety_ConcurrentTransitions()
    {
        var manager = new ServerConnectionStateManager();
        var exceptions = new List<Exception>();
        var successCount = 0;
        const int threadCount = 10;
        const int iterationsPerThread = 100;

        var tasks = Enumerable.Range(0, threadCount).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < iterationsPerThread; i++)
            {
                try
                {
                    manager.TransitionTo(ServerConnectionState.Connecting);
                    if (manager.Current == ServerConnectionState.Connecting)
                    {
                        manager.TransitionTo(ServerConnectionState.Connected);
                    }
                    else if (manager.Current == ServerConnectionState.Connected)
                    {
                        manager.TransitionTo(ServerConnectionState.Disconnected);
                    }
                    else if (manager.Current == ServerConnectionState.Disconnected)
                    {
                        manager.TransitionTo(ServerConnectionState.Connecting);
                    }

                    Interlocked.Increment(ref successCount);
                }
                catch (Exception ex) when (ex is InvalidOperationException)
                {
                    lock (exceptions)
                    {
                        exceptions.Add(ex);
                    }
                }
            }
        })).ToArray();

        Task.WaitAll(tasks);

        exceptions.Should().NotBeEmpty("Concurrent transitions will cause some to fail due to race conditions");
        successCount.Should().BeGreaterThan(0, "Some transitions should succeed");
        manager.Current.Should().BeOneOf(
            ServerConnectionState.Disconnected,
            ServerConnectionState.Connecting,
            ServerConnectionState.Connected);
    }

    [Fact]
    public void Current_ThreadSafety_ReadDuringConcurrentWrites()
    {
        var manager = new ServerConnectionStateManager();
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var readStates = new List<ServerConnectionState>();
        var writeTask = Task.Run(() =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                try
                {
                    manager.TransitionTo(ServerConnectionState.Connecting);
                    manager.TransitionTo(ServerConnectionState.Connected);
                    manager.TransitionTo(ServerConnectionState.Disconnected);
                    manager.TransitionTo(ServerConnectionState.Reconnecting);
                    manager.TransitionTo(ServerConnectionState.Failed);
                    manager.TransitionTo(ServerConnectionState.Disconnected);
                }
                catch (InvalidOperationException)
                {
                }
            }
        }, cts.Token);

        var readTask = Task.Run(() =>
        {
            while (!cts.Token.IsCancellationRequested)
            {
                readStates.Add(manager.Current);
            }
        }, cts.Token);

        Task.WaitAll(writeTask, readTask);

        readStates.Should().NotBeEmpty();
        readStates.Should().OnlyContain(s => Enum.IsDefined(typeof(ServerConnectionState), s));
    }

    [Fact]
    public void ServerConnectionState_Enum_HasExpectedValues()
    {
        var values = Enum.GetValues<ServerConnectionState>();
        values.Should().Contain(new[]
        {
            ServerConnectionState.Disconnected,
            ServerConnectionState.Connecting,
            ServerConnectionState.Connected,
            ServerConnectionState.Reconnecting,
            ServerConnectionState.Failed
        });
        values.Should().HaveCount(5);
    }

    private static ServerConnectionStateManager CreateManagerWithState(ServerConnectionState initialState)
    {
        var manager = new ServerConnectionStateManager();
        var transitions = GetPathToInitialState(initialState);
        foreach (var target in transitions)
        {
            manager.TransitionTo(target);
        }
        return manager;
    }

    private static IEnumerable<ServerConnectionState> GetPathToInitialState(ServerConnectionState target)
    {
        return target switch
        {
            ServerConnectionState.Disconnected => Array.Empty<ServerConnectionState>(),
            ServerConnectionState.Connecting => new[] { ServerConnectionState.Connecting },
            ServerConnectionState.Connected => new[] { ServerConnectionState.Connecting, ServerConnectionState.Connected },
            ServerConnectionState.Reconnecting => new[] { ServerConnectionState.Connecting, ServerConnectionState.Connected, ServerConnectionState.Reconnecting },
            ServerConnectionState.Failed => new[] { ServerConnectionState.Connecting, ServerConnectionState.Failed },
            _ => throw new ArgumentOutOfRangeException(nameof(target), target, null)
        };
    }
}
