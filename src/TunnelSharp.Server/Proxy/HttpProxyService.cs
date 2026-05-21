using System.Buffers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// HTTP 代理服务，基于 YARP 实现 Host 头路由
/// 支持动态路由配置和运行时添加/删除路由映射
/// </summary>
public sealed class HttpProxyService : IAsyncDisposable
{
    private readonly IRouteRegistry _routeRegistry;
    private readonly IClientConnectionManager _connectionManager;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<HttpProxyService> _logger;
    private readonly HttpForwarder _forwarder;
    private IHost? _host;
    private bool _disposed;
    private readonly string _bindAddr;
    private readonly int _bindPort;

    /// <summary>
    /// 获取服务是否正在运行
    /// </summary>
    public bool IsRunning => _host != null;

    /// <summary>
    /// 获取绑定地址
    /// </summary>
    public string BindAddr => _bindAddr;

    /// <summary>
    /// 获取绑定端口
    /// </summary>
    public int BindPort => _bindPort;

    /// <summary>
    /// 创建 HTTP 代理服务
    /// </summary>
    /// <param name="routeRegistry">路由注册表</param>
    /// <param name="connectionManager">客户端连接管理器</param>
    /// <param name="loggerFactory">日志工厂</param>
    /// <param name="bindAddr">绑定地址，默认 "0.0.0.0"</param>
    /// <param name="bindPort">绑定端口，默认 80</param>
    public HttpProxyService(
        IRouteRegistry routeRegistry,
        IClientConnectionManager connectionManager,
        ILoggerFactory loggerFactory,
        string bindAddr = "0.0.0.0",
        int bindPort = 80)
    {
        _routeRegistry = routeRegistry;
        _connectionManager = connectionManager;
        _loggerFactory = loggerFactory;
        _logger = loggerFactory.CreateLogger<HttpProxyService>();
        _forwarder = new HttpForwarder(connectionManager, routeRegistry, loggerFactory.CreateLogger<HttpForwarder>());
        _bindAddr = bindAddr;
        _bindPort = bindPort;
    }

    /// <summary>
    /// 启动 HTTP 代理服务
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">服务已启动</exception>
    public async Task StartAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (_host != null)
            throw new InvalidOperationException("HTTP proxy service is already running");

        _host = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder
                    .ConfigureServices(services =>
                    {
                        services.AddSingleton(_routeRegistry);
                        services.AddSingleton(_connectionManager);
                        services.AddSingleton(_forwarder);
                        services.AddSingleton(_loggerFactory);
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.UseEndpoints(endpoints =>
                        {
                            endpoints.Map("/{**catch-all}", HandleRequestAsync);
                        });
                    })
                    .UseUrls($"http://{_bindAddr}:{_bindPort}");
            })
            .Build();

        await _host.StartAsync(ct);
        _logger.LogInformation("HTTP proxy service started on {BindAddr}:{BindPort}", _bindAddr, _bindPort);
    }

    /// <summary>
    /// 停止 HTTP 代理服务
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_host == null) return;

        await _host.StopAsync(ct);
        _host.Dispose();
        _host = null;

        _logger.LogInformation("HTTP proxy service stopped");
    }

    /// <summary>
    /// 添加路由映射
    /// </summary>
    /// <param name="routeId">路由 ID</param>
    /// <param name="host">Host 名称</param>
    /// <param name="clientId">客户端 ID</param>
    /// <param name="localAddr">本地地址</param>
    /// <param name="localPort">本地端口</param>
    /// <returns>是否添加成功</returns>
    public bool AddRoute(
        string routeId,
        string host,
        string clientId,
        string localAddr = "127.0.0.1",
        int localPort = 80)
    {
        var entry = new RouteEntry
        {
            RouteId = routeId,
            Host = host,
            ClientId = clientId,
            LocalAddr = localAddr,
            LocalPort = localPort
        };

        var result = _routeRegistry.AddRoute(entry);
        if (result)
        {
            _logger.LogInformation("Route added: {RouteId} -> {Host} -> {ClientId}", routeId, host, clientId);
        }
        return result;
    }

    /// <summary>
    /// 移除路由映射
    /// </summary>
    /// <param name="routeId">路由 ID</param>
    /// <returns>是否移除成功</returns>
    public bool RemoveRoute(string routeId)
    {
        var result = _routeRegistry.RemoveRoute(routeId);
        if (result)
        {
            _logger.LogInformation("Route removed: {RouteId}", routeId);
        }
        return result;
    }

    /// <summary>
    /// 获取所有路由
    /// </summary>
    /// <returns>路由列表</returns>
    public IReadOnlyList<RouteEntry> GetRoutes() => _routeRegistry.GetAllRoutes();

    /// <summary>
    /// 根据 Host 查找路由
    /// </summary>
    /// <param name="host">Host 名称</param>
    /// <returns>路由条目</returns>
    public RouteEntry? FindRoute(string host) => _routeRegistry.FindRouteByHost(host);

    /// <summary>
    /// 启用路由
    /// </summary>
    /// <param name="routeId">路由 ID</param>
    /// <returns>是否操作成功</returns>
    public bool EnableRoute(string routeId)
    {
        var route = _routeRegistry.GetRoute(routeId);
        if (route == null) return false;
        route.IsEnabled = true;
        _logger.LogInformation("Route enabled: {RouteId}", routeId);
        return true;
    }

    /// <summary>
    /// 禁用路由
    /// </summary>
    /// <param name="routeId">路由 ID</param>
    /// <returns>是否操作成功</returns>
    public bool DisableRoute(string routeId)
    {
        var route = _routeRegistry.GetRoute(routeId);
        if (route == null) return false;
        route.IsEnabled = false;
        _logger.LogInformation("Route disabled: {RouteId}", routeId);
        return true;
    }

    private async Task HandleRequestAsync(HttpContext context)
    {
        ThrowIfDisposed();

        var host = context.Request.Host.Host;
        _logger.LogDebug("Handling request: {Method} {Path} from {Host}",
            context.Request.Method, context.Request.Path, host);

        try
        {
            await _forwarder.ForwardAsync(context, context.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("Request cancelled: {Method} {Path}", context.Request.Method, context.Request.Path);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling request: {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.StatusCode = StatusCodes.Status502BadGateway;
            await context.Response.WriteAsync($"Proxy error: {ex.Message}");
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    /// <summary>
    /// 释放资源
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        await StopAsync();
        await _forwarder.DisposeAsync();
    }
}
