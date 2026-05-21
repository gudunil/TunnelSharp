using System.Text.RegularExpressions;

namespace TunnelSharp.Shared.Config.Validation;

/// <summary>
/// 范围校验规则，用于校验数值是否在指定范围内。
/// </summary>
public sealed class RangeRule : IConfigRule
{
    private readonly int _min;
    private readonly int _max;

    /// <summary>
    /// 初始化范围校验规则。
    /// </summary>
    /// <param name="fieldPath">字段路径</param>
    /// <param name="min">最小值（包含）</param>
    /// <param name="max">最大值（包含）</param>
    /// <param name="errorMessage">校验失败时的错误消息</param>
    public RangeRule(string fieldPath, int min, int max, string errorMessage)
    {
        FieldPath = fieldPath;
        _min = min;
        _max = max;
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
        return lastPart == FieldPath || string.Equals(lastPart, FieldPath, StringComparison.OrdinalIgnoreCase);
    }

    public bool Validate(string fieldPath, object? value, object config)
    {
        if (value == null) return true;

        return value switch
        {
            int i => i >= _min && i <= _max,
            long l => l >= _min && l <= _max,
            uint u => u >= (uint)_min && u <= (uint)_max,
            ushort us => us >= _min && us <= _max,
            byte b => b >= _min && b <= _max,
            double d => d >= _min && d <= _max,
            float f => f >= _min && f <= _max,
            decimal m => m >= _min && m <= _max,
            _ => true
        };
    }

    public bool ValidateAll(object config) => true;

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
}
