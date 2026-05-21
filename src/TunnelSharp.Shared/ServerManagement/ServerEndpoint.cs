namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 服务端端点配置，定义单个服务端的连接信息和认证凭据
/// </summary>
/// <remarks>
/// 用于多服务端管理场景，每个 ServerEndpoint 代表一个可连接的服务端实例，
/// 包含地址、端口、认证信息、传输类型等配置。
/// </remarks>
public sealed class ServerEndpoint
{
    /// <summary>
    /// 服务端名称，用于标识和区分不同服务端
    /// </summary>
    /// <remarks>
    /// 必须唯一，用于服务端选择器和故障转移时的标识。
    /// </remarks>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 服务端地址（IP 或域名）
    /// </summary>
    public string Addr { get; set; } = string.Empty;

    /// <summary>
    /// 服务端端口号
    /// </summary>
    /// <remarks>
    /// 默认值：7000，取值范围：1 ~ 65535
    /// </remarks>
    public int Port { get; set; } = 7000;

    /// <summary>
    /// 服务端优先级，数值越小优先级越高
    /// </summary>
    /// <remarks>
    /// 默认值：1，用于自动选择最佳服务端时排序。
    /// </remarks>
    public int Priority { get; set; } = 1;

    /// <summary>
    /// 是否自动连接，客户端启动时是否自动尝试连接此服务端
    /// </summary>
    public bool AutoConnect { get; set; } = true;

    /// <summary>
    /// 传输类型，支持的协议
    /// </summary>
    /// <remarks>
    /// 默认值："tcp"，可选值："tcp", "quic", "tls"
    /// </remarks>
    public string TransportType { get; set; } = "tcp";

    /// <summary>
    /// 是否跳过 TLS 证书验证，仅用于开发/测试环境
    /// </summary>
    /// <remarks>
    /// 默认值：false。生产环境必须设置为 false。
    /// </remarks>
    public bool TlsInsecure { get; set; } = false;

    /// <summary>
    /// Noise Protocol 加密模式
    /// </summary>
    /// <remarks>
    /// 默认值："Noise_XX_25519_ChaChaPoly_SHA256"
    /// 可选值：Noise_XX_25519_ChaChaPoly_SHA256, Noise_XK_25519_ChaChaPoly_SHA256
    /// </remarks>
    public string NoisePattern { get; set; } = "Noise_XX_25519_ChaChaPoly_SHA256";

    /// <summary>
    /// 服务端 Noise 公钥（Base64 编码），用于 XK 模式
    /// </summary>
    public string NoiseRemotePublicKey { get; set; } = string.Empty;

    /// <summary>
    /// 认证 Token，用于 Token 认证模式
    /// </summary>
    /// <remarks>
    /// 如果为空则不使用 Token 认证。
    /// 禁止在日志中输出此值。
    /// </remarks>
    public string Token { get; set; } = string.Empty;

    /// <summary>
    /// 认证密码，用于密码认证模式
    /// </summary>
    /// <remarks>
    /// 如果为空则不使用密码认证。
    /// 禁止在日志中输出此值。
    /// </remarks>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// 获取完整的服务器地址字符串（格式：addr:port）
    /// </summary>
    /// <returns>格式化的地址字符串</returns>
    public string GetFullAddress() => $"{Addr}:{Port}";

    /// <summary>
    /// 返回服务端端点的字符串表示
    /// </summary>
    /// <returns>格式化的端点信息字符串</returns>
    public override string ToString() =>
        $"ServerEndpoint(Name={Name}, Addr={GetFullAddress()}, Transport={TransportType}, Priority={Priority})";
}
