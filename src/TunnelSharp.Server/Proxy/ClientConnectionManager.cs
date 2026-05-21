using System.Collections.Concurrent;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// 客户端连接管理器实现，管理客户端控制连接和多路复用流
/// </summary>
public sealed class ClientConnectionManager : IClientConnectionManager
{
    private readonly ConcurrentDictionary<string, ServerControlConnection> _connections = new();

    /// <inheritdoc/>
    public event Func<string, ValueTask>? OnClientConnected;

    /// <inheritdoc/>
    public event Func<string, ValueTask>? OnClientDisconnected;

    /// <summary>
    /// 注册客户端连接
    /// </summary>
    /// <param name="clientId">客户端 ID</param>
    /// <param name="connection">控制连接</param>
    public void RegisterClient(string clientId, ServerControlConnection connection)
    {
        _connections[clientId] = connection;
        _ = OnClientConnected?.Invoke(clientId);
    }

    /// <summary>
    /// 注销客户端连接
    /// </summary>
    /// <param name="clientId">客户端 ID</param>
    public void UnregisterClient(string clientId)
    {
        _connections.TryRemove(clientId, out _);
        _ = OnClientDisconnected?.Invoke(clientId);
    }

    /// <inheritdoc/>
    public ServerControlConnection? GetControlConnection(string clientId)
    {
        return _connections.TryGetValue(clientId, out var conn) ? conn : null;
    }

    /// <inheritdoc/>
    public IReadOnlyList<string> GetConnectedClientIds()
    {
        return _connections.Keys.ToList();
    }

    /// <inheritdoc/>
    public async ValueTask<MultiplexedStream> OpenStreamAsync(string clientId, CancellationToken ct)
    {
        var conn = GetControlConnection(clientId)
            ?? throw new InvalidOperationException($"Client {clientId} is not connected");

        return await conn.Demultiplexer.OpenStreamAsync(ct);
    }

    /// <summary>
    /// 获取已连接客户端数量
    /// </summary>
    public int ConnectedClientCount => _connections.Count;
}
