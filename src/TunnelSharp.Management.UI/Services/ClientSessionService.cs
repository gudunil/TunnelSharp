using System.Collections.Concurrent;

namespace TunnelSharp.Management.UI.Services;

/// <summary>
/// 客户端会话管理服务
/// 订阅 ServerHostService 的连接事件，维护客户端会话列表
/// </summary>
public sealed class ClientSessionService
{
    private readonly ServerHostService _host;
    private readonly ConcurrentDictionary<string, ClientSessionInfo> _sessions = new();

    public ClientSessionService(ServerHostService host)
    {
        _host = host;
        _host.ClientConnected += OnClientConnected;
        _host.ClientDisconnected += OnClientDisconnected;
    }

    /// <summary>
    /// 获取所有客户端会话
    /// </summary>
    public IReadOnlyList<ClientSessionInfo> GetAllSessions() =>
        _sessions.Values.OrderByDescending(s => s.ConnectedAt).ToList();

    /// <summary>
    /// 获取今日总会话数
    /// </summary>
    public int TotalSessionsToday => _sessions.Count;

    /// <summary>
    /// 断开指定客户端连接
    /// </summary>
    /// <param name="clientId">客户端 ID</param>
    /// <param name="ct">取消令牌</param>
    public async Task DisconnectClientAsync(string clientId, CancellationToken ct = default)
    {
        var conn = _host.Server.GetControlConnection(clientId);
        if (conn != null)
            await conn.DisposeAsync();
    }

    private ValueTask OnClientConnected(string clientId)
    {
        _sessions[clientId] = new ClientSessionInfo
        {
            ClientId = clientId,
            ConnectedAt = DateTime.UtcNow,
            Status = "Connected"
        };
        return ValueTask.CompletedTask;
    }

    private ValueTask OnClientDisconnected(string clientId)
    {
        if (_sessions.TryGetValue(clientId, out var session))
            session.Status = "Disconnected";
        return ValueTask.CompletedTask;
    }
}

/// <summary>
/// 客户端会话信息
/// </summary>
public sealed class ClientSessionInfo
{
    /// <summary>
    /// 客户端 ID
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// 用户名
    /// </summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// 客户端 IP 地址
    /// </summary>
    public string IpAddress { get; set; } = string.Empty;

    /// <summary>
    /// 连接时间（UTC）
    /// </summary>
    public DateTime ConnectedAt { get; set; }

    /// <summary>
    /// 连接状态
    /// </summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>
    /// 会话持续时长
    /// </summary>
    public TimeSpan SessionDuration => DateTime.UtcNow - ConnectedAt;
}
