using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// STUN 客户端，用于获取公网映射地址和检测 NAT 类型
/// 支持多 STUN 服务器自动故障转移
/// </summary>
public sealed class StunClient : IDisposable
{
    private readonly IPEndPoint[] _servers;
    private readonly ILogger _logger;
    private readonly TimeSpan _timeout;
    private readonly NatDetector _detector;
    private UdpClient? _udp;
    private int _disposed;

    /// <summary>
    /// 创建 STUN 客户端
    /// </summary>
    /// <param name="servers">STUN 服务器端点列表，按优先级排列</param>
    /// <param name="logger">日志记录器</param>
    /// <param name="timeout">单次请求超时时间，默认 3 秒</param>
    /// <exception cref="ArgumentException">服务器列表为空时抛出</exception>
    public StunClient(IPEndPoint[] servers, ILogger<StunClient> logger, TimeSpan? timeout = null)
    {
        if (servers is null || servers.Length == 0)
            throw new ArgumentException("At least one STUN server is required", nameof(servers));

        _servers = servers;
        _logger = logger;
        _timeout = timeout ?? TimeSpan.FromSeconds(3);
        _detector = new NatDetector(new NatDetectorLoggerAdapter(logger), _timeout);
    }

    /// <summary>
    /// 获取公网映射地址，自动尝试所有 STUN 服务器
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>公网 IPEndPoint，所有服务器均失败时抛出异常</returns>
    /// <exception cref="InvalidOperationException">所有 STUN 服务器均无响应时抛出</exception>
    public async ValueTask<IPEndPoint> GetPublicAddressAsync(CancellationToken ct)
    {
        EnsureNotDisposed();

        var exceptions = new List<Exception>();

        foreach (var server in _servers)
        {
            try
            {
                var result = await TryGetPublicAddressAsync(server, ct);
                if (result is not null)
                {
                    _logger.LogInformation("Obtained public address {Address} from {Server}", result, server);
                    return result;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "STUN server {Server} failed, trying next", server);
                exceptions.Add(ex);
            }
        }

        throw new InvalidOperationException($"All STUN servers failed. Attempted: {string.Join(", ", _servers.Select(s => s.ToString()))}", new AggregateException(exceptions));
    }

    /// <summary>
    /// 执行 NAT 类型检测，使用第一个可用的 STUN 服务器
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>NAT 检测结果</returns>
    public async ValueTask<NatInfo> DetectNatTypeAsync(CancellationToken ct)
    {
        EnsureNotDisposed();

        var exceptions = new List<Exception>();

        foreach (var server in _servers)
        {
            try
            {
                IPEndPoint? secondary = null;
                var secondaryServer = _servers.FirstOrDefault(s => !s.Equals(server));
                if (secondaryServer is not null)
                    secondary = secondaryServer;

                var result = await _detector.DetectAsync(server, secondary, ct);
                if (result.Type != NatType.Unknown)
                {
                    _logger.LogInformation("NAT type detected: {NatType} from {Server}", result.Type, server);
                    return result;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "NAT detection with server {Server} failed, trying next", server);
                exceptions.Add(ex);
            }
        }

        _logger.LogWarning("NAT type detection failed with all servers");
        return new NatInfo(NatType.Unknown, null, 0, null);
    }

    /// <summary>
    /// 解析 STUN 服务器地址字符串，支持格式：
    /// "stun:host:port"、"host:port"、"host"（默认端口 3478）
    /// </summary>
    /// <param name="server">STUN 服务器地址字符串</param>
    /// <returns>解析后的 IPEndPoint</returns>
    /// <exception cref="FormatException">地址格式无效时抛出</exception>
    public static IPEndPoint ParseStunServerAddress(string server)
    {
        if (string.IsNullOrWhiteSpace(server))
            throw new FormatException("STUN server address cannot be empty");

        var input = server.Trim();

        if (input.StartsWith("stun:", StringComparison.OrdinalIgnoreCase))
            input = input[5..];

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

        if (port < 0 || port > 65535)
            throw new FormatException($"Invalid STUN server port: {port}");

        if (string.IsNullOrWhiteSpace(host))
            throw new FormatException("STUN server host cannot be empty");

        var addresses = Dns.GetHostAddresses(host);
        if (addresses.Length == 0)
            throw new FormatException($"Cannot resolve STUN server host: {host}");

        var address = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork) ?? addresses[0];
        return new IPEndPoint(address, port);
    }

    /// <summary>
    /// 从配置中的 STUN 服务器列表解析为 IPEndPoint 数组
    /// </summary>
    /// <param name="stunServers">STUN 服务器地址字符串列表</param>
    /// <returns>解析后的 IPEndPoint 数组</returns>
    public static IPEndPoint[] ParseStunServers(IReadOnlyList<string> stunServers)
    {
        var endpoints = new List<IPEndPoint>();
        foreach (var server in stunServers)
        {
            try
            {
                endpoints.Add(ParseStunServerAddress(server));
            }
            catch (FormatException ex)
            {
                throw new FormatException($"Failed to parse STUN server address '{server}': {ex.Message}", ex);
            }
        }
        return endpoints.ToArray();
    }

    private async Task<IPEndPoint?> TryGetPublicAddressAsync(IPEndPoint server, CancellationToken ct)
    {
        var udp = _udp ??= new UdpClient();
        udp.Client.ReceiveTimeout = (int)_timeout.TotalMilliseconds;

        var request = StunMessage.CreateBindingRequest();
        var data = request.Serialize();

        await udp.SendAsync(data.AsMemory(), server, ct);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_timeout);

        try
        {
            var result = await udp.ReceiveAsync(cts.Token);
            var response = StunMessage.Deserialize(result.Buffer);

            if (response.MessageType != StunMessageType.BindingResponse)
            {
                _logger.LogWarning("Unexpected STUN response type: {Type} from {Server}", response.MessageType, server);
                return null;
            }

            if (!request.TransactionId.AsSpan().SequenceEqual(response.TransactionId.AsSpan()))
            {
                _logger.LogWarning("Transaction ID mismatch in STUN response from {Server}", server);
                return null;
            }

            return response.GetMappedEndpoint();
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("STUN request to {Server} timed out", server);
            return null;
        }
        catch (SocketException ex)
        {
            _logger.LogDebug(ex, "Socket error communicating with STUN server {Server}", server);
            return null;
        }
    }

    private void EnsureNotDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(StunClient));
    }

    /// <summary>
    /// 释放 STUN 客户端资源
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _udp?.Dispose();
    }

    private sealed class NatDetectorLoggerAdapter(ILogger<StunClient> inner) : ILogger<NatDetector>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => inner.BeginScope(state);
        public bool IsEnabled(LogLevel logLevel) => inner.IsEnabled(logLevel);
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => inner.Log(logLevel, eventId, state, exception, formatter);
    }
}
