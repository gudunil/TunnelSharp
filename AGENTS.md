# TunnelSharp AI Agents 指南

> 本文档为 AI 编程助手（如 GitHub Copilot、Cursor、Trae 等）提供项目上下文和协作指南

---

## 项目概述

**TunnelSharp** 是一个高性能内网穿透软件，采用 .NET 9/10 开发，支持 TCP/UDP/HTTP/HTTPS/WebSocket/SOCKS5 等多种代理协议，具备以下核心特性：

- **三平面架构**：控制平面、数据平面、P2P 平面分离
- **高性能传输**：基于 System.IO.Pipelines 的零拷贝数据转发
- **多协议支持**：TCP、UDP、HTTP、HTTPS、WebSocket、SOCKS5
- **安全加密**：Noise Protocol (XX/XK 模式) + TLS 1.3
- **NAT 穿透**：STUN、UDP 打洞、TURN 中继、ICE 协商
- **多服务端管理**：支持同时连接多个服务端，自动故障转移
- **可视化配置**：Blazor Hybrid (MAUI) 客户端 UI

---

## 技术栈

### 核心技术

| 领域 | 技术选型 | 版本 | 说明 |
|------|---------|------|------|
| 运行时 | .NET | 9.0/10.0 | LTS，原生 QUIC 支持 |
| 网络 I/O | System.IO.Pipelines | 内置 | 零拷贝管道 |
| 传输协议 | System.Net.Quic | 内置 | 原生多路复用 |
| 加密 | Noise.NET | 1.0+ | Noise Protocol 实现 |
| HTTP 代理 | YARP | 2.2+ | 微软官方反向代理 |
| 配置 | Tomlyn | 1.0+ | TOML 配置解析 |
| UI 框架 | Blazor Hybrid (MAUI) | 9.0+ | 跨平台原生 UI |
| MVVM | CommunityToolkit.Mvvm | 8.4+ | 消息通知、ObservableObject |
| 测试 | xUnit + FluentAssertions + NSubstitute | 最新 | 单元测试 + Mock |
| 性能测试 | BenchmarkDotNet | 0.14+ | 微基准测试 |

### 项目结构

```
TunnelSharp/
├── src/
│   ├── TunnelSharp.Shared/          # 共享库
│   │   ├── Protocol/                # 帧协议定义
│   │   ├── Crypto/                  # 加密模块
│   │   ├── Config/                  # 配置管理
│   │   ├── Memory/                  # 内存池管理
│   │   ├── Observability/           # 可观测性
│   │   └── Extensions/              # 扩展方法
│   │
│   ├── TunnelSharp.Server/          # 服务端
│   │   ├── Core/                    # 核心模块
│   │   ├── Control/                 # 控制连接
│   │   ├── Proxy/                   # 代理服务
│   │   ├── Certificates/            # 证书管理
│   │   └── Metrics/                 # 指标导出
│   │
│   ├── TunnelSharp.Client/          # 客户端
│   │   ├── Core/                    # 核心模块
│   │   ├── Control/                 # 控制连接
│   │   ├── Forwarders/              # 本地转发器
│   │   └── Transport/               # 传输层
│   │
│   ├── TunnelSharp.Client.UI/       # 客户端 UI (Blazor Hybrid)
│   ├── TunnelSharp.Management.UI/   # 服务端管理 UI (Blazor Server)
│   └── TunnelSharp.Cli/             # 命令行入口
│
├── tests/
│   ├── TunnelSharp.Shared.Tests/
│   ├── TunnelSharp.Server.Tests/
│   ├── TunnelSharp.Client.Tests/
│   └── TunnelSharp.Benchmarks/
│
├── config/
│   ├── tunnel-server.toml           # 服务端配置
│   └── tunnel-client.toml           # 客户端配置
│
├── .trae/
│   ├── rules/
│   │   ├── project_rules.md         # 项目规则
│   │   └── lessons.md               # 经验沉淀
│   └── skills/
│       └── lesson-learned/          # 错误记录技能
│
├── TECHNICAL_SPEC.md                # 技术方案文档
├── DEVELOPMENT_TASKS.md             # 开发任务清单
└── AGENTS.md                        # 本文件
```

---

## 架构设计

### 三平面架构

