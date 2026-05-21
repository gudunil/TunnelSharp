using System.Collections.Immutable;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 简单的 IObservable 实现，用于告警事件订阅与分发
/// </summary>
internal sealed class AlertObservable : IObservable<Alert>
{
    private readonly object _lock = new();
    private ImmutableHashSet<IObserver<Alert>> _observers = ImmutableHashSet<IObserver<Alert>>.Empty;

    /// <summary>
    /// 通知所有订阅者接收新的告警
    /// </summary>
    /// <param name="alert">新的告警实例</param>
    public void OnNext(Alert alert)
    {
        IObserver<Alert>[] snapshot;
        lock (_lock)
        {
            snapshot = _observers.ToArray();
        }

        foreach (var observer in snapshot)
        {
            observer.OnNext(alert);
        }
    }

    /// <summary>
    /// 通知所有订阅者发生错误
    /// </summary>
    /// <param name="error">错误实例</param>
    public void OnError(Exception error)
    {
        IObserver<Alert>[] snapshot;
        lock (_lock)
        {
            snapshot = _observers.ToArray();
        }

        foreach (var observer in snapshot)
        {
            observer.OnError(error);
        }
    }

    /// <summary>
    /// 通知所有订阅者序列完成
    /// </summary>
    public void OnCompleted()
    {
        IObserver<Alert>[] snapshot;
        lock (_lock)
        {
            snapshot = _observers.ToArray();
        }

        foreach (var observer in snapshot)
        {
            observer.OnCompleted();
        }
    }

    /// <summary>
    /// 订阅告警通知
    /// </summary>
    /// <param name="observer">告警观察者</param>
    /// <returns>用于取消订阅的 IDisposable</returns>
    /// <exception cref="ArgumentNullException">observer 为 null</exception>
    public IDisposable Subscribe(IObserver<Alert> observer)
    {
        ArgumentNullException.ThrowIfNull(observer);

        lock (_lock)
        {
            _observers = _observers.Add(observer);
        }

        return new Unsubscriber(this, observer);
    }

    private void RemoveObserver(IObserver<Alert> observer)
    {
        lock (_lock)
        {
            _observers = _observers.Remove(observer);
        }
    }

    private sealed class Unsubscriber : IDisposable
    {
        private readonly AlertObservable _observable;
        private readonly IObserver<Alert> _observer;

        public Unsubscriber(AlertObservable observable, IObserver<Alert> observer)
        {
            _observable = observable;
            _observer = observer;
        }

        public void Dispose()
        {
            _observable.RemoveObserver(_observer);
        }
    }
}
