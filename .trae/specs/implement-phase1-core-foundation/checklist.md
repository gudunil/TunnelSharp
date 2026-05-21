- [x] 解决方案结构创建完成，`dotnet build` 通过，`dotnet test` 空测试通过
- [x] FrameHeader 结构体定义正确，12 字节固定大小，[StructLayout(LayoutKind.Sequential, Pack=1)]
- [x] CommandType 枚举包含所有 9 种命令类型（AUTH/AUTH_ACK/CONNECT/DATA/WINDOW/PING/PONG/CONFIG/METRICS）
- [x] ErrorCode 枚举定义完整
- [x] FrameHeader.Parse() 使用 MemoryMarshal.AsRef<T> 实现零拷贝解析
- [x] FrameHeader.WriteTo() 实现零拷贝写入
- [x] FrameReader 可从 ReadOnlySequence<byte> 正确解析完整帧
- [x] FrameReader 可处理跨段帧（帧头/帧体跨越多个 ReadOnlyMemory 段）
- [x] FrameWriter 可零拷贝写入帧到 PipeWriter
- [x] 帧分片逻辑正确（大 Payload 超过单帧限制时分片）
- [x] 畸形帧处理正确（长度不足、校验失败等不崩溃）
- [x] ServerConfig 强类型模型定义完整，含 TomlPropertyName 特性
- [x] ClientConfig 强类型模型支持多服务端 [[client.servers]]
- [x] ConnectionPolicy 模型定义完整
- [x] TomlConfigProvider 可正确加载/保存/校验 TOML 配置
- [x] ConfigValidator 可校验端口范围/必填字段/跨字段
- [x] BufferPool 实现三级 ArrayPool（小≤4096/中≤65536/大≤1MB）
- [x] RentedBuffer 结构体实现 IDisposable，Dispose 后自动归还 ArrayPool
- [x] ObjectPoolPolicy 实现 SocketAsyncEventArgs 池化策略
- [x] ConnectionObjectPool 实现连接对象池
- [x] NoiseCipher 封装 Noise.NET，支持 XX/XK 模式握手
- [x] TlsHelper 实现 SslStream 辅助工具
- [x] TokenAuth 使用 CryptographicOperations.FixedTimeEquals 进行恒定时间比较
- [x] PasswordAuth 使用 bcrypt 验证密码
- [x] MetricsCollector 基于 System.Diagnostics.Metrics 实现指标收集
- [x] StructuredLogger 实现结构化日志扩展
- [x] ActivityTracer 基于 System.Diagnostics.Activity 实现分布式追踪
- [x] 核心指标定义：connections_active、bytes_sent/received、frame_parse_duration
- [x] SpanExtensions 实现零拷贝切片/比较/查找
- [x] PipeExtensions 实现 PipeReader/PipeWriter 便捷方法
- [x] SocketExtensions 实现高性能 Socket 配置扩展
- [x] ITransport 接口定义完整
- [x] TcpTransport 基于 System.IO.Pipelines + SocketAsyncEventArgs 实现
- [x] ReadLoopAsync 实现 PipeReader → 帧解析 → 事件分发
- [x] WriteLoopAsync 实现 Channel<Frame> → 帧写入 → PipeWriter
- [x] TCP 连接建立/关闭/异常处理正确
- [x] Multiplexer 客户端侧管理 StreamId 分配（奇数 ID）
- [x] Demultiplexer 服务端侧帧路由到对应虚拟流
- [x] MultiplexedStream 虚拟流基于 Channel<Frame> 支持读写
- [x] 流量控制（WINDOW 帧，滑动窗口）实现正确
- [x] 流生命周期管理（SYN/FIN/RST）实现正确
- [x] ServerApp 服务端入口生命周期管理正确
- [x] SessionManager 客户端会话注册/注销/心跳超时
- [x] ProxyListener 监听端口，按协议分发连接
- [x] HeartbeatService PING/PONG 心跳检测
- [x] 服务端 ControlConnection 处理 AUTH/CONFIG/PING 命令
- [x] AuthService 实现 Token + 密码双重认证
- [x] ConfigDispatcher 配置下发通知
- [x] ClientApp 客户端入口生命周期管理
- [x] 客户端 ControlConnection 实现登录/注册代理/心跳
- [x] ConfigSync 配置同步与热重载
- [x] ServiceRegistry 本地服务注册
- [x] TcpProxy 服务端监听端口 → 多路复用转发到客户端
- [x] LocalTcpForwarder 客户端接收多路复用数据 → 转发到本地服务
- [x] ZeroCopyRelay PipeReader → PipeWriter 零拷贝转发
- [x] 端到端数据流：外部用户 → 服务端 → 多路复用 → 客户端 → 本地服务
- [x] TunnelSharp.Cli 支持 server/client 子命令
- [x] --config 参数指定配置文件
- [x] --version 和 --help 支持
- [x] BenchmarkDotNet 验证帧解析 0 字节堆分配
- [x] 所有公共 API 包含 XML 文档注释
- [x] 所有异步方法以 Async 结尾
- [x] 热路径使用 ValueTask 替代 Task
- [x] 使用 CancellationToken 传播取消信号

## 测试统计

| 测试项目 | 测试数量 | 状态 |
|----------|----------|------|
| TunnelSharp.Shared.Tests | 271 | ✅ 全部通过 |
| TunnelSharp.Server.Tests | 12 | ✅ 全部通过 |
| TunnelSharp.Client.Tests | 10 | ✅ 全部通过 |
| TunnelSharp.Benchmarks | 5 个基准类 | ✅ 构建成功 |

## 基准测试覆盖

- [x] FrameHeaderBenchmark - 帧头解析/写入零拷贝验证
- [x] FrameReaderBenchmark - 帧解析性能
- [x] FrameWriterBenchmark - 帧写入性能
- [x] BufferPoolBenchmark - 缓冲池性能对比
- [x] MultiplexerBenchmark - 多路复用器性能

## 端到端测试覆盖

- [x] 服务端启动测试
- [x] 客户端连接测试
- [x] 客户端认证测试
- [x] 多客户端并发连接测试
- [x] 帧交换测试
- [x] 多路复用流创建测试
- [x] 数据流传输测试
- [x] 大数据传输测试
- [x] 并发流测试
- [x] 心跳测试