```
┌─────────────────────────────────────────────────────────────┐
│                      TunnelSharp 架构                        │
│                                                               │
│  ┌──────────────┐  ┌──────────────┐  ┌──────────────┐      │
│  │  控制平面     │  │  数据平面     │  │  P2P 平面     │      │
│  │              │  │              │  │              │      │
│  │ · 认证授权   │  │ · TCP 代理   │  │ · NAT 检测   │      │
│  │ · 配置下发   │  │ · UDP 代理   │  │ · 打洞连接   │      │
│  │ · 心跳保活   │  │ · HTTP 代理  │  │ · ICE 协商   │      │
│  │ · 会话管理   │  │ · HTTPS 代理 │  │ · TURN 中继  │      │
│  └──────────────┘  └──────────────┘  └──────────────┘      │
│                                                               │
│  ┌───────────────────────────────────────────────────┐      │
│  │              传输层 (Transport Layer)              │      │
│  │  TCP+Mux (帧级复用) | QUIC (原生多路) | Noise 加密  │      │
│  └───────────────────────────────────────────────────┘      │
│                                                               │
│  ┌───────────────────────────────────────────────────┐      │
│  │              基础设施层 (Infrastructure)            │      │
│  │  内存池 | 对象池 | 配置中心 | 日志 | 指标 | 插件    │      │
│  └───────────────────────────────────────────────────┘      │
└─────────────────────────────────────────────────────────────┘
```

### 帧协议格式

```
 0                   1                   2                   3
 0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1 2 3 4 5 6 7 8 9 0 1
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
|  Ver  | Flags |    Cmd        |         Stream ID             |
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
|                         Length                                |
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+
|                         Payload ...                           |
+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+-+

帧头固定 12 字节，使用 MemoryMarshal.AsRef<T> 实现零拷贝读写。
```

**命令类型**:
- `AUTH (0x01)`: 认证请求
- `AUTH_ACK (0x02)`: 认证响应
- `CONNECT (0x03)`: 建立代理连接
- `DATA (0x04)`: 数据传输
- `WINDOW (0x05)`: 流量控制窗口更新
- `PING (0x06)`: 心跳
- `PONG (0x07)`: 心跳回复
- `CONFIG (0x08)`: 配置下发
- `METRICS (0x09)`: 指标上报

---

## 代码规范

### 命名约定

```csharp
// 文件作用域命名空间 (C# 10+)
namespace TunnelSharp.Shared.Protocol;

// sealed 类优先，除非明确需要继承
public sealed class FrameReader
{
    // 异步方法以 Async 结尾
    public async ValueTask<Frame> ReadFrameAsync(CancellationToken ct)
    {
        // ...
    }
}

// readonly struct 传递小数据
public readonly struct RentedBuffer : IDisposable
{
    public Memory<byte> Memory { get; }
    public Span<byte> Span { get; }
    public void Dispose() { /* ... */ }
}

// 接口以 I 开头
public interface ITransport
{
    Task RunAsync(CancellationToken ct);
}
```

### 性能优化模式

```csharp
// ✅ 正确：使用 Span<T> 避免分配
public static ref readonly FrameHeader Parse(ReadOnlySpan<byte> span)
{
    return ref MemoryMarshal.AsRef<FrameHeader>(span);
}

// ✅ 正确：使用 ArrayPool 替代 new byte[]
byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
try
{
    // 使用 buffer
}
finally
{
    ArrayPool<byte>.Shared.Return(buffer);
}

// ✅ 正确：使用 stackalloc 处理小缓冲区
Span<byte> smallBuffer = stackalloc byte[256];

// ✅ 正确：热路径使用 ValueTask
public ValueTask<int> ReadAsync(Memory<byte> buffer)
{
    // 同步完成时避免分配
    if (_completed)
        return new ValueTask<int>(_result);
    
    return new ValueTask<int>(ReadAsyncCore(buffer));
}

// ✅ 正确：使用 Channel<T> 替代 BlockingCollection
var channel = Channel.CreateBounded<Frame>(new BoundedChannelOptions(8192)
{
    SingleWriter = true,
    SingleReader = true
});
```

### 注释规范

```csharp
/// <summary>
/// 从管道读取器中解析帧，支持跨段帧和零拷贝解析。
/// </summary>
/// <param name="reader">管道读取器实例</param>
/// <param name="ct">取消令牌</param>
/// <returns>解析成功的帧实例</returns>
/// <exception cref="InvalidDataException">帧格式无效时抛出</exception>
/// <remarks>
/// 性能优化：使用 MemoryMarshal.AsRef 实现零拷贝解析，
/// 帧头解析不产生任何堆分配。
/// </remarks>
public async ValueTask<Frame> ReadFrameAsync(PipeReader reader, CancellationToken ct)
{
    // 实现注释：先尝试读取至少 12 字节（帧头大小）
    ReadResult result = await reader.ReadAsync(ct);
    ReadOnlySequence<byte> buffer = result.Buffer;
    
    // 检查是否有足够数据
    if (buffer.Length < FrameHeader.Size)
    {
        // 标记已检查位置，等待更多数据
        reader.AdvanceTo(buffer.Start, buffer.End);
        continue;
    }
    
    // 零拷贝解析帧头
    ref readonly var header = ref FrameHeader.Parse(buffer.FirstSpan);
    
    // ...
}
```

