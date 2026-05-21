namespace TunnelSharp.Shared.Crypto;

/// <summary>
/// 双重认证服务，支持 token、password、dual 三种认证模式
/// 在 dual 模式下，Token 和密码必须同时验证通过
/// 集成失败追踪、账户锁定和会话令牌颁发
/// </summary>
public sealed class DualAuthService
{
    private readonly TokenAuth _tokenAuth;
    private readonly PasswordAuth _passwordAuth;
    private readonly AuthFailureTracker _failureTracker;
    private readonly SessionTokenProvider _sessionTokenProvider;
    private readonly string _method;

    /// <summary>
    /// 创建双重认证服务
    /// </summary>
    /// <param name="tokenAuth">Token 认证器</param>
    /// <param name="passwordAuth">密码认证器</param>
    /// <param name="failureTracker">认证失败追踪器</param>
    /// <param name="sessionTokenProvider">会话令牌提供者</param>
    /// <param name="method">认证模式：token、password、dual</param>
    public DualAuthService(
        TokenAuth tokenAuth,
        PasswordAuth passwordAuth,
        AuthFailureTracker failureTracker,
        SessionTokenProvider sessionTokenProvider,
        string method = "dual")
    {
        _tokenAuth = tokenAuth;
        _passwordAuth = passwordAuth;
        _failureTracker = failureTracker;
        _sessionTokenProvider = sessionTokenProvider;
        _method = method;
    }

    /// <summary>
    /// 执行认证，根据配置的模式验证凭据
    /// </summary>
    /// <param name="clientId">客户端标识</param>
    /// <param name="token">认证 Token</param>
    /// <param name="password">认证密码</param>
    /// <returns>认证结果</returns>
    public AuthResult Authenticate(string clientId, string? token, string? password)
    {
        if (_failureTracker.IsLocked(clientId))
            return AuthResult.Failure("Account is temporarily locked due to too many failed attempts");

        var methods = new List<string>();
        bool allPassed = true;

        switch (_method.ToLowerInvariant())
        {
            case "token":
                if (!_tokenAuth.Validate(token ?? string.Empty))
                    allPassed = false;
                else
                    methods.Add("token");
                break;

            case "password":
                if (!_passwordAuth.Validate(password ?? string.Empty))
                    allPassed = false;
                else
                    methods.Add("password");
                break;

            case "dual":
                bool tokenValid = _tokenAuth.Validate(token ?? string.Empty);
                bool passwordValid = _passwordAuth.Validate(password ?? string.Empty);

                if (tokenValid) methods.Add("token");
                if (passwordValid) methods.Add("password");

                if (!tokenValid || !passwordValid)
                    allPassed = false;
                break;

            default:
                return AuthResult.Failure($"Unknown auth method: {_method}");
        }

        if (!allPassed)
        {
            _failureTracker.RecordFailure(clientId);
            return AuthResult.Failure("Authentication failed");
        }

        _failureTracker.ResetFailures(clientId);
        string sessionToken = _sessionTokenProvider.GenerateToken(clientId);
        return AuthResult.Success(methods.ToArray(), sessionToken);
    }

    /// <summary>
    /// 验证会话令牌
    /// </summary>
    /// <param name="token">会话令牌</param>
    /// <returns>验证结果</returns>
    public SessionTokenResult ValidateSession(string token)
    {
        return _sessionTokenProvider.ValidateSessionToken(token);
    }
}
