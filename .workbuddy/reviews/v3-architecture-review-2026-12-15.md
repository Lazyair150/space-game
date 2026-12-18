# JarSystem V3 架构理解与审查报告

- 审查对象：`v3/`（仅此目录，不涉及 `space/`、`fps-world/` 等其它目录）
- 审查日期：2026-12-15
- 方法：只读代码与文档；按职责/所有权、功能/能力、数据流转三视角推导分层；每条结论挂 `路径:行号`
- 边界：未编译、未运行测试、未修改任何源码

## 【项目总览】

JarSystem V3 是 C#/.NET 10 的**资源转化规则引擎**：固定四区（Resource/Main/Secondary/Order）、A/B 两条路线、Fill/Drain/Reshape 三种原子操作、一 Jar 一次操作、每工作台一条 FIFO 队列；可配置容量、形状目录、液性集与初始资源。它对外以 `Contracts` DTO + `Runtime.V3WorldSession` 暴露，`Web` 是第二个宿主（HTTP + 控制台 + 供给/仿真），`samples/` 是最小接入。成熟度上：核心语义、差分求解、移动通道、提交观察契约、公开面快照测试均已落地；四份核心 ADR（0006–0009）仍处“待评审”，持久化与节点化明确不做。

## 【技术栈】

| 项 | 事实 | 证据 |
|---|---|---|
| 语言 / 运行时 | C#，`net10.0`，`Nullable=enable`、`ImplicitUsings=enable` | `v3/Directory.Build.props:5-11`、`v3/src/JarSystem.V3.Core/JarSystem.V3.Core.csproj:3` |
| 构建纪律 | `TreatWarningsAsErrors=true`、`EnforceCodeStyleInBuild=true`、`Deterministic=true` | `v3/Directory.Build.props:8-11` |
| 外部依赖 | 生产四个程序集零 NuGet 依赖；仅测试引用 `xunit.v3 4.0.1` | `v3/tests/JarSystem.V3.Tests/JarSystem.V3.Tests.csproj:9-12` |
| 通信 / 宿主 | ASP.NET Core Minimal API，固定 `http://127.0.0.1:5080`，camelCase + `JsonStringEnumConverter` | `v3/src/JarSystem.V3.Web/Program.cs:6-15` |
| 存储 | 无持久化；Core 不负责存档，快照只是观察，重放=种子+命令日志+推进计数 | `v3/docs/architecture/adr-0013-persistence-scope.md:12-18` |
| 并发模型 | Session 创建线程唯一读写；Web 用单 owner 线程串行化 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:35,709-718`、`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:45-81` |
| 版本 | `1.0.0-preview.23`，公开面由反射快照测试锁定 | `v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:458-464`、`v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:38-80` |

## 【分层架构】

本项目按三视角交叉推导为 **5 层**：自上而下为宿主接入与供给、会话门面与投影、订单过程与求解、物理世界与提交；`Contracts` 是横跨宿主与引擎的公开契约层（不是运行阶段，而是唯一数据语言与版本边界）。推导依据：`Core.Domain` 不引用 `Solving`、`Solving` 引用 `Domain`（命名空间 grep 结果），`Runtime` 是唯一同时承载 Core 并面向宿主的门面（`v3/src/JarSystem.V3.Runtime/JarSystem.V3.Runtime.csproj:6-7`），`Web` 只引用 Contracts+Runtime（`v3/src/JarSystem.V3.Web/JarSystem.V3.Web.csproj:7-8`）。同层并排：L1 的 HTTP/Dispatcher/供给是同一接入阶段的不同通道；L4 的区/工作台/提交管线/移动通道/队列是物理状态拥有的并列模块。

### L1 宿主接入与供给层

| 层级 | 职责 | 能力 | 数据变换 | 证据 |
|---|---|---|---|---|
| L1 宿主接入与供给层 | 拥有 HTTP 边界、UI 投影、供给与连续仿真，不拥有规则状态 | 38 条 HTTP 路由；控制台；供给累积与背压；显式周期仿真 | HTTP/UI 意图 → Runtime 命令；供给累积 → `AddJar/AddLiquid` | `v3/src/JarSystem.V3.Web/Program.cs:21-25`、`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:54-104`、`v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:50-96` |

- `V3SessionDispatcher` 把任意 ASP.NET 请求线程的调用入队到创建 Session 的 owner 线程，并同步等待结果；所有 Web 路由统一经它访问 Runtime → `v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:54-81`。
- `ResourceSupplyEngine` 不持有 World 对象，只通过 `V3WorldSession` 公开命令交付；Jar 身份由 `(引擎随机数, producerId, sequence)` 哈希稳定生成 → `v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:94,50-54`。
- 连续仿真顺序固定为“先供给一个周期，再推进一个调度 tick” → `v3/src/JarSystem.V3.Web/WorldSimulationRunner.cs:91-97`。

### L2 会话门面与投影层

| 层级 | 职责 | 能力 | 数据变换 | 证据 |
|---|---|---|---|---|
| L2 会话门面与投影层 | 持有会话生命周期、句柄注册表、提交缓冲、线程亲和；独占 Core 访问 | 23 个方法 + 5 个属性 + `StateChanged`；快照/执行事件/提交记录三类只读投影 | Contracts 命令 ↔ Core 调用；Core 状态/事件 → 稳定 DTO | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:89-107,425-534`、`v3/src/JarSystem.V3.Runtime/V3SnapshotProjector.cs:28-46`、`v3/src/JarSystem.V3.Runtime/V3ExecutionEventProjector.cs:22-159` |

