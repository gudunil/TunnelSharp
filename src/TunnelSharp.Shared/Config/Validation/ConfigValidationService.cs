using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Tomlyn.Serialization;

namespace TunnelSharp.Shared.Config.Validation;

/// <summary>
/// 配置校验服务，聚合所有校验规则，提供单字段校验和全量校验功能。
/// </summary>
public sealed class ConfigValidationService
{
    private readonly List<IConfigRule> _rules = [];

    /// <summary>
    /// 初始化配置校验服务，注册默认校验规则。
    /// </summary>
    public ConfigValidationService()
    {
        _rules.AddRange(CreateDefaultRules());
    }

    /// <summary>
    /// 注册自定义校验规则。
    /// </summary>
    /// <param name="rule">校验规则实例</param>
    public void AddRule(IConfigRule rule) => _rules.Add(rule);

    /// <summary>
    /// 校验指定字段的值。
    /// </summary>
    /// <param name="fieldPath">字段路径</param>
    /// <param name="value">字段值</param>
    /// <param name="config">完整的配置对象</param>
    /// <returns>校验结果</returns>
    public ValidationResult ValidateField(string fieldPath, object? value, object config)
    {
        var result = new ValidationResult();
        var applicableRules = _rules.Where(r => r.AppliesTo(fieldPath)).ToList();

        foreach (var rule in applicableRules)
        {
            if (!rule.Validate(fieldPath, value, config))
            {
                result.AddError(fieldPath, rule.ErrorMessage);
            }
        }

        return result;
    }

    /// <summary>
    /// 校验整个配置对象。
    /// </summary>
    /// <param name="config">完整的配置对象</param>
    /// <returns>校验结果</returns>
    public ValidationResult ValidateAll(object config)
    {
        var result = new ValidationResult();

        foreach (var rule in _rules)
        {
            if (!rule.ValidateAll(config))
            {
                result.AddError(rule.FieldPath, rule.ErrorMessage);
            }
        }

        var fields = EnumerateFields(config);
        foreach (var (fieldPath, value) in fields)
        {
            foreach (var rule in _rules.Where(r => r.AppliesTo(fieldPath)))
            {
                if (!rule.Validate(fieldPath, value, config))
                {
                    result.AddError(fieldPath, rule.ErrorMessage);
                }
            }
        }

        return result;
    }

    private static IEnumerable<IConfigRule> CreateDefaultRules()
    {
        yield return new RangeRule("BindPort", 0, 65535, "Port must be between 0 and 65535");
        yield return new RangeRule("Port", 0, 65535, "Port must be between 0 and 65535");
        yield return new RangeRule("LocalPort", 0, 65535, "Port must be between 0 and 65535");
        yield return new RangeRule("DashboardPort", 0, 65535, "Port must be between 0 and 65535");
        yield return new RequiredRule("BindAddr", "Server address is required");
        yield return new RequiredRule("Addr", "Address is required");
        yield return new RequiredRule("Name", "Name is required");
        yield return new RegexRule("LogLevel", "^(trace|debug|info|warn|error)$", "Invalid log level");
        yield return new RegexRule("TransportType", "^(tcp|quic)$", "Invalid transport type");
        yield return new RegexRule("Type", "^(tcp|udp|http|https|stcp|xtcp)$", "Invalid service type");
        yield return new CrossFieldRule(
            "AutoCert",
            "CustomDomains",
            (main, dependent) =>
            {
                if (main is true)
                {
                    return dependent is System.Collections.IList list && list.Count > 0;
                }
                return true;
            },
            "AutoCert requires at least one CustomDomain"
        );
        yield return new CustomRule(
            "TlsInsecure",
            SuppressIL2075(static config =>
            {
                var prop = config.GetType().GetProperty("TlsInsecure");
                if (prop?.GetValue(config) is true)
                {
                    return false;
                }
                return true;
            }),
            "TlsInsecure should not be enabled in production"
        );
    }

    private static Func<object, bool> SuppressIL2075(Func<object, bool> func) => func;

#pragma warning disable IL2075
    private static IEnumerable<(string FieldPath, object? Value)> EnumerateFields(object obj, string? prefix = null, string? tomlPrefix = null)
    {
        var type = obj.GetType();
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            // Skip indexed properties to avoid TargetParameterCountException
            if (prop.GetIndexParameters().Length > 0)
                continue;

            var tomlName = GetTomlName(prop);
            var propFieldName = tomlName ?? prop.Name;
            var csharpFieldName = prop.Name;
            var currentPrefix = prefix ?? "";
            var currentTomlPrefix = tomlPrefix ?? "";

            var fieldName = string.IsNullOrEmpty(currentPrefix) ? csharpFieldName : $"{currentPrefix}.{csharpFieldName}";
            var tomlFieldName = string.IsNullOrEmpty(currentTomlPrefix) ? propFieldName : $"{currentTomlPrefix}.{propFieldName}";

            if (prop.PropertyType.Namespace == "System" ||
                (prop.PropertyType.Namespace?.StartsWith("System.") == true &&
                 prop.PropertyType.Namespace != "System.Collections.Generic"))
            {
                var value = prop.GetValue(obj);
                yield return (fieldName, value);
                if (tomlFieldName != csharpFieldName)
                    yield return (tomlFieldName, value);
            }
            else if (prop.PropertyType.IsGenericType &&
                     prop.PropertyType.GetGenericTypeDefinition() == typeof(List<>))
            {
                var list = prop.GetValue(obj) as System.Collections.IList;
                if (list != null)
                {
                    for (var i = 0; i < list.Count; i++)
                    {
                        var item = list[i];
                        if (item != null && item.GetType().Namespace?.StartsWith("System.") != true)
                        {
                            var itemPrefix = string.IsNullOrEmpty(currentPrefix) ? $"{csharpFieldName}[{i}]" : $"{currentPrefix}.{csharpFieldName}[{i}]";
                            var itemTomlPrefix = string.IsNullOrEmpty(currentTomlPrefix) ? $"{propFieldName}[{i}]" : $"{currentTomlPrefix}.{propFieldName}[{i}]";
                            foreach (var field in EnumerateFields(item, itemPrefix, itemTomlPrefix))
                            {
                                yield return field;
                            }
                        }
                    }
                }
            }
            else if (!prop.PropertyType.IsPrimitive && prop.PropertyType != typeof(string))
            {
                var value = prop.GetValue(obj);
                if (value != null)
                {
                    var childPrefix = string.IsNullOrEmpty(currentPrefix) ? csharpFieldName : $"{currentPrefix}.{csharpFieldName}";
                    var childTomlPrefix = string.IsNullOrEmpty(currentTomlPrefix) ? propFieldName : $"{currentTomlPrefix}.{propFieldName}";
                    foreach (var field in EnumerateFields(value, childPrefix, childTomlPrefix))
                    {
                        yield return field;
                    }
                }
            }
        }
    }

    private static string? GetTomlName(PropertyInfo prop)
    {
        return prop.Name;
    }
#pragma warning restore IL2075
}