---

## 开发工作流

### 构建与测试

```bash
# 还原依赖
dotnet restore

# 构建项目
dotnet build

# 运行单元测试
dotnet test --filter "Category!=Integration"

# 运行集成测试
dotnet test --filter "Category=Integration"

# 运行性能测试
dotnet run --project tests/TunnelSharp.Benchmarks

# 发布单文件二进制
dotnet publish src/TunnelSharp.Cli -c Release -r linux-x64 --self-contained
```

### 配置文件示例

**服务端配置** (`config/tunnel-server.toml`):
```toml
[server]
bind_addr = "0.0.0.0"
bind_port = 7000

[server.auth]
method = "dual"
token = "secure-token-here"

[[server.services]]
name = "ssh"
type = "tcp"
bind_port = 6000
```

**客户端配置** (`config/tunnel-client.toml`):
```toml
[client]
log_level = "info"

[[client.servers]]
name = "primary"
addr = "my-server.com"
port = 7000
token = "secure-token-here"

[[client.services]]
name = "ssh"
type = "tcp"
local_port = 22
```

---

## AI 协作指南

### 理解项目上下文

在协助开发时，请遵循以下原则：

1. **性能优先**: 所有网络 I/O 和数据处理代码必须考虑零拷贝和零分配
2. **安全第一**: 敏感数据（Token、密钥）不得出现在日志或错误消息中
3. **异步模式**: 使用 `ValueTask`、`CancellationToken`、`Channel<T>` 等现代异步模式
4. **内存管理**: 使用 `ArrayPool`、`stackalloc`、`Span<T>` 等避免不必要的堆分配

### 常见任务模式

#### 1. 实现新的代理协议

```csharp
// 继承基础代理类，实现协议特定逻辑
public sealed class CustomProxy
{
    private readonly Channel<ReadOnlyMemory<byte>> _inbound;
    
    public async Task HandleAsync(Stream clientStream, CancellationToken ct)
    {
        // 1. 协议握手
        await HandshakeAsync(clientStream, ct);
        
        // 2. 解析目标地址
        var target = await ParseTargetAsync(clientStream, ct);
        
        // 3. 建立隧道连接
        await using var tunnel = await _tunnelClient.OpenStreamAsync(target, ct);
        
        // 4. 双向转发（零拷贝）
        var relayTask = RelayAsync(clientStream, tunnel, ct);
        await relayTask;
    }
    
    private static async Task RelayAsync(Stream source, Stream destination, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(8192);
        try
        {
            while (true)
            {
                int read = await source.ReadAsync(buffer, ct);
                if (read == 0) break;
                await destination.WriteAsync(buffer.AsMemory(0, read), ct);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
```

#### 2. 添加新的配置项

```csharp
// 1. 在 Config 模型中添加属性
public sealed class ServerConfig
{
    [TomlProperty("new_feature_enabled")]
    public bool NewFeatureEnabled { get; set; } = false; // 默认值
    
    // 必须注释说明默认值、取值范围、单位
}

// 2. 在 ConfigValidator 中添加校验规则
public sealed class ConfigValidator
{
    public ValidationResult Validate(ServerConfig config)
    {
        var errors = new List<ValidationError>();
        
        // 添加校验逻辑
        if (config.NewFeatureEnabled && string.IsNullOrEmpty(config.RequiredField))
        {
            errors.Add(new ValidationError("RequiredField", "Required when NewFeatureEnabled is true"));
        }
        
        return new ValidationResult(errors);
    }
}

// 3. 更新 TOML 配置文件示例
// [server.new_feature]
// enabled = true
```

#### 3. 实现性能关键路径

```csharp
// 使用 BenchmarkDotNet 验证性能
[MemoryDiagnoser]
[RankColumn]
public class CriticalPathBenchmark
{
    private byte[] _data = null!;
    
    [GlobalSetup]
    public void Setup()
    {
        _data = new byte[1024];
        Random.Shared.NextBytes(_data);
    }
    
    [Benchmark(Baseline = true)]
    public void TraditionalApproach()
    {
        // 传统方式：产生分配
        var result = ProcessData(_data);
    }
    
    [Benchmark]
    public void ZeroAllocationApproach()
    {
        // 优化方式：零分配
        var result = ProcessDataZeroAlloc(_data);
    }
}

// 验证目标：
// - 帧解析：0 字节堆分配
// - 数据转发：P50 延迟 < 0.1ms
// - 单连接内存：< 50KB
```

