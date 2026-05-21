namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 服务端连接状态，定义多服务端管理中的连接生命周期
/// </summary>
public enum ServerConnectionState
{
    /// <summary>未连接状态，初始状态或主动断开后</summary>
    Disconnected,

    /// <summary>正在连接中</summary>
    Connecting,

    /// <summary>已连接成功</summary>
    Connected,

    /// <summary>正在重连，连接断开后自动重连</summary>
    Reconnecting,

    /// <summary>连接失败，多次重试后仍无法连接</summary>
    Failed
}

/// <summary>
/// 服务端连接状态管理器，提供线程安全的状态转换和事件通知
/// </summary>
/// <remarks>
/// 状态转换规则：
/// - Disconnected → Connecting
/// - Connecting → Connected | Failed
/// - Connected → Reconnecting | Disconnected
/// - Reconnecting → Connected | Failed | Disconnected
/// - Failed → Connecting | Disconnected
/// </remarks>
public sealed class ServerConnectionStateManager
{
    private static readonly HashSet<(ServerConnectionState From, ServerConnectionState To)> ValidTransitions = new()
    {
        (ServerConnectionState.Disconnected, ServerConnectionState.Connecting),
        (ServerConnectionState.Connecting, ServerConnectionState.Connected),
        (ServerConnectionState.Connecting, ServerConnectionState.Failed),
        (ServerConnectionState.Connected, ServerConnectionState.Reconnecting),
        (ServerConnectionState.Connected, ServerConnectionState.Disconnected),
        (ServerConnectionState.Reconnecting, ServerConnectionState.Connected),
        (ServerConnectionState.Reconnecting, ServerConnectionState.Failed),
        (ServerConnectionState.Reconnecting, ServerConnectionState.Disconnected),
        (ServerConnectionState.Failed, ServerConnectionState.Connecting),
        (ServerConnectionState.Failed, ServerConnectionState.Disconnected)
    };

    private readonly object _lock = new();
    private ServerConnectionState _currentState = ServerConnectionState.Disconnected;

    /// <summary>
    /// 当前连接状态
    /// </summary>
    /// <exception cref="InvalidOperationException">状态转换无效时抛出</exception>
    public ServerConnectionState Current
    {
        get
        {
            lock (_lock)
            {
                return _currentState;
            }
        }
    }

    /// <summary>
    /// 状态变更事件，参数为 (旧状态, 新状态)
    /// </summary>
    public event Action<ServerConnectionState, ServerConnectionState>? OnStateChanged;

    /// <summary>
    /// 尝试将状态转换到目标状态
    /// </summary>
    /// <param name="newState">目标状态</param>
    /// <exception cref="InvalidOperationException">当状态转换不合法时抛出</exception>
    public void TransitionTo(ServerConnectionState newState)
    {
        ServerConnectionState oldState;

        lock (_lock)
        {
            oldState = _currentState;

            if (!IsValidTransition(oldState, newState))
            {
                throw new InvalidOperationException(
                    $"Invalid state transition from {oldState} to {newState}");
            }

            _currentState = newState;
        }

        OnStateChanged?.Invoke(oldState, newState);
    }

    /// <summary>
    /// 验证状态转换是否合法
    /// </summary>
    /// <param name="from">当前状态</param>
    /// <param name="to">目标状态</param>
    /// <returns>如果转换合法返回 true，否则返回 false</returns>
    public static bool IsValidTransition(ServerConnectionState from, ServerConnectionState to)
    {
        return ValidTransitions.Contains((from, to));
    }
}
