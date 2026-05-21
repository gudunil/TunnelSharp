using System.Collections.Concurrent;

namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// 认证失败追踪器，记录客户端连续认证失败次数并实现账户锁定机制
/// 线程安全，使用 ConcurrentDictionary 和原子操作
/// </summary>
public sealed class AuthFailureTracker
{
    private readonly ConcurrentDictionary<string, FailureRecord> _failures = new();
    private readonly int _maxAttempts;
    private readonly TimeSpan _lockoutDuration;

    /// <summary>
    /// 创建认证失败追踪器
    /// </summary>
    /// <param name="maxAttempts">最大连续失败次数，超过后锁定。默认 5</param>
    /// <param name="lockoutDuration">锁定持续时间。默认 15 分钟</param>
    public AuthFailureTracker(int maxAttempts = 5, TimeSpan? lockoutDuration = null)
    {
        _maxAttempts = maxAttempts > 0 ? maxAttempts : 5;
        _lockoutDuration = lockoutDuration ?? TimeSpan.FromMinutes(15);
    }

    /// <summary>
    /// 检查指定客户端是否处于锁定状态
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <returns>是否锁定中</returns>
    public bool IsLocked(string clientId)
    {
        if (!_failures.TryGetValue(clientId, out var record))
            return false;

        if (record.LockedUntil == null)
            return false;

        if (DateTimeOffset.UtcNow >= record.LockedUntil)
        {
            _failures.TryUpdate(clientId,
                record with { FailureCount = 0, LockedUntil = null },
                record);
            return false;
        }

        return true;
    }

    /// <summary>
    /// 记录一次认证失败，当连续失败次数达到阈值时自动锁定
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <returns>更新后的连续失败次数</returns>
    public int RecordFailure(string clientId)
    {
        var now = DateTimeOffset.UtcNow;

        var newRecord = _failures.AddOrUpdate(
            clientId,
            _ => new FailureRecord(1, now, 1 >= _maxAttempts ? now + _lockoutDuration : null),
            (_, existing) =>
            {
                if (existing.LockedUntil.HasValue && now < existing.LockedUntil)
                    return existing;

                int newCount = existing.FailureCount + 1;
                DateTimeOffset? lockedUntil = newCount >= _maxAttempts ? now + _lockoutDuration : null;
                return new FailureRecord(newCount, now, lockedUntil);
            });

        return newRecord.FailureCount;
    }

    /// <summary>
    /// 重置指定客户端的失败计数（认证成功后调用）
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    public void ResetFailures(string clientId)
    {
        _failures.TryRemove(clientId, out _);
    }

    /// <summary>
    /// 获取指定客户端的当前失败次数
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <returns>连续失败次数</returns>
    public int GetFailureCount(string clientId)
    {
        return _failures.TryGetValue(clientId, out var record) ? record.FailureCount : 0;
    }

    /// <summary>
    /// 清除所有失败记录
    /// </summary>
    public void Clear()
    {
        _failures.Clear();
    }
}

/// <summary>
/// 认证失败记录，包含失败次数、最后失败时间和锁定截止时间
/// </summary>
public sealed record FailureRecord
{
    /// <summary>连续失败次数</summary>
    public int FailureCount { get; init; }

    /// <summary>最后失败时间（UTC）</summary>
    public DateTimeOffset LastFailureTime { get; init; }

    /// <summary>锁定截止时间（UTC），为 null 表示未锁定</summary>
    public DateTimeOffset? LockedUntil { get; init; }

    /// <summary>
    /// 创建失败记录
    /// </summary>
    /// <param name="failureCount">连续失败次数</param>
    /// <param name="lastFailureTime">最后失败时间</param>
    /// <param name="lockedUntil">锁定截止时间</param>
    public FailureRecord(int failureCount, DateTimeOffset lastFailureTime, DateTimeOffset? lockedUntil)
    {
        FailureCount = failureCount;
        LastFailureTime = lastFailureTime;
        LockedUntil = lockedUntil;
    }
}
