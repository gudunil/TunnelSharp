# TunnelSharp 项目规则

## 1. 技术栈

- **运行时**：.NET 9 (LTS)
- **网络 I/O**：System.IO.Pipelines、System.Net.Quic
- **加密**：Noise Protocol (Noise.NET)
- **HTTP 代理**：YARP (Microsoft.ReverseProxy)
- **Web UI**：Blazor Server / Blazor Hybrid (MAUI)
- **MVVM**：CommunityToolkit.Mvvm
- **配置**：TOML (Tomlyn)
- **内存池**：ArrayPool + ObjectPool
- **日志**：Microsoft.Extensions.Logging
- **JSON**：System.Text.Json（Source Generator）
- **测试**：xUnit + FluentAssertions + NSubstitute + BenchmarkDotNet

## 2. 代码风格

- 使用文件作用域命名空间（C# 10+）
- 优先使用 `sealed` 类，除非明确需要继承
- 优先使用 `readonly struct` 传递小数据
- 热路径使用 `ValueTask` 替代 `Task`
- 异步方法必须以 `Async` 结尾
- 使用 `CancellationToken` 传播取消信号
- 优先使用 `Span<T>` / `Memory<T>` 避免分配
- 使用 `ArrayPool<byte>.Shared` 替代 `new byte[]`
- 使用 `stackalloc` 处理小缓冲区（≤256 字节）
- 使用 `string.Create` 替代字符串拼接
- 使用 `PeriodicTimer` 替代 `Timer`
- 使用 `Channel<T>` 替代 `BlockingCollection`
- 使用 `ConcurrentDictionary` / `ConcurrentQueue` 处理并发集合
- 使用 `Interlocked` / `Volatile` 处理原子操作
- 使用 `GC.TryStartNoGCRegion` 在关键路径避免 GC（谨慎使用）

## 3. 注释规范（强制）

- **所有公共 API** 必须包含 XML 文档注释（`<summary>`、`<param>`、`<returns>`、`<exception>`）
- **所有复杂算法** 必须包含实现注释，说明思路与关键步骤
- **所有性能优化点** 必须注释说明优化原因与预期效果
- **所有 TODO / FIXME** 必须包含创建者、日期、预期解决时间
- **帧协议字段** 必须注释说明二进制格式与含义
- **状态机转换** 必须注释说明转换条件
- **加密相关代码** 必须注释说明安全假设与威胁模型
- **配置项** 必须注释说明默认值、取值范围、单位

## 4. 项目结构

```
src/
  TunnelSharp.Shared/     -- 共享库（协议、加密、配置、内存、可观测性）
  TunnelSharp.Server/     -- 服务端（核心、控制、代理、中继、管理、指标、多租户）
  TunnelSharp.Client/     -- 客户端（核心、控制、服务端管理、代理、P2P、传输、UI、插件）
  TunnelSharp.Cli/        -- 命令行入口
tests/
  TunnelSharp.Shared.Tests/
  TunnelSharp.Server.Tests/
  TunnelSharp.Client.Tests/
  TunnelSharp.Benchmarks/
plugins/
  TunnelSharp.Plugin.Sample/
config/
  tunnel-server.toml
  tunnel-client.toml
```

## 5. 安全规范

- 使用 `CryptographicOperations.FixedTimeEquals` 进行敏感数据比较
- 使用 `BCrypt` 进行密码哈希
- 禁止在日志中输出 Token、密码、密钥
- 禁止提交密钥到版本控制
- 使用 `SslStream` / `QuicConnection` 时强制验证证书
- 所有网络输入必须经过长度校验与边界检查
- 使用 `ValidateNever` 标记不可信输入

## 6. 性能规范

- 帧解析必须零分配（使用 `MemoryMarshal.AsRef<T>`）
- Pipeline 转发必须零拷贝
- 加密层尽量零拷贝
- 单连接内存占用 < 50KB
- GC 暂停 < 0.5ms
- 使用 `BenchmarkDotNet` 验证性能关键路径

## 7. 测试规范

- 单元测试覆盖率 > 80%
- 性能关键路径必须有基准测试
- 安全相关代码必须有渗透测试用例
- 使用 `Category=Integration` 标记集成测试
- CI 必须运行：Build → Unit Tests → Integration Tests → Benchmarks → Security Scan