- Runtime 只导出 `V3WorldSession` 一个公开类型，其余映射/投影/解析/注册表全部 `internal` → `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:12`、`v3/src/JarSystem.V3.Runtime/V3SnapshotProjector.cs:12`。
- 跨线程与重入在门面统一拒绝：`WrongThread`、`ReentrantMutation`、`Disposed`、`WorldFaulted` → `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:709-718`。
- 形状名到整型编号的校验/翻译集中在 `V3ContractMapper`（目录 `Id>0`、名称与符号非空、`#RRGGBB`、Id/Name 唯一） → `v3/src/JarSystem.V3.Runtime/V3ContractMapper.cs:114-136`。

### L3 订单过程与求解层

| 层级 | 职责 | 能力 | 数据变换 | 证据 |
|---|---|---|---|---|
| L3 订单过程与求解层 | 拥有规则空间、规范化状态搜索、计划、执行过程事件；不拥有物理库存 | 规则空间因子化；数量求解；路径物化；执行状态机；放闸/工作台/交付动作 | `OrderDemand` + 世界快照 → `ModelFeasibilityPath` → `ModelPlan` → 世界动作与执行事件 | `v3/src/JarSystem.V3.Core/Solving/Execution.cs:89-145,312-391`、`v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:15-31` |

- `PreviewOrder` / `StartOrder` 共用 `Execution.PrepareForStart`：构造规则空间 → 数量求解 → `ModelPlanBuilder` → 本地绑定与预留计划；此时不写 World → `v3/src/JarSystem.V3.Core/Solving/Execution.cs:89-145`。
- 生产求解走 `ModelFeasibilityQuantitySolver`；旧逐副本 `ModelFeasibilityMatcher` 仅作为 `internal` 差分基准 → `v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:19-54`。
- 执行动作只有“放闸”和“工作台操作”，阶段检查是预测与实际的对照读数，不裁决订单成败 → `v3/src/JarSystem.V3.Core/Solving/Execution.cs:312-391`。

### L4 物理世界与提交层

| 层级 | 职责 | 能力 | 数据变换 | 证据 |
|---|---|---|---|---|
| L4 物理世界与提交层 | 独占全部物理状态（区、工作台、队列、锁、预留、通道、提交账本） | Check/Apply 分离；提交管线；22 种转移能力目录；12 条边界 FIFO；WorldInvariants | 转移体修改 + 业务意图/事实 → 一次原子提交与发布 | `v3/src/JarSystem.V3.Core/Domain/World.cs:52-88,1122-1328`、`v3/src/JarSystem.V3.Core/Domain/WorldCapabilityCatalog.cs:107-139` |

- `World.RunTransition` 固定阶段：入口守卫 → ResourceMutation → 零副作用校验 → 事实契约校验 → 参与者 Validate → Identity → 参与者 Apply → 消耗 CommitId → Publish/落账/通知；任一后段异常进入 `_commitFaulted` → `v3/src/JarSystem.V3.Core/Domain/World.cs:1130-1327`。
- 容量相关的物理入口按 Check→Apply 拆分；`Zone` 用 `ZoneCheck`/`ZoneRejectKind` 结构化拒绝 → `v3/src/JarSystem.V3.Core/Domain/Zone.cs:478-502,550-567,766-791`。
- 区域间移动统一走 12 条有向边界 FIFO：登记、处理、取回三次独立提交；处理项总是被消耗，零移动也产生事实 → `v3/src/JarSystem.V3.Core/Domain/MovementChannelProcessor.cs:47-196`、`v3/src/JarSystem.V3.Core/Domain/World.cs:973-1077`。

### L5 公开契约层

| 层级 | 职责 | 能力 | 数据变换 | 证据 |
|---|---|---|---|---|
| L5 公开契约层 | 定义宿主与引擎之间唯一稳定数据语言与版本边界，不持有状态 | 52 个公开类型：DTO、枚举、错误码、标识、版本；零依赖 | 领域事实形状 → 稳定 DTO Schema | `v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:4-120,355-464`、`v3/src/JarSystem.V3.Contracts/JarSystem.V3.Contracts.csproj:3` |

- 公开面由 `ApiPublicSurfaceTests` 锁定：Runtime 导出类型、方法/属性签名、Contracts 类型与 DTO 属性；增删会失败，强制走 ADR-0015 版本流程 → `v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:9-80`。
- 程序集方向由边界测试强制：Contracts/Core 不引用 V3 程序集，Web 不引用 Core，Runtime/Contracts 公开签名不出现 Core 类型 → `v3/tests/JarSystem.V3.Tests/V3PublicApiBoundaryTests.cs:11-44`。

**信任边界**：宿主只能看到 `Contracts + Runtime` 公开面；Core 通过 `InternalsVisibleTo` 只对 `Runtime` 与 `Tests` 开放，`Runtime` 的内部对 `Web` 与 `Tests` 开放，`Web` 的内部只对 `Tests` 开放 → `v3/src/JarSystem.V3.Core/Properties/AssemblyInfo.cs:3-4`、`v3/src/JarSystem.V3.Runtime/Properties/AssemblyInfo.cs:3-4`、`v3/src/JarSystem.V3.Web/Properties/AssemblyInfo.cs:3`。运行时边界是“线程亲和 + 重入守卫 + 结构化拒绝”，不是权限系统。

## 【模块明细】

