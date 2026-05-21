namespace TunnelSharp.Shared.Collections;

/// <summary>
/// 线程安全的固定容量循环缓冲区（环形缓冲区）。
/// 当缓冲区满时，新添加的元素会覆盖最旧的元素。
/// 适用于健康监控等需要保留最近 N 条记录的场景。
/// </summary>
/// <typeparam name="T">缓冲区元素类型</typeparam>
public sealed class CircularBuffer<T> : IEnumerable<T>
{
    private readonly T[] _buffer;
    private readonly object _lock = new();
    private int _head;
    private int _count;

    /// <summary>
    /// 初始化指定容量的循环缓冲区。
    /// </summary>
    /// <param name="capacity">缓冲区容量，必须大于 0</param>
    /// <exception cref="ArgumentOutOfRangeException">当 capacity 小于等于 0 时抛出</exception>
    public CircularBuffer(int capacity)
    {
        if (capacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be greater than zero.");
        }

        _buffer = new T[capacity];
        Capacity = capacity;
    }

    /// <summary>
    /// 获取缓冲区的固定容量。
    /// </summary>
    public int Capacity { get; }

    /// <summary>
    /// 获取当前缓冲区中的元素数量。
    /// </summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _count;
            }
        }
    }

    /// <summary>
    /// 获取指定索引处的元素。
    /// 索引 0 表示最旧的元素，索引 Count-1 表示最新的元素。
    /// </summary>
    /// <param name="index">从零开始的索引</param>
    /// <returns>指定位置的元素</returns>
    /// <exception cref="ArgumentOutOfRangeException">当索引超出范围时抛出</exception>
    public T this[int index]
    {
        get
        {
            lock (_lock)
            {
                if (index < 0 || index >= _count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index), "Index is out of range.");
                }

                return _buffer[(_head + index) % Capacity];
            }
        }
    }

    /// <summary>
    /// 向缓冲区添加一个元素。
    /// 当缓冲区已满时，最旧的元素将被覆盖。
    /// </summary>
    /// <param name="item">要添加的元素</param>
    public void Add(T item)
    {
        lock (_lock)
        {
            _buffer[(_head + _count) % Capacity] = item;

            if (_count < Capacity)
            {
                _count++;
            }
            else
            {
                _head = (_head + 1) % Capacity;
            }
        }
    }

    /// <summary>
    /// 计算缓冲区中所有数值元素的平均值。
    /// 仅支持 double 类型，其他类型将抛出异常。
    /// </summary>
    /// <returns>元素的平均值；缓冲区为空时返回 0</returns>
    /// <exception cref="InvalidOperationException">当 T 不是 double 类型时抛出</exception>
    public double Average()
    {
        if (typeof(T) != typeof(double))
        {
            throw new InvalidOperationException("Average() is only supported for CircularBuffer<double>.");
        }

        lock (_lock)
        {
            if (_count == 0)
            {
                return 0;
            }

            double sum = 0;
            for (int i = 0; i < _count; i++)
            {
                var item = _buffer[(_head + i) % Capacity];
                if (item is not null)
                {
                    sum += (double)(object)item;
                }
            }

            return sum / _count;
        }
    }

    /// <summary>
    /// 返回枚举器，按从最旧到最新的顺序遍历元素。
    /// </summary>
    /// <returns>枚举器实例</returns>
    public IEnumerator<T> GetEnumerator()
    {
        T[] snapshot;
        int count;

        lock (_lock)
        {
            snapshot = new T[_count];
            for (int i = 0; i < _count; i++)
            {
                snapshot[i] = _buffer[(_head + i) % Capacity];
            }
            count = _count;
        }

        for (int i = 0; i < count; i++)
        {
            yield return snapshot[i];
        }
    }

    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
}
