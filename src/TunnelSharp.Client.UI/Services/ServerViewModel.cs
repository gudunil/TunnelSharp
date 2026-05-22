using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Client.UI.Services;

/// <summary>
/// 服务端视图模型，合并 ServerStatus（运行时状态）与配置层字段
/// 供 ServerListPage 和 ServerDetailPage 共用
/// </summary>
public sealed class ServerViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Address { get; init; } = string.Empty;
    public int Port { get; init; }
    public ServerConnectionState State { get; init; }
    public int Priority { get; init; }
    public double LatencyMs { get; init; }
    public double PacketLoss { get; init; }
    public int ActiveConnections { get; init; }
    public TimeSpan? Uptime { get; init; }
    public string TransportType { get; init; } = "tcp";
    public string NoisePattern { get; init; } = string.Empty;
    public bool AutoConnect { get; init; } = true;
}
