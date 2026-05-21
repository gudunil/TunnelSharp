using System.Buffers;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging;
using TunnelSharp.Server.Certificates;
using TunnelSharp.Shared.Protocol;

namespace TunnelSharp.Server.Proxy;

/// <summary>
/// HTTPS 代理服务，基于 SNI 路由实现 TLS 终结
/// 支持 SNI 提取、证书选择、TLS 握手和流量转发
/// </summary>
public sealed class HttpsProxy : IAsyncDisposable
{
    private readonly ICertificateManager _certificateManager;
    private readonly IRouteRegistry _routeRegistry;
    private readonly IClientConnectionManager _connectionManager;
    private readonly ILogger<HttpsProxy> _logger;
    private readonly string _bindAddr;
    private readonly int _bindPort;
    private readonly X509Certificate2? _fallbackCertificate;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private bool _disposed;
    private int _activeConnections;

    /// <summary>
    /// 获取服务是否正在运行
    /// </summary>
    public bool IsRunning => _listener != null;

    /// <summary>
    /// 获取绑定地址
    /// </summary>
    public string BindAddr => _bindAddr;

    /// <summary>
    /// 获取绑定端口
    /// </summary>
    public int BindPort => _bindPort;

    /// <summary>
    /// 获取当前活动连接数
    /// </summary>
    public int ActiveConnections => _activeConnections;

    /// <summary>
    /// 创建 HTTPS 代理服务
    /// </summary>
    /// <param name="certificateManager">证书管理器</param>
    /// <param name="routeRegistry">路由注册表</param>
    /// <param name="connectionManager">客户端连接管理器</param>
    /// <param name="logger">日志器</param>
    /// <param name="bindAddr">绑定地址，默认 "0.0.0.0"</param>
    /// <param name="bindPort">绑定端口，默认 443</param>
    /// <param name="fallbackCertificate">备用证书（当找不到域名证书时使用）</param>
    public HttpsProxy(
        ICertificateManager certificateManager,
        IRouteRegistry routeRegistry,
        IClientConnectionManager connectionManager,
        ILogger<HttpsProxy> logger,
        string bindAddr = "0.0.0.0",
        int bindPort = 443,
        X509Certificate2? fallbackCertificate = null)
    {
        _certificateManager = certificateManager;
        _routeRegistry = routeRegistry;
        _connectionManager = connectionManager;
        _logger = logger;
        _bindAddr = bindAddr;
        _bindPort = bindPort;
        _fallbackCertificate = fallbackCertificate;
    }

    /// <summary>
    /// 启动 HTTPS 代理服务
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <exception cref="InvalidOperationException">服务已启动</exception>
    public async Task StartAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        if (_listener != null)
            throw new InvalidOperationException("HTTPS proxy service is already running");

        _listener = new TcpListener(IPAddress.Parse(_bindAddr), _bindPort);
        _listener.Start();

        _cts = new CancellationTokenSource();
        _acceptTask = AcceptLoopAsync(_cts.Token);

        _logger.LogInformation("HTTPS proxy service started on {BindAddr}:{BindPort}", _bindAddr, _bindPort);

