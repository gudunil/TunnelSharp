using TunnelSharp.Shared.Config;

namespace TunnelSharp.Client.UI.Services;

/// <summary>
/// 配置管理服务，封装 TomlConfigProvider 提供面向 UI 的配置读写接口
/// 配置来源为启动时指定的 TOML 文件，与 CLI 共享同一份配置
/// </summary>
public sealed class ClientConfigService
{
    private readonly TomlConfigProvider _tomlProvider;
    private readonly ClientConfig _currentConfig;
    private readonly string _configPath;

    public ClientConfigService(TomlConfigProvider tomlProvider, ClientConfig currentConfig, string configPath)
    {
        _tomlProvider = tomlProvider;
        _currentConfig = currentConfig;
        _configPath = configPath;
    }

    /// <summary>
    /// 获取当前运行中的配置对象
    /// </summary>
    public ClientConfig GetCurrentConfig() => _currentConfig;

    /// <summary>
    /// 获取当前配置的 TOML 文本表示
    /// </summary>
    public string GetCurrentToml() =>
        _tomlProvider.SerializeClientConfig(_currentConfig);

    /// <summary>
    /// 保存配置到原 TOML 文件
    /// </summary>
    /// <param name="config">要保存的配置</param>
    /// <param name="ct">取消令牌</param>
    public Task SaveAsync(ClientConfig config, CancellationToken ct = default)
    {
        _tomlProvider.SaveClientConfig(config, _configPath);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 从 TOML 文本解析配置
    /// </summary>
    /// <param name="toml">TOML 文本</param>
    /// <returns>解析后的配置对象</returns>
    public Task<ClientConfig> ParseFromTomlAsync(string toml) =>
        Task.FromResult(_tomlProvider.ParseClientConfig(toml));
}
