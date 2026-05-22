using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.UI.Services;

namespace TunnelSharp.Management.UI.Services;

/// <summary>
/// 仪表盘数据服务，聚合来自 TunnelServer 各组件的实时统计数据
/// </summary>
public sealed class DashboardService
{
    private readonly ServerHostService _host;
    private readonly ActivityLogService _activityLog;
    private readonly DateTime _startTime = DateTime.UtcNow;

    public DashboardService(ServerHostService host, ActivityLogService activityLog)
    {
        _host = host;
        _activityLog = activityLog;
    }

    /// <summary>
    /// 获取当前仪表盘数据快照
    /// </summary>
    public DashboardSnapshot GetSnapshot()
    {
        var server = _host.Server;
        var proxyStats = server.ProxyMonitor.GetSnapshot();
        var services = server.ServiceMappingTable.GetAll();
        var listeners = server.ProxyListenerManager.GetAllListeners();

        return new DashboardSnapshot
        {
            ActiveConnections = server.ActiveControlConnectionCount,
            ActiveProxyConnections = proxyStats.ActiveConnections,
            TotalConnections = proxyStats.TotalConnections,
            BytesSent = proxyStats.BytesSent,
            BytesReceived = proxyStats.BytesReceived,
            ActiveServices = services.Count,
            ActiveListeners = listeners.Count,
            Uptime = DateTime.UtcNow - _startTime,
            PeakConnections = proxyStats.PeakConnections,
            ErrorRate = proxyStats.ErrorRate,
            RecentActivities = _activityLog.GetRecent(20),
            ServiceMappings = services,
            ListenerEntries = listeners,
        };
    }
}

/// <summary>
/// 仪表盘数据快照
/// </summary>
public sealed class DashboardSnapshot
{
    /// <summary>
    /// 活跃控制连接数
    /// </summary>
    public int ActiveConnections { get; init; }

    /// <summary>
    /// 活跃代理连接数
    /// </summary>
    public long ActiveProxyConnections { get; init; }

    /// <summary>
    /// 历史总连接数
    /// </summary>
    public long TotalConnections { get; init; }

    /// <summary>
    /// 已发送字节数
    /// </summary>
    public long BytesSent { get; init; }

    /// <summary>
    /// 已接收字节数
    /// </summary>
    public long BytesReceived { get; init; }

    /// <summary>
    /// 活跃服务数
    /// </summary>
    public int ActiveServices { get; init; }

    /// <summary>
    /// 活跃监听器数
    /// </summary>
    public int ActiveListeners { get; init; }

    /// <summary>
    /// 服务运行时长
    /// </summary>
    public TimeSpan Uptime { get; init; }

    /// <summary>
    /// 峰值并发连接数
    /// </summary>
    public long PeakConnections { get; init; }

    /// <summary>
    /// 错误率
    /// </summary>
    public double ErrorRate { get; init; }

    /// <summary>
    /// 最近活动日志
    /// </summary>
    public List<ActivityLogEntry> RecentActivities { get; init; } = [];

    /// <summary>
    /// 服务映射列表
    /// </summary>
    public IReadOnlyList<ServiceMapping> ServiceMappings { get; init; } = [];

    /// <summary>
    /// 监听器列表
    /// </summary>
    public IReadOnlyList<ProxyListenerEntry> ListenerEntries { get; init; } = [];
}
