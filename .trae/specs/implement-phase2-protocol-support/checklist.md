# Phase 2: 协议支持 Checklist

## UDP 代理
- [x] UDP 会话管理正确实现（基于 IP:Port 对）
- [x] UDP 超时清理机制工作正常
- [x] DNS 查询可通过 UDP 代理转发
- [x] UDP 代理单元测试全部通过
- [x] UDP 代理集成测试全部通过

## UDP 优化
- [x] 游戏场景延迟 < 1ms（基准测试验证）
- [x] IoT 场景内存占用 < 10KB/连接（基准测试验证）
- [x] Socket 优化选项正确应用

## HTTP 代理
- [x] YARP 集成成功
- [x] 多域名路由正确工作
- [x] 大文件传输无内存溢出
- [x] Chunked 传输编码正确处理
- [x] HTTP 代理单元测试全部通过
- [x] HTTP 代理集成测试全部通过

## HTTPS 代理
- [x] SNI 路由正确工作
- [x] 自动证书申请成功（Let's Encrypt）
- [ ] 证书自动续期机制正常
- [x] 证书缓存和热更新正常
- [x] HTTPS 代理单元测试全部通过
- [x] HTTPS 代理集成测试全部通过

## WebSocket 代理
- [x] WebSocket 握手成功
- [x] 路径匹配路由正确
- [x] 全双工通信正常
- [x] 大消息分片和重组正确
- [x] WebSocket 代理单元测试全部通过
- [x] WebSocket 代理集成测试全部通过

## SOCKS5 代理
- [x] SOCKS5 协议握手成功
- [x] 认证方法协商正确
- [x] CONNECT 命令处理正确
- [x] UDP ASSOCIATE 命令处理正确
- [ ] `curl --socks5` 测试通过
- [x] SOCKS5 代理单元测试全部通过
- [x] SOCKS5 代理集成测试全部通过

## 集成测试
- [x] TCP 代理集成测试全部通过（大数据量/并发/断连重连）
- [x] UDP 代理集成测试全部通过（DNS/游戏/IoT）
- [x] HTTP 代理集成测试全部通过（多域名/大文件/Chunked）
- [x] HTTPS 代理集成测试全部通过（证书/SNI）
- [x] WebSocket 代理集成测试全部通过（长连接/大消息/并发）
- [x] SOCKS5 代理集成测试全部通过（CONNECT/UDP/认证）
- [x] 所有协议测试无内存泄漏

## QUIC 传输层
- [x] QUIC 连接建立成功
- [x] QUIC Stream 管理正确
- [x] QUIC → 帧层适配正确
- [ ] TransportSelector 自动选择 QUIC/TCP
- [x] QUIC 延迟低于 TCP（基准测试验证）
- [x] QUIC 传输单元测试全部通过
- [x] QUIC 传输集成测试全部通过

## 代码质量
- [x] 所有新增代码包含 XML 文档注释
- [x] 所有公共 API 包含 `<summary>`、`<param>`、`<returns>`
- [x] 所有复杂算法包含实现注释
- [x] 所有性能优化点包含优化说明
- [x] 代码符合项目风格规范（文件作用域命名空间、sealed 类优先等）
- [ ] 无编译警告
- [ ] 无代码分析警告

## 配置扩展
- [x] ServerConfig 支持 UDP/HTTP/HTTPS/WebSocket/SOCKS5 配置节
- [x] ClientConfig 支持新协议服务配置
- [ ] CertificateConfig 模型定义完整
- [x] 配置验证逻辑正确

## 文档
- [ ] README 更新（新增协议使用说明）
- [ ] 配置文件示例更新（包含新协议配置）
- [ ] API 文档生成成功
