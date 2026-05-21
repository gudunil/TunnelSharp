using TunnelSharp.Shared.Config;

namespace TunnelSharp.Management.UI.Services;

/// <summary>
/// 配置管理服务，封装 TomlConfigProvider 提供面向 UI 的配置读写接口
/// 配置来源为启动时指定的 TOML 文件，与 CLI 共享同一份配置
/// </summary>
public sealed class ConfigService
{
    private readonly TomlConfigProvider _tomlProvider;
    private readonly ServerSection _currentConfig;
    private readonly string _configPath;

    public ConfigService(TomlConfigProvider tomlProvider, ServerSection currentConfig, string configPath)
    {
        _tomlProvider = tomlProvider;
        _currentConfig = currentConfig;
        _configPath = configPath;
    }

    /// <summary>
    /// 获取当前运行中的配置对象
    /// </summary>
    public ServerConfig GetCurrentConfig() => new() { Server = _currentConfig };

    /// <summary>
    /// 获取当前配置的 TOML 文本表示
    /// </summary>
    public string GetCurrentToml() =>
        _tomlProvider.SerializeServerConfig(GetCurrentConfig());

    /// <summary>
    /// 保存配置到原 TOML 文件
    /// </summary>
    /// <param name="config">要保存的配置</param>
    /// <param name="ct">取消令牌</param>
    public Task SaveAsync(ServerConfig config, CancellationToken ct = default)
    {
        _tomlProvider.SaveServerConfig(config, _configPath);
        return Task.CompletedTask;
    }

    /// <summary>
    /// 从 TOML 文本解析配置
    /// </summary>
    /// <param name="toml">TOML 文本</param>
    /// <returns>解析后的配置对象</returns>
    public Task<ServerConfig> ParseFromTomlAsync(string toml) =>
        Task.FromResult(_tomlProvider.ParseServerConfig(toml));
}
