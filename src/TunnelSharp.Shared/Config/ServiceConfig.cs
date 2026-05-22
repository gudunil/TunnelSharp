using Tomlyn.Serialization;

namespace TunnelSharp.Shared.Config;

/// <summary>
/// 代理服务配置
/// </summary>
public sealed class ServiceConfig
{
    /// <summary>
    /// 服务名称，必填
    /// </summary>
    [TomlPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 服务类型，可选 tcp/udp/http/https/stcp/xtcp，默认 tcp
    /// </summary>
    [TomlPropertyName("type")]
    public string Type { get; set; } = "tcp";

    /// <summary>
    /// 服务端绑定地址，默认 "0.0.0.0"
    /// </summary>
    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "0.0.0.0";

    /// <summary>
    /// 服务端绑定端口，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 0;

    /// <summary>
    /// 本地转发地址，默认 "127.0.0.1"
    /// </summary>
    [TomlPropertyName("local_addr")]
    public string LocalAddr { get; set; } = "127.0.0.1";

    /// <summary>
    /// 本地转发端口，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("local_port")]
    public int LocalPort { get; set; } = 0;

    /// <summary>
    /// 自定义域名列表，用于 HTTP/HTTPS 类型服务
    /// </summary>
    [TomlPropertyName("custom_domains")]
    public List<string> CustomDomains { get; set; } = [];

    /// <summary>
    /// 是否自动申请 TLS 证书，默认 false
    /// </summary>
    [TomlPropertyName("auto_cert")]
    public bool AutoCert { get; set; } = false;

    /// <summary>
    /// UDP 优化策略，可选 default/native/relay，默认 default
    /// </summary>
    [TomlPropertyName("udp_optimization")]
    public string UdpOptimization { get; set; } = "default";

    /// <summary>
    /// 允许访问的用户列表，默认 ["*"] 表示所有用户
    /// </summary>
    [TomlPropertyName("allowed_users")]
    public List<string> AllowedUsers { get; set; } = ["*"];

    /// <summary>
    /// HTTP 路径前缀，用于 HTTP 类型服务
    /// </summary>
    [TomlPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    /// <summary>
    /// 关联的服务端名称，客户端配置中使用
    /// </summary>
    [TomlPropertyName("server")]
    public string Server { get; set; } = string.Empty;
}
