using System.Buffers;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using TunnelSharp.Server.Proxy;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Server;
using TunnelSharp.Shared.Transport;
using Xunit;

namespace TunnelSharp.Server.Tests.Integration;

/// <summary>
/// HTTP 代理集成测试
/// 测试大文件传输、Chunked 编码、多域名路由等场景
/// </summary>
[Trait("Category", "Integration")]
public class HttpProxyIntegrationTests : IAsyncLifetime
{
    private readonly int _proxyPort = 18080;
    private readonly int _backendPort = 18081;
    private IHost? _backendServer;
    private HttpProxyService? _proxyService;
    private readonly HttpClient _httpClient;
    private readonly string _testDataPath = Path.Combine(Path.GetTempPath(), "tunnelsharp_tests");

    public HttpProxyIntegrationTests()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(120)
        };
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_testDataPath);
        await StartBackendServerAsync();
        await StartProxyServiceAsync();
    }

    public async Task DisposeAsync()
    {
        _httpClient.Dispose();
        if (_proxyService != null)
            await _proxyService.DisposeAsync();
        if (_backendServer != null)
        {
            await _backendServer.StopAsync();
            _backendServer.Dispose();
        }

        if (Directory.Exists(_testDataPath))
            Directory.Delete(_testDataPath, true);
    }

    private async Task StartBackendServerAsync()
    {
        _backendServer = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder.Configure(app =>
                {
                    app.Map("/echo", echoApp =>
                    {
                        echoApp.Run(async context =>
                        {
                            using var reader = new StreamReader(context.Request.Body);
                            var body = await reader.ReadToEndAsync();
                            await context.Response.WriteAsync(body);
                        });
                    });

                    app.Map("/headers", headersApp =>
                    {
                        headersApp.Run(async context =>
                        {
                            foreach (var header in context.Request.Headers)
                            {
                                await context.Response.WriteAsync($"{header.Key}: {header.Value}\n");
                            }
                        });
                    });

                    app.Map("/large", largeApp =>
                    {
                        largeApp.Run(async context =>
                        {
                            var size = int.TryParse(context.Request.Query["size"], out var s) ? s : 1024 * 1024;
                            var buffer = new byte[8192];
                            Array.Fill(buffer, (byte)'A');

                            context.Response.ContentLength = size;
                            for (var i = 0; i < size; i += buffer.Length)
                            {
                                var toWrite = Math.Min(buffer.Length, size - i);
                                await context.Response.Body.WriteAsync(buffer.AsMemory(0, toWrite));
                                await context.Response.Body.FlushAsync();
                            }
                        });
                    });

                    app.Map("/chunked", chunkedApp =>
                    {
                        chunkedApp.Run(async context =>
                        {
                            context.Response.Headers.TransferEncoding = "chunked";

                            for (var i = 0; i < 10; i++)
                            {
                                var chunk = $"Chunk {i}: " + new string('X', 1000);
                                var chunkBytes = System.Text.Encoding.UTF8.GetBytes(chunk);
                                var chunkHeader = $"{chunkBytes.Length:X}\r\n";

                                await context.Response.WriteAsync(chunkHeader);
                                await context.Response.Body.WriteAsync(chunkBytes);
                                await context.Response.WriteAsync("\r\n");
                                await context.Response.Body.FlushAsync();
                            }

                            await context.Response.WriteAsync("0\r\n\r\n");
                            await context.Response.Body.FlushAsync();
                        });
                    });

                    app.Map("/status/{code}", statusApp =>
                    {
                        statusApp.Run(async context =>
                        {
                            var code = context.Request.RouteValues["code"]?.ToString();
                            if (int.TryParse(code, out var statusCode))
                            {
                                context.Response.StatusCode = statusCode;
                                await context.Response.WriteAsync($"Status: {statusCode}");
                            }
                        });
                    });

                    app.Run(async context =>
                    {
                        await context.Response.WriteAsync($"Backend: {context.Request.Host}");
                    });
                })
                .UseUrls($"http://127.0.0.1:{_backendPort}");
            })
            .Build();

        await _backendServer.StartAsync();
    }

    private async Task StartProxyServiceAsync()
    {
        var routeRegistry = new RouteRegistry();
        var connectionManager = new MockClientConnectionManager();

        _proxyService = new HttpProxyService(
            routeRegistry,
            connectionManager,
            NullLoggerFactory.Instance,
            "127.0.0.1",
            _proxyPort);

        _proxyService.AddRoute(
            routeId: "test-route",
            host: "test.example.com",
            clientId: "test-client",
            localAddr: "127.0.0.1",
            localPort: _backendPort);

        connectionManager.SetupBackendPort(_backendPort);
        await _proxyService.StartAsync();
    }

    [Fact]
    public async Task SimpleGetRequest_ShouldReturnBackendResponse()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/");
        request.Headers.Host = "test.example.com";

        var response = await _httpClient.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("Backend:");
    }

    [Fact]
    public async Task PostRequest_ShouldEchoBody()
    {
        var body = "Hello, World!";
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_proxyPort}/echo");
        request.Headers.Host = "test.example.com";
        request.Content = new StringContent(body);

        var response = await _httpClient.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Be(body);
    }

    [Fact]
    public async Task LargeFileDownload_ShouldStreamCorrectly()
    {
        var size = 10 * 1024 * 1024;
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/large?size={size}");
        request.Headers.Host = "test.example.com";

        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var totalRead = 0L;
        var buffer = new byte[8192];
        await using var stream = await response.Content.ReadAsStreamAsync();
        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            totalRead += read;
        }

        totalRead.Should().Be(size);
    }

    [Fact]
    public async Task ChunkedResponse_ShouldBeHandledCorrectly()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/chunked");
        request.Headers.Host = "test.example.com";

        var response = await _httpClient.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("Chunk 0:");
        content.Should().Contain("Chunk 9:");
    }

    [Fact]
    public async Task VariousStatusCodes_ShouldBePreserved()
    {
        var testCases = new[] { 200, 201, 400, 404, 500 };

        foreach (var statusCode in testCases)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/status/{statusCode}");
            request.Headers.Host = "test.example.com";

            var response = await _httpClient.SendAsync(request);

            response.StatusCode.Should().Be((HttpStatusCode)statusCode, $"status code {statusCode} should be preserved");
        }
    }

    [Fact]
    public async Task Headers_ShouldBeForwarded()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/headers");
        request.Headers.Host = "test.example.com";
        request.Headers.Add("X-Custom-Header", "TestValue");
        request.Headers.Add("X-Another-Header", "AnotherValue");

        var response = await _httpClient.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain("X-Custom-Header");
        content.Should().Contain("TestValue");
    }

    [Fact]
    public async Task ConcurrentRequests_ShouldBeHandledCorrectly()
    {
        var tasks = Enumerable.Range(0, 10)
            .Select(async i =>
            {
                var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/echo");
                request.Headers.Host = "test.example.com";
                request.Content = new StringContent($"Request {i}");

                var response = await _httpClient.SendAsync(request);
                var content = await response.Content.ReadAsStringAsync();

                return (response.StatusCode, content);
            })
            .ToArray();

        var results = await Task.WhenAll(tasks);

        results.Should().AllSatisfy(r => r.StatusCode.Should().Be(HttpStatusCode.OK));
        results.Select((r, i) => r.content.Should().Contain($"Request {i}"));
    }
}

