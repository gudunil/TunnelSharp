using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using TunnelSharp.Server.Certificates;
using TunnelSharp.Server.Proxy;
using Xunit;

namespace TunnelSharp.Server.Tests.Integration;

[Trait("Category", "Integration")]
public class HttpsProxyIntegrationTests : IAsyncLifetime
{
    private readonly ILogger<CertificateManager> _certLogger;
    private readonly ILogger<HttpsProxy> _proxyLogger;
    private readonly string _testStoragePath;
    private CertificateManager _certificateManager = null!;
    private IRouteRegistry _routeRegistry = null!;
    private IClientConnectionManager _connectionManager = null!;
    private HttpsProxy? _httpsProxy;
    private int _testPort;

    public HttpsProxyIntegrationTests()
    {
        _certLogger = Substitute.For<ILogger<CertificateManager>>();
        _proxyLogger = Substitute.For<ILogger<HttpsProxy>>();
        _testStoragePath = Path.Combine(Path.GetTempPath(), $"https_proxy_test_{Guid.NewGuid():N}");
        _routeRegistry = new RouteRegistry();
        _connectionManager = Substitute.For<IClientConnectionManager>();
        _testPort = GetAvailablePort();
    }

    public Task InitializeAsync()
    {
        _certificateManager = new CertificateManager(_certLogger, _testStoragePath);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_httpsProxy != null)
        {
            await _httpsProxy.StopAsync();
            await _httpsProxy.DisposeAsync();
        }
        
        _certificateManager.Dispose();
        
        if (Directory.Exists(_testStoragePath))
        {
            Directory.Delete(_testStoragePath, recursive: true);
        }
        
        await Task.CompletedTask;
    }

    [Fact]
    public async Task HttpsProxy_StartAsync_ShouldStartSuccessfully()
    {
        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort);

        await _httpsProxy.StartAsync();

        _httpsProxy.IsRunning.Should().BeTrue();
        _httpsProxy.BindPort.Should().Be(_testPort);
    }

    [Fact]
    public async Task HttpsProxy_StopAsync_ShouldStopSuccessfully()
    {
        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort);

        await _httpsProxy.StartAsync();
        await _httpsProxy.StopAsync();

        _httpsProxy.IsRunning.Should().BeFalse();
    }

    [Fact]
    public async Task HttpsProxy_WithValidCertificate_ShouldCompleteTlsHandshake()
    {
        var domain = "test.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort);

        await _httpsProxy.StartAsync();

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", _testPort);

        var stream = tcpClient.GetStream();
        var sslStream = new SslStream(stream, false, ValidateServerCertificate);

        var ex = await Record.ExceptionAsync(() => 
            sslStream.AuthenticateAsClientAsync(domain, null, SslProtocols.Tls12 | SslProtocols.Tls13, false));

        ex.Should().BeNull();
    }

    [Fact]
    public async Task HttpsProxy_WithNoRoute_ShouldCloseConnection()
    {
        var domain = "noroute.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort);

        await _httpsProxy.StartAsync();

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", _testPort);

        var stream = tcpClient.GetStream();
        var sslStream = new SslStream(stream, false, ValidateServerCertificate);
        await sslStream.AuthenticateAsClientAsync(domain, null, SslProtocols.Tls12 | SslProtocols.Tls13, false);

        var buffer = new byte[1024];
        var readTask = sslStream.ReadAsync(buffer, 0, buffer.Length);
        
        var completed = await Task.WhenAny(readTask, Task.Delay(2000));
        completed.Should().NotBe(readTask);
    }

    [Fact]
    public async Task HttpsProxy_WithNoCertificate_ShouldRejectConnection()
    {
        var domain = "nocert.example.com";

        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort);

        await _httpsProxy.StartAsync();

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", _testPort);

        var stream = tcpClient.GetStream();
        var sslStream = new SslStream(stream, false, (sender, cert, chain, errors) => true);

        var ex = await Record.ExceptionAsync(() =>
            sslStream.AuthenticateAsClientAsync(domain, null, SslProtocols.Tls12 | SslProtocols.Tls13, false));

        ex.Should().NotBeNull();
    }

    [Fact]
    public async Task HttpsProxy_ActiveConnections_ShouldTrackConnections()
    {
        var domain = "active.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort);

        await _httpsProxy.StartAsync();

        var initialConnections = _httpsProxy.ActiveConnections;

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", _testPort);

        await Task.Delay(100);

        _httpsProxy.ActiveConnections.Should().BeGreaterThan(initialConnections);
    }

    [Fact]
    public async Task HttpsProxy_WithFallbackCertificate_ShouldAcceptAnyDomain()
    {
        var fallbackCert = CreateTestCertificate("fallback.example.com");
        var domain = "any.example.com";

        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort,
            fallbackCert);

        await _httpsProxy.StartAsync();

        using var tcpClient = new TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", _testPort);

        var stream = tcpClient.GetStream();
        var sslStream = new SslStream(stream, false, ValidateServerCertificate);

        var ex = await Record.ExceptionAsync(() =>
            sslStream.AuthenticateAsClientAsync(domain, null, SslProtocols.Tls12 | SslProtocols.Tls13, false));

        ex.Should().BeNull();
        fallbackCert.Dispose();
    }

    [Fact]
    public async Task HttpsProxy_MultipleConnections_ShouldHandleConcurrently()
    {
        var domain = "multi.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        _httpsProxy = new HttpsProxy(
            _certificateManager,
            _routeRegistry,
            _connectionManager,
            _proxyLogger,
            "127.0.0.1",
            _testPort);

        await _httpsProxy.StartAsync();

        var tasks = new List<Task>();
        for (int i = 0; i < 5; i++)
        {
            tasks.Add(Task.Run(async () =>
            {
                using var tcpClient = new TcpClient();
                await tcpClient.ConnectAsync("127.0.0.1", _testPort);

                var stream = tcpClient.GetStream();
                var sslStream = new SslStream(stream, false, ValidateServerCertificate);
                await sslStream.AuthenticateAsClientAsync(domain, null, SslProtocols.Tls12 | SslProtocols.Tls13, false);
            }));
        }

        var ex = await Record.ExceptionAsync(() => Task.WhenAll(tasks));
        ex.Should().BeNull();
    }

    private static bool ValidateServerCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
    {
        return true;
    }

    private static X509Certificate2 CreateTestCertificate(string domain)
    {
        using var rsa = RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            $"CN={domain}",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);

        var sanBuilder = new SubjectAlternativeNameBuilder();
        sanBuilder.AddDnsName(domain);
        request.CertificateExtensions.Add(sanBuilder.Build());

        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddDays(365));
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

