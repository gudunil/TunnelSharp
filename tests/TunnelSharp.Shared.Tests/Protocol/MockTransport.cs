using System.Threading.Channels;
using TunnelSharp.Shared.Protocol;
using TunnelSharp.Shared.Transport;

namespace TunnelSharp.Shared.Tests.Protocol;

/// <summary>
/// 内存模拟传输层，用于单元测试
/// 通过 Channel 捕获发送的帧，通过事件模拟接收帧
/// </summary>
public sealed class MockTransport : ITransport
{
    private readonly Channel<Frame> _sentFrames;
    private readonly List<Frame> _sentFramesList = new();
    private bool _disposed;

#pragma warning disable CS0067
    /// <summary>
    /// 连接关闭事件
    /// </summary>
    public event Func<ValueTask>? OnClosed;
#pragma warning restore CS0067

    /// <summary>
    /// 帧接收事件
    /// </summary>
    public event Func<Frame, ValueTask>? OnFrameReceived;

    /// <summary>
    /// 是否已连接
    /// </summary>
    public bool IsConnected => !_disposed;

    /// <summary>
    /// 远端端点
    /// </summary>
    public string? RemoteEndPoint => "mock://test";

    /// <summary>
    /// 传输层是否已加密
    /// </summary>
    public bool IsEncrypted => false;

    /// <summary>
    /// 传输层加密类型
    /// </summary>
    public EncryptionType EncryptionType => EncryptionType.None;

    /// <summary>
    /// 已发送的帧列表
    /// </summary>
    public IReadOnlyList<Frame> SentFrames
    {
        get
        {
            lock (_sentFramesList)
            {
                return _sentFramesList.ToList();
            }
        }
    }

    /// <summary>
    /// 创建模拟传输
    /// </summary>
    public MockTransport()
    {
        _sentFrames = Channel.CreateUnbounded<Frame>();
    }

    /// <summary>
    /// 连接到远端（模拟实现，立即完成）
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public Task ConnectAsync(CancellationToken ct)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// 运行读写循环（模拟实现，立即完成）
    /// </summary>
    /// <param name="ct">取消令牌</param>
    public Task RunAsync(CancellationToken ct)
    {
        return Task.CompletedTask;
    }

    /// <summary>
    /// 发送帧，将帧记录到已发送列表
    /// </summary>
    /// <param name="frame">要发送的帧</param>
    /// <param name="ct">取消令牌</param>
    public ValueTask SendFrameAsync(Frame frame, CancellationToken ct)
    {
        lock (_sentFramesList)
        {
            _sentFramesList.Add(frame);
        }
        _sentFrames.Writer.TryWrite(frame);
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// 模拟接收帧，触发 OnFrameReceived 事件
    /// </summary>
    /// <param name="frame">模拟接收的帧</param>
    public async Task SimulateReceiveAsync(Frame frame)
    {
        if (OnFrameReceived != null)
        {
            await OnFrameReceived(frame);
        }
    }

    /// <summary>
    /// 获取已发送帧中指定类型的帧
    /// </summary>
    /// <param name="command">命令类型</param>
    /// <returns>匹配的帧列表</returns>
    public IReadOnlyList<Frame> GetSentFrames(CommandType command)
    {
        lock (_sentFramesList)
        {
            return _sentFramesList.Where(f => f.Header.Command == command).ToList();
        }
    }

    /// <summary>
    /// 获取已发送帧中包含指定标志的帧
    /// </summary>
    /// <param name="flag">标志位</param>
    /// <returns>匹配的帧列表</returns>
    public IReadOnlyList<Frame> GetSentFramesWithFlag(byte flag)
    {
        lock (_sentFramesList)
        {
            return _sentFramesList.Where(f => f.Header.HasFlag(flag)).ToList();
        }
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    public ValueTask DisposeAsync()
    {
        if (_disposed) return ValueTask.CompletedTask;
        _disposed = true;
        _sentFrames.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}