        await Task.CompletedTask;
    }

    /// <summary>
    /// 停止 HTTPS 代理服务
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public async Task StopAsync(CancellationToken ct = default)
    {
        if (_listener == null) return;

        _cts?.Cancel();

        if (_acceptTask != null)
        {
            try
            {
                await _acceptTask.WaitAsync(TimeSpan.FromSeconds(5), ct);
            }
            catch (TimeoutException)
            {
                _logger.LogWarning("Accept loop did not stop gracefully");
            }
        }

        _listener.Stop();
        _listener = null;
        _cts?.Dispose();
        _cts = null;

        _logger.LogInformation("HTTPS proxy service stopped");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener != null)
        {
            try
            {
                var client = await _listener.AcceptTcpClientAsync(ct);
                _ = HandleClientAsync(client, ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error accepting client connection");
            }
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        Interlocked.Increment(ref _activeConnections);
        
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var buffer = ArrayPool<byte>.Shared.Rent(16384);

                try
                {
                    var (sni, clientHello) = await ReadClientHelloAsync(stream, buffer, ct);

                    if (string.IsNullOrEmpty(sni))
                    {
                        _logger.LogWarning("No SNI found in ClientHello, closing connection");
                        return;
                    }

                    _logger.LogDebug("SNI extracted: {SNI}", sni);

                    var certificate = await SelectCertificateAsync(sni, ct);
                    if (certificate == null)
                    {
                        _logger.LogWarning("No certificate found for SNI: {SNI}", sni);
                        return;
                    }

                    var sslStream = await PerformTlsHandshakeAsync(stream, certificate, clientHello, ct);
                    if (sslStream == null)
                    {
                        _logger.LogWarning("TLS handshake failed for SNI: {SNI}", sni);
                        return;
                    }

                    await using (sslStream)
                    {
                        await ForwardTrafficAsync(sslStream, sni, ct);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error handling client connection");
        }
        finally
        {
            Interlocked.Decrement(ref _activeConnections);
        }
    }

    private async Task<(string? Sni, byte[] ClientHello)> ReadClientHelloAsync(
        NetworkStream stream,
        byte[] buffer,
        CancellationToken ct)
    {
        var bytesRead = await stream.ReadAsync(buffer.AsMemory(0, 5), ct);
        if (bytesRead < 5)
            throw new InvalidOperationException("Failed to read TLS record header");

        var recordLength = BitConverter.ToInt16(new byte[] { buffer[4], buffer[3] }, 0);
        if (recordLength > buffer.Length - 5)
            throw new InvalidOperationException($"TLS record too large: {recordLength} bytes");

        bytesRead = await stream.ReadAsync(buffer.AsMemory(5, recordLength), ct);
        if (bytesRead < recordLength)
            throw new InvalidOperationException("Failed to read complete TLS record");

        var totalLength = 5 + recordLength;
        var clientHello = buffer.AsSpan(0, totalLength).ToArray();

        var sni = Certificates.SniParser.ParseSni(clientHello);
        return (sni, clientHello);
    }

    private async Task<X509Certificate2?> SelectCertificateAsync(string sni, CancellationToken ct)
    {
        var certInfo = await _certificateManager.GetCertificateAsync(sni, ct);
        if (certInfo != null)
        {
            _logger.LogDebug("Certificate found for SNI: {SNI}", sni);
            return certInfo.Certificate;
        }

        if (_fallbackCertificate != null)
        {
            _logger.LogDebug("Using fallback certificate for SNI: {SNI}", sni);
            return _fallbackCertificate;
        }

        _logger.LogWarning("No certificate available for SNI: {SNI}", sni);
        return null;
    }

    private async Task<SslStream?> PerformTlsHandshakeAsync(
        NetworkStream stream,
        X509Certificate2 certificate,
        byte[] clientHello,
        CancellationToken ct)
    {
        try
        {
            var sslStream = new SslStream(stream, leaveInnerStreamOpen: false);

            var sslOptions = new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                ClientCertificateRequired = false,
                EnabledSslProtocols = SslProtocols.Tls13 | SslProtocols.Tls12,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck
            };

            await sslStream.AuthenticateAsServerAsync(sslOptions, ct);

            _logger.LogDebug("TLS handshake completed successfully");
            return sslStream;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "TLS handshake failed");
            return null;
        }
    }

    private async Task ForwardTrafficAsync(SslStream sslStream, string sni, CancellationToken ct)
    {
        var route = _routeRegistry.FindRouteByHost(sni);
        if (route == null)
        {
            _logger.LogWarning("No route found for SNI: {SNI}", sni);
            return;
        }

        var controlConn = _connectionManager.GetControlConnection(route.ClientId);
        if (controlConn == null)
        {
            _logger.LogWarning("Client not connected: {ClientId}", route.ClientId);
            return;
        }

        MultiplexedStream? stream = null;
        try
        {
            stream = await _connectionManager.OpenStreamAsync(route.ClientId, ct);
            await PipeStreamsAsync(sslStream, stream, ct);
        }
        finally
        {
            if (stream != null)
                await stream.DisposeAsync();
        }
    }

    private async Task PipeStreamsAsync(SslStream sslStream, MultiplexedStream clientStream, CancellationToken ct)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(8192);

        try
        {
            var sendTask = Task.Run(async () =>
            {
                try
                {
                    int bytesRead;
                    while ((bytesRead = await sslStream.ReadAsync(buffer, ct)) > 0)
                    {
                        await clientStream.WriteAsync(new ReadOnlyMemory<byte>(buffer, 0, bytesRead), ct);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Error reading from SSL stream");
                }
            }, ct);

            var receiveTask = Task.Run(async () =>
            {
                try
                {
                    int bytesRead;
                    while ((bytesRead = await clientStream.ReadAsync(buffer, ct)) > 0)
                    {
                        await sslStream.WriteAsync(new ReadOnlyMemory<byte>(buffer, 0, bytesRead), ct);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogDebug(ex, "Error reading from client stream");
                }
            }, ct);

            await Task.WhenAll(sendTask, receiveTask);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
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
        _fallbackCertificate?.Dispose();
    }
}
