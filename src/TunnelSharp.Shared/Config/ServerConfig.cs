using Tomlyn.Serialization;

namespace TunnelSharp.Shared.Config;

public sealed class ServerConfig
{
    [TomlPropertyName("server")]
    public ServerSection Server { get; set; } = new();
}

public sealed class ServerSection
{
    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "0.0.0.0";

    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 7000;

    [TomlPropertyName("dashboard_addr")]
    public string DashboardAddr { get; set; } = "0.0.0.0";

    [TomlPropertyName("dashboard_port")]
    public int DashboardPort { get; set; } = 7500;

    [TomlPropertyName("dashboard_user")]
    public string DashboardUser { get; set; } = "admin";

    [TomlPropertyName("dashboard_password")]
    public string DashboardPassword { get; set; } = "admin123";

    [TomlPropertyName("log_level")]
    public string LogLevel { get; set; } = "info";

    [TomlPropertyName("log_file")]
    public string LogFile { get; set; } = "/var/log/tunnelsharp/server.log";

    [TomlPropertyName("transport")]
    public TransportConfig Transport { get; set; } = new();

    [TomlPropertyName("auth")]
    public AuthConfig Auth { get; set; } = new();

    [TomlPropertyName("limits")]
    public LimitsConfig Limits { get; set; } = new();

    [TomlPropertyName("multi_tenancy")]
    public MultiTenancyConfig MultiTenancy { get; set; } = new();

    [TomlPropertyName("p2p")]
    public P2pConfig P2p { get; set; } = new();

    [TomlPropertyName("metrics")]
    public MetricsConfig Metrics { get; set; } = new();

    [TomlPropertyName("inspector")]
    public InspectorConfig Inspector { get; set; } = new();

    [TomlPropertyName("relay")]
    public RelayConfig Relay { get; set; } = new();

    [TomlPropertyName("services")]
    public List<ServiceConfig> Services { get; set; } = [];
}

public sealed class TransportConfig
{
    [TomlPropertyName("type")]
    public string Type { get; set; } = "tcp";

    [TomlPropertyName("tls_cert")]
    public string TlsCert { get; set; } = "";

    [TomlPropertyName("tls_key")]
    public string TlsKey { get; set; } = "";

    /// <summary>
    /// mTLS 客户端证书 CA 路径，用于验证客户端证书，默认空
    /// </summary>
    [TomlPropertyName("tls_client_cert_path")]
    public string TlsClientCertPath { get; set; } = "";

    /// <summary>
    /// 是否要求客户端证书（mTLS），默认 false
    /// </summary>
    [TomlPropertyName("tls_require_client_cert")]
    public bool TlsRequireClientCert { get; set; } = false;

    [TomlPropertyName("noise")]
    public NoiseConfig Noise { get; set; } = new();

    [TomlPropertyName("quic")]
    public QuicServerConfig Quic { get; set; } = new();
}

public sealed class QuicServerConfig
{
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 7443;

    [TomlPropertyName("alpn")]
    public string Alpn { get; set; } = "tunnelsharp";

    [TomlPropertyName("max_streams_per_connection")]
    public int MaxStreamsPerConnection { get; set; } = 100;

    [TomlPropertyName("idle_timeout")]
    public string IdleTimeout { get; set; } = "30s";

    [TomlPropertyName("max_bidirectional_streams")]
    public int MaxBidirectionalStreams { get; set; } = 100;
}

public sealed class NoiseConfig
{
    [TomlPropertyName("pattern")]
    public string Pattern { get; set; } = "Noise_XX_25519_ChaChaPoly_SHA256";

    [TomlPropertyName("local_private_key")]
    public string LocalPrivateKey { get; set; } = "";
}

public sealed class AuthConfig
{
    /// <summary>认证方式：token、password、dual。默认 dual（双重认证）</summary>
    [TomlPropertyName("method")]
    public string Method { get; set; } = "dual";

    /// <summary>认证 Token</summary>
    [TomlPropertyName("token")]
    public string Token { get; set; } = "";

    /// <summary>密码哈希（bcrypt 格式）</summary>
    [TomlPropertyName("password_hash")]
    public string PasswordHash { get; set; } = "";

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

public sealed class LimitsConfig
{
    [TomlPropertyName("max_connections")]
    public int MaxConnections { get; set; } = 10000;

    [TomlPropertyName("max_connections_per_client")]
    public int MaxConnectionsPerClient { get; set; } = 100;

    [TomlPropertyName("max_bandwidth_per_client")]
    public string MaxBandwidthPerClient { get; set; } = "100MB/s";

    [TomlPropertyName("connection_timeout")]
    public string ConnectionTimeout { get; set; } = "30s";

    [TomlPropertyName("heartbeat_interval")]
    public string HeartbeatInterval { get; set; } = "10s";

    [TomlPropertyName("heartbeat_timeout")]
    public string HeartbeatTimeout { get; set; } = "90s";
}

public sealed class MultiTenancyConfig
{
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    [TomlPropertyName("isolation")]
    public string Isolation { get; set; } = "strict";
}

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

public sealed class TurnServerConfig
{
    [TomlPropertyName("url")]
    public string Url { get; set; } = "";

    [TomlPropertyName("username")]
    public string Username { get; set; } = "";

    [TomlPropertyName("credential")]
    public string Credential { get; set; } = "";
}

public sealed class MetricsConfig
{
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [TomlPropertyName("bind_addr")]
    public string BindAddr { get; set; } = "0.0.0.0";

    [TomlPropertyName("bind_port")]
    public int BindPort { get; set; } = 9090;

    [TomlPropertyName("path")]
    public string Path { get; set; } = "/metrics";
}

public sealed class InspectorConfig
{
    [TomlPropertyName("enabled")]
    public bool Enabled { get; set; } = false;

    [TomlPropertyName("max_records")]
    public int MaxRecords { get; set; } = 10000;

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
