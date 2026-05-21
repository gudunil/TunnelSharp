namespace TunnelSharp.Shared.Config;

/// <summary>
/// 配置管理器接口，封装客户端配置的读取、更新、保存、导入导出操作。
/// </summary>
public interface IConfigManager
{
    /// <summary>
    /// 获取当前配置实例。
    /// </summary>
    /// <returns>当前 ClientConfig 实例</returns>
    ClientConfig GetCurrent();

    /// <summary>
    /// 更新当前配置。
    /// </summary>
    /// <param name="config">新的配置实例</param>
    /// <param name="ct">取消令牌</param>
    ValueTask UpdateAsync(ClientConfig config, CancellationToken ct = default);

    /// <summary>
    /// 将当前配置持久化到文件。
    /// </summary>
    /// <param name="ct">取消令牌</param>
    ValueTask SaveAsync(CancellationToken ct = default);

    /// <summary>
    /// 将当前配置导出为 TOML 格式字节数组。
    /// </summary>
    /// <returns>TOML 内容字节数组</returns>
    Task<byte[]> ExportAsTomlAsync(CancellationToken ct = default);

    /// <summary>
    /// 从流中导入 TOML 配置并应用。
    /// </summary>
    /// <param name="stream">包含 TOML 配置的输入流</param>
    /// <param name="ct">取消令牌</param>
    Task<ClientConfig> ImportFromStreamAsync(Stream stream, CancellationToken ct = default);
}
