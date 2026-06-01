using Tomlyn.Serialization;

namespace TunnelSharp.Shared.Config;

/// <summary>
/// 服务端配置顶层包装，对应 TOML 中的 [server] 根节点
/// </summary>
public sealed class ServerConfig
{
    /// <summary>
    /// 服务端核心配置段，对应 TOML 中的 [server]
    /// </summary>
    [TomlPropertyName("server")]
    public ServerSection Server { get; set; } = new();
}

/// <summary>
/// 服务端核心配置段，包含监听地址、认证、限流等所有服务端配置
/// </summary>
public sealed class ServerSection
{
    /// <summary>
    /// 服务端监听地址，默认 "0.0.0.0"
    /// </summary>
    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "0.0.0.0";

    /// <summary>
    /// 服务端监听端口，默认 7000，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 7000;

    /// <summary>
    /// 日志级别，可选 trace/debug/info/warn/error，默认 info
    /// </summary>
    [TomlPropertyName("log_level")]
    public string LogLevel { get; set; } = "info";

    /// <summary>
    /// 日志文件路径
    /// </summary>
    [TomlPropertyName("log_file")]
    public string LogFile { get; set; } = "/var/log/tunnelsharp/server.log";

    /// <summary>
    /// Web 仪表盘 UI 配置
    /// </summary>
    [TomlPropertyName("ui")]
    public ServerUiConfig Ui { get; set; } = new();

    /// <summary>
    /// 传输层配置（TCP/TLS/Noise/QUIC）
    /// </summary>
    [TomlPropertyName("transport")]
    public TransportConfig Transport { get; set; } = new();

    /// <summary>
    /// 认证配置
    /// </summary>
    [TomlPropertyName("auth")]
    public AuthConfig Auth { get; set; } = new();

    /// <summary>
    /// 连接限流配置
    /// </summary>
    [TomlPropertyName("limits")]
    public LimitsConfig Limits { get; set; } = new();

    /// <summary>
    /// 多租户隔离配置
    /// </summary>
    [TomlPropertyName("multi_tenancy")]
    public MultiTenancyConfig MultiTenancy { get; set; } = new();

    /// <summary>
    /// P2P 穿透配置
    /// </summary>
    [TomlPropertyName("p2p")]
    public P2pConfig P2p { get; set; } = new();

    /// <summary>
    /// Prometheus 指标暴露配置
    /// </summary>
    [TomlPropertyName("metrics")]
    public MetricsConfig Metrics { get; set; } = new();

    /// <summary>
    /// 流量检查器配置
    /// </summary>
    [TomlPropertyName("inspector")]
    public InspectorConfig Inspector { get; set; } = new();

    /// <summary>
    /// TURN 中继服务配置
    /// </summary>
    [TomlPropertyName("relay")]
    public RelayConfig Relay { get; set; } = new();
}

/// <summary>
/// 服务端 Web 仪表盘 UI 配置
/// </summary>
public sealed class ServerUiConfig
{
    /// <summary>
    /// 仪表盘监听地址，默认 "0.0.0.0"
    /// </summary>
    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "0.0.0.0";

    /// <summary>
    /// 仪表盘监听端口，默认 7500，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 7500;

    /// <summary>
    /// 仪表盘登录用户名，默认 "admin"
    /// </summary>
    [TomlPropertyName("dashboard_user")]
    public string DashboardUser { get; set; } = "admin";

    /// <summary>
    /// 仪表盘登录密码，默认 "admin123"
    /// </summary>
    [TomlPropertyName("dashboard_password")]
    public string DashboardPassword { get; set; } = "admin123";
}

/// <summary>
/// 传输层配置，支持 TCP/TLS/Noise/QUIC 四种模式
/// </summary>
public sealed class TransportConfig
{
    /// <summary>
    /// 传输类型，可选 tcp/quic，默认 tcp
    /// </summary>
    [TomlPropertyName("type")]
    public string Type { get; set; } = "tcp";

    /// <summary>
    /// TLS 证书文件路径
    /// </summary>
    [TomlPropertyName("tls_cert")]
    public string TlsCert { get; set; } = string.Empty;

    /// <summary>
    /// TLS 私钥文件路径
    /// </summary>
    [TomlPropertyName("tls_key")]
    public string TlsKey { get; set; } = string.Empty;

    /// <summary>
    /// mTLS 客户端证书 CA 路径，用于验证客户端证书，默认空
    /// </summary>
    [TomlPropertyName("tls_client_cert_path")]
    public string TlsClientCertPath { get; set; } = string.Empty;

