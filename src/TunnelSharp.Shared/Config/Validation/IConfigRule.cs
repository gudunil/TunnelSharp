namespace TunnelSharp.Shared.Config.Validation;

/// <summary>
/// 配置校验规则接口，定义单个校验规则的行为。
/// </summary>
public interface IConfigRule
{
    /// <summary>
    /// 规则适用的字段路径，支持通配符或精确匹配。
    /// </summary>
    string FieldPath { get; }

    /// <summary>
    /// 校验失败时的错误消息。
    /// </summary>
    string ErrorMessage { get; }

    /// <summary>
    /// 判断该规则是否适用于指定字段路径。
    /// </summary>
    /// <param name="fieldPath">字段路径</param>
    /// <returns>如果适用返回 true，否则返回 false</returns>
    bool AppliesTo(string fieldPath);

    /// <summary>
    /// 校验单个字段值是否满足规则。
    /// </summary>
    /// <param name="fieldPath">字段路径</param>
    /// <param name="value">字段值</param>
    /// <param name="config">完整的配置对象</param>
    /// <returns>如果校验通过返回 true，否则返回 false</returns>
    bool Validate(string fieldPath, object? value, object config);

    /// <summary>
    /// 校验整个配置对象。
    /// </summary>
    /// <param name="config">完整的配置对象</param>
    /// <returns>如果校验通过返回 true，否则返回 false</returns>
    bool ValidateAll(object config);
}
