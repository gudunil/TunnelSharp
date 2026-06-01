using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;

namespace TunnelSharp.Management.UI.Services;

/// <summary>
/// Dashboard 登录认证服务
/// 基于 ServerSection.Ui 中的 DashboardUser/DashboardPassword 进行凭据验证
/// 使用 FixedTimeEquals 防止时序攻击
/// </summary>
public sealed class AuthService
{
    private readonly ServerSection _config;
    private readonly ILogger<AuthService> _logger;

    public AuthService(ServerSection config, ILogger<AuthService> logger)
    {
        _config = config;
        _logger = logger;
    }

    /// <summary>
    /// 验证用户名和密码
    /// </summary>
    /// <param name="username">用户名</param>
    /// <param name="password">密码</param>
    /// <returns>验证是否通过</returns>
    public bool ValidateCredentials(string username, string password)
    {
        var userMatch = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(username),
            Encoding.UTF8.GetBytes(_config.Ui.DashboardUser));

        var passMatch = CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(password),
            Encoding.UTF8.GetBytes(_config.Ui.DashboardPassword));

        if (!userMatch || !passMatch)
        {
            _logger.LogWarning("Dashboard login failed for user: {User}", username);
            return false;
        }

        return true;
    }
}
