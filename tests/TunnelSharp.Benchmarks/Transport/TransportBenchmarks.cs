using System.Net;
using System.Net.Quic;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Benchmarks;

[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
[ThreadingDiagnoser]
[SupportedOSPlatform("linux")]
[SupportedOSPlatform("macOS")]
[SupportedOSPlatform("windows")]
public class TransportBenchmarks
{
    private TcpTransportListener? _tcpListener;
    private QuicTransportListener? _quicListener;
    private X509Certificate2? _certificate;
    private IPEndPoint _tcpEndPoint = null!;
    private IPEndPoint _quicEndPoint = null!;
    private bool _quicSupported;

    [Params(100, 1000)]
    public int DataSize { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        _tcpEndPoint = new IPEndPoint(IPAddress.Loopback, 0);
        _tcpListener = new TcpTransportListener(_tcpEndPoint);
        _ = _tcpListener.AcceptLoopAsync(CancellationToken.None);
        _tcpEndPoint = _tcpListener.LocalEndPoint;

        _quicSupported = QuicConnection.IsSupported;
        if (_quicSupported)
        {
            _certificate = CreateSelfSignedCertificate();
            _quicEndPoint = new IPEndPoint(IPAddress.Loopback, 0);
            _quicListener = new QuicTransportListener(_quicEndPoint, _certificate, "tunnelsharp");
            await _quicListener.StartAsync();
            _ = _quicListener.AcceptLoopAsync(CancellationToken.None);
            _quicEndPoint = _quicListener.LocalEndPoint;
        }
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        if (_tcpListener != null)
            await _tcpListener.DisposeAsync();
        if (_quicListener != null)
            await _quicListener.DisposeAsync();
        _certificate?.Dispose();
    }

    private static X509Certificate2 CreateSelfSignedCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName("localhost");
        sanBuilder.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(sanBuilder.Build());

        var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(365));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null, X509KeyStorageFlags.MachineKeySet);
    }

    [Benchmark(Description = "TCP 连接建立", Baseline = true)]
    public async Task TcpConnection()
    {
        var client = new TcpTransport(_tcpEndPoint.Address.ToString(), _tcpEndPoint.Port);
        await client.ConnectAsync(CancellationToken.None);
        await client.DisposeAsync();
    }

    [Benchmark(Description = "QUIC 连接建立")]
    public async Task QuicConnectionBenchmark()
    {
        if (!_quicSupported)
        {
            throw new PlatformNotSupportedException("QUIC is not supported");
        }

        var client = new QuicTransport(_quicEndPoint.Address.ToString(), _quicEndPoint.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);
        await client.DisposeAsync();
    }

    [Benchmark(Description = "TCP 数据传输")]
    public async Task TcpDataTransfer()
    {
        var tcs = new TaskCompletionSource<TcpTransport>(TaskCreationOptions.RunContinuationsAsynchronously);
        _tcpListener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var client = new TcpTransport(_tcpEndPoint.Address.ToString(), _tcpEndPoint.Port);
        await client.ConnectAsync(CancellationToken.None);
        var server = await tcs.Task;

        var clientRunTask = client.RunAsync(CancellationToken.None);
        var serverRunTask = server.RunAsync(CancellationToken.None);

        var data = new byte[DataSize];
        Random.Shared.NextBytes(data);
        var frame = new Frame(CommandType.Data, 1, data);

        await client.SendFrameAsync(frame, CancellationToken.None);

        await client.DisposeAsync();
        await server.DisposeAsync();
    }

    [Benchmark(Description = "QUIC 数据传输")]
    public async Task QuicDataTransferBenchmark()
    {
        if (!_quicSupported)
        {
            throw new PlatformNotSupportedException("QUIC is not supported");
        }

        var tcs = new TaskCompletionSource<QuicTransport>(TaskCreationOptions.RunContinuationsAsynchronously);
        _quicListener!.OnConnectionAccepted += transport =>
        {
            tcs.SetResult(transport);
            return ValueTask.CompletedTask;
        };

        var client = new QuicTransport(_quicEndPoint.Address.ToString(), _quicEndPoint.Port, "tunnelsharp", tlsInsecure: true);
        await client.ConnectAsync(CancellationToken.None);
        var server = await tcs.Task;

        var clientRunTask = client.RunAsync(CancellationToken.None);
        var serverRunTask = server.RunAsync(CancellationToken.None);

        var data = new byte[DataSize];
        Random.Shared.NextBytes(data);
        var frame = new Frame(CommandType.Data, 1, data);

        await client.SendFrameAsync(frame, CancellationToken.None);

        await client.DisposeAsync();
        await server.DisposeAsync();
    }
}

[SimpleJob(RuntimeMoniker.Net90)]
[MemoryDiagnoser]
public class TransportSelectorBenchmark
{
    private TcpTransportListener? _tcpListener;
    private IPEndPoint _tcpEndPoint = null!;
    private TransportSelector? _selector;

    [GlobalSetup]
    public void Setup()
    {
        _tcpEndPoint = new IPEndPoint(IPAddress.Loopback, 0);
        _tcpListener = new TcpTransportListener(_tcpEndPoint);
        _ = _tcpListener.AcceptLoopAsync(CancellationToken.None);
        _tcpEndPoint = _tcpListener.LocalEndPoint;

        _selector = new TransportSelector(priority: new[] { TransportType.Tcp });
    }

    [GlobalCleanup]
    public async Task Cleanup()
    {
        if (_tcpListener != null)
            await _tcpListener.DisposeAsync();
        if (_selector != null)
            await _selector.DisposeAsync();
    }

    [Benchmark(Description = "TransportSelector 选择传输")]
    public async Task SelectTransport()
    {
        var transport = await _selector!.ConnectAsync(
            _tcpEndPoint.Address.ToString(),
            _tcpEndPoint.Port,
            CancellationToken.None,
            preferQuic: false);

        await transport.DisposeAsync();
    }
}