### 错误处理模式

```csharp
// ✅ 正确：使用结构化日志
_logger.LogError(
    "Frame parsing failed: {ErrorType}, StreamId={StreamId}, Length={Length}",
    errorType,
    streamId,
    length);

// ❌ 错误：敏感数据出现在日志中
_logger.LogError("Authentication failed: token={Token}", token); // 禁止！

// ✅ 正确：使用 CryptographicOperations.FixedTimeEquals 防止时序攻击
if (CryptographicOperations.FixedTimeEquals(
    Encoding.UTF8.GetBytes(providedToken),
    Encoding.UTF8.GetBytes(_validToken)))
{
    // 认证成功
}

// ✅ 正确：边界检查
public void ProcessFrame(ReadOnlySpan<byte> data)
{
    if (data.Length < FrameHeader.Size)
        throw new InvalidDataException($"Frame too small: {data.Length} < {FrameHeader.Size}");
    
    // 安全处理
}
```

---

## 关键模块说明

### 1. 帧协议层 (`TunnelSharp.Shared/Protocol`)

**核心类**:
- `FrameHeader`: 帧头结构体，12 字节固定大小
- `FrameReader`: 从 `PipeReader` 解析帧
- `FrameWriter`: 向 `PipeWriter` 写入帧
- `Multiplexer`: 客户端侧多路复用器（奇数 StreamId）
- `Demultiplexer`: 服务端侧帧解复用器

**性能要求**:
- 帧头解析必须零分配（使用 `MemoryMarshal.AsRef`）
- 支持跨段帧（帧头/帧体跨越多个 `ReadOnlyMemory` 段）
- 流量控制窗口管理（WINDOW 帧）

### 2. 传输层 (`TunnelSharp.Shared/Transport`)

**核心接口**:
```csharp
public interface ITransport : IAsyncDisposable
{
    Task RunAsync(CancellationToken ct);
    ValueTask SendFrameAsync(Frame frame, CancellationToken ct);
    IAsyncEnumerable<Frame> ReceiveFramesAsync(CancellationToken ct);
}
```

**实现**:
- `TcpTransport`: 基于 `System.IO.Pipelines` 的 TCP 传输
- `QuicTransport`: 基于 `System.Net.Quic` 的 QUIC 传输
- `TransportSelector`: 自动选择最佳传输方式

### 3. 加密层 (`TunnelSharp.Shared/Crypto`)

**Noise Protocol 模式**:
- `Noise_XX_25519_ChaChaPoly_SHA256`: 3 次握手，双向认证
- `Noise_XK_25519_ChaChaPoly_SHA256`: 2 次握手，客户端已知服务端公钥

**使用示例**:
```csharp
var cipher = new NoiseCipher("Noise_XX_25519_ChaChaPoly_SHA256");
await cipher.HandshakeAsync(stream, localPrivateKey, remotePublicKey, isInitiator, ct);

// 加密
int encrypted = cipher.Encrypt(plaintext, ciphertext);

// 解密
int decrypted = cipher.Decrypt(ciphertext, plaintext);
```

### 4. 配置系统 (`TunnelSharp.Shared/Config`)

**特性**:
- TOML 格式配置文件
- 强类型配置模型
- 配置热重载（`FileSystemWatcher`）
- 配置校验（字段级、跨字段级）

**配置加载流程**:
```
TOML 文件 → Tomlyn 解析 → 强类型 Config → 校验器 → 默认值填充 → 配置实例
```

---

## 性能目标

| 指标 | 目标值 | 验证方法 |
|------|--------|---------|
| 帧解析延迟 | P50 < 0.1ms | BenchmarkDotNet |
| 数据转发延迟 | P50 < 0.1ms, P99 < 1ms | 压测工具 |
| 单连接内存 | < 50KB | dotnet-counters |
| 并发连接数 | > 50,000 | 逐步加压测试 |
| 吞吐量 | > 10 Gbps | iperf3 |
| GC 暂停 | < 0.5ms | dotnet-trace |
| 帧解析分配 | 0 字节 | BenchmarkDotNet |

---

## 安全规范

### 敏感数据处理

