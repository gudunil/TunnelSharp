using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Xml;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// UPnP IGD 客户端，通过 SSDP 发现网关设备并使用 SOAP 协议管理端口映射
/// 支持 UPnP IGDv1 和 IGDv2 设备
/// </summary>
public sealed class UpnpClient : IDisposable
{
    private readonly ILogger _logger;
    private UdpClient? _ssdpClient;
    private HttpClient? _httpClient;
    private int _disposed;

    private const int SsdpPort = 1900;
    private static readonly IPAddress SsdpMulticastAddress = IPAddress.Parse("239.255.255.250");
    private static readonly string SsdpSearchMessage =
        "M-SEARCH * HTTP/1.1\r\n" +
        "HOST: 239.255.255.250:1900\r\n" +
        "ST: urn:schemas-upnp-org:device:InternetGatewayDevice:1\r\n" +
        "MAN: \"ssdp:discover\"\r\n" +
        "MX: 3\r\n\r\n";

    /// <summary>
    /// 创建 UPnP 客户端
    /// </summary>
    /// <param name="logger">日志记录器</param>
    /// <exception cref="ArgumentNullException">logger 为 null 时抛出</exception>
    public UpnpClient(ILogger<UpnpClient> logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// 发现局域网内的 UPnP IGD 网关设备
    /// 通过 SSDP M-SEARCH 广播搜索 InternetGatewayDevice
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>网关信息，未发现设备时返回 null</returns>
    public async Task<UpnpGatewayInfo?> DiscoverGatewayAsync(CancellationToken ct)
    {
        EnsureNotDisposed();

        _ssdpClient ??= new UdpClient();
        _ssdpClient.Client.ReceiveTimeout = 5000;

        var searchBytes = Encoding.UTF8.GetBytes(SsdpSearchMessage);
        var ssdpEndpoint = new IPEndPoint(SsdpMulticastAddress, SsdpPort);

        _logger.LogDebug("Sending SSDP M-SEARCH for UPnP IGD devices");

        await _ssdpClient.SendAsync(searchBytes, searchBytes.Length, ssdpEndpoint);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(5));

        try
        {
            while (!cts.Token.IsCancellationRequested)
            {
                var result = await _ssdpClient.ReceiveAsync(cts.Token);
                var response = Encoding.UTF8.GetString(result.Buffer);

                if (!response.Contains("InternetGatewayDevice", StringComparison.OrdinalIgnoreCase))
                    continue;

                var location = ExtractHeader(response, "LOCATION");
                if (string.IsNullOrEmpty(location))
                    continue;

                _logger.LogInformation("Found UPnP IGD device at {Location}", location);

                var gatewayInfo = await GetGatewayInfoAsync(location, ct);
                if (gatewayInfo is not null)
                    return gatewayInfo;
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogDebug("SSDP discovery timed out");
        }
        catch (SocketException ex)
        {
            _logger.LogWarning(ex, "SSDP discovery socket error");
        }

        _logger.LogInformation("No UPnP IGD gateway found");
        return null;
    }

    /// <summary>
    /// 添加端口映射，将外部端口转发到内部端口
    /// </summary>
    /// <param name="internalPort">内部端口号</param>
    /// <param name="externalPort">请求的外部端口号</param>
    /// <param name="protocol">协议类型 ("TCP" 或 "UDP")</param>
    /// <param name="description">映射描述信息</param>
    /// <param name="leaseDuration">映射租期（秒），0 表示永久</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>实际映射的外部端口号，失败时返回 0</returns>
    /// <exception cref="ArgumentOutOfRangeException">端口号超出有效范围时抛出</exception>
    /// <exception cref="ArgumentException">协议类型无效时抛出</exception>
    public async Task<int> AddPortMappingAsync(
        int internalPort, int externalPort, string protocol, string description,
        int leaseDuration, CancellationToken ct)
    {
        EnsureNotDisposed();

        if (internalPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(internalPort), "Port must be between 1 and 65535");
        if (externalPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(externalPort), "Port must be between 1 and 65535");
        if (protocol is not ("TCP" or "UDP"))
            throw new ArgumentException("Protocol must be TCP or UDP", nameof(protocol));

        var gateway = await DiscoverGatewayAsync(ct);
        if (gateway is null)
        {
            _logger.LogWarning("Cannot add port mapping: no UPnP gateway found");
            return 0;
        }

        var controlUrl = await GetControlUrlAsync(gateway.GatewayUrl, "WANIPConnection", ct);
        if (controlUrl is null)
        {
            controlUrl = await GetControlUrlAsync(gateway.GatewayUrl, "WANPPPConnection", ct);
        }

        if (controlUrl is null)
        {
            _logger.LogWarning("Cannot add port mapping: no WANIPConnection or WANPPPConnection service found");
            return 0;
        }

        var localIp = GetLocalIpAddress(gateway.GatewayUrl);
        var soapBody = $"""
            <?xml version="1.0"?>
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"
                        s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
              <s:Body>
                <u:AddPortMapping xmlns:u="urn:schemas-upnp-org:service:WANIPConnection:1">
                  <NewRemoteHost></NewRemoteHost>
                  <NewExternalPort>{externalPort}</NewExternalPort>
                  <NewProtocol>{protocol}</NewProtocol>
                  <NewInternalPort>{internalPort}</NewInternalPort>
                  <NewInternalClient>{localIp}</NewInternalClient>
                  <NewEnabled>1</NewEnabled>
                  <NewPortMappingDescription>{description}</NewPortMappingDescription>
                  <NewLeaseDuration>{leaseDuration}</NewLeaseDuration>
                </u:AddPortMapping>
              </s:Body>
            </s:Envelope>
            """;

        var success = await SendSoapRequestAsync(controlUrl, "AddPortMapping",
            "urn:schemas-upnp-org:service:WANIPConnection:1", soapBody, ct);

        if (success)
        {
            _logger.LogInformation(
                "Port mapping added: External {ExternalPort} -> Internal {InternalPort} ({Protocol})",
                externalPort, internalPort, protocol);
            return externalPort;
        }

        _logger.LogWarning("Failed to add port mapping");
        return 0;
    }

    /// <summary>
    /// 删除端口映射
    /// </summary>
    /// <param name="externalPort">外部端口号</param>
    /// <param name="protocol">协议类型 ("TCP" 或 "UDP")</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>是否删除成功</returns>
    /// <exception cref="ArgumentOutOfRangeException">端口号超出有效范围时抛出</exception>
    /// <exception cref="ArgumentException">协议类型无效时抛出</exception>
    public async Task<bool> DeletePortMappingAsync(int externalPort, string protocol, CancellationToken ct)
    {
        EnsureNotDisposed();

        if (externalPort is < 1 or > 65535)
            throw new ArgumentOutOfRangeException(nameof(externalPort), "Port must be between 1 and 65535");
        if (protocol is not ("TCP" or "UDP"))
            throw new ArgumentException("Protocol must be TCP or UDP", nameof(protocol));

        var gateway = await DiscoverGatewayAsync(ct);
        if (gateway is null)
        {
            _logger.LogWarning("Cannot delete port mapping: no UPnP gateway found");
            return false;
        }

        var controlUrl = await GetControlUrlAsync(gateway.GatewayUrl, "WANIPConnection", ct);
        if (controlUrl is null)
            controlUrl = await GetControlUrlAsync(gateway.GatewayUrl, "WANPPPConnection", ct);

        if (controlUrl is null)
        {
            _logger.LogWarning("Cannot delete port mapping: no control URL found");
            return false;
        }

        var soapBody = $"""
            <?xml version="1.0"?>
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"
                        s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
              <s:Body>
                <u:DeletePortMapping xmlns:u="urn:schemas-upnp-org:service:WANIPConnection:1">
                  <NewRemoteHost></NewRemoteHost>
                  <NewExternalPort>{externalPort}</NewExternalPort>
                  <NewProtocol>{protocol}</NewProtocol>
                </u:DeletePortMapping>
              </s:Body>
            </s:Envelope>
            """;

        var success = await SendSoapRequestAsync(controlUrl, "DeletePortMapping",
            "urn:schemas-upnp-org:service:WANIPConnection:1", soapBody, ct);

        if (success)
            _logger.LogInformation("Port mapping deleted: External {ExternalPort} ({Protocol})", externalPort, protocol);

        return success;
    }

    /// <summary>
    /// 获取网关的外部 IP 地址
    /// </summary>
    /// <param name="ct">取消令牌</param>
    /// <returns>外部 IP 地址，获取失败时返回 null</returns>
    public async Task<IPAddress?> GetExternalIpAddressAsync(CancellationToken ct)
    {
        EnsureNotDisposed();

        var gateway = await DiscoverGatewayAsync(ct);
        if (gateway is null)
        {
            _logger.LogWarning("Cannot get external IP: no UPnP gateway found");
            return null;
        }

        var controlUrl = await GetControlUrlAsync(gateway.GatewayUrl, "WANIPConnection", ct);
        if (controlUrl is null)
            controlUrl = await GetControlUrlAsync(gateway.GatewayUrl, "WANPPPConnection", ct);

        if (controlUrl is null)
        {
            _logger.LogWarning("Cannot get external IP: no control URL found");
            return null;
        }

        var soapBody = """
            <?xml version="1.0"?>
            <s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/"
                        s:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/">
              <s:Body>
                <u:GetExternalIPAddress xmlns:u="urn:schemas-upnp-org:service:WANIPConnection:1">
                </u:GetExternalIPAddress>
              </s:Body>
            </s:Envelope>
            """;

        _httpClient ??= new HttpClient();
        var request = new HttpRequestMessage(HttpMethod.Post, controlUrl);
        request.Headers.Add("SOAPAction", "\"urn:schemas-upnp-org:service:WANIPConnection:1#GetExternalIPAddress\"");
        request.Content = new StringContent(soapBody, Encoding.UTF8, "text/xml");

        try
        {
            using var response = await _httpClient.SendAsync(request, ct);
            var responseBody = await response.Content.ReadAsStringAsync(ct);

            var ipStart = responseBody.IndexOf("<NewExternalIPAddress>", StringComparison.Ordinal);
            if (ipStart < 0)
                return null;

            ipStart += "<NewExternalIPAddress>".Length;
            var ipEnd = responseBody.IndexOf("</NewExternalIPAddress>", ipStart, StringComparison.Ordinal);
            if (ipEnd < 0)
                return null;

            var ipString = responseBody[ipStart..ipEnd];
            return IPAddress.TryParse(ipString, out var ip) ? ip : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to get external IP address via UPnP");
            return null;
        }
    }

    /// <summary>
    /// 构建 SSDP M-SEARCH 发现消息（用于测试）
    /// </summary>
    /// <returns>SSDP M-SEARCH 消息字节数组</returns>
    internal static byte[] BuildSsdpSearchMessage() => Encoding.UTF8.GetBytes(SsdpSearchMessage);

    /// <summary>
    /// 解析 SSDP 响应中的 LOCATION 头（用于测试）
    /// </summary>
    /// <param name="response">SSDP 响应字符串</param>
    /// <returns>LOCATION 头的值，未找到时返回 null</returns>
    internal static string? ParseSsdpLocation(string response) => ExtractHeader(response, "LOCATION");

    private async Task<UpnpGatewayInfo?> GetGatewayInfoAsync(string location, CancellationToken ct)
    {
        _httpClient ??= new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        try
        {
            var descXml = await _httpClient.GetStringAsync(location, ct);
            var doc = new XmlDocument();
            doc.LoadXml(descXml);

            var nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("ns", "urn:schemas-upnp-org:device-1-0");

            var friendlyNameNode = doc.SelectSingleNode("//ns:friendlyName", nsmgr);
            var friendlyName = friendlyNameNode?.InnerText ?? "Unknown UPnP Gateway";

            IPAddress? externalIp = null;
            var controlUrl = await GetControlUrlAsync(new Uri(location), "WANIPConnection", ct);
            if (controlUrl is not null)
            {
                externalIp = await GetExternalIpAddressAsync(ct);
            }

            return new UpnpGatewayInfo(new Uri(location), externalIp, friendlyName);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Failed to get gateway info from {Location}", location);
            return null;
        }
    }

    private async Task<Uri?> GetControlUrlAsync(Uri gatewayUrl, string serviceType, CancellationToken ct)
    {
        _httpClient ??= new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        try
        {
            var descXml = await _httpClient.GetStringAsync(gatewayUrl, ct);
            var doc = new XmlDocument();
            doc.LoadXml(descXml);

            var nsmgr = new XmlNamespaceManager(doc.NameTable);
            nsmgr.AddNamespace("ns", "urn:schemas-upnp-org:device-1-0");

            var serviceNodes = doc.SelectNodes("//ns:service", nsmgr);
            if (serviceNodes is null)
                return null;

            foreach (XmlNode serviceNode in serviceNodes)
            {
                var typeNode = serviceNode.SelectSingleNode("ns:serviceType", nsmgr);
                if (typeNode?.InnerText.Contains(serviceType, StringComparison.OrdinalIgnoreCase) == true)
                {
                    var controlNode = serviceNode.SelectSingleNode("ns:controlURL", nsmgr);
                    if (controlNode is not null)
                    {
                        var controlPath = controlNode.InnerText;
                        return new Uri(gatewayUrl, controlPath);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogDebug(ex, "Failed to find {ServiceType} control URL", serviceType);
        }

        return null;
    }

    private async Task<bool> SendSoapRequestAsync(Uri controlUrl, string action, string serviceType, string soapBody, CancellationToken ct)
    {
        _httpClient ??= new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        var request = new HttpRequestMessage(HttpMethod.Post, controlUrl);
        request.Headers.Add("SOAPAction", $"\"{serviceType}#{action}\"");
        request.Content = new StringContent(soapBody, Encoding.UTF8, "text/xml");

        try
        {
            using var response = await _httpClient.SendAsync(request, ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "SOAP request {Action} failed", action);
            return false;
        }
    }

    private static string? ExtractHeader(string response, string headerName)
    {
        var lines = response.Split(["\r\n", "\n"], StringSplitOptions.None);
        foreach (var line in lines)
        {
            var colonIndex = line.IndexOf(':');
            if (colonIndex < 0) continue;

            var name = line[..colonIndex].Trim();
            if (name.Equals(headerName, StringComparison.OrdinalIgnoreCase))
            {
                return line[(colonIndex + 1)..].Trim();
            }
        }
        return null;
    }

    private static string GetLocalIpAddress(Uri gatewayUrl)
    {
        try
        {
            var host = gatewayUrl.Host;
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(host, gatewayUrl.Port);
            var localEndPoint = (IPEndPoint?)socket.LocalEndPoint;
            return localEndPoint?.Address.ToString() ?? "0.0.0.0";
        }
        catch
        {
            return "0.0.0.0";
        }
    }

    private void EnsureNotDisposed()
    {
        if (Volatile.Read(ref _disposed) != 0)
            throw new ObjectDisposedException(nameof(UpnpClient));
    }

    /// <summary>
    /// 释放 UPnP 客户端资源
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _ssdpClient?.Dispose();
        _httpClient?.Dispose();
    }
}
