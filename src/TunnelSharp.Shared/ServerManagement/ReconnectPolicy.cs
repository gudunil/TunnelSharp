using Microsoft.Extensions.Logging;
using TunnelSharp.Shared.Config;

namespace TunnelSharp.Shared.ServerManagement;

/// <summary>
/// 重连策略，根据 ConnectionPolicy 计算指数退避延迟
/// </summary>
public sealed class ReconnectPolicy
{
    private readonly ConnectionPolicy _policy;
    private readonly ILogger<ReconnectPolicy> _logger;
    private readonly TimeSpan _initialDelay;
    private readonly TimeSpan _maxDelay;

    /// <summary>
    /// 创建重连策略实例
    /// </summary>
    /// <param name="policy">连接策略配置</param>
    /// <param name="logger">日志记录器</param>
    public ReconnectPolicy(ConnectionPolicy policy, ILogger<ReconnectPolicy> logger)
    {
        _policy = policy;
        _logger = logger;
        _initialDelay = ParseTimeSpan(policy.ReconnectInitialDelay);
        _maxDelay = ParseTimeSpan(policy.ReconnectMaxDelay);
    }

    /// <summary>
    /// 计算指定尝试次数的重连延迟
    /// </summary>
    /// <param name="attemptNumber">当前尝试次数（从 1 开始）</param>
    /// <returns>等待的延迟时间，如果不应重连则返回 Timeout.InfiniteTimeSpan</returns>
    public TimeSpan GetDelay(int attemptNumber)
    {
        if (!_policy.ReconnectEnabled)
        {
            _logger.LogDebug("Reconnect disabled, returning infinite delay");
            return Timeout.InfiniteTimeSpan;
        }

        if (_policy.ReconnectMaxAttempts > 0 && attemptNumber > _policy.ReconnectMaxAttempts)
        {
            _logger.LogDebug("Max attempts ({MaxAttempts}) reached at attempt {AttemptNumber}",
                _policy.ReconnectMaxAttempts, attemptNumber);
            return Timeout.InfiniteTimeSpan;
        }

        var baseDelayTicks = (long)(_initialDelay.Ticks * Math.Pow(2, attemptNumber - 1));
        var baseDelay = TimeSpan.FromTicks(baseDelayTicks);

        var cappedDelay = baseDelay > _maxDelay ? _maxDelay : baseDelay;

        var finalDelay = ApplyJitter(cappedDelay);

        _logger.LogDebug(
            "Calculated reconnect delay: {FinalDelay} (attempt={AttemptNumber}, base={BaseDelay}, capped={CappedDelay})",
            finalDelay, attemptNumber, baseDelay, cappedDelay);

        return finalDelay;
    }

    private TimeSpan ApplyJitter(TimeSpan delay)
    {
        if (!_policy.ReconnectJitter)
        {
            return delay;
        }

        var jitterMultiplier = 0.5 + Random.Shared.NextDouble() * 0.5;
        var jitteredTicks = (long)(delay.Ticks * jitterMultiplier);
        return TimeSpan.FromTicks(jitteredTicks);
    }

    private static TimeSpan ParseTimeSpan(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return TimeSpan.FromSeconds(1);
        }

        value = value.Trim().ToLowerInvariant();

        if (value.EndsWith("ms"))
        {
            var num = double.Parse(value[..^2]);
            return TimeSpan.FromMilliseconds(num);
        }

        if (value.EndsWith('s'))
        {
            var num = double.Parse(value[..^1]);
            return TimeSpan.FromSeconds(num);
        }

        if (value.EndsWith('m'))
        {
            var num = double.Parse(value[..^1]);
            return TimeSpan.FromMinutes(num);
        }

        if (double.TryParse(value, out var seconds))
        {
            return TimeSpan.FromSeconds(seconds);
        }

        return TimeSpan.Parse(value);
    }
}
