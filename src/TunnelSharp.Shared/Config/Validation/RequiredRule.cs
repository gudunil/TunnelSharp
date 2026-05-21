namespace TunnelSharp.Shared.Config.Validation;

/// <summary>
/// 必填字段校验规则，校验字段不为 null、空字符串或仅空白字符串。
/// </summary>
public sealed class RequiredRule : IConfigRule
{
    /// <summary>
    /// 初始化必填字段校验规则。
    /// </summary>
    /// <param name="fieldPath">字段路径</param>
    /// <param name="errorMessage">校验失败时的错误消息</param>
    public RequiredRule(string fieldPath, string errorMessage)
    {
        FieldPath = fieldPath;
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

    public bool Validate(string fieldPath, object? value, object config) =>
        value switch
        {
            null => false,
            string s => !string.IsNullOrWhiteSpace(s),
            _ => true
        };

    public bool ValidateAll(object config) => true;
}
