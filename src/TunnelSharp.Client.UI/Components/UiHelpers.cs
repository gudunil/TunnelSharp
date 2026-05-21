namespace TunnelSharp.Client.UI.Components;

/// <summary>
/// UI 层共享的工具方法
/// </summary>
internal static class UiHelpers
{
    /// <summary>
    /// 根据延迟值返回 Bootstrap 文本颜色类名
    /// </summary>
    public static string GetLatencyColor(double latencyMs)
    {
        if (latencyMs < 50) return "text-success";
        if (latencyMs < 150) return "text-warning";
        return "text-danger";
    }

    /// <summary>
    /// 根据传输类型返回 Bootstrap badge 颜色类名
    /// </summary>
    public static string GetTransportBadgeClass(string transportType)
    {
        return transportType.ToLower() switch
        {
            "tcp" => "bg-info",
            "quic" => "bg-success",
            "tls" => "bg-warning",
            _ => "bg-secondary"
        };
    }
}
