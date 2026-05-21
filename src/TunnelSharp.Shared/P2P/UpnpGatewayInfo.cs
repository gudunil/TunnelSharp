using System.Net;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// UPnP IGD 网关信息，包含网关 URL、外部 IP 和设备名称
/// </summary>
public sealed class UpnpGatewayInfo
{
    /// <summary>网关控制 URL，用于 SOAP 请求</summary>
    public Uri GatewayUrl { get; }

    /// <summary>网关外部 IP 地址</summary>
    public IPAddress? ExternalIp { get; }

    /// <summary>网关设备友好名称</summary>
    public string FriendlyName { get; }

    /// <summary>
    /// 创建 UPnP 网关信息
    /// </summary>
    /// <param name="gatewayUrl">网关控制 URL</param>
    /// <param name="externalIp">网关外部 IP 地址</param>
    /// <param name="friendlyName">网关设备友好名称</param>
    /// <exception cref="ArgumentNullException">gatewayUrl 或 friendlyName 为 null 时抛出</exception>
    public UpnpGatewayInfo(Uri gatewayUrl, IPAddress? externalIp, string friendlyName)
    {
        GatewayUrl = gatewayUrl ?? throw new ArgumentNullException(nameof(gatewayUrl));
        ExternalIp = externalIp;
        FriendlyName = friendlyName ?? throw new ArgumentNullException(nameof(friendlyName));
    }

    /// <summary>返回 UPnP 网关信息的字符串表示</summary>
    public override string ToString() =>
        $"UpnpGatewayInfo(Url={GatewayUrl}, ExternalIp={ExternalIp}, Name={FriendlyName})";
}
