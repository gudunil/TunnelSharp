using System.Net.Sockets;
using Microsoft.Extensions.ObjectPool;

namespace TunnelSharp.Shared.Memory;

/// <summary>
/// SocketAsyncEventArgs 对象池策略
/// </summary>
public sealed class SocketAsyncEventArgsPoolPolicy : IPooledObjectPolicy<SocketAsyncEventArgs>
{
    private readonly Action<SocketAsyncEventArgs>? _completedCallback;

    /// <summary>
    /// 创建池策略
    /// </summary>
    /// <param name="completedCallback">异步操作完成回调</param>
    public SocketAsyncEventArgsPoolPolicy(Action<SocketAsyncEventArgs>? completedCallback = null)
    {
        _completedCallback = completedCallback;
    }

    /// <summary>
    /// 创建新的 SocketAsyncEventArgs 实例
    /// </summary>
    /// <returns>新创建的 SocketAsyncEventArgs</returns>
    public SocketAsyncEventArgs Create()
    {
        var args = new SocketAsyncEventArgs();
        if (_completedCallback != null)
        {
            args.Completed += (sender, e) => _completedCallback(e);
        }
        return args;
    }

    /// <summary>
    /// 归还时重置 SocketAsyncEventArgs
    /// </summary>
    /// <param name="obj">要归还的 SocketAsyncEventArgs</param>
    /// <returns>是否可以归还到池中</returns>
    public bool Return(SocketAsyncEventArgs obj)
    {
        if (obj.DisconnectReuseSocket || obj.SocketError != SocketError.Success)
        {
            obj.Dispose();
            return false;
        }
        return true;
    }
}
