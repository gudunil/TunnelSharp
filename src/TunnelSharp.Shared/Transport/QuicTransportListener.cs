using System.Net;
using System.Net.Quic;
using System.Net.Security;
using System.Runtime.Versioning;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using TunnelSharp.Shared.Memory;

namespace TunnelSharp.Shared.Transport;

[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macOS")]
[SupportedOSPlatform("windows")]
public sealed class QuicTransportListener : IAsyncDisposable
{
    private QuicListener? _listener;
    private readonly IPEndPoint _bindEndPoint;
    private readonly X509Certificate2 _certificate;
    private readonly string _alpn;
    private readonly ConnectionObjectPool _objectPool;
    private bool _disposed;

    public event Func<QuicTransport, ValueTask>? OnConnectionAccepted;

    public IPEndPoint LocalEndPoint => _bindEndPoint;

    public QuicTransportListener(IPEndPoint bindEndPoint, X509Certificate2 certificate, string alpn, ConnectionObjectPool? objectPool = null)
    {
        _bindEndPoint = bindEndPoint;
        _certificate = certificate ?? throw new ArgumentNullException(nameof(certificate));
        _alpn = alpn;
        _objectPool = objectPool ?? new ConnectionObjectPool(new BufferPool());
    }

    public async ValueTask StartAsync(CancellationToken ct = default)
    {
        ThrowIfDisposed();

        var serverConnectionOptions = new QuicServerConnectionOptions
        {
            ServerAuthenticationOptions = new SslServerAuthenticationOptions
            {
                ServerCertificate = _certificate,
                EnabledSslProtocols = SslProtocols.Tls13
            },
            DefaultStreamErrorCode = 0x0A,
            DefaultCloseErrorCode = 0x0B
        };

        var options = new QuicListenerOptions
        {
            ListenEndPoint = _bindEndPoint,
            ConnectionOptionsCallback = (_, _, _) => ValueTask.FromResult(serverConnectionOptions)
        };
        options.ApplicationProtocols.Add(new SslApplicationProtocol(_alpn));

        _listener = await QuicListener.ListenAsync(options, ct);
    }

    public async Task AcceptLoopAsync(CancellationToken ct)
    {
        ThrowIfDisposed();

        if (_listener == null)
            throw new InvalidOperationException("Listener not started. Call StartAsync first.");

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var connection = await _listener.AcceptConnectionAsync(ct);

                if (OnConnectionAccepted != null)
                {
                    var transport = new QuicTransport(connection, _objectPool);
                    await OnConnectionAccepted(transport);
                }
            }
        }
        catch (OperationCanceledException) { } // Expected on connection shutdown
        catch (QuicException) { } // Expected on connection shutdown
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;

        if (_listener != null)
        {
            await _listener.DisposeAsync();
        }
    }
}
