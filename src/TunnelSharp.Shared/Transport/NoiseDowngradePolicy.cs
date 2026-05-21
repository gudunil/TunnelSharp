namespace TunnelSharp.Shared.Transport;

/// <summary>
/// Noise 握手降级策略
/// 当 Noise 加密不可用时，决定是否允许降级到其他加密方式
/// </summary>
public enum NoiseDowngradePolicy
{
    /// <summary>不允许降级，Noise 不可用时连接失败</summary>
    None = 0,
    /// <summary>允许降级到 TLS 加密（如 QUIC 内置 TLS 1.3）</summary>
    AllowTls = 1,
    /// <summary>允许降级到明文传输（仅用于开发/测试环境）</summary>
    AllowPlain = 2
}
