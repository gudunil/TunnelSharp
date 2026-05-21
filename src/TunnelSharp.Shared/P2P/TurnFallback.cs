using System.Net;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// TURN 回退策略结果
/// </summary>
public readonly struct TurnFallbackResult
{
    /// <summary>是否成功建立 TURN 中继连接</summary>
    public bool Success { get; init; }

    /// <summary>TURN 客户端实例，成功时可用</summary>
    public TurnClient? Client { get; init; }

    /// <summary>中继分配信息</summary>
    public TurnAllocation Allocation { get; init; }

    /// <summary>失败原因</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// 创建成功的回退结果
    /// </summary>
    public static TurnFallbackResult Ok(TurnClient client, TurnAllocation allocation) => new()
    {
        Success = true,
        Client = client,
        Allocation = allocation
    };

    /// <summary>
    /// 创建失败的回退结果
    /// </summary>
    public static TurnFallbackResult Fail(string message) => new()
    {
        Success = false,
        ErrorMessage = message
    };
}

/// <summary>
/// TURN 回退策略，当 P2P 打洞失败时自动尝试使用 TURN 中继
/// 判断逻辑：
/// - 对称 NAT → 必须使用 TURN
/// - 打洞超时 → 尝试 TURN 回退
/// - TURN 服务器不可用 → 返回失败
/// </summary>
public sealed class TurnFallback
{
    private readonly ILogger _logger;
    private readonly TimeSpan _holePunchTimeout;

    /// <summary>
    /// 创建 TURN 回退策略
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <param name="holePunchTimeout">打洞超时时间，默认 10 秒</param>
    public TurnFallback(ILogger<TurnFallback> logger, TimeSpan? holePunchTimeout = null)
    {
        _logger = logger;
        _holePunchTimeout = holePunchTimeout ?? TimeSpan.FromSeconds(10);
    }

    /// <summary>
    /// 根据 STUN 检测结果判断是否需要 TURN 回退
    /// </summary>
    /// <param name="stunResult">STUN NAT 检测结果</param>
    /// <returns>是否需要 TURN 回退</returns>
    public static bool RequiresTurnFallback(NatInfo stunResult)
    {
        return stunResult.IsSymmetric || stunResult.Type == NatType.Unknown;
    }

    /// <summary>
    /// 尝试 TURN 回退，当 P2P 打洞失败时建立 TURN 中继连接
    /// </summary>
    /// <param name="stunResult">STUN NAT 检测结果</param>
    /// <param name="turnConfig">TURN 服务器配置</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回退结果，成功时包含 TurnClient 和分配信息</returns>
    public async ValueTask<TurnFallbackResult> TryTurnFallbackAsync(
        NatInfo stunResult,
        TurnServerConfig turnConfig,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(turnConfig.Url))
            return TurnFallbackResult.Fail("TURN server URL is not configured");

        if (string.IsNullOrWhiteSpace(turnConfig.Username) || string.IsNullOrWhiteSpace(turnConfig.Credential))
            return TurnFallbackResult.Fail("TURN credentials are not configured");

        _logger.LogInformation(
            "Attempting TURN fallback: NatType={NatType}, Server={Url}",
            stunResult.Type, turnConfig.Url);

        try
        {
            var (host, port) = ParseTurnServerUrl(turnConfig.Url);

            var client = new TurnClient(host, port, turnConfig.Username, turnConfig.Credential, _logger);
            var allocation = await client.AllocateAsync(ct);

            _logger.LogInformation(
                "TURN fallback succeeded: RelayAddress={RelayAddress}, Lifetime={Lifetime}s",
                allocation.RelayAddress, allocation.Lifetime);

            return TurnFallbackResult.Ok(client, allocation);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "TURN fallback failed for server {Url}", turnConfig.Url);
            return TurnFallbackResult.Fail($"TURN fallback failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 尝试从多个 TURN 服务器中选择一个可用的进行回退
    /// </summary>
    /// <param name="stunResult">STUN NAT 检测结果</param>
    /// <param name="turnServers">TURN 服务器配置列表</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回退结果</returns>
    public async ValueTask<TurnFallbackResult> TryTurnFallbackAsync(
        NatInfo stunResult,
        IReadOnlyList<TurnServerConfig> turnServers,
        CancellationToken ct)
    {
        if (turnServers.Count == 0)
            return TurnFallbackResult.Fail("No TURN servers configured");

        var exceptions = new List<Exception>();

        foreach (var server in turnServers)
        {
            if (string.IsNullOrWhiteSpace(server.Url))
                continue;

            var result = await TryTurnFallbackAsync(stunResult, server, ct);
            if (result.Success)
                return result;

            if (result.ErrorMessage is not null)
                _logger.LogWarning("TURN server {Url} failed: {Error}", server.Url, result.ErrorMessage);
        }

        return TurnFallbackResult.Fail(
            $"All TURN servers failed. Attempted: {turnServers.Count}");
    }

    private static (string host, int port) ParseTurnServerUrl(string url)
    {
        var input = url.Trim();

        if (input.StartsWith("turn:", StringComparison.OrdinalIgnoreCase))
            input = input[5..];
        else if (input.StartsWith("turns:", StringComparison.OrdinalIgnoreCase))
            input = input[6..];

        if (input.StartsWith("//", StringComparison.Ordinal))
            input = input[2..];

        string host;
        int port;

        var lastColon = input.LastIndexOf(':');
        if (lastColon >= 0)
        {
            var portPart = input[(lastColon + 1)..];
            if (int.TryParse(portPart, out port))
            {
                host = input[..lastColon];
            }
            else
            {
                host = input;
                port = 3478;
            }
        }
        else
        {
            host = input;
            port = 3478;
        }

        return (host, port);
    }

    private sealed class LoggerWrapper<T> : ILogger<T>
    {
        private readonly ILogger _logger;

        public LoggerWrapper(ILogger logger) => _logger = logger;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _logger.Log(logLevel, eventId, state, exception, formatter);

        public bool IsEnabled(LogLevel logLevel) => _logger.IsEnabled(logLevel);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _logger.BeginScope(state);
    }
}
