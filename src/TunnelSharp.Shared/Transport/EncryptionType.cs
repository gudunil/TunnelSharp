namespace TunnelSharp.Shared.Transport;

/// <summary>
/// 传输层加密类型
/// </summary>
public enum EncryptionType
{
    /// <summary>无加密</summary>
    None = 0,
    /// <summary>Noise Protocol 加密（XX/XK 模式）</summary>
    Noise = 1,
    /// <summary>TLS 加密（QUIC 内置 TLS 1.3）</summary>
    Tls = 2
}
