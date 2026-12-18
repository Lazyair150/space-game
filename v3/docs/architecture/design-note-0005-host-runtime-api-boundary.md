# Design Note 0005：宿主 Runtime 与公开 API 边界

> 状态：Accepted for V1 implementation
> 日期：2026-12-06
> 适用范围：V3 作为游戏世界规则模块的第一版宿主接入

> **现状校正（2026-12-15）**：本文是 V1 宿主边界的设计记录。第 4 节“Jar 目前没有 Core 稳定 ID；V1 Runtime 以对象引用身份维护 JarId 映射”已被 ADR-0005 与当前实现替代：Core `Jar.Id` 已是稳定身份，Runtime 的 `V3JarId` 由 `Jar.Id` 派生（`src/JarSystem.V3.Runtime/V3SessionIdentityRegistry.cs:118`），快照逐只投影身份。其余接入边界仍成立。

## 背景

当前 Core 的领域对象大多是 public：World、Zone、Workbench、Jar、Execution、WorldScheduler、OrderDemand 等。World 还直接暴露 Resource/Main/Secondary/Order Zone 与多个接受 Core 对象参数的命令。Web 通过 ProjectReference 直接引用 Core。

这适合当前规则原型和测试，但不是稳定的游戏宿主边界。若游戏直接持有这些对象，Core 内部结构、固定 Zone 索引和执行实现就会成为事实上的外部 API。

另外，当前提交观察接口和快照类型是 internal；资源快照没有 JarId，WorkbenchResourceSnapshot 也没有 WorkbenchId。外部宿主需要稳定句柄与 DTO，不能把 Core 对象引用或数组索引当作持久身份。

## 决策

### 1. 第一交付形态

V3 V1 的第一接入形态为 **.NET 进程内 API**，目标宿主是 Godot .NET / C# 游戏宿主。暂不定义网络协议、C ABI 或跨语言绑定。

理由：当前 Core 是 net10.0 C# 项目；进程内 API 可以直接保持同步、确定性和低开销，不需要提前引入分布式协议。

### 2. Runtime 与 World 生命周期

- 一个 `V3WorldSession` 对应一个独立 Core World 和一个 WorldScheduler。
- 同一进程可创建多个互相隔离的 Session；不使用静态全局 World。
- Session 创建时完成初始装配和 Seal；后续装配通过公开命令执行。
- Session 使用显式推进，不启动后台线程；宿主调用 `AdvanceTick` / `AdvanceTicks`。
- Session 创建线程是唯一写入线程；其他线程只能通过宿主自行排队，把命令转交到创建线程。V1 不承诺并发写入。
- 命令和推进同步执行；结果在方法返回时确定。V1 不引入 CommandId 异步回执机制。
- Dispose 关闭 API 入口并释放 Runtime 持有的订阅/映射；不伪称 Core 当前支持持久化或恢复。

### 3. 公开边界

新增独立的 Contracts 与 Runtime 程序集：

- `JarSystem.V3.Contracts`：稳定 ID、配置、命令结果、查询 DTO、快照和公开枚举；不引用 Core。
- `JarSystem.V3.Runtime`：`V3WorldSession` 生命周期和宿主 Facade；引用 Core 与 Contracts，但公开方法签名只使用 Contracts/BCL 类型。
- `JarSystem.V3.Core`：继续作为规则实现，不被 Godot/Web 类型污染。

宿主示例和 API 契约测试只引用 Runtime/Contracts，不直接引用 Core。若 .NET 项目引用传播导致 Core 暴露，使用 NuGet 包资产边界和独立消费者构建验证；不通过随意把既有 Core 类型改为 internal 来破坏旧调用方。

### 4. 稳定身份

- API 对外使用独立 GUID 句柄：World、Workbench、Jar、Order、Execution。
- WorkbenchId 可映射到 Core WorkbenchId；Jar/Order/Execution 的 API 句柄由 Runtime 映射到 Core 对象/实例。
- Jar 目前没有 Core 稳定 ID；V1 Runtime 以对象引用身份维护 JarId 映射，不擅自改变 Jar 的领域身份规则。
- Zone 用固定语义枚举 Resource/Main/Secondary/Order 表达当前 V3 拓扑；它不是任意动态 ZoneId。
- WorkbenchId 与 Main/Secondary 槽位分离；卸载不销毁 Workbench 身份。
- Session Dispose 后句柄失效；V1 不承诺跨 Session 或跨进程复用句柄。

### 5. 命令、查询和推进

- 公开命令以稳定 ID/地址为参数，不接受 Core 对象。
- 命令返回不可变结果 DTO，包含 Accepted、稳定错误码、说明和相关实体句柄。
- 查询返回不可变 DTO 快照，不返回可变 Core 集合。
- 一次 `AdvanceTick` 调用一次现有 WorldScheduler.Tick；`AdvanceTicks(n)` 明确重复调用 n 次并返回汇总。
- 游戏帧、游戏回合和 V3 Scheduler Tick 的换算属于宿主适配策略；Runtime 不擅自把一帧等同于一个 V3 Tick。
- V1 先提供同步命令结果与版本化快照；提交事件订阅作为独立任务实现，必须覆盖所有 API 写入口，不能只暴露 Core 当前部分提交观察。

### 6. 事件和故障

- API 不将 Core 的内部 CommitEnvelope、CommitFact 或 ZoneIndex 直接暴露。
- 事件 DTO 必须使用稳定公开枚举/字符串和稳定 ID。
- 事件是提交后的通知，不是第二条写入入口。
- Observer 异常不得改变已经完成的领域命令结果；必须隔离并在诊断查询中提供。
- 当前 Core 观察器只覆盖 RunTransition；V1 API 不得据此宣称所有修改都已事件化。需要由 API 层统一包装或先完成 Core 所有写入口的提交化，再开放全量事件订阅。

### 7. 持久化

V1 暂不承诺存档/恢复。Core 当前快照是观察投影，不是恢复格式；没有经过完整一致性、版本迁移和故障恢复测试前，不把 JSON 序列化 DTO 叫作存档。

## 后果

正面：
- Godot 和其他 .NET 宿主不需要了解 Zone、Execution 或模型内部结构。
- Core 可以内部重构而不必同步修改游戏业务。
- 稳定句柄可支持宿主对象映射和 UI 引用。
- 每个 Session 的生命周期与推进由宿主控制。

代价：
- Runtime 需要维护 Core 对象与公开句柄之间的映射。
- 快照需要由 Runtime 从 Core 当前状态构建；不能直接暴露内部快照。
- 事件订阅需要额外统一，不能直接转发现有 internal observer。
- V1 暂不提供持久化与跨进程 API。

## 验收

1. Contracts 项目不引用 Core。
2. Runtime 公开 API 的签名不包含任何 Core 类型。
3. 独立消费者项目只引用 Runtime/Contracts 即可创建 Session、装配 Workbench、创建/转移 Jar、创建订单、推进 Scheduler、读取快照并 Dispose。
4. 同一 Session 的跨线程写入明确拒绝；同一线程推进结果确定。
5. 多 Session 的对象、ID、版本和故障相互隔离。
6. 任何拒绝命令不改变快照和版本。
7. API 快照包含稳定 JarId/WorkbenchId/ExecutionHandle，不使用内部 Zone 数组索引作为外部身份。
8. 文档明确 V1 不支持的持久化、并发写入和跨语言能力。
