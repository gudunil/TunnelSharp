# 修复 Phase 1 / Phase 2 缺口计划

## 背景

根据对 `TECHNICAL_SPEC.md` 与代码实现的评估，Phase 1 和 Phase 2 存在以下关键缺口：

1. **QUIC 传输未完整实现** — `QuicTransport.cs` 核心方法为 `NotImplementedException`
2. **传输选择器未实现** — `TransportSelector.cs` 返回 `null`
3. **心跳命令类型与规范不一致** — 实际使用 `HEARTBEAT`，规范要求 `PING`/`PONG`
4. **部分公共 API 缺少 XML 文档注释**
5. **边界检查与日志可进一步完善**

本计划按优先级排序，逐步修复上述问题。

---

## 步骤 1: 完成 QUIC 传输实现

**目标**: 使 `QuicTransport` 达到与 `TcpTransport` 同等可用程度。

**具体工作**:
- 在 `ConnectAsync` 中调用 `QuicConnection.ConnectAsync(clientOptions)` 建立连接，打开出站流并保存 `QuicStream` 实例
- 在 `RunAsync` 中启动帧读取循环：使用 `PipeReader.Create(QuicStream)` 读取数据，通过 `FrameReader` 解析帧，触发 `OnFrameReceived`
- 在 `SendFrameAsync` 中使用 `PipeWriter.Create(QuicStream)` 写入帧，通过 `FrameWriter` 序列化
- 实现 `DisposeAsync` 关闭 `QuicConnection` 和 `QuicStream`
- 确保异常处理覆盖 `QuicException`、`OperationCanceledException`
- 添加完整 XML 文档注释

**验证方式**:
- 编译通过
- 基准测试 `QuicTransportBenchmark` 可运行（如不存在则创建骨架）

---

## 步骤 2: 完成传输选择器实现

**目标**: 实现 `TransportSelector.SelectTransportAsync` 的自动选择逻辑。

**具体工作**:
- 读取 `ClientConfig` 中的 `prefer_quic` 配置项
- 若 `prefer_quic = true`，先尝试创建 `QuicTransport` 并调用 `ConnectAsync`
  - 成功则返回 `QuicTransport`
  - 失败（`QuicException`、`TimeoutException`）则回退到 `TcpTransport`
- 若 `prefer_quic = false`，直接返回 `TcpTransport`
- 添加连接超时控制（建议 5 秒）
- 添加日志记录选择结果
- 添加完整 XML 文档注释

**验证方式**:
- 编译通过
- 单元测试覆盖 QUIC 优先、TCP 回退、TCP 直接三种场景

---

## 步骤 3: 统一心跳命令类型

**目标**: 将心跳机制从 `HEARTBEAT` 改为 `PING`/`PONG`，与 `TECHNICAL_SPEC.md` 保持一致。

**具体工作**:
- 在 `ClientControlConnection` 中：
  - `SendHeartbeatAsync` 发送 `CommandType.Ping` 而非 `Heartbeat`
  - `HandleHeartbeatAsync` 改为 `HandlePingAsync`，收到 `Ping` 后回复 `Pong`
- 在 `ServerControlConnection` 中：
  - 心跳处理分支从 `Heartbeat` 改为 `Ping`
  - 收到 `Ping` 后回复 `Pong`
  - 心跳超时检测逻辑保持不变（30s 发送 / 90s 超时）
- 检查 `CommandType` 枚举，保留 `Heartbeat` 但标记为 `[Obsolete]` 或注释说明已弃用
- 更新相关单元测试和基准测试中的命令类型引用

**验证方式**:
- 编译通过
- 端到端测试 `EndToEndTests` 通过

---

## 步骤 4: 补充 XML 文档注释

**目标**: 为所有公共 API 补充符合项目规则的 XML 文档注释。

**具体工作**:
- `ProxyListenerManager` 及其相关类型（`ProxyListenerEntry`、`ProxyListenerResult`）
- `DataRelayer` 的公共构造函数和方法
- `ClientControlConnection` 的公共事件和方法
- `ServerControlConnection` 的公共属性和方法
- `ProxyStream`、`LocalProxyConnection`、`ProxyMonitor`、`ProxySnapshot`
- `BufferPool`、`ConnectionObjectPool<T>`、`RentedBuffer`
- `MetricsCollector`、`StructuredLogger`、`ActivityTracer`

**规范要求**:
- 所有公共 API 必须包含 `<summary>`、`<param>`、`<returns>`、`<exception>`
- 性能优化点必须注释说明优化原因与预期效果
- 状态机转换必须注释说明转换条件

**验证方式**:
- 编译时无 CS1591（缺少 XML 注释）警告

---

## 步骤 5: 完善异常处理与日志

**目标**: 增强关键路径的异常处理和结构化日志。

**具体工作**:
- `ClientControlConnection.HandleAuthResponseAsync`:
  - 认证失败时记录结构化日志（脱敏，不输出 token）
- `DataRelayer`:
  - `SocketException` 不静默吞掉，改为 `_logger.LogWarning` 记录异常类型和流 ID
  - 连接关闭时记录持续时间、收发字节数
- `LocalProxyConnection`:
  - 同样增加异常日志和连接统计日志
- `Multiplexer` / `Demultiplexer`:
  - 流创建/关闭/重置时增加 Debug 级别日志

**验证方式**:
- 编译通过
- 运行单元测试确认无异常泄漏

---

## 步骤 6: 运行基准测试与单元测试验证

**目标**: 确保修复后性能目标仍然达标。

**具体工作**:
- 运行 `dotnet build` 全量编译
- 运行 `dotnet test --filter "Category!=Integration"` 单元测试
- 运行 `dotnet run --project tests/TunnelSharp.Benchmarks` 基准测试
- 检查关键指标：
  - 帧解析零分配
  - 数据转发延迟
  - 缓冲池 Rent/Return 性能

**验证方式**:
- 构建成功
- 单元测试通过率 > 95%
- 基准测试无异常退出

---

## 执行顺序

```
步骤 1 → 步骤 2 → 步骤 3 → 步骤 4 → 步骤 5 → 步骤 6
```

前三个步骤有依赖关系（传输选择器依赖 QUIC 传输，心跳修改涉及控制连接），后三个步骤可相对独立执行。

---

## 风险与回退

| 风险 | 应对措施 |
|---|---|
| QUIC API 在 .NET 9 中有变更 | 查阅 .NET 9 官方文档，使用 `System.Net.Quic` 的 LTS API |
| 心跳命令类型修改破坏现有测试 | 同步更新测试代码，确保端到端测试覆盖 |
| XML 注释补充导致编译警告激增 | 分批次补充，每次编译验证 |
| 基准测试环境不支持 QUIC | 跳过 QUIC 基准测试，仅验证编译和 TCP 路径 |