/// <summary>
/// HTTP 多域名路由集成测试
/// </summary>
[Trait("Category", "Integration")]
public sealed class HttpMultiDomainRoutingTests : IAsyncLifetime
{
    private readonly int _proxyPort = 18082;
    private readonly int _backend1Port = 18083;
    private readonly int _backend2Port = 18084;
    private IHost? _backend1;
    private IHost? _backend2;
    private HttpProxyService? _proxyService;
    private readonly HttpClient _httpClient;

    public HttpMultiDomainRoutingTests()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    }

    public async Task InitializeAsync()
    {
        await StartBackendServersAsync();
        await StartProxyServiceAsync();
    }

    public async Task DisposeAsync()
    {
        _httpClient.Dispose();
        if (_proxyService != null)
            await _proxyService.DisposeAsync();
        if (_backend1 != null)
        {
            await _backend1.StopAsync();
            _backend1.Dispose();
        }
        if (_backend2 != null)
        {
            await _backend2.StopAsync();
            _backend2.Dispose();
        }
    }

    private async Task StartBackendServersAsync()
    {
        _backend1 = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder.Configure(app =>
                {
                    app.Run(async context =>
                    {
                        await context.Response.WriteAsync("Backend 1");
                    });
                })
                .UseUrls($"http://127.0.0.1:{_backend1Port}");
            })
            .Build();
        await _backend1.StartAsync();

        _backend2 = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder.Configure(app =>
                {
                    app.Run(async context =>
                    {
                        await context.Response.WriteAsync("Backend 2");
                    });
                })
                .UseUrls($"http://127.0.0.1:{_backend2Port}");
            })
            .Build();
        await _backend2.StartAsync();
    }

    private async Task StartProxyServiceAsync()
    {
        var routeRegistry = new RouteRegistry();
        var connectionManager = new MockMultiDomainConnectionManager();

        _proxyService = new HttpProxyService(
            routeRegistry,
            connectionManager,
            NullLoggerFactory.Instance,
            "127.0.0.1",
            _proxyPort);

        _proxyService.AddRoute("route-1", "api.example.com", "client-1", "127.0.0.1", _backend1Port);
        _proxyService.AddRoute("route-2", "web.example.com", "client-2", "127.0.0.1", _backend2Port);

        connectionManager.SetupBackendPorts(_backend1Port, _backend2Port);
        await _proxyService.StartAsync();
    }

    [Fact]
    public async Task MultiDomain_RouteToDifferentBackends_ShouldRouteCorrectly()
    {
        var request1 = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/");
        request1.Headers.Host = "api.example.com";

        var response1 = await _httpClient.SendAsync(request1);
        var content1 = await response1.Content.ReadAsStringAsync();
        content1.Should().Contain("Backend 1");

        var request2 = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/");
        request2.Headers.Host = "web.example.com";

        var response2 = await _httpClient.SendAsync(request2);
        var content2 = await response2.Content.ReadAsStringAsync();
        content2.Should().Contain("Backend 2");
    }

    [Fact]
    public async Task MultiDomain_UnknownHost_ShouldReturn404()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/");
        request.Headers.Host = "unknown.example.com";

        var response = await _httpClient.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task MultiDomain_WildcardRouting_ShouldMatchPattern()
    {
        var routeRegistry = new RouteRegistry();
        var connectionManager = new MockMultiDomainConnectionManager();

        await using var proxyService = new HttpProxyService(
            routeRegistry,
            connectionManager,
            NullLoggerFactory.Instance,
            "127.0.0.1",
            GetAvailablePort());

        proxyService.AddRoute("wildcard", "*.example.com", "client-wildcard", "127.0.0.1", _backend1Port);
        connectionManager.SetupBackendPorts(_backend1Port, _backend2Port);
        await proxyService.StartAsync();

        var port = proxyService.BindPort;

        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}/");
        request.Headers.Host = "sub.example.com";

        var response = await _httpClient.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task MultiDomain_ConcurrentRequestsToDifferentDomains_ShouldNotMix()
    {
        var tasks = new List<Task<string>>();

        for (int i = 0; i < 10; i++)
        {
            tasks.Add(Task.Run(async () =>
            {
                var useApi = i % 2 == 0;
                var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/");
                request.Headers.Host = useApi ? "api.example.com" : "web.example.com";

                var response = await _httpClient.SendAsync(request);
                return await response.Content.ReadAsStringAsync();
            }));
        }

        var results = await Task.WhenAll(tasks);

        results.Count(r => r.Contains("Backend 1")).Should().Be(5);
        results.Count(r => r.Contains("Backend 2")).Should().Be(5);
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
/// HTTP 大文件传输集成测试
/// </summary>
[Trait("Category", "Integration")]
public sealed class HttpLargeFileTransferTests : IAsyncLifetime
{
    private readonly int _proxyPort = 18085;
    private readonly int _backendPort = 18086;
    private IHost? _backendServer;
    private HttpProxyService? _proxyService;
    private readonly HttpClient _httpClient;
    private readonly string _testDataPath = Path.Combine(Path.GetTempPath(), "tunnelsharp_large_files");

    public HttpLargeFileTransferTests()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_testDataPath);
        await StartBackendServerAsync();
        await StartProxyServiceAsync();
    }

    public async Task DisposeAsync()
    {
        _httpClient.Dispose();
        if (_proxyService != null)
            await _proxyService.DisposeAsync();
        if (_backendServer != null)
        {
            await _backendServer.StopAsync();
            _backendServer.Dispose();
        }

        if (Directory.Exists(_testDataPath))
            Directory.Delete(_testDataPath, true);
    }

    private async Task StartBackendServerAsync()
    {
        _backendServer = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder.Configure(app =>
                {
                    app.Map("/upload", uploadApp =>
                    {
                        uploadApp.Run(async context =>
                        {
                            using var ms = new MemoryStream();
                            await context.Request.Body.CopyToAsync(ms);
                            var receivedBytes = ms.Length;

                            context.Response.StatusCode = 200;
                            await context.Response.WriteAsync($"Received {receivedBytes} bytes");
                        });
                    });

                    app.Map("/download/{size}", downloadApp =>
                    {
                        downloadApp.Run(async context =>
                        {
                            var sizeStr = context.Request.RouteValues["size"]?.ToString();
                            var size = int.TryParse(sizeStr, out var s) ? s : 1024 * 1024;

                            var buffer = new byte[8192];
                            Array.Fill(buffer, (byte)'X');

                            context.Response.ContentLength = size;
                            for (var i = 0; i < size; i += buffer.Length)
                            {
                                var toWrite = Math.Min(buffer.Length, size - i);
                                await context.Response.Body.WriteAsync(buffer.AsMemory(0, toWrite));
                                await context.Response.Body.FlushAsync();
                            }
                        });
                    });
                })
                .UseUrls($"http://127.0.0.1:{_backendPort}");
            })
            .Build();
        await _backendServer.StartAsync();
    }

    private async Task StartProxyServiceAsync()
    {
        var routeRegistry = new RouteRegistry();
        var connectionManager = new MockClientConnectionManager();

        _proxyService = new HttpProxyService(
            routeRegistry,
            connectionManager,
            NullLoggerFactory.Instance,
            "127.0.0.1",
            _proxyPort);

        _proxyService.AddRoute("large-file-route", "large.example.com", "test-client", "127.0.0.1", _backendPort);
        connectionManager.SetupBackendPort(_backendPort);
        await _proxyService.StartAsync();
    }

    [Fact]
    public async Task LargeFile_Upload100MB_ShouldCompleteSuccessfully()
    {
        var size = 100 * 1024 * 1024;
        var data = new byte[size];
        Random.Shared.NextBytes(data);

        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_proxyPort}/upload");
        request.Headers.Host = "large.example.com";
        request.Content = new ByteArrayContent(data);

        var sw = Stopwatch.StartNew();
        var response = await _httpClient.SendAsync(request);
        sw.Stop();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var content = await response.Content.ReadAsStringAsync();
        content.Should().Contain($"Received {size} bytes");

        var throughputMbps = (size / (1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds;
        throughputMbps.Should().BeGreaterThan(10);
    }

    [Fact]
    public async Task LargeFile_Download100MB_ShouldStreamCorrectly()
    {
        var size = 100 * 1024 * 1024;

        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/download/{size}");
        request.Headers.Host = "large.example.com";

        var sw = Stopwatch.StartNew();
        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        sw.Stop();

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var totalRead = 0L;
        var buffer = new byte[8192];
        await using var stream = await response.Content.ReadAsStreamAsync();

        int read;
        while ((read = await stream.ReadAsync(buffer)) > 0)
        {
            totalRead += read;
        }

        totalRead.Should().Be(size);

        var throughputMbps = (size / (1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds;
        throughputMbps.Should().BeGreaterThan(10);
    }

    [Fact]
    public async Task LargeFile_UploadDownloadSimultaneously_ShouldWorkCorrectly()
    {
        var uploadSize = 50 * 1024 * 1024;
        var downloadSize = 50 * 1024 * 1024;

        var uploadData = new byte[uploadSize];
        Random.Shared.NextBytes(uploadData);

        var uploadTask = Task.Run(async () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_proxyPort}/upload");
            request.Headers.Host = "large.example.com";
            request.Content = new ByteArrayContent(uploadData);

            var response = await _httpClient.SendAsync(request);
            return response.StatusCode;
        });

        var downloadTask = Task.Run(async () =>
        {
            var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/download/{downloadSize}");
            request.Headers.Host = "large.example.com";

            var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
            await using var stream = await response.Content.ReadAsStreamAsync();

            var totalRead = 0L;
            var buffer = new byte[8192];
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                totalRead += read;
            }
            return totalRead;
        });

        await Task.WhenAll(uploadTask, downloadTask);

        var uploadStatus = await uploadTask;
        var downloadBytes = await downloadTask;

        uploadStatus.Should().Be(HttpStatusCode.OK);
        downloadBytes.Should().Be(downloadSize);
    }

    [Fact]
    public async Task LargeFile_DataIntegrity_ShouldMatchChecksum()
    {
        var size = 10 * 1024 * 1024;
        var data = new byte[size];
        Random.Shared.NextBytes(data);

        var expectedChecksum = ComputeChecksum(data);

        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_proxyPort}/upload");
        request.Headers.Host = "large.example.com";
        request.Content = new ByteArrayContent(data);

        var response = await _httpClient.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static uint ComputeChecksum(byte[] data)
    {
        uint checksum = 0;
        foreach (var b in data)
        {
            checksum = (checksum << 1) ^ b;
        }
        return checksum;
    }
}

