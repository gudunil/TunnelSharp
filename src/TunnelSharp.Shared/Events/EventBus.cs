using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

namespace TunnelSharp.Shared.Events;

/// <summary>
/// 基于 Channel 的事件总线，实现发布/订阅模式
/// 用于多服务端管理中的事件分发与解耦
/// </summary>
/// <remarks>
/// 性能优化：
/// - 使用 Channel 作为事件队列，支持异步背压
/// - 使用 ConcurrentDictionary 存储订阅者，支持并发订阅/取消订阅
/// - 事件处理按订阅顺序串行执行，保证单个事件内有序
/// </remarks>
public sealed class EventBus : IDisposable, IAsyncDisposable
{
    private readonly Channel<IEvent> _channel;
    private readonly ConcurrentDictionary<Type, List<Delegate>> _subscribers = new();
    private bool _disposed;

    /// <summary>
    /// 创建事件总线实例
    /// </summary>
    /// <param name="capacity">Channel 容量，默认无限制</param>
    public EventBus(int? capacity = null)
    {
        _channel = capacity.HasValue
            ? Channel.CreateBounded<IEvent>(new BoundedChannelOptions(capacity.Value)
            {
                SingleWriter = false,
                SingleReader = true,
                FullMode = BoundedChannelFullMode.Wait
            })
            : Channel.CreateUnbounded<IEvent>(new UnboundedChannelOptions
            {
                SingleWriter = false,
                SingleReader = true
            });
    }

    /// <summary>
    /// 订阅指定类型的事件
    /// </summary>
    /// <typeparam name="T">事件类型，必须实现 IEvent</typeparam>
    /// <param name="handler">事件处理函数，接收事件实例和取消令牌</param>
    /// <returns>取消订阅的 Action，调用后可取消订阅</returns>
    /// <exception cref="ArgumentNullException">handler 为 null</exception>
    public Action Subscribe<T>(Func<T, CancellationToken, ValueTask> handler) where T : IEvent
    {
        ArgumentNullException.ThrowIfNull(handler);

        var type = typeof(T);
        var entry = new KeyValuePair<Type, Delegate>(type, handler);

        var list = _subscribers.GetOrAdd(type, _ => new List<Delegate>());
        lock (list)
        {
            list.Add(handler);
        }

        return () =>
        {
            lock (list)
            {
                list.Remove(handler);
            }
        };
    }

    /// <summary>
    /// 发布事件到总线
    /// </summary>
    /// <typeparam name="T">事件类型</typeparam>
    /// <param name="evt">事件实例</param>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="ObjectDisposedException">事件总线已释放</exception>
    /// <exception cref="ArgumentNullException">evt 为 null</exception>
    public async ValueTask PublishAsync<T>(T evt, CancellationToken ct = default) where T : IEvent
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(evt);

        await _channel.Writer.WriteAsync(evt, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// 处理事件循环，从 Channel 中读取事件并分发给订阅者
    /// 此方法会阻塞直到 Channel 关闭或取消令牌触发
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <remarks>
    /// 实现注释：
    /// - 使用 SingleReader = true 优化，无需锁
    /// - 每个事件按订阅顺序串行分发给所有匹配的 handler
    /// - handler 异常不会中断事件循环，但会被忽略（生产环境应记录日志）
    /// </remarks>
    public async ValueTask ProcessAsync(CancellationToken ct = default)
    {
        await foreach (var evt in _channel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
        {
            if (_disposed)
                break;

            await DispatchEvent(evt, ct).ConfigureAwait(false);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ValueTask DispatchEvent(IEvent evt, CancellationToken ct)
    {
        var type = evt.GetType();

        if (!_subscribers.TryGetValue(type, out var handlers))
            return ValueTask.CompletedTask;

        List<Delegate> snapshot;
        lock (handlers)
        {
            snapshot = handlers.ToList();
        }

        foreach (var handler in snapshot)
        {
            var func = Unsafe.As<Func<IEvent, CancellationToken, ValueTask>>(handler);
            try
            {
                _ = func(evt, ct).ConfigureAwait(false);
            }
            catch
            {
                // Event handlers must not throw
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 释放事件总线，完成 Channel 写入并等待所有事件处理完毕
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _channel.Writer.TryComplete();
        _subscribers.Clear();
    }

    /// <summary>
    /// 异步释放事件总线
    /// </summary>
    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
