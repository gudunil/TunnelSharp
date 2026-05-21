# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## 交流语言

**所有交流和文档必须使用中文。** 代码、注释、commit message、变量名等保持英文。

---

## 项目概述

**TunnelSharp** 是一个高性能内网穿透代理工具（类似 ngrok/frp），基于 .NET 10 开发，支持 TCP/UDP/HTTP/HTTPS/WebSocket/SOCKS5 代理协议。

核心架构为**三平面分离**：控制平面（认证、配置、心跳）、数据平面（多协议代理）、P2P 平面（NAT 穿透、ICE 协商、TURN 中继）。

---

## 常用命令

```bash
# 构建
dotnet build

# 运行单元测试（排除集成测试）
dotnet test --filter "Category!=Integration"

# 运行集成测试
dotnet test --filter "Category=Integration"

# 运行性能基准测试
dotnet run --project tests/TunnelSharp.Benchmarks

# 集成测试脚本（PowerShell 7+）
./scripts/run-integration-tests.ps1 [-Configuration Debug|Release] [-Verbose] [-Filter "..."] [-Parallel] [-NoBuild]

# 发布（单文件、自包含、裁剪）
dotnet publish src/TunnelSharp.Cli -c Release -r win-x64 --self-contained
```

运行单个测试：
```bash
dotnet test --filter "FullyQualifiedName~TunnelSharp.Shared.Tests.FrameReaderTests.Parse_ValidHeader"
```

---

## 架构

### 项目依赖关系

```
TunnelSharp.Cli（CLI 入口，System.CommandLine，PublishAot）
  ├── TunnelSharp.Server → TunnelSharp.Shared
  └── TunnelSharp.Client → TunnelSharp.Shared

TunnelSharp.Client.UI（Blazor Server SSR）→ TunnelSharp.Shared
TunnelSharp.Management.UI（Blazor Server SSR，内嵌 TunnelServer）→ TunnelSharp.Shared
```

### 核心模块（TunnelSharp.Shared）

| 目录 | 职责 |
|------|------|
| `Protocol/` | 自定义帧协议：12 字节帧头（`FrameHeader`），零拷贝解析（`MemoryMarshal.AsRef<T>`），多路复用（`Multiplexer`/`Demultiplexer`） |
| `Transport/` | 传输层抽象：`TcpTransport`（Pipelines）、`TlsTransport`、`QuicTransport`，`TransportSelector` 自动选择 QUIC 优先、TCP 回退 |
| `Crypto/` | Noise Protocol 加密（XX/XK 模式）、Token/Password 认证、双因素认证 |
| `Config/` | TOML 配置解析（Tomlyn）、校验（`ConfigValidator`）、历史快照与回滚 |
| `Server/` | 服务端核心：`TunnelServer`、`ServerControlConnection`、`ProxyListenerManager`、`DataRelayer` |
| `Client/` | 客户端核心：`TunnelClient`、`ClientControlConnection`、本地代理监听 |
| `P2P/` | NAT 穿透：STUN、打洞、ICE、TURN、CGNAT 检测 |
| `Security/` | 零信任安全层：ACL、访问控制、安全审计 |
| `Memory/` | 内存池：`BufferPool`、`RentedBuffer`、对象池 |
| `ServerManagement/` | 多服务端管理、自动故障转移、重连策略、告警 |

### TunnelSharp.Server

- `Proxy/` — HTTP/HTTPS/SOCKS5/UDP/WebSocket 代理实现、路由注册
- `Certificates/` — 证书管理、ACME 客户端、SNI 解析
- `Relay/` — TURN 中继服务

### TunnelSharp.Client

- `Core/` — `ClientApp` 编排器（连接管理、健康监控、自动重连）
- `Api/` — REST API 端点（`/api/v1/`）
- `Forwarders/` — 本地 UDP 转发器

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
```

帧头固定 12 字节，使用 `StructLayout Sequential Pack=1`。命令类型：AUTH(0x01)、AUTH_ACK(0x02)、CONNECT(0x03)、DATA(0x04)、WINDOW(0x05)、PING(0x06)、PONG(0x07)、CONFIG(0x08)、METRICS(0x09)、OpenTunnel(0x0A)、CloseTunnel(0x0B)、P2pSignal(0x0C)、P2pConnect(0x0D)、Relay(0x0E)。

---

## 代码规范

### 必须遵守

- **TreatWarningsAsErrors=true**：所有警告即错误，必须修复
- **文件作用域命名空间**（C# 10+）
- **sealed 类优先**，除非明确需要继承
- **readonly struct** 传递小数据
- 异步方法必须以 `Async` 结尾
- 使用 `CancellationToken` 传播取消信号
- 热路径使用 `ValueTask` 替代 `Task`
- 使用 `Span<T>`/`Memory<T>` 避免分配
- 使用 `ArrayPool<byte>.Shared` 替代 `new byte[]`
- 使用 `stackalloc` 处理小缓冲区（≤256 字节）
- 使用 `Channel<T>` 替代 `BlockingCollection`
- 使用 `PeriodicTimer` 替代 `Timer`

### 注释规范

- **所有公共 API** 必须包含 XML 文档注释（`<summary>`/`<param>`/`<returns>`/`<exception>`）
- 复杂算法、性能优化点、帧协议字段、状态机转换、加密相关代码必须有实现注释
- 配置项必须注释说明默认值、取值范围、单位

### 安全规范

- 使用 `CryptographicOperations.FixedTimeEquals` 进行敏感数据比较
- 禁止在日志中输出 Token、密码、密钥
- 所有网络输入必须经过长度校验与边界检查

---

## 测试

- 框架：xUnit + FluentAssertions + NSubstitute
- 集成测试使用 `[Trait("Category", "Integration")]` 标记
- UI 组件测试使用 bUnit
- 性能基准测试使用 BenchmarkDotNet（`tests/TunnelSharp.Benchmarks`）
- 跳过条件测试使用 `xunit.SkippableFact`

### 性能目标

| 指标 | 目标值 |
|------|--------|
| 帧解析延迟 | P50 < 0.1ms |
| 单连接内存 | < 50KB |
| 并发连接数 | > 50,000 |
| 帧解析分配 | 0 字节 |
| GC 暂停 | < 0.5ms |

---

## 配置

- 格式：TOML（通过 Tomlyn 解析）
- 服务端配置：`config/tunnel-server.toml`
- 客户端配置：`config/tunnel-client.toml`
- CLI 入口：`tunnel server --config <path>` 或 `tunnel client --config <path>`
- UI 入口：`tunnel-server-ui --config <path>`（Management.UI，内嵌服务端 + Web 仪表盘）

---

## 关键参考文档

- `TECHNICAL_SPEC.md` — 完整技术规格（106KB）
- `DEVELOPMENT_TASKS.md` — 分阶段开发任务清单
- `AGENTS.md` — AI 协作指南（详细架构和代码示例）
- `.trae/rules/project_rules.md` — 编码规范
- `.trae/specs/` — 各阶段实现规格文档