    /// <summary>
    /// 是否要求客户端证书（mTLS），默认 false
    /// </summary>
    [TomlPropertyName("tls_require_client_cert")]
    public bool TlsRequireClientCert { get; set; } = false;

    /// <summary>
    /// Noise Protocol 加密配置
    /// </summary>
    [TomlPropertyName("noise")]
    public NoiseConfig Noise { get; set; } = new();

    /// <summary>
    /// QUIC 传输配置
    /// </summary>
    [TomlPropertyName("quic")]
    public QuicServerConfig Quic { get; set; } = new();
}

/// <summary>
/// 服务端 QUIC 传输配置
/// </summary>
public sealed class QuicServerConfig
{
    /// <summary>
    /// 是否启用 QUIC，默认 false
    /// </summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// QUIC 监听端口，默认 7443，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 7443;

    /// <summary>
    /// ALPN 协议标识，默认 "tunnelsharp"
    /// </summary>
    [TomlPropertyName("alpn")]
    public string Alpn { get; set; } = "tunnelsharp";

    /// <summary>
    /// 每连接最大双向流数量，默认 100
    /// </summary>
    [TomlPropertyName("max_streams_per_connection")]
    public int MaxStreamsPerConnection { get; set; } = 100;

    /// <summary>
    /// 空闲超时，默认 "30s"
    /// </summary>
    [TomlPropertyName("idle_timeout")]
    public string IdleTimeout { get; set; } = "30s";

    /// <summary>
    /// 最大双向流数量，默认 100
    /// </summary>
    [TomlPropertyName("max_bidirectional_streams")]
    public int MaxBidirectionalStreams { get; set; } = 100;
}

/// <summary>
/// Noise Protocol 加密配置
/// </summary>
public sealed class NoiseConfig
{
    /// <summary>
    /// Noise 握手模式，默认 "Noise_XX_25519_ChaChaPoly_SHA256"
    /// </summary>
    [TomlPropertyName("pattern")]
    public string Pattern { get; set; } = "Noise_XX_25519_ChaChaPoly_SHA256";

    /// <summary>
    /// 本地私钥（Base64 编码）
    /// </summary>
    [TomlPropertyName("local_private_key")]
    public string LocalPrivateKey { get; set; } = string.Empty;
}

/// <summary>
/// 认证配置，支持 Token、密码和双重认证三种模式
/// </summary>
public sealed class AuthConfig
{
    /// <summary>认证方式：token、password、dual。默认 dual（双重认证）</summary>
    [TomlPropertyName("method")]
    public string Method { get; set; } = "dual";

    /// <summary>认证 Token</summary>
    [TomlPropertyName("token")]
    public string Token { get; set; } = string.Empty;

    /// <summary>密码哈希（bcrypt 格式）</summary>
    [TomlPropertyName("password_hash")]
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>最大连续认证失败次数，超过后锁定账户。默认 5</summary>
    [TomlPropertyName("max_auth_attempts")]
    public int MaxAuthAttempts { get; set; } = 5;

    /// <summary>账户锁定持续时间。默认 "15m"（15 分钟）。支持 s/m/h 后缀</summary>
    [TomlPropertyName("lockout_duration")]
    public string LockoutDuration { get; set; } = "15m";

    /// <summary>会话令牌有效期。默认 "24h"（24 小时）。支持 s/m/h 后缀</summary>
    [TomlPropertyName("session_token_ttl")]
    public string SessionTokenTtl { get; set; } = "24h";
}

/// <summary>
/// 连接限流配置
/// </summary>
public sealed class LimitsConfig
{
    /// <summary>
    /// 最大并发连接数，默认 10000
    /// </summary>
    [TomlPropertyName("max_connections")]
    public int MaxConnections { get; set; } = 10000;

    /// <summary>
    /// 每客户端最大连接数，默认 100
    /// </summary>
    [TomlPropertyName("max_connections_per_client")]
    public int MaxConnectionsPerClient { get; set; } = 100;

    /// <summary>
    /// 每客户端最大带宽，默认 "100MB/s"
    /// </summary>
    [TomlPropertyName("max_bandwidth_per_client")]
    public string MaxBandwidthPerClient { get; set; } = "100MB/s";

    /// <summary>
    /// 连接超时，默认 "30s"
    /// </summary>
    [TomlPropertyName("connection_timeout")]
    public string ConnectionTimeout { get; set; } = "30s";

