using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace TunnelSharp.Shared.P2P;

/// <summary>
/// 端口预测器，通过收集多个 STUN 映射样本来分析 NAT 端口分配规律
/// 支持检测线性模式（恒定增量）和随机模式（不可预测）
/// </summary>
public sealed class PortPredictor
{
    private readonly StunClient _stunClient;
    private readonly ILogger _logger;
    private readonly List<int> _mappedPorts = [];
    private PortPattern _detectedPattern = PortPattern.Random;
    private int _averageDelta;
    private float _confidence;
    private int _lastPort;

    /// <summary>
    /// 创建端口预测器
    /// </summary>
    /// <param name="stunClient">STUN 客户端实例，用于获取映射端口</param>
    /// <param name="logger">日志记录器</param>
    /// <exception cref="ArgumentNullException">stunClient 或 logger 为 null 时抛出</exception>
    public PortPredictor(StunClient stunClient, ILogger<PortPredictor> logger)
    {
        _stunClient = stunClient ?? throw new ArgumentNullException(nameof(stunClient));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>
    /// 收集多个 STUN 映射样本，用于分析端口分配规律
    /// 每次使用新的本地端口向 STUN 服务器查询映射端口
    /// </summary>
    /// <param name="localPort">起始本地端口号（实际使用随机端口以确保独立性）</param>
    /// <param name="sampleCount">需要收集的样本数量，建议 5-10 个</param>
    /// <param name="ct">取消令牌</param>
    /// <returns>收集到的映射端口列表</returns>
    /// <exception cref="ArgumentOutOfRangeException">sampleCount 小于 2 时抛出</exception>
    public async Task<IReadOnlyList<int>> CollectMappingSamplesAsync(int localPort, int sampleCount, CancellationToken ct)
    {
        if (sampleCount < 2)
            throw new ArgumentOutOfRangeException(nameof(sampleCount), "At least 2 samples are required");

        _mappedPorts.Clear();
        _detectedPattern = PortPattern.Random;
        _averageDelta = 0;
        _confidence = 0f;

        for (int i = 0; i < sampleCount; i++)
        {
            try
            {
                using var udp = new UdpClient(0);
                udp.Client.ReceiveTimeout = 5000;

                var request = StunMessage.CreateBindingRequest();
                var data = request.Serialize();

                var serverEndpoint = GetServerEndpoint();
                await udp.SendAsync(data.AsMemory(), serverEndpoint, ct);

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(TimeSpan.FromSeconds(5));

                var result = await udp.ReceiveAsync(cts.Token);
                var response = StunMessage.Deserialize(result.Buffer);

                if (response.MessageType == StunMessageType.BindingResponse &&
                    request.TransactionId.AsSpan().SequenceEqual(response.TransactionId.AsSpan()))
                {
                    var mapped = response.GetMappedEndpoint();
                    if (mapped is not null)
                    {
                        _mappedPorts.Add(mapped.Port);
                        _lastPort = mapped.Port;
                        _logger.LogDebug("Collected mapping sample {Index}/{Total}: local -> {MappedPort}",
                            i + 1, sampleCount, mapped.Port);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Failed to collect mapping sample {Index}/{Total}", i + 1, sampleCount);
            }

            if (i < sampleCount - 1)
            {
                await Task.Delay(100, ct);
            }
        }

        if (_mappedPorts.Count >= 2)
        {
            AnalyzePattern();
        }

        _logger.LogInformation(
            "Port mapping analysis: Pattern={Pattern}, Confidence={Confidence:F2}, Samples={Count}",
            _detectedPattern, _confidence, _mappedPorts.Count);

        return _mappedPorts.AsReadOnly();
    }

    /// <summary>
    /// 基于已收集的样本预测下一个映射端口
    /// </summary>
    /// <returns>端口预测结果，包含预测端口、范围和置信度</returns>
    /// <exception cref="InvalidOperationException">尚未收集足够样本时抛出</exception>
    public PortPrediction PredictNextPort()
    {
        if (_mappedPorts.Count < 2)
            throw new InvalidOperationException("At least 2 mapping samples are required before prediction");

        if (_detectedPattern == PortPattern.Random)
        {
            return new PortPrediction(
                predictedPort: 0,
                rangeMin: 1024,
                rangeMax: 65535,
                confidence: _confidence,
                pattern: PortPattern.Random);
        }

        var predictedPort = _lastPort + _averageDelta;
        var rangeMin = Math.Max(1024, predictedPort - (int)(Math.Abs(_averageDelta) * 0.5));
        var rangeMax = Math.Min(65535, predictedPort + (int)(Math.Abs(_averageDelta) * 0.5));

        return new PortPrediction(
            predictedPort: predictedPort,
            rangeMin: rangeMin,
            rangeMax: rangeMax,
            confidence: _confidence,
            pattern: _detectedPattern);
    }

    /// <summary>
    /// 获取当前端口预测的置信度
    /// </summary>
    /// <returns>置信度值，范围 0.0-1.0</returns>
    public float GetPredictionConfidence() => _confidence;

    /// <summary>
    /// 使用已知的映射端口列表分析端口分配规律（用于测试）
    /// </summary>
    /// <param name="ports">已知的映射端口列表</param>
    internal void AnalyzeFromPorts(IReadOnlyList<int> ports)
    {
        _mappedPorts.Clear();
        _mappedPorts.AddRange(ports);
        if (ports.Count > 0)
            _lastPort = ports[^1];
        if (ports.Count >= 2)
            AnalyzePattern();
    }

    private void AnalyzePattern()
    {
        if (_mappedPorts.Count < 2)
        {
            _detectedPattern = PortPattern.Random;
            _confidence = 0f;
            return;
        }

        var deltas = new int[_mappedPorts.Count - 1];
        for (int i = 1; i < _mappedPorts.Count; i++)
        {
            deltas[i - 1] = _mappedPorts[i] - _mappedPorts[i - 1];
        }

        var avgDelta = (int)deltas.Average(d => (double)d);
        var variance = deltas.Average(d => Math.Pow(d - avgDelta, 2));
        var stdDev = (float)Math.Sqrt(variance);

        var avgAbsDelta = Math.Max(1, Math.Abs(avgDelta));
        var coefficientOfVariation = stdDev / avgAbsDelta;

        if (coefficientOfVariation < 0.3f && deltas.All(d => d > 0))
        {
            _detectedPattern = PortPattern.Linear;
            _averageDelta = avgDelta;
            _confidence = Math.Clamp(1f - coefficientOfVariation, 0.5f, 0.95f);
        }
        else if (coefficientOfVariation < 0.5f && deltas.All(d => d > 0))
        {
            _detectedPattern = PortPattern.Linear;
            _averageDelta = avgDelta;
            _confidence = Math.Clamp(0.7f - coefficientOfVariation, 0.2f, 0.5f);
        }
        else
        {
            _detectedPattern = PortPattern.Random;
            _averageDelta = 0;
            _confidence = Math.Clamp(0.1f, 0f, 0.2f);
        }

        _logger.LogDebug(
            "Pattern analysis: AvgDelta={AvgDelta}, StdDev={StdDev:F1}, CV={CV:F2}, Pattern={Pattern}",
            avgDelta, stdDev, coefficientOfVariation, _detectedPattern);
    }

    private IPEndPoint GetServerEndpoint()
    {
        var field = typeof(StunClient).GetField("_servers",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        if (field?.GetValue(_stunClient) is IPEndPoint[] servers && servers.Length > 0)
            return servers[0];

        return new IPEndPoint(IPAddress.Parse("64.233.177.127"), 19302);
    }
}
