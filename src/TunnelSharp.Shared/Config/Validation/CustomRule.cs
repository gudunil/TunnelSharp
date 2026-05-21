namespace TunnelSharp.Shared.Config.Validation;

/// <summary>
/// 自定义校验规则，使用用户提供的校验函数进行校验。
/// </summary>
public sealed class CustomRule : IConfigRule
{
    private readonly Func<object, bool> _validator;

    /// <summary>
    /// 初始化自定义校验规则。
    /// </summary>
    /// <param name="fieldPath">字段路径</param>
    /// <param name="validator">自定义校验函数</param>
    /// <param name="errorMessage">校验失败时的错误消息</param>
    public CustomRule(string fieldPath, Func<object, bool> validator, string errorMessage)
    {
        FieldPath = fieldPath;
        _validator = validator;
        ErrorMessage = errorMessage;
    }

    public string FieldPath { get; }
    public string ErrorMessage { get; }

    public bool AppliesTo(string fieldPath) => fieldPath == FieldPath;

    public bool Validate(string fieldPath, object? value, object config) => _validator(config);

    public bool ValidateAll(object config) => _validator(config);
}
