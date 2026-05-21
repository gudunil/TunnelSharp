using System.Net.Sockets;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// ICE 连接状态，定义 RFC 5245 ICE 处理状态机
/// </summary>
public enum IceConnectionState
{
    /// <summary>初始状态，尚未开始候选地址收集</summary>
    New,

    /// <summary>正在收集候选地址</summary>
    Gathering,

    /// <summary>正在执行连接性检查</summary>
    Checking,

    /// <summary>连接性检查成功，已建立连接</summary>
    Connected,

    /// <summary>连接性检查失败，无法建立连接</summary>
    Failed,

    /// <summary>已建立的连接断开</summary>
    Disconnected
}

/// <summary>
/// ICE 协商结果，包含选中的候选对和连接对象
/// </summary>
public sealed class IceResult
{
    /// <summary>选中的本地候选地址</summary>
    public IceCandidate SelectedLocalCandidate { get; init; }

    /// <summary>选中的远端候选地址</summary>
    public IceCandidate SelectedRemoteCandidate { get; init; }

    /// <summary>当前连接状态</summary>
    public IceConnectionState ConnectionState { get; init; }

    /// <summary>
    /// 已连接的 UdpClient，当直接连接（Host/Srflx）成功时非空
    /// 调用方负责释放此资源
    /// </summary>
    public UdpClient? ConnectedUdpClient { get; init; }

    /// <summary>
    /// TURN 中继客户端，当通过中继连接成功时非空
    /// 调用方负责释放此资源
    /// </summary>
    public TurnClient? RelayTurnClient { get; init; }

    /// <summary>是否为直接 P2P 连接（非中继）</summary>
    public bool IsDirectConnection => ConnectedUdpClient is not null;

    /// <summary>是否为中继连接</summary>
    public bool IsRelayConnection => RelayTurnClient is not null;

    /// <summary>
    /// 创建 ICE 协商结果
    /// </summary>
    /// <param name="selectedLocalCandidate">选中的本地候选地址</param>
    /// <param name="selectedRemoteCandidate">选中的远端候选地址</param>
    /// <param name="connectionState">连接状态</param>
    /// <param name="connectedUdpClient">已连接的 UdpClient</param>
    /// <param name="relayTurnClient">TURN 中继客户端</param>
    public IceResult(
        IceCandidate selectedLocalCandidate,
        IceCandidate selectedRemoteCandidate,
        IceConnectionState connectionState,
        UdpClient? connectedUdpClient = null,
        TurnClient? relayTurnClient = null)
    {
        SelectedLocalCandidate = selectedLocalCandidate;
        SelectedRemoteCandidate = selectedRemoteCandidate;
        ConnectionState = connectionState;
        ConnectedUdpClient = connectedUdpClient;
        RelayTurnClient = relayTurnClient;
    }

    /// <summary>返回 ICE 结果的字符串表示</summary>
    public override string ToString()
    {
        var connType = IsDirectConnection ? "Direct" : IsRelayConnection ? "Relay" : "None";
        return $"IceResult(State={ConnectionState}, Local={SelectedLocalCandidate}, Remote={SelectedRemoteCandidate}, Type={connType})";
    }
}
