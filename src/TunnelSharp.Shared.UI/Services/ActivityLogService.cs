using System.Collections.Concurrent;

namespace TunnelSharp.Shared.UI.Services;

/// <summary>
/// 活动日志收集服务，使用内存队列存储最近的活动记录
/// 线程安全，供 Dashboard 页面展示 Recent Activity
/// </summary>
public sealed class ActivityLogService
{
    private readonly ConcurrentQueue<ActivityLogEntry> _entries = new();
    private const int MaxEntries = 500;

    /// <summary>
    /// 记录一条活动日志
    /// </summary>
    /// <param name="message">日志消息</param>
    public void Log(string message)
    {
        _entries.Enqueue(new ActivityLogEntry
        {
            Timestamp = DateTime.UtcNow,
            Message = message
        });

        while (_entries.Count > MaxEntries)
            _entries.TryDequeue(out _);
    }

    /// <summary>
    /// 获取最近的活动日志
    /// </summary>
    /// <param name="count">返回条数</param>
    /// <returns>按时间倒序的活动列表</returns>
    public List<ActivityLogEntry> GetRecent(int count)
    {
        return _entries.ToArray()
            .OrderByDescending(e => e.Timestamp)
            .Take(count)
            .ToList();
    }
}

/// <summary>
/// 活动日志条目
/// </summary>
public sealed class ActivityLogEntry
{
    /// <summary>
    /// 发生时间（UTC）
    /// </summary>
    public DateTime Timestamp { get; init; }

    /// <summary>
    /// 日志消息
    /// </summary>
    public string Message { get; init; } = string.Empty;
}