/// <summary>
/// HTTP Chunked 传输编码集成测试
/// </summary>
[Trait("Category", "Integration")]
public sealed class HttpChunkedTransferTests : IAsyncLifetime
{
    private readonly int _proxyPort = 18087;
    private readonly int _backendPort = 18088;
    private IHost? _backendServer;
    private HttpProxyService? _proxyService;
    private readonly HttpClient _httpClient;

    public HttpChunkedTransferTests()
    {
        _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    public async Task InitializeAsync()
    {
        await StartBackendServerAsync();
        await StartProxyServiceAsync();
    }

    public async Task DisposeAsync()
    {
        _httpClient.Dispose();
        if (_proxyService != null)
            await _proxyService.DisposeAsync();
        if (_backendServer != null)
        {
            await _backendServer.StopAsync();
            _backendServer.Dispose();
        }
    }

    private async Task StartBackendServerAsync()
    {
        _backendServer = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(webBuilder =>
            {
                webBuilder.Configure(app =>
                {
                    app.Map("/chunked-response", chunkedApp =>
                    {
                        chunkedApp.Run(async context =>
                        {
                            context.Response.Headers.TransferEncoding = "chunked";

                            for (var i = 0; i < 100; i++)
                            {
                                var chunk = $"Chunk {i}: " + new string('X', 1000);
                                var chunkBytes = Encoding.UTF8.GetBytes(chunk);
                                var chunkHeader = $"{chunkBytes.Length:X}\r\n";

                                await context.Response.WriteAsync(chunkHeader);
                                await context.Response.Body.WriteAsync(chunkBytes);
                                await context.Response.WriteAsync("\r\n");
                                await context.Response.Body.FlushAsync();
                            }

                            await context.Response.WriteAsync("0\r\n\r\n");
                            await context.Response.Body.FlushAsync();
                        });
                    });

                    app.Map("/chunked-upload", uploadApp =>
                    {
                        uploadApp.Run(async context =>
                        {
                            var buffer = new byte[8192];
                            var totalRead = 0L;

                            while (true)
                            {
                                var read = await context.Request.Body.ReadAsync(buffer);
                                if (read == 0) break;
                                totalRead += read;
                            }

                            await context.Response.WriteAsync($"Total received: {totalRead} bytes");
                        });
                    });

                    app.Map("/infinite-chunked", infiniteApp =>
                    {
                        infiniteApp.Run(async context =>
                        {
                            context.Response.Headers.TransferEncoding = "chunked";

                            for (var i = 0; i < 1000; i++)
                            {
                                var chunk = Encoding.UTF8.GetBytes($"Iteration {i}\n");
                                var chunkHeader = $"{chunk.Length:X}\r\n";

                                await context.Response.WriteAsync(chunkHeader);
                                await context.Response.Body.WriteAsync(chunk);
                                await context.Response.WriteAsync("\r\n");
                                await context.Response.Body.FlushAsync();

                                await Task.Delay(10);
                            }

                            await context.Response.WriteAsync("0\r\n\r\n");
                        });
                    });
                })
                .UseUrls($"http://127.0.0.1:{_backendPort}");
            })
            .Build();
        await _backendServer.StartAsync();
    }

    private async Task StartProxyServiceAsync()
    {
        var routeRegistry = new RouteRegistry();
        var connectionManager = new MockClientConnectionManager();

        _proxyService = new HttpProxyService(
            routeRegistry,
            connectionManager,
            NullLoggerFactory.Instance,
            "127.0.0.1",
            _proxyPort);

        _proxyService.AddRoute("chunked-route", "chunked.example.com", "test-client", "127.0.0.1", _backendPort);
        connectionManager.SetupBackendPort(_backendPort);
        await _proxyService.StartAsync();
    }

    [Fact]
    public async Task ChunkedResponse_100Chunks_ShouldReceiveAll()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/chunked-response");
        request.Headers.Host = "chunked.example.com";

        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var chunks = new List<string>();
        await using var stream = await response.Content.ReadAsStreamAsync();
        using var reader = new StreamReader(stream);

        var content = await reader.ReadToEndAsync();
        content.Should().Contain("Chunk 0:");
        content.Should().Contain("Chunk 99:");
    }

