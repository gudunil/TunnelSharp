using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Client;
using TunnelSharp.Shared.Config;
using TunnelSharp.Shared.Events;
using TunnelSharp.Shared.ServerManagement;

namespace TunnelSharp.Client.Core;

/// <summary>
/// 基于 TunnelClient 的服务端连接管理器，执行真实的 TCP 连接、认证和隧道建立
/// </summary>
public sealed class TunnelServerConnectionManager : ServerConnectionManager, IAsyncDisposable
{
    private readonly List<ServiceConfig> _services;
    private readonly ILogger<TunnelServerConnectionManager> _logger;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ConcurrentDictionary<string, TunnelClient> _tunnelClients = new();

    /// <summary>
    /// 创建隧道服务端连接管理器实例
    /// </summary>
    /// <param name="eventBus">事件总线</param>
    /// <param name="policy">连接策略</param>
    /// <param name="services">代理服务配置列表</param>
    /// <param name="loggerFactory">日志工厂</param>
    public TunnelServerConnectionManager(
        EventBus eventBus,
        ConnectionPolicy policy,
        List<ServiceConfig> services,
        ILoggerFactory loggerFactory)
        : base(eventBus, policy, loggerFactory.CreateLogger<TunnelServerConnectionManager>())
    {
        _services = services;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<TunnelServerConnectionManager>();
    }

    /// <inheritdoc />
    protected override async ValueTask ConnectToServerAsync(
        string name, ServerEndpoint endpoint, CancellationToken ct)
    {
        // 如果已有连接，先清理
        if (_tunnelClients.TryRemove(name, out var existing))
        {
            await existing.DisposeAsync();
        }

        // 创建 TunnelClient 执行真实连接
        var serverConfig = new ServerEndpointConfig
        {
            Name = endpoint.Name,
            Addr = endpoint.Addr,
            Port = endpoint.Port,
            TransportType = endpoint.TransportType,
            TlsInsecure = endpoint.TlsInsecure,
            NoisePattern = endpoint.NoisePattern,
            NoiseRemotePublicKey = endpoint.NoiseRemotePublicKey,
            Token = endpoint.Token,
            Password = endpoint.Password
        };

        var tunnelClient = new TunnelClient(serverConfig, logger: _loggerFactory.CreateLogger<TunnelClient>());

        try
        {
            // 等待认证完成
            var authTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            tunnelClient.OnAuthenticated += () =>
            {
                authTcs.TrySetResult();
                return ValueTask.CompletedTask;
            };

            await tunnelClient.ConnectAsync(ct);

            // 等待认证（带超时）
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
            try
            {
                await authTcs.Task.WaitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TimeoutException($"Authentication timed out for server '{name}'");
            }

            _tunnelClients[name] = tunnelClient;
        }
        catch
        {
            // 连接或认证失败时释放资源
            await tunnelClient.DisposeAsync();
            throw;
        }

        // 为此服务端的所有代理服务建立隧道
        var serverServices = _services.Where(s =>
            string.IsNullOrEmpty(s.Server) || s.Server == name);

        var tunnelTasks = serverServices
            .Where(s => s.BindPort != 0 && s.LocalPort != 0)
            .Select(s => tunnelClient.OpenTunnelAsync(
                s.Name, s.LocalPort, s.BindPort, s.LocalAddr, s.BindAddr, s.Type, ct).AsTask());

        await Task.WhenAll(tunnelTasks);
    }

    /// <summary>
    /// 释放所有 TunnelClient 实例
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        foreach (var kvp in _tunnelClients)
        {
            try
            {
                await kvp.Value.DisposeAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to dispose TunnelClient for server '{ServerName}'", kvp.Key);
            }
        }
        _tunnelClients.Clear();
    }
}
