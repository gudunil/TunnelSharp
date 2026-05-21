using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Shared.Transport;

/// <summary>
/// 传输层接口，定义连接建立、数据收发和生命周期管理
/// </summary>
public interface ITransport : IAsyncDisposable
{
    /// <summary>
    /// 连接到远端
    /// </summary>
    /// <param name="ct">取消令牌</param>
    Task ConnectAsync(CancellationToken ct);

    /// <summary>
    /// 运行读写循环
    /// </summary>
    /// <param name="ct">取消令牌</param>
    Task RunAsync(CancellationToken ct);

    /// <summary>
    /// 发送帧
    /// </summary>
    /// <param name="frame">要发送的帧</param>
    /// <param name="ct">取消令牌</param>
    ValueTask SendFrameAsync(Frame frame, CancellationToken ct);

    /// <summary>
    /// 帧接收事件
    /// </summary>
    event Func<Frame, ValueTask>? OnFrameReceived;

    /// <summary>
    /// 连接关闭事件
    /// </summary>
    event Func<ValueTask>? OnClosed;

    /// <summary>
    /// 是否已连接
    /// </summary>
    bool IsConnected { get; }

    /// <summary>
    /// 远端端点
    /// </summary>
    string? RemoteEndPoint { get; }

    /// <summary>
    /// 传输层是否已加密
    /// </summary>
    bool IsEncrypted { get; }

    /// <summary>
    /// 传输层加密类型
    /// </summary>
    EncryptionType EncryptionType { get; }
}