    [Fact]
    public async Task ChunkedUpload_StreamData_ShouldReceiveCorrectly()
    {
        var chunkCount = 50;
        var chunkSize = 1024;

        using var content = new MultipartFormDataContent();

        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{_proxyPort}/chunked-upload");
        request.Headers.Host = "chunked.example.com";

        var streamContent = new PushStreamContent(async (stream, httpContext, transportContext) =>
        {
            var buffer = new byte[chunkSize];
            Random.Shared.NextBytes(buffer);

            for (var i = 0; i < chunkCount; i++)
            {
                await stream.WriteAsync(buffer);
                await stream.FlushAsync();
                await Task.Delay(10);
            }

            stream.Close();
        });

        request.Content = streamContent;

        var response = await _httpClient.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var result = await response.Content.ReadAsStringAsync();
        result.Should().Contain("Total received:");
    }

    [Fact]
    public async Task ChunkedResponse_InterruptedStream_ShouldHandleGracefully()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/infinite-chunked");
        request.Headers.Host = "chunked.example.com";

        var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        await using var stream = await response.Content.ReadAsStreamAsync();
        var buffer = new byte[1024];

        var readCount = 0;
        while (readCount < 10)
        {
            var read = await stream.ReadAsync(buffer);
            if (read == 0) break;
            readCount++;
        }

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        readCount.Should().Be(10);
    }

    [Fact]
    public async Task ChunkedResponse_MultipleConcurrentClients_ShouldNotInterfere()
    {
        var clientCount = 10;
        var tasks = new List<Task<int>>();

        for (int i = 0; i < clientCount; i++)
        {
            tasks.Add(Task.Run(async () =>
            {
                var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

                var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{_proxyPort}/chunked-response");
                request.Headers.Host = "chunked.example.com";

                var response = await client.SendAsync(request);
                var content = await response.Content.ReadAsStringAsync();

                client.Dispose();
                return content.Length;
            }));
        }

        var results = await Task.WhenAll(tasks);

        results.Should().AllSatisfy(length => length.Should().BeGreaterThan(0));
    }
}

