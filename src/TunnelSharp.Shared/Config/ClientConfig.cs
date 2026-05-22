using Tomlyn.Serialization;

namespace TunnelSharp.Shared.Config;

/// <summary>
/// 客户端配置模型
/// </summary>
public sealed class ClientConfig
{
    /// <summary>
    /// 客户端核心配置段，对应 TOML 中的 [client]
    /// </summary>
    [TomlPropertyName("client")]
    public ClientSection Client { get; set; } = new();
}

/// <summary>
/// 客户端核心配置段
/// </summary>
public sealed class ClientSection
{
    /// <summary>
    /// 日志级别，可选 trace/debug/info/warn/error，默认 info
    /// </summary>
    [TomlPropertyName("log_level")]
    public string LogLevel { get; set; } = "info";

    /// <summary>
    /// 日志文件路径
    /// </summary>
    [TomlPropertyName("log_file")]
    public string LogFile { get; set; } = "/var/log/tunnelsharp/client.log";

    /// <summary>
    /// 客户端 UI 配置
    /// </summary>
    [TomlPropertyName("ui")]
    public ClientUiConfig Ui { get; set; } = new();

    /// <summary>
    /// 连接策略配置
    /// </summary>
    [TomlPropertyName("connection_policy")]
    public ConnectionPolicy ConnectionPolicy { get; set; } = new();

    /// <summary>
    /// P2P 穿透配置
    /// </summary>
    [TomlPropertyName("p2p")]
    public P2pConfig P2p { get; set; } = new();

    /// <summary>
    /// 服务端端点列表，对应 TOML 中的 [[client.servers]]
    /// </summary>
    [TomlPropertyName("servers")]
    public List<ServerEndpointConfig> Servers { get; set; } = [];

    /// <summary>
    /// 代理服务列表，对应 TOML 中的 [[client.services]]
    /// </summary>
    [TomlPropertyName("services")]
    public List<ServiceConfig> Services { get; set; } = [];
}

/// <summary>
/// 客户端 UI 配置
/// </summary>
public sealed class ClientUiConfig
{
    /// <summary>
    /// 是否启用 Web UI，默认 true
    /// </summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// UI 监听地址，默认 "127.0.0.1"
    /// </summary>
    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "127.0.0.1";

    /// <summary>
    /// UI 监听端口，默认 7600，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 7600;

    /// <summary>
    /// Dashboard 登录用户名，默认 "admin"
    /// </summary>
    [TomlPropertyName("dashboard_user")]
    public string DashboardUser { get; set; } = "admin";

    /// <summary>
    /// Dashboard 登录密码，默认 "admin123"
    /// </summary>
    [TomlPropertyName("dashboard_password")]
    public string DashboardPassword { get; set; } = "admin123";
}

/// <summary>
/// 服务端端点配置
/// </summary>
public sealed class ServerEndpointConfig
{
    /// <summary>
    /// 服务端名称，必填
    /// </summary>
    [TomlPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 服务端地址，必填
    /// </summary>
    [TomlPropertyName("addr")]
    public string Addr { get; set; } = string.Empty;

    /// <summary>
    /// 服务端端口，默认 7000，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("port")]
    public int Port { get; set; } = 7000;

    /// <summary>
    /// 连接优先级，数值越小优先级越高，默认 1
    /// </summary>
    [TomlPropertyName("priority")]
    public int Priority { get; set; } = 1;

    /// <summary>
    /// 是否自动连接，默认 true
    /// </summary>
    [TomlPropertyName("auto_connect")]
    public bool AutoConnect { get; set; } = true;

    /// <summary>
    /// 传输类型，可选 tcp/quic，默认 tcp
    /// </summary>
    [TomlPropertyName("transport_type")]
    public string TransportType { get; set; } = "tcp";

    /// <summary>
    /// 是否跳过 TLS 证书验证，默认 false
    /// </summary>
    [TomlPropertyName("tls_insecure")]
    public bool TlsInsecure { get; set; } = false;

    /// <summary>
    /// 客户端 TLS 证书路径（mTLS），默认空
    /// </summary>
    [TomlPropertyName("tls_client_cert_path")]
    public string TlsClientCertPath { get; set; } = string.Empty;

    /// <summary>
    /// Noise 握手模式，默认 Noise_XX_25519_ChaChaPoly_SHA256
    /// </summary>
    [TomlPropertyName("noise_pattern")]
    public string NoisePattern { get; set; } = "Noise_XX_25519_ChaChaPoly_SHA256";

    /// <summary>
    /// 远端公钥（Base64 编码），用于 Noise 认证
    /// </summary>
    [TomlPropertyName("noise_remote_public_key")]
    public string NoiseRemotePublicKey { get; set; } = string.Empty;

    /// <summary>
    /// Token 认证密钥
    /// </summary>
    [TomlPropertyName("token")]
    public string Token { get; set; } = string.Empty;

    /// <summary>
    /// 密码认证凭据
    /// </summary>
    [TomlPropertyName("password")]
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// QUIC 传输配置
    /// </summary>
    [TomlPropertyName("quic")]
    public QuicClientConfig Quic { get; set; } = new();
}

/// <summary>
/// 客户端 QUIC 配置
/// </summary>
public sealed class QuicClientConfig
{
    /// <summary>
    /// 是否启用 QUIC，默认 false
    /// </summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// ALPN 协议标识，默认 "tunnelsharp"
    /// </summary>
    [TomlPropertyName("alpn")]
    public string Alpn { get; set; } = "tunnelsharp";

