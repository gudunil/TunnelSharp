using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace TunnelSharp.Shared.Config.History;

/// <summary>
/// 配置历史服务，记录、查询和回滚配置变更。
/// 线程安全，使用 BoundedChannel 进行内存缓存。
/// </summary>
public sealed class ConfigHistoryService
{
    private const int MaxCachedSnapshots = 1000;
    private const string SnapshotFileExtension = ".json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _historyDir;
    private readonly Channel<ConfigSnapshot> _cache;

    /// <summary>
    /// 创建配置历史服务实例。
    /// </summary>
    /// <param name="historyDir">历史文件存储目录，不存在时自动创建</param>
    public ConfigHistoryService(string historyDir)
    {
        _historyDir = historyDir ?? throw new ArgumentNullException(nameof(historyDir));
        Directory.CreateDirectory(_historyDir);

        _cache = Channel.CreateBounded<ConfigSnapshot>(new BoundedChannelOptions(MaxCachedSnapshots)
        {
            SingleWriter = false,
            SingleReader = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });
    }

    /// <summary>
    /// 记录一次配置变更，序列化前后配置为 JSON 并保存到文件。
    /// </summary>
    /// <param name="action">操作类型（如 Create、Update、Delete、Rollback）</param>
    /// <param name="before">变更前的配置对象</param>
    /// <param name="after">变更后的配置对象</param>
    /// <param name="description">操作描述（可选）</param>
    /// <param name="ct">取消令牌</param>
    public async Task RecordAsync(string action, object before, object after, string? description = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(action))
            throw new ArgumentNullException(nameof(action));
        if (before == null)
            throw new ArgumentNullException(nameof(before));
        if (after == null)
            throw new ArgumentNullException(nameof(after));

        var beforeJson = JsonSerializer.Serialize(before, JsonOptions);
        var afterJson = JsonSerializer.Serialize(after, JsonOptions);

        var snapshot = new ConfigSnapshot
        {
            Id = Guid.NewGuid().ToString("N"),
            Timestamp = DateTimeOffset.UtcNow,
            Action = action,
            Description = description,
            BeforeHash = ComputeHash(before),
            AfterHash = ComputeHash(after),
            Diff = ComputeDiff(before, after),
            Before = beforeJson,
            After = afterJson,
        };

        var fileName = $"{snapshot.Timestamp:yyyy-MM-dd_HHmmss_ffff}_{snapshot.Id}{SnapshotFileExtension}";
        var filePath = Path.Combine(_historyDir, fileName);

        var fileJson = JsonSerializer.Serialize(snapshot, JsonOptions);
        await File.WriteAllTextAsync(filePath, fileJson, Encoding.UTF8, ct);

