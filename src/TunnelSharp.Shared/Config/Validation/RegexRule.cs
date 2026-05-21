using System.Text.RegularExpressions;

namespace TunnelSharp.Shared.Config.Validation;

/// <summary>
/// 正则表达式校验规则，校验字段值是否匹配指定的正则模式。
/// </summary>
public sealed class RegexRule : IConfigRule
{
    private readonly Regex _regex;

    /// <summary>
    /// 初始化正则表达式校验规则。
    /// </summary>
    /// <param name="fieldPath">字段路径</param>
    /// <param name="pattern">正则表达式模式</param>
    /// <param name="errorMessage">校验失败时的错误消息</param>
    public RegexRule(string fieldPath, string pattern, string errorMessage)
    {
        FieldPath = fieldPath;
        _regex = new Regex(pattern, RegexOptions.Compiled);
        ErrorMessage = errorMessage;
    }

    public string FieldPath { get; }
    public string ErrorMessage { get; }

    public bool AppliesTo(string fieldPath)
    {
        if (fieldPath == FieldPath) return true;
        if (fieldPath.EndsWith("." + FieldPath)) return true;
        if (fieldPath.EndsWith("]." + FieldPath)) return true;
        var lastPart = GetLastFieldPart(fieldPath);
        return lastPart == FieldPath || string.Equals(lastPart, FieldPath, StringComparison.OrdinalIgnoreCase)
               || ToSnakeCase(lastPart) == FieldPath;
    }

    private static string GetLastFieldPart(string fieldPath)
    {
        var idx = fieldPath.LastIndexOf('.');
        var name = idx >= 0 ? fieldPath.Substring(idx + 1) : fieldPath;
        var bracketIdx = name.LastIndexOf('[');
        if (bracketIdx >= 0)
        {
            name = name.Substring(bracketIdx + 1);
            idx = name.IndexOf(']');
            if (idx >= 0) name = name.Substring(idx + 1).TrimStart('.');
            idx = name.LastIndexOf('.');
            if (idx >= 0) name = name.Substring(idx + 1);
        }
        return name;
    }

    private static string ToSnakeCase(string str)
    {
        if (string.IsNullOrEmpty(str)) return str;
        var sb = new System.Text.StringBuilder();
        sb.Append(char.ToLowerInvariant(str[0]));
        for (var i = 1; i < str.Length; i++)
        {
            if (char.IsUpper(str[i]))
            {
                sb.Append('_');
                sb.Append(char.ToLowerInvariant(str[i]));
            }
            else
            {
                sb.Append(str[i]);
            }
        }
        return sb.ToString();
    }

    public bool Validate(string fieldPath, object? value, object config)
    {
        if (value is null) return true;
        return value is string s && _regex.IsMatch(s);
    }

    public bool ValidateAll(object config) => true;
}