    /// <summary>
    /// 是否跳过 TLS 证书验证，默认 false
    /// </summary>
    [TomlPropertyName("tls_insecure")]
    public bool TlsInsecure { get; set; } = false;

    /// <summary>
    /// 连接超时，默认 "10s"
    /// </summary>
    [TomlPropertyName("connect_timeout")]
    public string ConnectTimeout { get; set; } = "10s";

    /// <summary>
    /// 空闲超时，默认 "30s"
    /// </summary>
    [TomlPropertyName("idle_timeout")]
    public string IdleTimeout { get; set; } = "30s";

    /// <summary>
    /// 每连接最大流数量，默认 100
    /// </summary>
    [TomlPropertyName("max_streams_per_connection")]
    public int MaxStreamsPerConnection { get; set; } = 100;
}

/// <summary>
/// 连接策略配置
/// </summary>
public sealed class ConnectionPolicy
{
    /// <summary>
    /// 是否启用断线重连，默认 true
    /// </summary>
    [TomlPropertyName("reconnect_enabled")]
    public bool ReconnectEnabled { get; set; } = true;

    /// <summary>
    /// 重连初始延迟，默认 "1s"
    /// </summary>
    [TomlPropertyName("reconnect_initial_delay")]
    public string ReconnectInitialDelay { get; set; } = "1s";

    /// <summary>
    /// 重连最大延迟，默认 "60s"
    /// </summary>
    [TomlPropertyName("reconnect_max_delay")]
    public string ReconnectMaxDelay { get; set; } = "60s";

    /// <summary>
    /// 重连最大尝试次数，0 表示无限重试，默认 0
    /// </summary>
    [TomlPropertyName("reconnect_max_attempts")]
    public int ReconnectMaxAttempts { get; set; } = 0;

    /// <summary>
    /// 是否启用重连抖动，默认 true
    /// </summary>
    [TomlPropertyName("reconnect_jitter")]
    public bool ReconnectJitter { get; set; } = true;

    /// <summary>
    /// 是否启用故障转移，默认 true
    /// </summary>
    [TomlPropertyName("failover_enabled")]
    public bool FailoverEnabled { get; set; } = true;

    /// <summary>
    /// 故障转移阈值（连续失败次数），默认 3
    /// </summary>
    [TomlPropertyName("failover_threshold")]
    public int FailoverThreshold { get; set; } = 3;

    /// <summary>
    /// 健康检查间隔，默认 "10s"
    /// </summary>
    [TomlPropertyName("health_check_interval")]
    public string HealthCheckInterval { get; set; } = "10s";

    /// <summary>
    /// 健康检查超时，默认 "5s"
    /// </summary>
    [TomlPropertyName("health_check_timeout")]
    public string HealthCheckTimeout { get; set; } = "5s";

    /// <summary>
    /// 断线时是否告警，默认 true
    /// </summary>
    [TomlPropertyName("alert_on_disconnect")]
    public bool AlertOnDisconnect { get; set; } = true;

    /// <summary>
    /// 健康降级时是否告警，默认 true
    /// </summary>
    [TomlPropertyName("alert_on_health_degrade")]
    public bool AlertOnHealthDegrade { get; set; } = true;
}