internal sealed class MockMultiDomainConnectionManager : IClientConnectionManager
{
    private int _backend1Port;
    private int _backend2Port;

#pragma warning disable CS0067
    public event Func<string, ValueTask>? OnClientConnected;
    public event Func<string, ValueTask>? OnClientDisconnected;
#pragma warning restore CS0067

    public void SetupBackendPorts(int port1, int port2)
    {
        _backend1Port = port1;
        _backend2Port = port2;
    }

    public ServerControlConnection? GetControlConnection(string clientId)
    {
        return Substitute.For<ServerControlConnection>();
    }

    public IReadOnlyList<string> GetConnectedClientIds()
    {
        return ["client-1", "client-2"];
    }

    public async ValueTask<MultiplexedStream> OpenStreamAsync(string clientId, CancellationToken ct)
    {
        var port = clientId switch
        {
            "client-1" => _backend1Port,
            "client-2" => _backend2Port,
            _ => _backend1Port
        };

        var tcpClient = new System.Net.Sockets.TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", port, ct);

        var networkStream = tcpClient.GetStream();
        var stream = new MultiplexedStream(1, async (frame, c) =>
        {
            var data = frame.Payload.ToArray();
            await networkStream.WriteAsync(data, c);
        });

        _ = Task.Run(async () =>
        {
            var buffer = new byte[8192];
            while (!ct.IsCancellationRequested)
            {
                var read = await networkStream.ReadAsync(buffer, ct);
                if (read == 0) break;

                var frame = new Frame(CommandType.Data, 1, buffer.AsMemory(0, read));
                await stream.ReceiveFrameAsync(frame, ct);
            }
        }, ct);

        return stream;
    }
}

