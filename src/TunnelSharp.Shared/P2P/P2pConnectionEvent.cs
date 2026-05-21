namespace TunnelSharp.Shared.P2P;

/// <summary>
/// P2P 连接状态变更事件，当连接状态发生转换时发布
/// </summary>
public sealed class P2pConnectionEvent
{
    /// <summary>发生状态变更的连接标识</summary>
    public string ConnectionId { get; init; } = string.Empty;

    /// <summary>变更前的连接状态</summary>
    public P2pConnectionState OldState { get; init; }

    /// <summary>变更后的连接状态</summary>
    public P2pConnectionState NewState { get; init; }

    /// <summary>远端客户端标识</summary>
    public string RemoteClientId { get; init; } = string.Empty;

    /// <summary>事件发生时间戳</summary>
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>返回事件的字符串表示</summary>
    public override string ToString() =>
        $"P2pConnectionEvent({ConnectionId}: {OldState} → {NewState}, Remote={RemoteClientId})";
}
