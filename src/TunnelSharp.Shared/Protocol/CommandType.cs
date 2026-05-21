namespace TunnelSharp.Shared.Protocol;

/// <summary>
/// 帧命令类型定义
/// </summary>
public enum CommandType : byte
{
    /// <summary>认证请求</summary>
    Auth = 0x01,
    /// <summary>认证响应</summary>
    AuthAck = 0x02,
    /// <summary>建立代理连接</summary>
    Connect = 0x03,
    /// <summary>数据传输</summary>
    Data = 0x04,
    /// <summary>流量控制窗口更新</summary>
    Window = 0x05,
    /// <summary>心跳</summary>
    Ping = 0x06,
    /// <summary>心跳回复</summary>
    Pong = 0x07,
    /// <summary>配置下发</summary>
    Config = 0x08,
    /// <summary>指标上报</summary>
    Metrics = 0x09,
    /// <summary>打开隧道</summary>
    OpenTunnel = 0x0A,
    /// <summary>关闭隧道</summary>
    CloseTunnel = 0x0B,
    /// <summary>已弃用：请使用 Ping/Pong 替代</summary>
    [Obsolete("Use Ping/Pong instead. See TECHNICAL_SPEC.md for protocol details.")]
    Heartbeat = 0x0C,

    /// <summary>P2P 信令，用于交换候选地址和连接参数</summary>
    P2pSignal = 0x0D,

    /// <summary>P2P 连接建立，用于确认 P2P 隧道</summary>
    P2pConnect = 0x0E,

    /// <summary>中继转发，用于 TURN 中继数据传输</summary>
    Relay = 0x0F
}
