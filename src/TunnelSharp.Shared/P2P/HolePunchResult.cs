using System.Net.Sockets;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// UDP 打洞结果，包含成功/失败状态、已连接的 UdpClient 和错误信息
/// </summary>
public readonly struct HolePunchResult
{
    /// <summary>打洞是否成功</summary>
    public bool Success { get; init; }

    /// <summary>成功时已连接的 UdpClient，失败时为 null</summary>
    public UdpClient? UdpClient { get; init; }

    /// <summary>失败时的错误信息</summary>
    public string? Error { get; init; }

    /// <summary>
    /// 创建打洞结果
    /// </summary>
    /// <param name="success">是否成功</param>
    /// <param name="udpClient">已连接的 UdpClient</param>
    /// <param name="error">错误信息</param>
    public HolePunchResult(bool success, UdpClient? udpClient = null, string? error = null)
    {
        Success = success;
        UdpClient = udpClient;
        Error = error;
    }

    /// <summary>返回打洞结果的字符串表示</summary>
    public override readonly string ToString() =>
        Success ? "HolePunchResult(Success)" : $"HolePunchResult(Failed: {Error})";
}
