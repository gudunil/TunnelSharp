using System.Text.Json.Serialization;

namespace TunnelSharp.Shared.Config.History;

/// <summary>
/// 配置快照，记录配置变更的完整历史。
/// </summary>
public sealed class ConfigSnapshot
{
    /// <summary>
    /// 快照唯一标识符（GUID）
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// 快照时间戳
    /// </summary>
    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; init; }

    /// <summary>
    /// 操作类型（如 Create、Update、Delete、Rollback）
    /// </summary>
    [JsonPropertyName("action")]
    public string Action { get; init; } = string.Empty;

    /// <summary>
    /// 操作描述（可选）
    /// </summary>
    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// 变更前配置的 SHA256 哈希值
    /// </summary>
    [JsonPropertyName("before_hash")]
    public string BeforeHash { get; init; } = string.Empty;

    /// <summary>
    /// 变更后配置的 SHA256 哈希值
    /// </summary>
    [JsonPropertyName("after_hash")]
    public string AfterHash { get; init; } = string.Empty;

    /// <summary>
    /// 变更差异的 JSON diff 字符串（可选）
    /// </summary>
    [JsonPropertyName("diff")]
    public string? Diff { get; init; }

    /// <summary>
    /// 变更前的完整配置 JSON
    /// </summary>
    [JsonPropertyName("before")]
    public string Before { get; init; } = string.Empty;

    /// <summary>
    /// 变更后的完整配置 JSON
    /// </summary>
    [JsonPropertyName("after")]
    public string After { get; init; } = string.Empty;
}
