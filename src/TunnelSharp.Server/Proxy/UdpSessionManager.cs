using System.Collections.Concurrent;
using System.Net;
using TunnelSharp.Shared.Models;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// UDP 会话管理器，负责会话的创建、查找、删除和超时清理
/// 使用 ConcurrentDictionary 存储会话，支持高并发访问
/// 使用 PeriodicTimer 定期扫描空闲会话并清理
/// </summary>
public sealed class UdpSessionManager : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, UdpSession> _sessions = new();
    private readonly ConcurrentDictionary<uint, string> _sessionIdToKey = new();
    private readonly PeriodicTimer _cleanupTimer;
    private readonly Task _cleanupTask;
    private readonly CancellationTokenSource _cts = new();
    private int _nextSessionId;
    private bool _disposed;

    /// <summary>
    /// 默认会话超时时间：60 秒
    /// </summary>
    public static readonly TimeSpan DefaultSessionTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// 默认清理间隔：10 秒
    /// </summary>
    public static readonly TimeSpan DefaultCleanupInterval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// 会话超时时间
    /// </summary>
    public TimeSpan SessionTimeout { get; }

    /// <summary>
    /// 清理间隔
    /// </summary>
    public TimeSpan CleanupInterval { get; }

    /// <summary>
    /// 获取当前活跃会话数量
    /// </summary>
    public int ActiveSessionCount => _sessions.Count;

    /// <summary>
    /// 会话超时事件，参数为被清理的会话 ID
    /// </summary>
    public event Action<uint>? OnSessionExpired;

    /// <summary>
    /// 会话创建事件
    /// </summary>
    public event Action<UdpSession>? OnSessionCreated;

    /// <summary>
    /// 会话删除事件
    /// </summary>
    public event Action<uint>? OnSessionRemoved;

    /// <summary>
    /// 创建 UDP 会话管理器
    /// </summary>
    /// <param name="sessionTimeout">会话超时时间，默认 60 秒</param>
    /// <param name="cleanupInterval">清理间隔，默认 10 秒</param>
    public UdpSessionManager(TimeSpan? sessionTimeout = null, TimeSpan? cleanupInterval = null)
    {
        SessionTimeout = sessionTimeout ?? DefaultSessionTimeout;
        CleanupInterval = cleanupInterval ?? DefaultCleanupInterval;
        _cleanupTimer = new PeriodicTimer(CleanupInterval);
        _cleanupTask = CleanupLoopAsync(_cts.Token);
    }

    /// <summary>
    /// 获取或创建会话
    /// 如果会话存在，更新最后活动时间并返回
    /// 如果会话不存在，创建新会话
    /// </summary>
    /// <param name="clientEndpoint">客户端端点</param>
    /// <param name="localEndpoint">本地端点</param>
    /// <returns>UDP 会话</returns>
    public UdpSession GetOrCreateSession(IPEndPoint clientEndpoint, IPEndPoint localEndpoint)
    {
        ThrowIfDisposed();
        var key = $"{clientEndpoint.Address}:{clientEndpoint.Port}";

        var session = _sessions.AddOrUpdate(
            key,
            _ =>
            {
                var sessionId = (uint)Interlocked.Increment(ref _nextSessionId);
                var newSession = new UdpSession(sessionId, clientEndpoint, localEndpoint);
                _sessionIdToKey[sessionId] = key;
                OnSessionCreated?.Invoke(newSession);
                return newSession;
            },
            (_, existing) =>
            {
                var updated = existing.Touch();
                _sessionIdToKey[updated.SessionId] = key;
                return updated;
            });

        return session;
    }

    /// <summary>
    /// 根据客户端端点查找会话
    /// </summary>
    /// <param name="clientEndpoint">客户端端点</param>
    /// <returns>找到的会话，如果不存在返回 null</returns>
    public UdpSession? FindSession(IPEndPoint clientEndpoint)
    {
        ThrowIfDisposed();
        var key = $"{clientEndpoint.Address}:{clientEndpoint.Port}";

        if (_sessions.TryGetValue(key, out var session))
        {
            return session;
        }

        return null;
    }

    /// <summary>
    /// 根据会话 ID 查找会话
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <returns>找到的会话，如果不存在返回 null</returns>
    public UdpSession? FindSession(uint sessionId)
    {
        ThrowIfDisposed();
        if (_sessionIdToKey.TryGetValue(sessionId, out var key))
        {
            if (_sessions.TryGetValue(key, out var session))
            {
                return session;
            }
        }

        return null;
    }

    /// <summary>
    /// 更新会话的最后活动时间
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <returns>如果成功更新返回 true，会话不存在返回 false</returns>
    public bool TouchSession(uint sessionId)
    {
        ThrowIfDisposed();
        if (_sessionIdToKey.TryGetValue(sessionId, out var key))
        {
            if (_sessions.TryGetValue(key, out var session))
            {
                _sessions[key] = session.Touch();
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 删除指定会话
    /// </summary>
    /// <param name="sessionId">会话 ID</param>
    /// <returns>如果成功删除返回 true，会话不存在返回 false</returns>
    public bool RemoveSession(uint sessionId)
    {
        ThrowIfDisposed();
        if (_sessionIdToKey.TryRemove(sessionId, out var key))
        {
            if (_sessions.TryRemove(key, out _))
            {
                OnSessionRemoved?.Invoke(sessionId);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 根据客户端端点删除会话
    /// </summary>
    /// <param name="clientEndpoint">客户端端点</param>
    /// <returns>如果成功删除返回 true，会话不存在返回 false</returns>
    public bool RemoveSession(IPEndPoint clientEndpoint)
    {
        ThrowIfDisposed();
        var key = $"{clientEndpoint.Address}:{clientEndpoint.Port}";

        if (_sessions.TryRemove(key, out var session))
        {
            _sessionIdToKey.TryRemove(session.SessionId, out _);
            OnSessionRemoved?.Invoke(session.SessionId);
            return true;
        }

        return false;
    }

    /// <summary>
    /// 获取所有活跃会话的快照
    /// </summary>
    /// <returns>会话列表</returns>
    public IReadOnlyList<UdpSession> GetAllSessions()
    {
        return _sessions.Values.ToList();
    }

    /// <summary>
    /// 清理所有已超时的会话
    /// </summary>
    /// <returns>被清理的会话数量</returns>
    public int CleanupExpiredSessions()
    {
        ThrowIfDisposed();
        var expiredSessions = new List<uint>();

        foreach (var kvp in _sessions)
        {
            if (kvp.Value.IsExpired(SessionTimeout))
            {
                expiredSessions.Add(kvp.Value.SessionId);
            }
        }

        foreach (var sessionId in expiredSessions)
        {
            if (RemoveSession(sessionId))
            {
                OnSessionExpired?.Invoke(sessionId);
            }
        }

        return expiredSessions.Count;
    }

    /// <summary>
    /// 清理循环，定期扫描并清理超时会话
    /// </summary>
    private async Task CleanupLoopAsync(CancellationToken ct)
    {
        try
        {
            while (await _cleanupTimer.WaitForNextTickAsync(ct))
            {
                if (ct.IsCancellationRequested)
                    break;

                CleanupExpiredSessions();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>
    /// 释放资源，停止清理任务
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await _cts.CancelAsync();
        _cleanupTimer.Dispose();

        try
        {
            await _cleanupTask.WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
        }
        catch (OperationCanceledException)
        {
        }

        _cts.Dispose();
        _sessions.Clear();
        _sessionIdToKey.Clear();
    }
}