    /// <summary>
    /// 心跳间隔，默认 "10s"
    /// </summary>
    [TomlPropertyName("heartbeat_interval")]
    public string HeartbeatInterval { get; set; } = "10s";

    /// <summary>
    /// 心跳超时，默认 "90s"
    /// </summary>
    [TomlPropertyName("heartbeat_timeout")]
    public string HeartbeatTimeout { get; set; } = "90s";
}

/// <summary>
/// 多租户隔离配置
/// </summary>
public sealed class MultiTenancyConfig
{
    /// <summary>
    /// 是否启用多租户，默认 false
    /// </summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// 隔离级别，可选 strict/relaxed，默认 "strict"
    /// </summary>
    [TomlPropertyName("isolation")]
    public string Isolation { get; set; } = "strict";
}

/// <summary>
/// P2P NAT 穿透配置，支持 STUN/TURN/ICE 协议
/// </summary>
public sealed class P2pConfig
{
    /// <summary>是否启用 P2P 穿透，默认 true</summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>STUN 服务器列表，用于 NAT 类型检测和公网地址获取</summary>
    [TomlPropertyName("stun_servers")]
    public List<string> StunServers { get; set; } = ["stun:stun.l.google.com:19302"];

    /// <summary>TURN 中继服务器列表，打洞失败时回退使用</summary>
    [TomlPropertyName("turn_servers")]
    public List<TurnServerConfig> TurnServers { get; set; } = [];

    /// <summary>是否优先使用直接 P2P 连接而非中继，默认 true</summary>
    [TomlPropertyName("prefer_direct")]
    public bool PreferDirect { get; set; } = true;
}

/// <summary>
/// TURN 中继服务器端点配置
/// </summary>
public sealed class TurnServerConfig
{
    /// <summary>
    /// TURN 服务器 URL
    /// </summary>
    [TomlPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>
    /// TURN 认证用户名
    /// </summary>
    [TomlPropertyName("username")]
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// TURN 认证凭据
    /// </summary>
    [TomlPropertyName("credential")]
    public string Credential { get; set; } = string.Empty;
}

/// <summary>
/// Prometheus 指标暴露配置
/// </summary>
public sealed class MetricsConfig
{
    /// <summary>
    /// 是否启用指标暴露，默认 true
    /// </summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// 指标监听地址，默认 "0.0.0.0"
    /// </summary>
    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "0.0.0.0";

    /// <summary>
    /// 指标监听端口，默认 9090，取值范围 0-65535
    /// </summary>
    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 9090;

    /// <summary>
    /// 指标 HTTP 路径，默认 "/metrics"
    /// </summary>
    [TomlPropertyName("path")]
    public string Path { get; set; } = "/metrics";
}

/// <summary>
/// 流量检查器配置，用于调试和审计
/// </summary>
public sealed class InspectorConfig
{
    /// <summary>
    /// 是否启用流量检查器，默认 false
    /// </summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    /// <summary>
    /// 最大记录数，默认 10000
    /// </summary>
    [TomlPropertyName("max_records")]
    public int MaxRecords { get; set; } = 10000;

    /// <summary>
    /// 是否捕获请求/响应体，默认 false
    /// </summary>
    [TomlPropertyName("capture_body")]
    public bool CaptureBody { get; set; } = false;
}

/// <summary>
/// TURN 中继服务配置，控制服务端中继行为
/// </summary>
public sealed class RelayConfig
{
    /// <summary>是否启用 TURN 中继服务，默认 true</summary>
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>中继服务监听地址，默认 "0.0.0.0"</summary>
    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "0.0.0.0";

    /// <summary>中继服务监听端口，默认 3478</summary>
    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 3478;

    /// <summary>每个客户端最大中继带宽（字节/秒），默认 100MB/s</summary>
    [TomlPropertyName("max_relay_bandwidth")]
    public long MaxRelayBandwidth { get; set; } = 100 * 1024 * 1024;

    /// <summary>每个客户端最大分配数，默认 10</summary>
    [TomlPropertyName("max_allocations_per_client")]
    public int MaxAllocationsPerClient { get; set; } = 10;

    /// <summary>分配默认生命周期（秒），默认 600（10 分钟）</summary>
    [TomlPropertyName("default_lifetime")]
    public uint DefaultLifetime { get; set; } = 600;

    /// <summary>分配最大生命周期（秒），默认 3600（1 小时）</summary>
    [TomlPropertyName("max_lifetime")]
    public uint MaxLifetime { get; set; } = 3600;
}