        await _cache.Writer.WriteAsync(snapshot, ct);
    }

    /// <summary>
    /// 获取最近的配置快照列表。
    /// </summary>
    /// <param name="count">返回的最大快照数量，默认 50</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>按时间倒序排列的配置快照列表</returns>
    public async Task<List<ConfigSnapshot>> GetHistoryAsync(int count = 50, CancellationToken ct = default)
    {
        if (count <= 0)
            throw new ArgumentOutOfRangeException(nameof(count), count, "Count must be greater than 0");

        var snapshots = new List<ConfigSnapshot>();

        var files = Directory.GetFiles(_historyDir, $"*{SnapshotFileExtension}")
            .OrderByDescending(f => f)
            .Take(count)
            .ToArray();

        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested();

            var content = await File.ReadAllTextAsync(file, Encoding.UTF8, ct);
            var snapshot = JsonSerializer.Deserialize<ConfigSnapshot>(content, JsonOptions);
            if (snapshot != null)
            {
                snapshots.Add(snapshot);
            }
        }

        return snapshots;
    }

    /// <summary>
    /// 回滚到指定快照，加载快照并返回反序列化的 "Before" 配置。
    /// </summary>
    /// <typeparam name="T">配置类型</typeparam>
    /// <param name="snapshotId">快照 ID</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>回滚目标配置（快照的 Before 状态）</returns>
    /// <exception cref="KeyNotFoundException">找不到指定 ID 的快照时抛出</exception>
    public async Task<T?> RollbackAsync<T>(string snapshotId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(snapshotId))
            throw new ArgumentNullException(nameof(snapshotId));

        var file = FindSnapshotById(snapshotId);
        if (file == null)
            throw new KeyNotFoundException($"Snapshot not found: {snapshotId}");

        var content = await File.ReadAllTextAsync(file, Encoding.UTF8, ct);
        var snapshot = JsonSerializer.Deserialize<ConfigSnapshot>(content, JsonOptions)
            ?? throw new InvalidDataException($"Failed to deserialize snapshot: {snapshotId}");

        if (string.IsNullOrEmpty(snapshot.Before))
        {
            return default;
        }

        return JsonSerializer.Deserialize<T>(snapshot.Before, JsonOptions);
    }

    /// <summary>
    /// 计算配置对象的 SHA256 哈希值。
    /// </summary>
    /// <param name="config">配置对象</param>
    /// <returns>Base64 编码的 SHA256 哈希字符串</returns>
    public static string ComputeHash(object config)
    {
        if (config == null)
            throw new ArgumentNullException(nameof(config));

        var json = JsonSerializer.Serialize(config, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);

        var hash = SHA256.HashData(bytes);
        return Convert.ToBase64String(hash);
    }

    /// <summary>
    /// 计算两个配置对象的 JSON diff 字符串。
    /// </summary>
    /// <param name="before">变更前配置</param>
    /// <param name="after">变更后配置</param>
    /// <returns>JSON diff 描述字符串</returns>
    public static string ComputeDiff(object before, object after)
    {
        if (before == null)
            throw new ArgumentNullException(nameof(before));
        if (after == null)
            throw new ArgumentNullException(nameof(after));

        var beforeJson = JsonSerializer.SerializeToElement(before, JsonOptions);
        var afterJson = JsonSerializer.SerializeToElement(after, JsonOptions);

        var diffs = new List<string>();
        ComputeDiffRecursive(beforeJson, afterJson, string.Empty, diffs);

        return diffs.Count > 0 ? string.Join("\n", diffs) : "No changes detected";
    }

    private static void ComputeDiffRecursive(JsonElement before, JsonElement after, string path, List<string> diffs)
    {
        if (before.ValueKind != after.ValueKind)
        {
            diffs.Add($"[{path}] Type changed: {before.ValueKind} -> {after.ValueKind}");
            return;
        }

        switch (before.ValueKind)
        {
            case JsonValueKind.Object:
                ComputeObjectDiff(before, after, path, diffs);
                break;
            case JsonValueKind.Array:
                ComputeArrayDiff(before, after, path, diffs);
                break;
            default:
                ComputeValueDiff(before, after, path, diffs);
                break;
        }
    }

    private static void ComputeObjectDiff(JsonElement before, JsonElement after, string path, List<string> diffs)
    {
        var beforeKeys = before.EnumerateObject().Select(p => p.Name).ToHashSet();
        var afterKeys = after.EnumerateObject().Select(p => p.Name).ToHashSet();

        foreach (var key in beforeKeys.Except(afterKeys))
        {
            var propPath = string.IsNullOrEmpty(path) ? key : $"{path}.{key}";
            diffs.Add($"[{propPath}] Removed");
        }

        foreach (var key in afterKeys.Except(beforeKeys))
        {
            var propPath = string.IsNullOrEmpty(path) ? key : $"{path}.{key}";
            diffs.Add($"[{propPath}] Added");
        }

        foreach (var key in beforeKeys.Intersect(afterKeys))
        {
            var propPath = string.IsNullOrEmpty(path) ? key : $"{path}.{key}";
            var beforeValue = before.GetProperty(key);
            var afterValue = after.GetProperty(key);
            ComputeDiffRecursive(beforeValue, afterValue, propPath, diffs);
        }
    }

    private static void ComputeArrayDiff(JsonElement before, JsonElement after, string path, List<string> diffs)
    {
        var beforeCount = before.GetArrayLength();
        var afterCount = after.GetArrayLength();

        if (beforeCount != afterCount)
        {
            diffs.Add($"[{path}] Array length changed: {beforeCount} -> {afterCount}");
        }

        var minLength = Math.Min(beforeCount, afterCount);
        for (int i = 0; i < minLength; i++)
        {
            var itemPath = $"{path}[{i}]";
            ComputeDiffRecursive(before[i], after[i], itemPath, diffs);
        }
    }

    private static void ComputeValueDiff(JsonElement before, JsonElement after, string path, List<string> diffs)
    {
        if (!JsonElementEquals(before, after))
        {
            diffs.Add($"[{path}] Value changed: {before.GetRawText()} -> {after.GetRawText()}");
        }
    }

    private static bool JsonElementEquals(JsonElement a, JsonElement b)
    {
        if (a.ValueKind != b.ValueKind)
            return false;

        return a.ValueKind switch
        {
            JsonValueKind.String => a.GetString() == b.GetString(),
            JsonValueKind.Number => a.GetDecimal() == b.GetDecimal(),
            JsonValueKind.True or JsonValueKind.False => a.GetBoolean() == b.GetBoolean(),
            JsonValueKind.Null => true,
            _ => a.GetRawText() == b.GetRawText(),
        };
    }

    private string? FindSnapshotById(string snapshotId)
    {
        var files = Directory.GetFiles(_historyDir, $"*{snapshotId}*{SnapshotFileExtension}");
        return files.FirstOrDefault();
    }
}
