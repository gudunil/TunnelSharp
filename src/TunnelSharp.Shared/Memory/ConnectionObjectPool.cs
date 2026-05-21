using System.Net.Sockets;
using Microsoft.Extensions.ObjectPool;

namespace TunnelSharp.Shared.Memory;

/// <summary>
/// 连接对象池，管理可复用的连接相关对象
/// </summary>
public sealed class ConnectionObjectPool
{
    private readonly DefaultObjectPool<SocketAsyncEventArgs> _socketArgsPool;
    private readonly BufferPool _bufferPool;

    /// <summary>
    /// 创建连接对象池
    /// </summary>
    /// <param name="bufferPool">缓冲区池</param>
    /// <param name="maxRetained">最大保留对象数</param>
    public ConnectionObjectPool(BufferPool bufferPool, int maxRetained = 1024)
    {
        _bufferPool = bufferPool;
        var policy = new SocketAsyncEventArgsPoolPolicy();
        _socketArgsPool = new DefaultObjectPool<SocketAsyncEventArgs>(policy, maxRetained);
    }

    /// <summary>
    /// 获取 SocketAsyncEventArgs
    /// </summary>
    /// <returns>从池中获取的 SocketAsyncEventArgs</returns>
    public SocketAsyncEventArgs RentSocketArgs() => _socketArgsPool.Get();

    /// <summary>
    /// 归还 SocketAsyncEventArgs
    /// </summary>
    /// <param name="args">要归还的 SocketAsyncEventArgs</param>
    public void ReturnSocketArgs(SocketAsyncEventArgs args) => _socketArgsPool.Return(args);

    /// <summary>
    /// 获取缓冲区池
    /// </summary>
    public BufferPool BufferPool => _bufferPool;
}
