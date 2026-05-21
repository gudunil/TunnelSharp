using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// 客户端连接管理器接口，用于获取客户端的控制连接和多路复用流
/// </summary>
public interface IClientConnectionManager
{
    /// <summary>
    /// 获取指定客户端的控制连接
    /// </summary>
    /// <param name="clientId">客户端 ID</param>
    /// <returns>控制连接，不存在则返回 null</returns>
    ServerControlConnection? GetControlConnection(string clientId);

    /// <summary>
    /// 获取所有已连接的客户端 ID
    /// </summary>
    /// <returns>客户端 ID 列表</returns>
    IReadOnlyList<string> GetConnectedClientIds();

    /// <summary>
    /// 为指定客户端打开新的多路复用流
    /// </summary>
    /// <param name="clientId">客户端 ID</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>新创建的多路复用流</returns>
    /// <exception cref="InvalidOperationException">客户端未连接</exception>
    ValueTask<MultiplexedStream> OpenStreamAsync(string clientId, CancellationToken ct);

    /// <summary>
    /// 客户端连接建立事件
    /// </summary>
    event Func<string, ValueTask>? OnClientConnected;

    /// <summary>
    /// 客户端断开连接事件
    /// </summary>
    event Func<string, ValueTask>? OnClientDisconnected;
}
