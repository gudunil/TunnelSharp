using System.Diagnostics.CodeAnalysis;
using Tomlyn;
using Tomlyn.Serialization;

namespace TunnelSharp.Shared.Config;

/// <summary>
/// TOML 配置提供者，负责加载/保存/校验配置。
/// 使用 Tomlyn 1.0 的 TomlSerializer 进行 TOML 序列化/反序列化，
/// 配置模型通过 [TomlPropertyName] 特性映射 TOML 键名。
/// 使用源生成的 TunnelSharpTomlContext 支持 NativeAOT。
/// </summary>
public sealed class TomlConfigProvider
{
    private static readonly TunnelSharpTomlContext Context = TunnelSharpTomlContext.Default;

    /// <summary>
    /// 从文件加载服务端配置
    /// </summary>
    /// <param name="path">TOML 配置文件路径</param>
    /// <returns>解析后的服务端配置</returns>
    /// <exception cref="FileNotFoundException">配置文件不存在</exception>
    /// <exception cref="TomlException">TOML 格式错误</exception>
    public ServerConfig LoadServerConfig(string path)
    {
        var text = File.ReadAllText(path);
        return ParseServerConfig(text);
    }

    /// <summary>
    /// 从字符串解析服务端配置
    /// </summary>
    /// <param name="tomlText">TOML 格式配置文本</param>
    /// <returns>解析后的服务端配置</returns>
    /// <exception cref="TomlException">TOML 格式错误</exception>
    public ServerConfig ParseServerConfig(string tomlText)
    {
        return TomlSerializer.Deserialize<ServerConfig>(tomlText, Context) ?? new ServerConfig();
    }

    /// <summary>
    /// 从文件加载客户端配置
    /// </summary>
    /// <param name="path">TOML 配置文件路径</param>
    /// <returns>解析后的客户端配置</returns>
    /// <exception cref="FileNotFoundException">配置文件不存在</exception>
    /// <exception cref="TomlException">TOML 格式错误</exception>
    public ClientConfig LoadClientConfig(string path)
    {
        var text = File.ReadAllText(path);
        return ParseClientConfig(text);
    }

    /// <summary>
    /// 从字符串解析客户端配置
    /// </summary>
    /// <param name="tomlText">TOML 格式配置文本</param>
    /// <returns>解析后的客户端配置</returns>
    /// <exception cref="TomlException">TOML 格式错误</exception>
    public ClientConfig ParseClientConfig(string tomlText)
    {
        return TomlSerializer.Deserialize<ClientConfig>(tomlText, Context) ?? new ClientConfig();
    }

    /// <summary>
    /// 保存服务端配置到文件
    /// </summary>
    /// <param name="config">服务端配置</param>
    /// <param name="path">目标文件路径</param>
    public void SaveServerConfig(ServerConfig config, string path)
    {
        var tomlText = SerializeServerConfig(config);
        File.WriteAllText(path, tomlText);
    }

    /// <summary>
    /// 保存客户端配置到文件
    /// </summary>
    /// <param name="config">客户端配置</param>
    /// <param name="path">目标文件路径</param>
    public void SaveClientConfig(ClientConfig config, string path)
    {
        var tomlText = SerializeClientConfig(config);
        File.WriteAllText(path, tomlText);
    }

    /// <summary>
    /// 序列化服务端配置为 TOML 字符串
    /// </summary>
    /// <param name="config">服务端配置</param>
    /// <returns>TOML 格式字符串</returns>
    public string SerializeServerConfig(ServerConfig config)
    {
        return TomlSerializer.Serialize(config, Context);
    }

    /// <summary>
    /// 序列化客户端配置为 TOML 字符串
    /// </summary>
    /// <param name="config">客户端配置</param>
    /// <returns>TOML 格式字符串</returns>
    public string SerializeClientConfig(ClientConfig config)
    {
        return TomlSerializer.Serialize(config, Context);
    }
}