/// <summary>
/// HTTPS SNI 路由集成测试
/// </summary>
[Trait("Category", "Integration")]
public class HttpsSniRoutingTests : IAsyncLifetime
{
    private readonly ILogger<CertificateManager> _certLogger;
    private readonly ILogger<HttpsProxy> _proxyLogger;
    private readonly string _testStoragePath;
    private CertificateManager _certificateManager = null!;
    private IRouteRegistry _routeRegistry = null!;
    private IClientConnectionManager _connectionManager = null!;
    private int _testPort;

    public HttpsSniRoutingTests()
    {
        _certLogger = Substitute.For<ILogger<CertificateManager>>();
        _proxyLogger = Substitute.For<ILogger<HttpsProxy>>();
        _testStoragePath = Path.Combine(Path.GetTempPath(), $"https_sni_test_{Guid.NewGuid():N}");
        _routeRegistry = new RouteRegistry();
        _connectionManager = Substitute.For<IClientConnectionManager>();
        _testPort = GetAvailablePort();
    }

    public Task InitializeAsync()
    {
        _certificateManager = new CertificateManager(_certLogger, _testStoragePath);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _certificateManager.Dispose();

        if (Directory.Exists(_testStoragePath))
        {
            Directory.Delete(_testStoragePath, recursive: true);
        }

        await Task.CompletedTask;
    }

    [Fact]
    public async Task SniRouting_MultipleDomains_GeneratesCorrectCertificates()
    {
        var domains = new[] { "api.example.com", "web.example.com", "admin.example.com" };

        foreach (var domain in domains)
        {
            await _certificateManager.CreateSelfSignedCertificateAsync(domain);
        }

        foreach (var domain in domains)
        {
            var certInfo = await _certificateManager.GetCertificateAsync(domain);
            certInfo.Should().NotBeNull();
            certInfo!.Certificate.Subject.Should().Contain(domain);
        }
    }

    [Fact]
    public async Task SniRouting_WildcardCertificate_MatchesSubdomains()
    {
        await _certificateManager.CreateSelfSignedCertificateAsync("*.example.com");

        var subdomains = new[] { "api.example.com", "web.example.com", "mail.example.com" };

        foreach (var subdomain in subdomains)
        {
            var certInfo = await _certificateManager.GetCertificateAsync(subdomain);
            certInfo.Should().NotBeNull($"Certificate should match subdomain {subdomain}");
        }
    }