```csharp
// ✅ 正确：使用 FixedTimeEquals 防止时序攻击
if (CryptographicOperations.FixedTimeEquals(
    Encoding.UTF8.GetBytes(providedToken),
    Encoding.UTF8.GetBytes(_validToken)))
{
    // 认证成功
}

// ✅ 正确：密码使用 bcrypt 哈希
string hash = BCrypt.HashPassword(password, workFactor: 12);
bool valid = BCrypt.Verify(password, hash);

// ❌ 错误：敏感数据出现在日志中
_logger.LogInformation("User login: {Password}", password); // 禁止！

// ✅ 正确：日志脱敏
_logger.LogInformation("User login: {Username}", username);
```

### 网络输入验证

```csharp
// ✅ 正确：边界检查
public void ProcessFrame(ReadOnlySpan<byte> data)
{
    if (data.Length < FrameHeader.Size)
        throw new InvalidDataException($"Frame too small: {data.Length} < {FrameHeader.Size}");
    
    ref readonly var header = ref FrameHeader.Parse(data);
    
    // 长度校验
    if (header.Length > MaxFrameSize)
        throw new InvalidDataException($"Frame too large: {header.Length} > {MaxFrameSize}");
    
    // StreamId 范围校验
    if (header.StreamId == 0)
        throw new InvalidDataException("Invalid StreamId: 0");
}
```

---

## 测试策略

### 单元测试

```csharp
public class FrameReaderTests
{
    [Fact]
    public void Parse_ValidHeader_ReturnsCorrectFrame()
    {
        byte[] data = CreateTestFrame(CommandType.Data, 42, 100);
        ref readonly var header = ref FrameHeader.Parse(data);
        
        header.Version.Should().Be(1);
        header.Command.Should().Be(CommandType.Data);
        header.StreamId.Should().Be(42);
        header.Length.Should().Be(100);
    }
    
    [Fact]
    public void Parse_ZeroCopy_NoHeapAllocation()
    {
        byte[] data = CreateTestFrame(CommandType.Data, 1, 50);
        
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        FrameHeader.Parse(data);
        long diff = GC.GetAllocatedBytesForCurrentThread() - allocated;
        
        diff.Should().Be(0, "zero-copy parsing should not allocate");
    }
}
```

### 集成测试

```csharp
[Trait("Category", "Integration")]
public class TcpProxyIntegrationTests
{
    [Fact]
    public async Task EndToEnd_TcpProxy_ShouldRelayData()
    {
        // 1. 启动测试服务端
        await using var server = new TestServer();
        await server.StartAsync();
        
        // 2. 启动测试客户端
        await using var client = new TestClient(server.Endpoint);
        await client.ConnectAsync();
        
        // 3. 发送测试数据
        var data = new byte[1024];
        Random.Shared.NextBytes(data);
        await client.SendAsync(data);
        
        // 4. 验证接收
        var received = await client.ReceiveAsync();
        received.Should().Equal(data);
    }
}
```

---

## 常见问题

### Q1: 如何选择 TCP 还是 QUIC 传输？

**A**: 默认优先使用 QUIC，原因：
- 原生多路复用，无需自定义帧协议
- 0-RTT 连接恢复
- 无队头阻塞
- 内置加密（TLS 1.3）

TCP 作为回退选项，适用于：
- QUIC 不可用的环境
- 需要自定义加密（Noise Protocol）的场景

### Q2: 如何确保零拷贝性能？

**A**: 遵循以下原则：
1. 使用 `Span<T>` 和 `Memory<T>` 而非 `byte[]`
2. 使用 `MemoryMarshal.AsRef` 进行结构体零拷贝转换
3. 使用 `PipeReader` 和 `PipeWriter` 进行流式处理
4. 避免不必要的 `CopyTo` 操作
5. 使用 BenchmarkDotNet 验证性能

### Q3: 如何处理配置热重载？

**A**: 使用 `FileSystemWatcher` 监听配置文件变更：
```csharp
var watcher = new FileSystemWatcher(configDir, configName)
{
    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size
};
watcher.Changed += OnConfigChanged;
watcher.EnableRaisingEvents = true;

// 防抖处理
private void OnConfigChanged(object sender, FileSystemEventArgs e)
{
    _debouncer.Debounce(() => ReloadConfigAsync());
}
```

---

## 参考资源

- [技术方案文档](TECHNICAL_SPEC.md) - 完整的技术架构和实现细节
- [开发任务清单](DEVELOPMENT_TASKS.md) - 详细的开发任务拆解
- [项目规则](.trae/rules/project_rules.md) - 代码规范和最佳实践
- [经验沉淀](.trae/rules/lessons.md) - 历史错误及避免方法

---

## 更新日志

- **2026-05-03**: 初始版本，基于 TECHNICAL_SPEC.md 和 DEVELOPMENT_TASKS.md 创建
