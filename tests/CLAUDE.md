# CLAUDE.md — tests/ 目录

> 上层规则参见根目录 `CLAUDE.md`，所有交流和文档使用中文。

## 测试项目说明

| 项目 | 测试范围 |
|------|---------|
| `TunnelSharp.Shared.Tests` | 协议、加密、传输、配置、P2P、安全、内存、事件总线、可观测性、服务端管理 |
| `TunnelSharp.Server.Tests` | HTTP/SOCKS5/UDP/WebSocket 代理、DataRelayer、证书、中继 |
| `TunnelSharp.Client.Tests` | 客户端控制连接、TunnelClient、ProxyStream、REST API、UI 组件（bUnit） |
| `TunnelSharp.Benchmarks` | 帧头/帧读写/多路复用/BufferPool/传输/UDP 的 BenchmarkDotNet 基准测试 |

## 运行方式

```bash
# 全部单元测试
dotnet test --filter "Category!=Integration"

# 全部集成测试
dotnet test --filter "Category=Integration"

# 单个测试项目
dotnet test tests/TunnelSharp.Shared.Tests

# 单个测试方法
dotnet test --filter "FullyQualifiedName~FrameReaderTests.Parse_ValidHeader"

# 性能基准测试
dotnet run --project tests/TunnelSharp.Benchmarks -c Release
```

## 测试约定

- 使用 **xUnit** + **FluentAssertions** + **NSubstitute**
- 集成测试必须标记 `[Trait("Category", "Integration")]`
- 内存泄漏测试标记 `[Trait("Category", "Memory")]`
- 性能测试标记 `[Trait("Category", "Performance")]`
- 条件跳过使用 `xunit.SkippableFact`（如跳过无 QUIC 支持的环境）
- UI 组件测试使用 **bUnit**
- 性能基准测试使用 **BenchmarkDotNet**，必须加 `[MemoryDiagnoser]`
- 测试项目通过 `<IsTestProject>true</IsTestProject>` 标识，不参与发布裁剪