| 模块 | 负责 | 不负责 | 关键文件 | 证据 |
|---|---|---|---|---|
| V3.Contracts | 全部公开 DTO/枚举/错误码/标识/版本 | 任何规则、状态、依赖 | `V3ApiContracts.cs`（464 行，52 公开类型） | `v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:4-464` |
| Core.Domain / 世界 | World、Zone、Workbench、Jar、队列、通道、提交对象模型、能力目录、观察者注册表 | 订单求解、执行推进、UI | `World.cs` 1553 行、`Zone.cs` 957 行、`Workbench.cs` 425 行、`MovementChannel*.cs`、`Commit*.cs`、`IntentLedger.cs` | `v3/src/JarSystem.V3.Core/Domain/World.cs:22-88`、`v3/src/JarSystem.V3.Core/Domain/Zone.cs:77-140` |
| Core.Solving / 过程 | Execution、WorldScheduler、Monitor、OrderDemand、OrderLibrary、阶段求值、交付/中止/清理处理器、不变量 | 区库存所有权、工作台状态所有权 | `Execution.cs` 1244 行、`WorldScheduler.cs` 314 行、`Monitor.cs` 265 行、`OrderDemand.cs`、`WorldInvariants.cs` | `v3/src/JarSystem.V3.Core/Solving/Execution.cs:12-59`、`v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:29-221` |
| Core.Solving.Model / 求解 | 规则空间、规范化状态、数量求解、路径物化、液体调度、旧逐副本匹配器 | 世界物理状态、执行推进 | `ModelFeasibilityRuleSpace.cs` 248 行、`ModelFeasibilityQuantitySolver.cs` 405 行、`ModelFeasibilityMatcher.cs` 412 行、`ModelPlanBuilder.cs` | `v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:37-138`、`v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:15-65` |
| V3.Runtime | 唯一会话门面、身份注册表、地址解析、契约映射、快照/事件/提交投影 | 领域规则、持久化、后台线程 | `V3WorldSession.cs` 800 行、`V3SnapshotProjector.cs` 264 行、`V3ExecutionEventProjector.cs` 172 行、`V3SessionIdentityRegistry.cs` 119 行 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:32-87` |
| V3.Web | HTTP 38 路由、控制台静态资源、会话串行化、供给引擎、连续仿真、重建世界 | 直接引用 Core（项目不引用）、领域判断 | `Program.cs`、`V3SessionDispatcher.cs`、`ResourceSupplyEngine.cs`、`WorldSimulationRunner.cs`、`wwwroot/*` | `v3/src/JarSystem.V3.Web/JarSystem.V3.Web.csproj:7-8`、`v3/src/JarSystem.V3.Web/Program.cs:21-25` |
| HostSample | 最小库接入示例：只引用 Runtime，演示宿主键到 V3 句柄的映射 | 业务语义、控制台 | `Program.cs`、`HostIdentityRegistry.cs` | `v3/samples/JarSystem.V3.HostSample/JarSystem.V3.HostSample.csproj:9` |

## 【数据流表】

| 数据实体 | 来源 | 去向 | 载体 | 变换 | 持久化 | 证据 |
|---|---|---|---|---|---|---|
| HTTP 命令 / 控制台意图 | 浏览器或外部 HTTP 客户端 | `V3SessionDispatcher` → `V3WorldSession` | JSON DTO（camelCase） | 路由参数校验 → 调度到 owner 线程 → Runtime 命令 | 无 | `v3/src/JarSystem.V3.Web/Program.cs:11-15`、`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:54-81` |
| `V3OrderRequest` | 宿主 HTTP/库调用 | `OrderDemand` → `Execution.PrepareForStart` | Contracts DTO → Core `OrderDemand` | 形状名→类型编号；正数、非空、禁阴阳混装；规则空间→数量求解→`ModelPlan` | 无（内存执行对象与事件流） | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:656-680`、`v3/src/JarSystem.V3.Core/Solving/OrderDemand.cs:12-39` |
| 世界物理状态（Jar/散装液/槽位/锁/预留/队列/通道） | Core.Domain `World` 各对象 | `V3SnapshotProjector` → 宿主 | Core 对象引用 → `V3WorldSnapshot` / `V3ZoneSnapshot` / `V3WorkbenchSnapshot` | 四区固定序捕获；多液性按 `V3LiquidStock` 分账；JarId 由 Core `Jar.Id` 派生 | 无；快照是观察，不是恢复格式 | `v3/src/JarSystem.V3.Runtime/V3SnapshotProjector.cs:28-46,218-263`、`v3/src/JarSystem.V3.Runtime/V3SessionIdentityRegistry.cs:118` |
| 订单动作与执行过程事实 | `Execution.Step()` 驱动放闸/工作台/交付 | 执行事件流 + 世界提交 | Core `ExecutionEvent` → `V3ExecutionEvent` | 事件种类/描述/代价/动作游标/StepChecks/JarMove/JarChange/LiquidMove 等逐条映射 | 无；每个 Execution 保留完整事件历史 | `v3/src/JarSystem.V3.Core/Solving/Execution.cs:312-391`、`v3/src/JarSystem.V3.Runtime/V3ExecutionEventProjector.cs:22-159` |
| 提交事实与提交瞬间区快照 | `World.RunTransition` 发布观察 | `V3WorldSession.OnCommitted` → 提交缓冲 → 宿主 | `WorldCommitRecord` → `V3CommitRecord`（含 256 条上限缓冲） | 按固定区序投影；`MovementRegistrations` 结构化暴露登记号/边界/来源/位次/载荷 | 无；内存有界 256 条，每条含完整区快照 | `v3/src/JarSystem.V3.Core/Domain/World.cs:1122-1328`、`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:24,536-580` |
| 跨区转移登记 | 宿主 `TransferJar/TransferLiquid` 或执行放闸 | 边界 `MovementChannel` → `MovementChannelProcessor` → 事实/结果 | `MovementRegistration`（载荷=Jar 数组 + 液性/份数） | 登记提交→按边界序处理队首→稳定排序逐个体 Check/Apply→零移动也消耗→订单登记缓存结果 | 无；通道为内存 FIFO | `v3/src/JarSystem.V3.Core/Domain/World.cs:973-1077`、`v3/src/JarSystem.V3.Core/Domain/MovementChannelProcessor.cs:26-196` |
| 供给批次（Jar/Liquid） | `ResourceSupplyEngine` 累积与背压缓冲 | `V3WorldSession.AddJar/AddLiquid` | 内部缓冲 → 公开命令 | 每周期累积；达阈值产出；按 `DeliveryRate` 交付；满仓拒绝计 `BlockedTotal` | 无；来源台账为宿主内存 | `v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:50-96`、`v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:83-88` |
| 状态变化通知 | `V3WorldSession.NotifyStateChanged` | 宿主 `StateChanged` 订阅者 | `V3StateChangedEventArgs` | 每次成功命令/推进递增 `SessionRevision`，按 handler 逐个隔离异常 | 无；`ObserverErrors` 保留最近 32 条 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:743-767` |

## 【主调用链】

```text
1. 启动：Program.cs 注册 Dispatcher/Runner 与 5 组端点 → v3/src/JarSystem.V3.Web/Program.cs:6-25
2. Dispatcher 启动 owner 线程并创建 Session（默认演示配置） → v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:45-95
3. Session 构造：创建 Core World → 装配主/次工作台与初始资源 → Seal → 订阅 ObserveCommits → v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:32-87
4. 写命令（如 AddJar/StartOrder）：HTTP 端点 → Dispatcher.Invoke → V3WorldSession 命令 → World.Try* / Scheduler → World.RunTransition → v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:167-249,353-383
5. 提交管线：守卫 → body(Check→Apply) → 零副作用校验 → 业务意图事实校验 → 参与者 Validate/Identity/Apply → 消耗 CommitId → Publish/落账/通知 → v3/src/JarSystem.V3.Core/Domain/World.cs:1122-1328
6. 订单预览：PreviewOrder → TryCreateOrderDemand → Execution.PrepareForStart（BuildRuleSpace → FindBestMatchingPath → ModelPlanBuilder → 本地绑定）→ 投影 V3OrderPreview；不写 World → v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:328-351、v3/src/JarSystem.V3.Core/Solving/Execution.cs:89-145
7. 订单启动：StartOrder → WorldScheduler.TryStart → Execution.Create（PrepareForStart + Lock 提交）→ ExecutionLock/ExecutionBound → v3/src/JarSystem.V3.Core/Solving/Execution.cs:61-66、v3/src/JarSystem.V3.Core/Domain/WorldCapabilityCatalog.cs:250-260
8. 推进：AdvanceTick → WorldScheduler.Tick：①每条边界通道处理队首 ②每台工作台泵队首 ③逐活跃执行 Step → v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:111-221
9. 执行分支：StepGate → 登记 MovementRegistered → 等结果 → 取回 MovementResultConsume；StepOperation → 入队 QueueEnqueue / 等待 / 取回 QueueResultConsume；全部动作结束 → Deliver → ExecutionDeliver → v3/src/JarSystem.V3.Core/Solving/ExecutionGateActionProcessor.cs:69-160、v3/src/JarSystem.V3.Core/Solving/Execution.cs:809-949
10. 观察出口：World 通知 → Runtime OnCommitted 投影提交记录 → GetCommits/LastCommitId；GetExecutionEvents 读取执行事件流；CaptureSnapshot 读取当前投影 → v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:471-514,536-580
```

## 【状态与事件轨】

| 轨道 | 状态/事件 | 转换触发与锚点 | 证据 |
|---|---|---|---|
| 执行状态机 | `Created → Locked → {Gate / WaitingBench / Ready / Operating} → Delivered / Aborted / Failed / Faulted` | 执行创建→锁定提交；放闸登记/取回；工作台入队/取回；最终交付验收；宿主 Abort；提交故障 | `v3/src/JarSystem.V3.Core/Solving/ExecutionEventContracts.cs:6-18`、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:312-391` |
| 执行事件种类 | `Locked / GateOpened / OperationApplied / Delivered / Aborted / Failed / OperationWaiting / ActionSkipped / Faulted` | 每个 Execution 私有序列 `Sequence` 单调递增，不冒充全局顺序 | `v3/src/JarSystem.V3.Core/Solving/ExecutionEventContracts.cs:21-32`、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:165-181` |
| 提交管线 / 故障轨 | 成功消耗 CommitId，普通拒绝不消耗；ResourceMutation/Validate/Identity/Apply/Publish 异常进入 `CommitFaulted` | 故障后世界冻结，不再接受普通写命令；故障记录只增不减 | `v3/src/JarSystem.V3.Core/Domain/World.cs:1122-1328`、`v3/src/JarSystem.V3.Core/Domain/World.cs:1333-1366` |
| 意图账本 | `Describing → Frozen → Checked → Applying → Applied`，失败分支 `Rejected / Faulted` 终态 | 非法跃迁抛异常；事实草稿不是事实 | `v3/src/JarSystem.V3.Core/Domain/IntentLedger.cs:1-195`、`v3/docs/03-三层契约.md:69-77` |
| 能力目录 | 22 个 `TransitionKind`、22 个 `BusinessIntentKind`、8 个 `PrimitiveOpKind` | 每条能力声明 Owner/Precondition/Atomicity/Granularity/Channel/ArrangedBy/IntentKind/ExpectedFactKinds；转移体自己登记意图 | `v3/src/JarSystem.V3.Core/Domain/WorldCapabilityCatalog.cs:126-396`、`v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:7-57` |
| 移动通道轨 | 12 条有向边界 FIFO；登记 `MovementRegistered` → 处理 `MovementProcessed`/`GateOpened` → 取回 `MovementResultConsume` | 每条边界每 tick 至多处理队首一项；零移动也消耗；订单登记缓存结果，宿主登记不缓存；中止/失败统一取消未处理项 | `v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:117-131`、`v3/src/JarSystem.V3.Core/Domain/MovementChannelProcessor.cs:43-196`、`v3/src/JarSystem.V3.Core/Domain/World.cs:1093-1110` |
| 工作台队列轨 | FIFO 入队 `QueueEnqueue`、执行 `QueueExecute`、消费 `QueueResultConsume` | 队首复核失败不推进；结果缓存；等待不推进动作游标 | `v3/src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:126-180`、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:831-949` |
| 提交观察轨 | `WorldCommitRecord`（转换名、事实、提交瞬间区快照、移动登记列表） | Runtime 每次成功提交投影后入队；上限 256，淘汰最旧 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:536-580`、`v3/docs/05-对外API.md:77` |
| 通知轨 | `StateChanged(V3StateChangedEventArgs)` | 回调中重入写命令被拒绝，异常被隔离进 `ObserverErrors`（最多 32 条） | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:743-767` |
| 恢复锚点 | 无持久化；标准策略为“种子 + 命令日志 + 推进计数”重放 | 快照只作观察；同 Major 内重放产生相同领域状态，随机句柄不承诺相同 | `v3/docs/architecture/adr-0013-persistence-scope.md:12-18`、`v3/docs/06-宿主接入与语义化适配.md:37-46` |

## 【架构风险与关注点】

| 风险 | 影响 | 证据 |
|---|---|---|
| 提交缓冲按“条数 × 完整区快照”占用内存，且每条提交都做一次全量投影 | 世界规模大时内存与提交延迟线性放大；文档已实测 10000 周期、`int.MaxValue` 容量下响应从 1 MB 涨到 344 MB | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:24,536-580`、`v3/docs/07-运行与运维.md:113-127` |
| 快照/提交投影按 Jar 逐个 `FindExecutionHandle` 线性扫描全部执行 | 投影复杂度约 `O(jar 数 × 执行数)`；长时间多执行会话中 `GET /api/state`、提交观察会逐步变慢 | `v3/src/JarSystem.V3.Runtime/V3SnapshotProjector.cs:220-225`、`v3/src/JarSystem.V3.Runtime/V3SessionIdentityRegistry.cs:102-107` |
| Runtime 自己的提交观察者异常没有公开出口 | `OnCommitted` 在 Core 观察回调内执行；若投影抛出，异常被 Core 隔离到内部 `CommitObserverErrors`，`V3WorldSession` 只暴露 `StateChanged` 的 `ObserverErrors`，宿主看不到缺失的提交记录 | `v3/src/JarSystem.V3.Core/Domain/WorldCommitObserverRegistry.cs:77-130`、`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:97-104,536-580`、`v3/src/JarSystem.V3.Web/V3WorldEndpoints.cs:60-67` |
| Jar 身份索引依赖“事实字符串包含 ExecutionDelivered”触发惰性对账 | 交付以外的物理移除路径若未同步注销，会留下残留索引并在下次 AddJar 时抛出“身份索引残留”；新增移除路径需理解这条隐式约定 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:536-544,583-588,600-608` |
| 跨区命令语义是“接受=已登记，不是已移动” | 宿主若沿用“Accepted 即资源已到位”的旧假设会误判；必须再推进 tick 并从提交事实/快照确认 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:232-249,305-326`、`v3/docs/05-对外API.md:50` |
| Core 公开类型面没有任何 API 快照治理 | `World/Zone/Workbench/Execution/ModelPlanner` 等全为 public；只有 Runtime/Contracts 受快照锁定，宿主引用 Core 即可绕过公开面纪律，边界测试只检查已约定程序集的引用 | `v3/src/JarSystem.V3.Core/Domain/World.cs:22-185`、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:12-210`、`v3/tests/JarSystem.V3.Tests/V3PublicApiBoundaryTests.cs:21-44` |
| 核心类体量大、职责汇聚 | `World.cs` 1553 行同时承担状态所有权、身份校验、提交管线、通道、工作台泵、观察分发；`Execution.cs` 1244 行、`Zone.cs` 957 行；修改面集中，回归风险高 | `v3/src/JarSystem.V3.Core/Domain/World.cs:22-1553`、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:12-1244`、`v3/src/JarSystem.V3.Core/Domain/Zone.cs:77-957` |
| Web 单 owner 线程串行所有调用 | 确定性换来了请求排队；一次慢求解/大批量推进阻塞 `/api/state` 等读接口；无请求超时/取消 | `v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:54-81` |
| 订单需求未强制 1–9 件上限 | `OrderDemand` 只校验非空、数量为正、禁阴阳混装；模板分级是展示分类，宿主直接构造可提交超限订单，性能与预期边界不受模板保护 | `v3/src/JarSystem.V3.Core/Solving/OrderDemand.cs:12-39`、`v3/docs/architecture/supersession-register.md:124-131` |
| 每执行事件历史无上限保留 | 会话内长期运行订单越多，事件内存线性增长；文档亦将其列为有意线性增长 | `v3/src/JarSystem.V3.Core/Solving/Execution.cs:165-174`、`v3/docs/07-运行与运维.md:129-133` |
| 文档/治理状态存在漂移 | 索引说 ADR-0016“未实施”但代码已实现 H1–H5；ADR-0016 自标“待迁移”却称全部完成，与 ADR-0009 对“待迁移”的定义互相矛盾；测试数量与行数描述过期；部分 ADR/设计说明引用已删除文件 | `v3/docs/architecture/README.md:38`、`v3/docs/architecture/adr-0016-world-capability-catalog-and-movement-channel.md:3,218-228`、`v3/docs/architecture/adr-0009-design-supersession-policy.md:45-50`、`v3/docs/07-运行与运维.md:159`、`v3/docs/02-架构与分层.md:53`、`v3/docs/architecture/adr-0006-physical-world-contract.md:19` |

补充一致性观察：`World.AddJar` 先在 World 内 `CanAcceptJar`，再调用 `zone.AddJar`，而 `zone.AddJar` 内部会再次 `CheckAddJar` + `ApplyAddJar`（`v3/src/JarSystem.V3.Core/Domain/World.cs:712-717`、`v3/src/JarSystem.V3.Core/Domain/Zone.cs:497-502`）。功能上没有错误，但与文档“Apply 不再复核、状态在预检后变化属于程序错误”的强表述存在局部偏差，属于契约措辞与实现的细微不一致。

## 【待确认项】

- **未验证**：文档声称“602 个测试”（`v3/docs/07-运行与运维.md:159`）；当前源码统计为 607 个 `[Fact]` + 7 个 `[Theory]` = 614 个测试方法，另有 29 条 `[InlineData]`。本轮未执行测试程序集，无法确认实际执行用例总数与是否全绿；需运行 `tests/JarSystem.V3.Tests/bin/.../JarSystem.V3.Tests.dll` 才能确认。
- **未验证**：`docs/07` 的性能基线（`v3/docs/07-运行与运维.md:94-133`）是 2026-12-10 的本机实测，本轮未复测，不代表当前机器/当前代码事实。
- **未验证**：`run.bat` 的构建、端口占用提示、就绪探测（API 与 `/`、`/app.js` 双重探测）行为本轮只读了脚本开头，未实际运行；需在 Windows 上执行 `run.bat --help` 或构建启动验证。
- **未验证**：`wwwroot/app.js`（1211 行）与 `index.html`（243 行）的完整 UI 行为未逐行审阅，只核对了其调用的路由集合；控制台是否完全覆盖文档声称的能力需在真实浏览器中验收。
- **未验证**：ADR-0016 H1–H5 的完整测试清单（12 条契约）是否逐条有对应测试，本轮未逐条映射测试文件；需按 ADR-0016 §迁移与测试逐项核对。
- 待人工决策（非事实缺口）：`supersession-register.md` 的 12 条候选是否封存、ADR-0006–0009 是否转正，均属用户评审结论，本轮不替用户判定。

## 【架构图】

独立 SVG 已生成并通过校验：`v3-architecture-review-2026-12-15.svg`（与本文同目录）。图按本次推导的 L1–L5 分层绘制：灰色实线为命令/控制流，绿色虚线为只读事实与事件投影；底部标注不变量“计划是预测，执行事件才是事实；失败不回滚”。

---

## 附录 A：文档真伪核对（源码对表）

### 已核实为真

| 文档声明 | 核对结果 | 源码证据 |
|---|---|---|
| 四层程序集依赖方向：Contracts ← Runtime ← Web；Core ← Runtime | 真：Runtime 引 Contracts+Core，Web 只引 Contracts+Runtime，Contracts/Core csproj 无任何引用 | `v3/src/JarSystem.V3.Runtime/JarSystem.V3.Runtime.csproj:5-8`、`v3/src/JarSystem.V3.Web/JarSystem.V3.Web.csproj:6-9`、`v3/src/JarSystem.V3.Contracts/JarSystem.V3.Contracts.csproj:3-5` |
| Runtime 只导出一个公开类型 `V3WorldSession` | 真：反射/扫描仅 1 个公开类型 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:12` |
| Contracts 52 个公开类型；V3WorldSession 23 个方法 + 5 个属性 | 真：计数一致；属性为 `ApiVersion/Id/IsDisposed/ObserverErrors/LastCommitId` | `v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs`、`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:89-107,425-534` |
| 32 条 HTTP 路由数量写为 38 条 | 真：五组端点 `Map*` 共 38 个 | `v3/src/JarSystem.V3.Web/V3WorldEndpoints.cs:10-75`、`V3SupplyEndpoints.cs`、`V3SimulationEndpoints.cs`、`V3WorkbenchResourceEndpoints.cs`、`V3ExecutionEndpoints.cs` |
| 契约版本 `1.0.0-preview.23` | 真 | `v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:458-464` |
| 22 种 `TransitionKind`、22 种 `BusinessIntentKind`、能力目录覆盖全部转移 | 真：枚举 22 项；目录 22 条；BusinessIntentKind 10+9+3=22 | `v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:9-39`、`v3/src/JarSystem.V3.Core/Domain/CommitIntent.cs:7-37`、`v3/src/JarSystem.V3.Core/Domain/WorldCapabilityCatalog.cs:126-396` |
| 四区固定、A 路线 `Resource→Main→Order`、B 路线 `Resource→Main→Secondary→Order` | 真 | `v3/src/JarSystem.V3.Core/Domain/World.cs:61-64,1471-1480` |
| 不可阴阳混装；`OrderDemand` 不强制 1–9 件 | 真 | `v3/src/JarSystem.V3.Core/Solving/OrderDemand.cs:12-39` |
| 多液性普通区按液种分账；单液种 API 用于普通区会拒绝/抛异常 | 真：`World.TryRemoveLiquid(zone,count)` 在多液性时返回 InvalidArgument；`Zone` 的相关单液种重载只对工作台有意义 | `v3/src/JarSystem.V3.Core/Domain/World.cs:304-314`、`v3/src/JarSystem.V3.Core/Domain/Zone.cs:230-264,918-956` |
| 锁定资源仍占容量、进占位计数而非可用计数；预留液体同理 | 真：`ModelWorld.CopyZone` 对锁定 Jar 走 `AddBlockedJar`，对预留液走 `AddBlockedLiquid` | `v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:109-138` |
| `PreviewOrder` 只读，不锁不预留 | 真：实现只构造候选执行与本地绑定；测试断言版本/修订/通知/区状态不变 | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:328-351`、`v3/tests/JarSystem.V3.Tests/V3WorldSessionTests.cs:354-395` |
| 旧 `ModelFeasibilityMatcher` 仅作差分基准；生产走数量求解器 | 真：生产 `FindBestMatchingPath` 调 `ModelFeasibilityQuantitySolver`，Matcher 只挂 legacy internal 入口 | `v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:19-46`、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:128` |
| 移动通道 12 条有向边界、登记/处理/取回三次提交、零移动也消耗、宿主命令同走通道 | 真 | `v3/src/JarSystem.V3.Core/Domain/World.cs:70-73,905-967,973-1077`、`MovementChannelProcessor.cs:26-196` |
| 执行 10 状态、9 事件种类、失败不回滚、Faulted 不经过终态清理 | 真 | `v3/src/JarSystem.V3.Core/Solving/ExecutionEventContracts.cs:6-32`、`v3/src/JarSystem.V3.Core/Solving/WorldInvariants.cs:80-127` |
| 文档纪律声明 Core 内部无环：Domain 不引用 Solving，Solving 引用 Domain | 真：Domain 目录 0 处引用 Solving | `v3/src/JarSystem.V3.Core/Domain/*.cs` 扫描、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:1-2` |

### 已核实为假 / 已过时 / 自相矛盾

| 文档位置 | 原文声明 | 代码事实与判据 |
|---|---|---|
| `v3/docs/architecture/README.md:38` | ADR-0016 状态“**待迁移**，已决策未实施” | **已过时/与事实不符**：`MovementChannel`、`MovementChannelProcessor`、`WorldCapabilityCatalog`、`World` 的通道登记/处理/取回与 `V3ApiVersion preview.22/23` 均已存在并在生产路径使用；ADR-0016 自己也写 H1–H5 全部“已完成”。 |
| `v3/docs/architecture/adr-0016...md:3` | 状态“待迁移（H1–H5 已实施…）” | **状态语义自相矛盾**：ADR-0009 定义“待迁移=仍有效但当前实现未满足”，而 ADR-0016 声明实现已完成；按自身标签体系应为“现行/待评审”，不应是“待迁移”。 |
| `v3/docs/07-运行与运维.md:159` | “602 个测试” | **已过时/不一致**：当前源码有 607 个 `[Fact]` + 7 个 `[Theory]` 测试方法（614 个属性、含 29 条 `[InlineData]`）；实际执行数未验证。 |
| `v3/docs/02-架构与分层.md:53` | `Execution.cs`（约 1160 行） | **数字过时**：当前 1244 行；`World.cs` 1553 行、`Zone.cs` 957 行与文档近似一致。 |
| `v3/docs/architecture/adr-0006-physical-world-contract.md:19` | 引用 `Domain/CommitExpanders.cs:32-33,51-57` 作为现状证据 | **文件已不存在**：`src/.../Domain/` 无 `CommitExpanders.cs`；该 ADR 的问题描述是历史诊断快照（按 architecture/README 阅读规则属允许的历史记录，但不可当现行事实引用）。 |
| `v3/docs/architecture/design-note-0002-commit-object-model.md:3,301` | 引用 `docs/architecture/c-phase-implementation-log.md` 与 `CommitExpanders` 作为实施记录 | **已删除/过时**：architecture/README 第 5 条说明过程文档已在 2026-12-10 清理；文件清单中不存在；design-note-0002 自述“保持设计基线不改写”，属历史文档而非现状。 |
| `v3/docs/architecture/design-note-0005-host-runtime-api-boundary.md:47` | “Jar 目前没有 Core 稳定 ID；V1 Runtime 以对象引用身份维护 JarId 映射” | **已被后续决策替代**：Core `Jar` 已有稳定 `Jar.Id`（`Jar.cs`），Runtime 由 `Jar.Id.Value` 派生 `V3JarId`（`V3SessionIdentityRegistry.cs:118`），并由 ADR-0005 覆盖；design-note-0005 是旧基线。 |
| `v3/docs/03-三层契约.md:38` | 每个物理入口 Check/Apply 两段式，Apply 不再复核 | **局部过强**：`World.AddJar` 先 `CanAcceptJar`，再经 `Zone.AddJar` 内部再次 Check 后 Apply（`World.cs:712-717`、`Zone.cs:497-502`）；语义安全但与“Apply 不再复核”的强表述不完全一致。 |
| `v3/docs/architecture/README.md:5` + `v3/docs/README.md:45` | `docs/01–07` 每句话都能在 `src/` 或 `tests/` 找到事实；architecture 中“行号是决策当时快照” | **部分成立、需按文件区分**：`01–07` 主体语义与代码一致，但测试数、行数、部分实现细节存在漂移；architecture 文档本身按规则允许历史行号，但索引摘要“已决策未实施”把历史/实现状态写错，属于治理层不一致。 |

### 文档与测试数量统计口径备注

- `ApiPublicSurfaceTests` 已明确列出 23 个 Runtime 方法签名与属性快照，对应 `docs/02`、`docs/05` 的“23 方法 + 5 属性”→ `v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:44-80`。
- `docs/03` 将 `TransitionKind` 写成“原有 19 种 + MovementRegistered/MovementProcessed/MovementResultConsume=22”，与枚举声明顺序完全一致 → `v3/src/JarSystem.V3.Core/Domain/WorldTransitionScope.cs:9-39`。

## 附录 B：开发理念、规则与习惯（由代码与文档共同还原）

1. **领域先于窗口（先系统后窗口）**：UI 只是 `V3WorldSession` 快照、提交流、执行事件流的投影；`Web` 不引用 Core，控制台通过 Runtime 公开命令驱动世界 → `v3/src/JarSystem.V3.Web/JarSystem.V3.Web.csproj:7-8`、`v3/docs/02-架构与分层.md:24-28`。
2. **固定机器本体，参数可换**：四区、A/B 路线、三种工作台操作、一 Jar 一次操作、每工作台一条 FIFO 是结构；容量、形状目录、液性集、初始资源、工作台配置是参数 → `v3/README.md:5-7`、`v3/docs/06-宿主接入与语义化适配.md:73-107`。
3. **计划是预测，执行事件才是事实；失败不回滚**：`Expected/Actual` 分标签；局部物理动作偏差记 `ActionSkipped / Partial / ObservedMismatch` 并继续；仅交付边界验收决定 `Delivered / Failed`；`Aborted` 是宿主主动取消；`Faulted` 是基础设施故障 → `v3/docs/03-三层契约.md:89-111`、`v3/docs/architecture/adr-0007-process-contract.md:110-129`。
4. **占位与可用分离，容量上界是世界物理**：“挤压/涌现”只是口语化现象，不是独立机制；锁定与预留仍占容量，模型必须同时看见占位与可用 → `v3/docs/architecture/adr-0006-physical-world-contract.md:9,44-49`、`v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:109-138`。
5. **契约式原子提交，不引入事务回滚**：所有写路径经 `World.RunTransition`；被拒绝的转移不得留下已登记变更；后段异常进入世界故障态而非假装成功；`CommitId` 只在成功提交时消耗 → `v3/src/JarSystem.V3.Core/Domain/World.cs:1122-1328`。
6. **ADR 先行 + 四态标签 + 替代登记**：设计条目只允许“现行/待迁移/待重验/已封存”；旧记录保留、旧结论不自动继承；只为公开契约的既有使用者做兼容，不为错误抽象留双轨；四份核心 ADR 状态必须同批转正 → `v3/docs/architecture/adr-0009-design-supersession-policy.md:41-90,133-140`。
7. **测试先行、断言替换不删除、警告即错误**：公开面快照测试 + 边界测试 + 差分验证 + 既有行为断言替换规则；构建开启 `TreatWarningsAsErrors` 与 `EnforceCodeStyleInBuild` → `v3/Directory.Build.props:7-11`、`v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs`、`v3/docs/architecture/adr-0009-design-supersession-policy.md:76-82`。
8. **确定性优先**：单线程 owner、显式 `AdvanceTick`、无线程/时钟侵入 Core、调度顺序固定（通道队首→工作台队首→执行步进）、稳定排序与候选 `Signature` 字典序打破并列 → `v3/docs/architecture/adr-0014-game-time-adaptation.md:11-18`、`v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:111-221`。
9. **文档分层习惯**：`docs/01–07` 只写当前代码事实；`docs/architecture/` 保存决策历史与纠错记录；`docs/diagrams/*.puml` 为维护图；源码注释大量解释“为什么这样做/不这样做”，并显式标注 ADR/缺口编号 → `v3/docs/README.md:43-47`、`v3/docs/architecture/README.md:6-9`。
10. **宿主隔离习惯**：V3 文档不引用外部宿主工程；宿主业务概念（角色/技能/UI/存档）归宿主；Web 只是“第二个宿主示例”，配置通过 `V3SessionDispatcher` 组合接缝注入 → `v3/docs/architecture/README.md:19`、`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:25-41`。
11. **显式身份与可重放意识**：所有 ID 为会话内句柄；跨会话/重放依赖宿主显式传入 `Guid? identity` 或维护宿主键映射；数据库式“自动恢复”不在 Core 承诺内 → `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:183-211`、`v3/docs/06-宿主接入与语义化适配.md:36-46`。
12. **可观察性优先于静默**：失败、部分移动、管道等待、队列结果、锁变化、液体预留变化均有结构化事件/DTO；拒绝使用错误码与 `DetailCode`，不靠文本匹配 → `v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:355-413`、`v3/docs/03-三层契约.md:29`。
