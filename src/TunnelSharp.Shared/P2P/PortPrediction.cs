namespace TunnelSharp.Shared.P2P;

/// <summary>
/// 端口预测模式，描述 NAT 端口分配规律
/// </summary>
public enum PortPattern
{
    /// <summary>线性模式：端口增量恒定，可预测下一个映射端口</summary>
    Linear,

    /// <summary>随机模式：端口增量无规律，无法可靠预测</summary>
    Random
}

/// <summary>
/// 端口预测结果，包含预测端口、范围和置信度
/// </summary>
public readonly struct PortPrediction
{
    /// <summary>预测的下一个映射端口</summary>
    public int PredictedPort { get; init; }

    /// <summary>预测端口范围下限</summary>
    public int RangeMin { get; init; }

    /// <summary>预测端口范围上限</summary>
    public int RangeMax { get; init; }

    /// <summary>预测置信度，范围 0.0-1.0</summary>
    public float Confidence { get; init; }

    /// <summary>检测到的端口分配模式</summary>
    public PortPattern Pattern { get; init; }

    /// <summary>
    /// 创建端口预测结果
    /// </summary>
    /// <param name="predictedPort">预测的下一个映射端口</param>
    /// <param name="rangeMin">预测端口范围下限</param>
    /// <param name="rangeMax">预测端口范围上限</param>
    /// <param name="confidence">预测置信度 0.0-1.0</param>
    /// <param name="pattern">端口分配模式</param>
    public PortPrediction(int predictedPort, int rangeMin, int rangeMax, float confidence, PortPattern pattern)
    {
        PredictedPort = predictedPort;
        RangeMin = rangeMin;
        RangeMax = rangeMax;
        Confidence = Math.Clamp(confidence, 0f, 1f);
        Pattern = pattern;
    }

    /// <summary>返回端口预测结果的字符串表示</summary>
    public override readonly string ToString() =>
        $"PortPrediction(Port={PredictedPort}, Range=[{RangeMin}-{RangeMax}], Confidence={Confidence:F2}, Pattern={Pattern})";
}