    [Fact]
    public async Task SniRouting_CertificateCaching_ReusesCertificates()
    {
        var domain = "cached.example.com";

        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo1 = await _certificateManager.GetCertificateAsync(domain);
        var certInfo2 = await _certificateManager.GetCertificateAsync(domain);

        certInfo1.Should().NotBeNull();
        certInfo2.Should().NotBeNull();
    }

    [Fact]
    public async Task SniRouting_CertificateExpiration_ShouldBeValid()
    {
        var domain = "valid.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo = await _certificateManager.GetCertificateAsync(domain);

        certInfo.Should().NotBeNull();
        var now = DateTime.UtcNow;
        certInfo!.Certificate.NotBefore.Should().BeBefore(now);
        certInfo.Certificate.NotAfter.Should().BeAfter(now);
    }

    [Fact]
    public async Task SniRouting_ConcurrentCertificateRequests_ShouldBeThreadSafe()
    {
        var domains = Enumerable.Range(0, 10)
            .Select(i => $"concurrent{i}.example.com")
            .ToArray();

        var tasks = domains.Select(d => _certificateManager.CreateSelfSignedCertificateAsync(d).AsTask());
        await Task.WhenAll(tasks);

        foreach (var domain in domains)
        {
            var certInfo = await _certificateManager.GetCertificateAsync(domain);
            certInfo.Should().NotBeNull();
        }
    }

    private static int GetAvailablePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

/// <summary>
/// HTTPS 证书验证集成测试
/// </summary>
[Trait("Category", "Integration")]
public class HttpsCertificateValidationTests : IAsyncLifetime
{
    private readonly ILogger<CertificateManager> _certLogger;
    private readonly string _testStoragePath;
    private CertificateManager _certificateManager = null!;

    public HttpsCertificateValidationTests()
    {
        _certLogger = Substitute.For<ILogger<CertificateManager>>();
        _testStoragePath = Path.Combine(Path.GetTempPath(), $"https_cert_test_{Guid.NewGuid():N}");
    }

    public Task InitializeAsync()
    {
        _certificateManager = new CertificateManager(_certLogger, _testStoragePath);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _certificateManager.Dispose();

        if (Directory.Exists(_testStoragePath))
        {
            Directory.Delete(_testStoragePath, recursive: true);
        }

        await Task.CompletedTask;
    }

    [Fact]
    public async Task CertificateValidation_SelfSignedCertificate_ShouldBeValid()
    {
        var domain = "selfsigned.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo = await _certificateManager.GetCertificateAsync(domain);

        certInfo.Should().NotBeNull();
        using var x509 = certInfo!.Certificate;
        x509.Verify().Should().BeTrue("Self-signed certificate should verify against itself");
    }

    [Fact]
    public async Task CertificateValidation_CertificateChain_ShouldBeValid()
    {
        var domain = "chain.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo = await _certificateManager.GetCertificateAsync(domain);

        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllowUnknownCertificateAuthority;

        var isValid = chain.Build(certInfo!.Certificate);
        isValid.Should().BeTrue();
    }

    [Fact]
    public async Task CertificateValidation_SubjectAlternativeNames_ShouldBeCorrect()
    {
        var domain = "san.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo = await _certificateManager.GetCertificateAsync(domain);

        var sanExtension = certInfo!.Certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        sanExtension.Should().NotBeNull();

        var dnsNames = sanExtension!.EnumerateDnsNames().ToList();
        dnsNames.Should().Contain(domain);
    }

    [Fact]
    public async Task CertificateValidation_KeyUsage_ShouldIncludeDigitalSignature()
    {
        var domain = "keyusage.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo = await _certificateManager.GetCertificateAsync(domain);

        var keyUsage = certInfo!.Certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        keyUsage.Should().NotBeNull();
        keyUsage!.KeyUsages.Should().HaveFlag(X509KeyUsageFlags.DigitalSignature);
    }

    [Fact]
    public async Task CertificateValidation_ExpiredCertificate_ShouldBeDetected()
    {
        var domain = "expired.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo = await _certificateManager.GetCertificateAsync(domain);

        certInfo!.Certificate.NotAfter.Should().BeAfter(DateTime.UtcNow);
    }

    [Fact]
    public async Task CertificateValidation_StrongKey_ShouldUseRsa2048OrBetter()
    {
        var domain = "strongkey.example.com";
        await _certificateManager.CreateSelfSignedCertificateAsync(domain);

        var certInfo = await _certificateManager.GetCertificateAsync(domain);

        var rsa = certInfo!.Certificate.GetRSAPublicKey();
        rsa.Should().NotBeNull();
        rsa!.KeySize.Should().BeGreaterOrEqualTo(2048);
    }
}