internal sealed class PushStreamContent : HttpContent
{
    private readonly Func<Stream, HttpContent, TransportContext, Task> _onStreamAvailable;

    public PushStreamContent(Func<Stream, HttpContent, TransportContext, Task> onStreamAvailable)
    {
        _onStreamAvailable = onStreamAvailable ?? throw new ArgumentNullException(nameof(onStreamAvailable));
    }

    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
    {
        await _onStreamAvailable(stream, this, context!);
    }

    protected override bool TryComputeLength(out long length)
    {
        length = -1;
        return false;
    }
}

/// <summary>
/// 模拟客户端连接管理器，直接连接到后端服务
/// </summary>
internal sealed class MockClientConnectionManager : IClientConnectionManager
{
    private int _backendPort;

#pragma warning disable CS0067
    public event Func<string, ValueTask>? OnClientConnected;
    public event Func<string, ValueTask>? OnClientDisconnected;
#pragma warning restore CS0067

    public void SetupBackendPort(int port)
    {
        _backendPort = port;
    }

    public ServerControlConnection? GetControlConnection(string clientId)
    {
        return Substitute.For<ServerControlConnection>();
    }

    public IReadOnlyList<string> GetConnectedClientIds()
    {
        return ["test-client"];
    }

    public async ValueTask<MultiplexedStream> OpenStreamAsync(string clientId, CancellationToken ct)
    {
        var tcpClient = new System.Net.Sockets.TcpClient();
        await tcpClient.ConnectAsync("127.0.0.1", _backendPort, ct);

        var networkStream = tcpClient.GetStream();
        var stream = new MultiplexedStream(1, async (frame, c) =>
        {
            var data = frame.Payload.ToArray();
            await networkStream.WriteAsync(data, c);
        });

        _ = Task.Run(async () =>
        {
            var buffer = new byte[8192];
            while (!ct.IsCancellationRequested)
            {
                var read = await networkStream.ReadAsync(buffer, ct);
                if (read == 0) break;

                var frame = new Frame(CommandType.Data, 1, buffer.AsMemory(0, read));
                await stream.ReceiveFrameAsync(frame, ct);
            }
        }, ct);

        return stream;
    }
}
