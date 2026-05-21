namespace TunnelSharp.Shared.Config;

/// <summary>
/// 配置校验结果
/// </summary>
public sealed class ValidationResult
{
    /// <summary>
    /// 校验错误列表
    /// </summary>
    public List<ValidationError> Errors { get; } = [];

    /// <summary>
    /// 是否通过校验
    /// </summary>
    public bool IsValid => Errors.Count == 0;

    /// <summary>
    /// 添加校验错误
    /// </summary>
    /// <param name="field">错误字段路径</param>
    /// <param name="message">错误描述</param>
    public void AddError(string field, string message) => Errors.Add(new ValidationError(field, message));
}

/// <summary>
/// 校验错误详情
/// </summary>
/// <param name="Field">错误字段路径</param>
/// <param name="Message">错误描述</param>
public sealed record ValidationError(string Field, string Message);

/// <summary>
/// 配置校验器，负责校验服务端和客户端配置的合法性
/// </summary>
public sealed class ConfigValidator
{
    /// <summary>
    /// 校验服务端配置
    /// </summary>
    /// <param name="config">服务端配置</param>
    /// <returns>校验结果</returns>
    public ValidationResult ValidateServerConfig(ServerConfig config)
    {
        var result = new ValidationResult();
        ValidatePort(config.Server.BindPort, "server.bind_port", result);
        ValidatePort(config.Server.DashboardPort, "server.dashboard_port", result);
        ValidatePort(config.Server.Metrics.BindPort, "server.metrics.bind_port", result);
        ValidateRequired(config.Server.BindAddr, "server.bind_addr", result);
        ValidateAuthConfig(config.Server.Auth, result);
        foreach (var service in config.Server.Services)
        {
            ValidateServiceConfig(service, result);
        }
        return result;
    }

    /// <summary>
    /// 校验客户端配置
    /// </summary>
    /// <param name="config">客户端配置</param>
    /// <returns>校验结果</returns>
    public ValidationResult ValidateClientConfig(ClientConfig config)
    {
        var result = new ValidationResult();
        if (config.Client.Servers.Count == 0)
            result.AddError("client.servers", "At least one server must be configured");
        foreach (var server in config.Client.Servers)
        {
            ValidateServerEndpoint(server, result);
        }
        foreach (var service in config.Client.Services)
        {
            ValidateServiceConfig(service, result);
        }
        return result;
    }

    private static void ValidatePort(int port, string field, ValidationResult result)
    {
        if (port < 0 || port > 65535)
            result.AddError(field, $"Port must be between 0 and 65535, got {port}");
    }

    private static void ValidateRequired(string value, string field, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(value))
            result.AddError(field, $"{field} is required");
    }

    private static void ValidateAuthConfig(AuthConfig auth, ValidationResult result)
    {
        if (auth.Method is not ("token" or "password" or "dual"))
            result.AddError("server.auth.method", $"Invalid auth method: {auth.Method}");
        if (auth.Method is "token" or "dual" && string.IsNullOrWhiteSpace(auth.Token))
            result.AddError("server.auth.token", "Token is required when auth method includes token");
        if (auth.Method is "password" or "dual" && string.IsNullOrWhiteSpace(auth.PasswordHash))
            result.AddError("server.auth.password_hash", "Password hash is required when auth method includes password");
    }

    private static void ValidateServiceConfig(ServiceConfig service, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(service.Name))
            result.AddError("service.name", "Service name is required");
        ValidatePort(service.BindPort, $"service[{service.Name}].bind_port", result);
        ValidatePort(service.LocalPort, $"service[{service.Name}].local_port", result);
    }

    private static void ValidateServerEndpoint(ServerEndpointConfig server, ValidationResult result)
    {
        if (string.IsNullOrWhiteSpace(server.Name))
            result.AddError("server.name", "Server name is required");
        if (string.IsNullOrWhiteSpace(server.Addr))
            result.AddError($"server[{server.Name}].addr", "Server address is required");
        ValidatePort(server.Port, $"server[{server.Name}].port", result);
    }
}
