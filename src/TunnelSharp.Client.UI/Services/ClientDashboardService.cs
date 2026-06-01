using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.ServerManagement;
using TunnelSharp.Shared.UI.Services;

namespace TunnelSharp.Client.UI.Services;

/// <summary>
/// 客户端仪表盘数据服务，聚合来自 ClientApp 各组件的实时统计数据
/// </summary>
public sealed class ClientDashboardService
{
    private readonly ClientHostService _host;
    private readonly ClientConfig _config;
    private readonly ActivityLogService _activityLog;
    private readonly DateTime _startTime = DateTime.UtcNow;

    public ClientDashboardService(ClientHostService host, ClientConfig config, ActivityLogService activityLog)
    {
        _host = host;
        _config = config;
        _activityLog = activityLog;
    }

    /// <summary>
    /// 获取当前仪表盘数据快照
    /// </summary>
    public async Task<ClientDashboardSnapshot> GetSnapshotAsync(CancellationToken ct = default)
    {
        if (!_host.AppReady.IsCompleted)
            await _host.AppReady;

        var app = _host.App;
        var serverManager = app.ServerManager;
        var alertService = app.AlertService;

        var serverViewModels = GetServerViewModels();
        var connectedCount = serverViewModels.Count(s => s.State == ServerConnectionState.Connected);
        var totalCount = serverViewModels.Count;

        var avgLatency = serverViewModels
            .Where(s => s.State == ServerConnectionState.Connected && s.LatencyMs > 0)
            .Select(s => s.LatencyMs)
            .DefaultIfEmpty(0)
            .Average();

        var alertCount = alertService?.GetRecentAlerts(100).Count ?? 0;

        return new ClientDashboardSnapshot
        {
            ConnectedServers = connectedCount,
            TotalServers = totalCount,
            ActiveServices = _config.Client.Services.Count,
            AverageLatency = Math.Round(avgLatency, 1),
            ActiveAlerts = alertCount,
            P2pEnabled = app.P2pManager is not null,
            Uptime = DateTime.UtcNow - _startTime,
            RecentActivities = _activityLog.GetRecent(20),
            ServerStatuses = serverViewModels,
        };
    }

    /// <summary>
    /// 获取所有服务端的视图模型（合并运行时状态与配置字段）
    /// </summary>
    public List<ServerViewModel> GetServerViewModels()
    {
        var statuses = _host.App.ServerManager?.GetAllStatuses() ?? [];
        var servers = _config.Client.Servers;
        var serverLookup = servers.ToDictionary(x => x.Name);

        return statuses.Select(s =>
        {
            serverLookup.TryGetValue(s.Name, out var cfg);
            return new ServerViewModel
            {
                Name = s.Name,
                Address = s.Address,
                Port = s.Port,
                State = s.State,
                Priority = s.Priority,
                LatencyMs = s.LatencyMs,
                PacketLoss = s.PacketLoss,
                ActiveConnections = s.ActiveConnections,
                Uptime = s.Uptime,
                TransportType = cfg?.TransportType ?? "tcp",
                NoisePattern = cfg?.NoisePattern ?? "",
                AutoConnect = cfg?.AutoConnect ?? true,
            };
        }).ToList();
    }
}

/// <summary>
/// 客户端仪表盘数据快照
/// </summary>
public sealed class ClientDashboardSnapshot
{
    /// <summary>
    /// 已连接服务端数
    /// </summary>
    public int ConnectedServers { get; init; }

    /// <summary>
    /// 总服务端数
    /// </summary>
    public int TotalServers { get; init; }

    /// <summary>
    /// 活跃代理服务数
    /// </summary>
    public int ActiveServices { get; init; }

    /// <summary>
    /// 平均延迟（毫秒）
    /// </summary>
    public double AverageLatency { get; init; }

    /// <summary>
    /// 活跃告警数
    /// </summary>
    public int ActiveAlerts { get; init; }

    /// <summary>
    /// P2P 是否启用
    /// </summary>
    public bool P2pEnabled { get; init; }

    /// <summary>
    /// 运行时长
    /// </summary>
    public TimeSpan Uptime { get; init; }

    /// <summary>
    /// 最近活动日志
    /// </summary>
    public List<ActivityLogEntry> RecentActivities { get; init; } = [];

    /// <summary>
    /// 各服务端视图模型列表
    /// </summary>
    public List<ServerViewModel> ServerStatuses { get; init; } = [];
}
