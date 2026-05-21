using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace TunnelSharp.Shared.Config.Validation;

/// <summary>
/// 跨字段依赖校验规则，用于校验多个字段之间的依赖关系。
/// </summary>
public sealed class CrossFieldRule : IConfigRule
{
    private readonly Func<object, object, bool> _validator;
    private readonly string _dependentFieldPath;

    /// <summary>
    /// 初始化跨字段依赖校验规则。
    /// </summary>
    /// <param name="fieldPath">主字段路径</param>
    /// <param name="dependentFieldPath">依赖字段路径</param>
    /// <param name="validator">校验函数，参数为主字段值和依赖字段值</param>
    /// <param name="errorMessage">校验失败时的错误消息</param>
    public CrossFieldRule(string fieldPath, string dependentFieldPath, Func<object, object, bool> validator, string errorMessage)
    {
        FieldPath = fieldPath;
        _dependentFieldPath = dependentFieldPath;
        _validator = validator;
        ErrorMessage = errorMessage;
    }

    public string FieldPath { get; }
    public string ErrorMessage { get; }

    public bool AppliesTo(string fieldPath) =>
        fieldPath == FieldPath || fieldPath == _dependentFieldPath;

    public bool Validate(string fieldPath, object? value, object config)
    {
        var mainValue = ResolveValue(config, FieldPath)!;
        var dependentValue = ResolveValue(config, _dependentFieldPath)!;
        return _validator(mainValue!, dependentValue!);
    }

    public bool ValidateAll(object config) => Validate(FieldPath, null, config);

#pragma warning disable IL2075, IL2070
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2070", Justification = "Validation uses reflection, not trim-safe by design")]
    [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2075", Justification = "Validation uses reflection, not trim-safe by design")]
    private static object? ResolveValue(object obj, string fieldPath)
    {
        var parts = fieldPath.Split('.');
        var current = obj;
        foreach (var part in parts)
        {
            if (current == null) return null;
            var prop = current.GetType().GetProperty(part)
                      ?? current.GetType().GetProperties().FirstOrDefault(p =>
                          string.Equals(p.Name, part, StringComparison.OrdinalIgnoreCase));
            current = prop?.GetValue(current);
        }
        return current;
    }
#pragma warning restore IL2075, IL2070
}
