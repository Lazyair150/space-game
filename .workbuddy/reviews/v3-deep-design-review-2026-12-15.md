# V3 全局设计、架构风险根因与重构走向评估

- 对象：`v3/` 当前源码（未修改任何源码，仅修改文档）
- 日期：2026-12-15
- 性质：设计分析 / 架构修正建议，不替代 ADR，也不构成公开契约变更
- 关联：`v3-architecture-review-2026-12-15.md`（现状梳理与文档真伪核对）

---

## 1. 全局项目设计

### 1.1 核心功能（系统到底做什么）

| 能力 | 一句话定义 | 主要实现 | 证据 |
|---|---|---|---|
| F1 物理世界 | 固定四区刚体容器：容量、占位、可用、预留、锁、工作台装配、FIFO 队列、12 条边界移动通道 | `Core.Domain`：`World`、`Zone`、`Workbench`、`WorkbenchOperationQueue`、`MovementChannel`、`MovementChannelProcessor` | `v3/src/JarSystem.V3.Core/Domain/World.cs:52-88`、`v3/src/JarSystem.V3.Core/Domain/MovementChannelProcessor.cs:26-196` |
| F2 规则求解 | 订单需求 + 工作台规则 → 因子化规则空间 → 规范化状态数量搜索 → 最低代价路径 → 可执行 `ModelPlan` | `Core.Solving.Model`：`ModelPlanner`、`ModelFeasibilityRuleSpace`、`ModelFeasibilityQuantitySolver`、`ModelPlanBuilder`、`ModelLiquidFlowAllocator` | `v3/src/JarSystem.V3.Core/Solving/Model/ModelPlanner.cs:15-31`、`v3/src/JarSystem.V3.Core/Solving/Execution.cs:89-145` |
| F3 订单过程 | 把计划动作逐事件落到世界：锁定 → 放闸/工作台 → 交付/中止/失败；过程事件是事实 | `Core.Solving`：`Execution`、`WorldScheduler`、`ExecutionGateActionProcessor`、`ExecutionWorkbenchActionProcessor`、`ExecutionTerminalCleanup`、`ExecutionStageEvaluator` | `v3/src/JarSystem.V3.Core/Solving/Execution.cs:312-391`、`v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:111-221` |
| F4 提交与观察 | 所有写命令经统一原子提交管线；成功提交产出事实与提交记录；观察者只读且异常隔离 | `World.RunTransition`、`IntentLedger`、`CommitEnvelope`、`WorldCommitObserverRegistry`、`WorldCapabilityCatalog` | `v3/src/JarSystem.V3.Core/Domain/World.cs:1122-1328`、`v3/src/JarSystem.V3.Core/Domain/WorldCommitObserverRegistry.cs:77-130` |
| F5 宿主接入 | 稳定 Contracts + 唯一 Runtime 门面 + 线程亲和 + 投影；Web 是第二个宿主（HTTP/控制台/供给/仿真） | `Contracts`、`V3WorldSession`、`V3SessionDispatcher`、`ResourceSupplyEngine`、`WorldSimulationRunner` | `v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:32-87`、`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:54-104` |

核心设计公理：
1. 机器本体固定：四区、A/B 两条路线、三种原子操作、一 Jar 一次操作、每工作台一条 FIFO（`v3/docs/01-概念与术语.md:3-7`）。
2. 计划是预测，执行事件才是事实；失败不回滚，资源停在半成品态（`v3/docs/03-三层契约.md:87-111`）。
3. 占位与可用分离：锁定/预留资源不可调用但仍占容量（`v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:109-138`）。
4. 单一物理移动路径：订单放闸与宿主跨区命令共用边界 FIFO，无后门（`v3/docs/03-三层契约.md:85`）。
5. 单线程显式推进：不启后台线程、不做持久化、世界时间只有 tick（`v3/docs/architecture/adr-0013-persistence-scope.md:12-18`、`v3/docs/architecture/adr-0014-game-time-adaptation.md:11-18`）。

### 1.2 模块设计与依赖关系

```text
宿主（Web / HostSample / 测试）
   │  Contracts DTO / V3CommandResult / Snapshots / Events
   ▼
Runtime  V3WorldSession ─── V3ContractMapper
   │        ├─ V3SessionIdentityRegistry（V3 句柄 ↔ Core 对象）
   │        ├─ V3ResourceAddressResolver
   │        ├─ V3SnapshotProjector
   │        └─ V3ExecutionEventProjector
   │  命令 / 查询 / 投影
   ▼
Core.Solving  Execution / WorldScheduler / ModelPlanner / Monitor / Invariants
   │  调用 World 写命令；读取 World 状态做求解
   ▼
Core.Domain   World ── Zone ── Workbench ── WorkbenchOperationQueue
   │           ├─ MovementChannel / MovementChannelProcessor
   │           ├─ Commit 管线（IntentLedger / CommitEnvelope / ObserverRegistry）
   │           ├─ WorldCapabilityCatalog / WorldTopology / WorldTransitionScope
   │           └─ Jar / JarType / LiquidMark / OrderType
   ▼
无持久化；仅内存状态 + 可重放命令日志（宿主职责）
```

模块所有权边界：
- **Runtime 不拥有规则**：只做地址解析、身份映射、DTO 投影与生命周期守卫；唯一的公开面入口（`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:12-87`）。
- **Solving 不拥有库存**：只读 World 快照求解、通过 World 命令改变状态；本地绑定保存“本次过程计划映射”（`v3/src/JarSystem.V3.Core/Solving/ExecutionResourceBindings.cs:7-52`）。
- **Domain 不依赖 Solving**：`World` 不知道订单存在，只认提交种类、能力目录与事实（`v3/docs/02-架构与分层.md:30`、`v3/src/JarSystem.V3.Core/Domain/World.cs:1122-1328`）。
- **Web 不引用 Core**：项目文件只引 Contracts + Runtime（`v3/src/JarSystem.V3.Web/JarSystem.V3.Web.csproj:6-9`）。

### 1.3 当前设计的主要优点（应保留）

1. **物理模型是“容器”而非“流程脚本”**：拒绝/部分接收是区容量下的真实结果，模型快照与闸门同样按占位计算，避免“幻影规划”（`v3/src/JarSystem.V3.Core/Solving/Model/ModelWorld.cs:109-138`）。
2. **提交语义清楚**：意图/事实契约/零副作用校验/故障态区分普通拒绝与基础设施故障，不引入回滚事务；`TransitionKind` 与 `WorldCapabilityCatalog` 一一对应（`v3/src/JarSystem.V3.Core/Domain/World.cs:1150-1320`、`v3/src/JarSystem.V3.Core/Domain/WorldCapabilityCatalog.cs:107-396`）。
3. **确定性与可诊断性强**：单线程 owner、固定调度顺序、稳定排序、结构化事件与 `Code` 字段、边界测试与 API 快照测试（`v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs:111-221`、`v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs:9-80`）。
4. **已具备良好局部拆分**：放闸动作处理器、工作台动作处理器、终态清理、容量投影器、能力目录等已从大对象中析出（`v3/src/JarSystem.V3.Core/Solving/ExecutionGateActionProcessor.cs:67-160`、`ExecutionWorkbenchActionProcessor.cs`、`ExecutionTerminalCleanup.cs`）。

---

## 2. 架构风险：根因分析与修正走向

> 原则：先判问题属于哪一层（物理/过程/投影/契约），再判断是“正确性缺陷”还是“规模/可演化性缺陷”。当前问题中大部分是**投影层与宿主层的规模问题**，不是物理语义错误；修正时不应破坏既有语义和公开契约。

### R1 提交观察的“全量快照 × 固定条数”内存与投影成本

**现象**
- 每次成功提交都捕获四区完整资源快照并进入最近 256 条记录缓冲；World 每增加一只 Jar/一份液，所有后续提交都变重（`v3/src/JarSystem.V3.Core/Domain/World.cs:607-618`、`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:24,536-580`）。
- `docs/07` 实测 10 000 周期无人消费时，`GET /api/commits` 响应可达 344 MB（`v3/docs/07-运行与运维.md:113-127`）。
- Runtime 在 Core 提交观察回调内同步做四区 DTO 投影并复制快照（`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:536-577`）。

**根因**
1. **观察契约选型为“值快照”而非“版本化结构”**：`CommitInfo` 的 `Snapshot` 是每次提交生成的完整 `WorldResourceSnapshot`（逐区复制 Jar 列表与液体库存），没有持久化/共享未变区结构（`v3/src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs`、`World.cs:614-618`）。
2. **有界策略按条数而非按内存/数据量**：256 条是常量，但单条大小随世界规模线性增长，导致上限不可控（`V3WorldSession.cs:24`、`v3/src/JarSystem.V3.Core/Domain/WorldCommitObserverRegistry.cs` 无内存预算）。
3. **投影在提交回调内急切执行**：`OnCommitted` 一收到就做全量 `CaptureCommitZone`/`CaptureCommitWorkbench`（`V3WorldSession.cs:546-577`），把提交发布路径与投影成本耦合。
4. 记录缓冲的 `Facts` 是字符串列表，宿主侧消费依赖文本/枚举字符串，增加了投影与诊断不一致的概率。

**失效场景**
- 大世界（资源区几千 Jar 或长周期生产）下：每次提交耗时上升 → 单线程 owner 阻塞所有 HTTP；缓冲内存持续等于 `256 × 世界规模`；GC 压力导致交互卡顿。
- 重放/回放工具批量拉取提交记录时，单次响应与序列化开销线性膨胀。

**修正走向**

| 方案 | 做法 | 根因命中 | 代价 / 风险 | 评价 |
|---|---|---|---|---|
| A 结构共享的持久化快照 | `Zone` 状态改为不可变节点或 copy-on-write 根；每次提交只复制受影响区，未变区共享同一快照根；`WorldResourceSnapshot` 持快照根引用 | 命中根因 1、2 | 中高：Zone 全部写路径需 COW/不可变；测试需补快照不被后续提交污染 | **推荐主方向**：语义仍是“提交瞬间完整快照”，宿主契约不变 |
| B 提交增量 + 关键帧 | Core 提交只存结构化 delta（JarMove/Change、LiquidDelta、Queue/Channel 变化），Runtime 维护物化投影并周期存关键帧 | 命中 1、2、3 | 高：重建历史快照需要回放；投影可能出错导致“历史快照”错；跨会话/取消路径复杂 | 不建议一期做；作为 R1-A 的长期演进备选 |
| C 投影延迟化 + 字节预算 | 提交记录只在被 `GetCommits` 读取时投影；缓冲按字节/记录双阈值淘汰；`CaptureResourceSnapshot` 仍复制但只保留更少条或对无订阅者不捕获 | 命中原因 2、3，部分 1 | 低-中：若仍每提交复制全量，内存上限降到预算但吞吐成本仍在；快照捕获不可延迟（提交瞬间语义） | 作为 R1-A 的配套措施：即使采用 A，也应改为**读时投影 + 字节预算** |

**R1 推荐组合**：A（共享快照）+ C 的延迟投影/字节预算。保留 `V3CommitRecord.Zones` 语义（提交瞬间快照），公开 DTO 字段不变，无需违反 ADR-0015 的破坏性流程；需要新增 ADR（物理/观察内部实现）与补充“快照不可变/淘汰边界/投影失败可见”测试。`SnapshotCaptureFailed` 行为应保留。

**前后替换评估**

| 维度 | 现状 | 修正后 | 结论 |
|---|---|---|---|
| 语义 | 每次提交捕获完整区快照，保留 256 条 | 同一语义；未变区共享结构 | 兼容 |
| 契约 | `V3CommitRecord` / `V3ZoneSnapshot` 不变 | 字段不变 | 无版本变更（内部实现为主） |
| 行为 | `GET /api/commits?maxCount=256` 可能巨大 | 同样返回正确记录，但内存/时延下降 | 改善 |
| 风险 | 规模线性膨胀 | 需要严格保证历史快照不被后续写入污染 | 需测试保障 |
| 实施量 | — | Core `Zone` 状态结构 + 快照捕获改造；Runtime `OnCommitted` 去投影 | 中-大，建议一期先行 |

---

### R2 身份映射与投影查找：Runtime 第二账本 + 线性扫描

**现象**
- Runtime 维护 `_jars`（V3JarId→Jar）与 `_jarIds`（对象引用→V3JarId）双字典；Jar 被交付移除后，靠 `OnCommitted` 收到“事实字符串含 `ExecutionDelivered`”再全量扫描四区对账（`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:541-544,583-588`）。
- `FindExecutionHandle(int? executionId)` 每次线性遍历 `_executions.Values`；快照投影对每只 Jar 调用一次（`v3/src/JarSystem.V3.Runtime/V3SessionIdentityRegistry.cs:102-107`、`V3SnapshotProjector.cs:220-225`）。

**根因**
1. **身份的双源**：Core `Jar.Id` 已是稳定身份，但 Runtime 仍需维护一套可反向查 Jar 的表，原因是 `RemoveJar`/`TryGetJar` 需要按 `V3JarId` 找回对象，而 Core 没有按 Id 的索引。
2. **对账由事实字符串驱动**：Core 没有结构化“Jar 已退出世界”的通知；交付路径在 Zone 内部移除 Jar，Runtime 只能猜。
3. **执行查找结构选择错误**：用 `Dictionary<Execution, Handle>` 反查，正向按 `ExecutionId` 查找退化成线性扫描。

**失效场景**
- 长期运行后 `_executions` 增长：每次快照/提交投影成本 `O(Σ jars × executions)`；控制台刷新变慢。
- 未来新增任何物理移除路径（例如非交付清除）若未更新 Runtime 字典：残留身份在下次 `AddJar` 触发 `InvalidOperationException("Runtime Jar 身份索引残留")`（`V3WorldSession.cs:604-607`）；这是把内部一致性风险暴露成运行时异常。
- 重放/快照恢复时若宿主传入的 JarId 与 Runtime 缓存不一致，可能误判重复。

**修正走向**

| 方案 | 做法 | 评价 |
|---|---|---|
| A Core 单一身份索引 | Core 在 `World`（或 `Zone` 之上）维护 `Dictionary<JarId, Jar>`，由唯一写入路径 Add/Remove/Deliver 统一维护；Runtime 不再保存 Jar 双字典，`TryGetJar` 直接查 Core；`Jar→JarId` 直接由 `jar.Id.Value` 派生 | **推荐**：消除第二账本与字符串对账；内存更小；语义单一 |
| B Runtime 修正结构但不迁移所有权 | Runtime 改 `Dictionary<int, Execution>` 解决 O(1) 查找；用结构化提交事实（非字符串）触发对账；仍保留 Jar 双字典 | 低风险、快速缓解；但双账本根因仍在 |
| C 快照/事件中直接带 Jar 对象标识并每步重建 | 每轮重新扫描世界重建 Runtime 索引 | 简单但 O(n) 每轮，不推荐 |

**R2-A 细节与兼容影响**
- 新增 Core 内部索引不改变公开 Contracts；`V3WorldSession.AddJar` 仍返回 Core `Jar.Id` 派生的 `V3JarId`。
- 需要统一 Core 的 Jar 移除点：目前至少有 `World.RemoveJar`、`Zone.ApplyTransferJarTo`（跨区不退出世界，不需删索引）、`Zone.ApplyDeliverJars`（退出世界）、终态清理（不删 Jar）、`BootstrapAddJar`（需要加入）。索引应由 `Zone.AddJarCore/RemoveJarCore` + 交付路径调用统一通知 World，或把索引放在 World 的拓扑对象中并用 `InternalsVisibleTo` 测试覆盖所有出口。
- `RemoveJar` 的 Runtime 侧也要改成按 `V3JarId` 从 Core 索引取对象，避免直接依赖字典查找失败语义。
- `ExecutionId→Handle`：Runtime 在 `RegisterExecution` 时同时维护 `Dictionary<int, V3ExecutionHandle>`；ExecutionId 一旦分配不变，O(1)。
- 测试影响：现有 identity/replay/reconcile 测试继续有效；新增“交付后索引无残留”“非交付移除”“重复身份”“并发/重放”用例。
- 风险：Core 索引与 Zone 列表一致性必须通过不变量测试保证（可并入 `WorldInvariants` 检查 `JarId` 唯一且与四区列表一致）。

---

### R3 提交投影失败对宿主不可见

**现象**
- `WorldCommitObserverRegistry` 捕获观察者异常并写入内部 `_observerErrors`/`CommitObserverErrors`，不改变已提交结果（`v3/src/JarSystem.V3.Core/Domain/WorldCommitObserverRegistry.cs:77-130`、`World.cs:601-605`）。
- Runtime 的 `OnCommitted` 是普通观察者；它内部做 DTO 投影、读取 `_identities`、调用 `_mapper`，一旦抛出（如未注册形状、索引不一致），异常进入 Core 内部诊断，Runtime 的 `ObserverErrors` 不会记录；`/api/diagnostics` 只看 Runtime 的 `ObserverErrors`（`v3/src/JarSystem.V3.Web/V3WorldEndpoints.cs:60-67`），宿主只看到“提交记录少了”，没有原因。

**根因**
1. 观察者的“异常隔离”是正确的，但缺少**把隔离结果反馈给宿主**的合法公开通道；Core 的内部诊断不投影到公开面。
2. 提交投影逻辑与观察回调强耦合：投影越重，越容易在回调内失败（见 R1）。
3. 字符串 `Facts` 语义弱于结构化事件，使“缺记录/缺对账”的诊断难以定位到具体阶段。

**修正走向**
- 与 R1 联动：`OnCommitted` 只存原始 `WorldCommitRecord`/快照根，不在回调内做 DTO 投影；投影改为 `GetCommits` 读时执行，异常可直接以结构化失败/诊断结果返回请求方，而不是静默丢失。
- 公开面补一个只读诊断入口：在 `V3WorldSnapshot` 或 `V3WorldSession` 暴露 `CommitObserverErrors`（或统一 `V3Diagnostics` DTO），把 Core 的 `CommitObservationDiagnostics`（错误计数/样本）投影出来。这属于新增公开成员，需按 ADR-0015 走 Minor 版本（`1.0.0-preview.24` 或正式版前推进），同步更新 `ApiPublicSurfaceTests`。
- 若不想立刻扩公开面：最低限度在 `/api/diagnostics` 通过 Runtime 内部投影增加运行诊断字段（Web 侧 DTO，不影响 Contracts 版本），但 Contract 消费者拿不到；建议前者以保持“宿主只经公开面收事实”的原则。

**评估**：R1 的延迟投影解决大部分失败概率；新增只读诊断字段成本低、风险低，但需要版本治理，建议与 R1 同批设计。

---

### R4 Web 单 owner 线程串行化：确定性换吞吐

**现象**
- `V3SessionDispatcher.Invoke` 把每个请求放入 `BlockingCollection`，请求线程阻塞等待 owner 线程执行（`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:54-81`）。
- 一次慢命令（大订单求解 `StartOrder`、`RunUntilIdle`、`RecreateWorld`、供给大周期）会阻塞同一会话的所有读请求（`/api/state`、`/api/commits` 等）。

**根因**
- 线程亲和是 Session 的确定性契约（`V3WorldSession.cs:35,709-718`），Dispatcher 为满足它把所有调用串行；这是设计选择而非 bug。瓶颈不在锁本身，而在**所有读也必须排队**，且请求线程同步等待。

**修正走向**
1. **异步化 Dispatcher（低风险，不改变语义）**：端点返回 `Task<T>`，`InvokeAsync` 不阻塞 ASP.NET 线程；单会话仍串行，但线程池不被占满，耗时命令可设超时/取消（取消只在队列前生效，执行中必须保持原子性）。
2. **只读投影缓存（读隔离，推荐若出现读延迟需求）**：Runtime/宿主在成功提交后发布不可变投影（或复用 R1 的共享快照），HTTP 读端点直接读最近一次已发布投影，并附带 `WorldVersion/CommitId/SessionRevision` 标识新鲜度；写命令仍经 owner 线程。投影缓存不是第二账本——它只镜像已提交事实，不参与规则判断，符合 ADR-0008 V7 的精神；需要明确“缓存可能滞后一个提交”的契约说明。
3. **多会话并行**：一个进程可按会话分片（每会话一个 owner 线程），Web 目前单会话；若多房间/多局并行，需 Dispatcher 支持多 Session 路由（这是宿主架构演进，不是 Core 改动）。

**评估**：不改 Contracts，不改世界语义；Web 层内部改造，测试需覆盖并发请求有序性、投影新鲜度、Recreate 与请求竞争。优先级取决于是否出现读接口延迟/吞吐需求；当前控制台/单机场景可作为 P2 演进项。

---

### R5 Core 公开类型面失控

**现象**
- Core 的领域/求解类型基本都是 `public`（`World`、`Zone`、`Workbench`、`Jar`、`Execution`、`WorldScheduler`、`OrderDemand`、`ModelPlanner`、`ModelWorld` 等）。
- 只有 Contracts/Runtime 有快照测试（`v3/tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs`），Core 没有任何导出面约束；任何宿主只要加 ProjectReference 就能绕过 Runtime 直接调用 World/Execution（`v3/docs/06-宿主接入与语义化适配.md:29-34` 只是纪律，不是编译期强制）。

**根因**
- Core 最初作为可独立测试的原型库，公开类型方便测试；Runtime 通过 `InternalsVisibleTo` 已能访问 internal，实际上不需要这些类型对最终程序集公开（测试也已有 `InternalsVisibleTo`）。

**修正走向**
- 把所有 Core 类型（`Domain` + `Solving` + `Solving.Model`）降为 `internal`，只保留必要的 `InternalsVisibleTo(Runtime, Tests)`；Runtime 与 Tests 通过现有 IVT 正常编译；Web 未引用 Core，不受影响。
- 若担心第三方/示例引用：检查 solution 只有 `samples/JarSystem.V3.HostSample`（只引 Runtime）与 Tests（有 IVT）——没有外部消费者，符合 ADR-0009 “不为内部错误抽象做兼容层”。
- 需要 ADR 决策（Core 不是公开契约，理论上无需 API 版本 bump；但这是可见性收紧，应在 ADR 中声明并全量构建/测试验证遗漏引用）。
- 额外收益：编译期就能阻止 Web/宿主越过 Runtime 门面；Core 内部重构自由度显著上升。

**评估**：改动机械但面广（约 40+ 个类型声明），行为零变化；风险主要是漏改或测试/示例编译错误（编译器会直接报错，容易修）；建议在任意 Core 大重构（R1/R2/R6）之前或之后做，避免同时改两件。

---

### R6 `World` / `Execution` 巨型类：聚合根过载

**现象**
- `World.cs` 1553 行，同时承担状态所有权、四区拓扑与身份校验、提交管线、能力目录接线、移动通道、工作台泵、观察者通知、版本管理、测试接缝（`v3/src/JarSystem.V3.Core/Domain/World.cs:22-1553`）。
- `Execution.cs` 1244 行，含状态机、阶段评估、事件发射、资源绑定、放闸/工作台/交付驱动（`v3/src/JarSystem.V3.Core/Solving/Execution.cs:12-1244`）。
- 已有拆分：`ExecutionGateActionProcessor`（363 行）、`ExecutionWorkbenchActionProcessor`（242 行）、`ExecutionResourceBindings`（344 行）、`ExecutionTerminalCleanup`、`ExecutionEventStream`、`WorldTransitionScope`、`IntentLedger`、`CommitEnvelope`、`WorldCommitObserverRegistry`、`WorldCapabilityCatalog`、`WorldTopology`、`WorldVersionIndex`、`WorldResourceSnapshotProjector`。

**根因**
- 聚合根承担“状态所有者 + 提交协调者 + 拓扑导航 + 物理校验入口”多个角色；`World` 需要访问所有区与内部账本，因此天然耦合多个内部类型。
- 过程类 `Execution` 同时是状态机和动作协调器；部分行为已抽出但主循环与事件记录仍集中。

**修正走向**
- **World 组合式拆分（内部行为保持）**：
  - `WorldCommitCoordinator`：`RunTransition` 的守卫、事务作用域、验证/应用/发布顺序。
  - `WorldMovementCoordinator`：`_movementChannels` 的登记/处理/取回/取消（当前 `MovementChannelProcessor` 是静态类直连 World 私有字段，可改为通过 facility）。
  - `WorldWorkbenchCoordinator`：装/卸、装配槽、工作台队列泵。
  - `WorldIdentityGuard`：槽位空、重复 JarId、归属校验。
  - `World` 保留状态所有权与公开/内部命令门面，委托上述内部类；状态字段仍单一所有者。
- **Execution 拆分（行为保持）**：
  - `ExecutionStepper`：`Step` 主循环与动作游标（可保留在 `Execution`）。
  - `ExecutionEventRecorder`：`Emit`、message/ActionIndex/StepChecks 组装与 `ActualCost` 累加。
  - `ExecutionStageObserver`：`EvaluateCurrentStage`/阶段要求对照。
  - 与现有 `ExecutionGateActionProcessor`、`ExecutionWorkbenchActionProcessor`、`ExecutionTerminalCleanup` 统一命名/边界。
- 原则：内部重构优先于 R1/R2 之后；每步保持全量测试通过；不改变对外事件顺序与提交种类。

**评估**：纯内部重构，无契约影响；风险在于提取时改变调用顺序/异常路径（例如提交管线里故障记录顺序、事件发射顺序），需要以现有 607+7 个测试方法与新增 golden trace 测试护航；工作量大、优先级低于 R1/R2/R5。

---

### R7 跨区宿主命令两阶段语义的宿主误用风险

**现象**
- `TransferJar` / `TransferLiquid` 返回 `Accepted=true` 只表示登记成功，资源实际移动在后续 `AdvanceTick`；结果通过提交事实与快照可见（`v3/docs/05-对外API.md:50`、`v3/src/JarSystem.V3.Core/Domain/World.cs:358-455`）。

**根因**
- ADR-0016 D4/Q2 为保证“世界只有一条移动路径、顺序由边界 FIFO 决定”，将宿主命令并入移动通道；契约版本已通过 preview.22 明示，但宿主若把 `Accepted` 当“已完成”会误判。

**修正走向**
- 保留两阶段语义（不要让宿主跨区走即时后门，否则破坏 D4 有序承诺）。
- 宿主易用性改进建议（不改物理）：在文档/示例中固定“登记 → tick → 读快照/提交事实”模式；可考虑在 Web/示例层提供显式 `MoveAndAdvance` 组合辅助（宿主层，不改 Core API）；若加 Runtime 便利 API，需 ADR-0015 流程并明确它是显式推进，不是同步原语。
- 不建议增加“等待直到完成”的阻塞 API 到 Core/Runtime；单线程会话中宿主自己阻塞会死锁（owner 线程无法推进 tick）。

**评估**：当前设计正确，属于**接受并文档化**的风险；唯一可做的是示例/文档强化。零代码改动。

---

### R8 订单 1–9 件约束与模板的边界

**现象**：`OrderDemand` 只校验非空/正数/禁阴阳混装（`OrderDemand.cs:12-39`）；`OrderLibrary.TierFor` 只对模板分类强制 1–9（`OrderLibrary.cs:95-101`）。

**根因**：1–9 是示例模板的展示分级，不是世界物理上限；Core 允许任意正整数订单是“通用规则世界”的设计选择。宿主若需要游戏化上限，应在宿主层校验，而不是压进 Core。

**走向**：保持 Core 现状；在接口文档与 Web 表单明确模板上限是 UI/模板约束。不改代码。**评估**：无需替换。

---

### R9 文档/状态治理漂移

**根因**：当前文档与 ADR 索引手写引用行号、测试数量与状态；代码变更后没有自动校验；ADR 四态之外还混用“待评审/已实现”等自由文本，导致“待迁移”被误用（本次已修 ADR-0016）。

**修正走向**
- 已完成本轮事实修正（见附录改动清单）。
- 规则建议：`docs/01–07` 只写稳定符号/语义，避免写会漂移的行数/测试数量；必须写时由测试或脚本校验。ADR 只追加“现状校正”块，不改历史正文。四态标签严格限定；“待评审/已实现待评审”这类过渡状态在表外说明。
- 可选加一个 `docs` 一致性检查（脚本/测试）：扫描现行文档中的公开类型/方法数量、路由数量与源码/快照对比；不在本次实施范围。

---

## 3. 已实现功能的拆解与替代方案评估

### 3.1 功能：订单预览/启动共用的 `PrepareForStart` 与 Runtime 投影耦合

**现状拆解**
- `V3WorldSession.PreviewOrder` 直接调用 `Core.Solving.Execution.PrepareForStart`（`internal` 经 IVT）→ 返回一个“候选 Execution”对象，再通过 `V3SnapshotProjector.CaptureOrderPreview` 读取其 `PreviewModel/PreviewLockedJars/PreviewLiquidReservations/Plan`（`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs:328-351`、`V3SnapshotProjector.cs:137-202`）。
- 优点：预览与启动共用同一条求解/复核路径，保证“预览与随后启动一致”（测试已覆盖，`V3WorldSessionTests.cs:354-395`）。
- 问题：Runtime 依赖 Solving 的内部候选对象形状；任何 `Execution` 内部重构都会传导到 Runtime 投影；`PrepareForStart` 语义是“只读候选”，但对象类型与真实执行相同（`Execution`），边界容易混淆；候选对象携带资源绑定状态（虽然不写世界），可被误用。

**替代方向**
- 在 Core.Solving 增加一个明确的只读规划结果类型（如 `OrderPlanPreview`：规则路径、计划动作列表、锁定/预留需求、模型路线）作为 `PrepareForStart` 的独立返回或 `OrderPlanner.Preview` 输出；`Execution.Create` 内部复用同一结果并继续锁资源。
- Runtime 只投影 `OrderPlanPreview`，不再持有 `Execution` 候选对象；`Execution` 完整对象只存在于真正启动后的 Query 路径。
- 不改变 `V3OrderPreview` 公开 DTO；不改变预览只读性；`ApiPublicSurfaceTests` 不变。

**替换评估**：解决 Runtime 与 Execution 内部结构耦合，降低未来 R6 拆分 Execution 时的跨层修改；需新增一个 Core 内部类型与调整 `V3SnapshotProjector`，中等偏小工作量；风险是保持动作/代价/需求投影逐字段一致（用现有预览与启动对比测试覆盖）。**建议 R2/R6 之间实施或随 R6 一起做。**

### 3.2 功能：移动通道（放闸三步 + 宿主两步）

**现状拆解**
- `MovementChannel`（326 行）：每边界一条 FIFO，存登记项与已处理结果；`MovementChannelProcessor`（500 行）：逐个体 Check/Apply + 液体整批移动 + 事实生成；`ExecutionGateActionProcessor`（363 行）：登记/取回/后置检查；`World.RegisterMovement/TryTakeMovementResult/Cancel...`：三次独立提交与取消。
- 设计优点：通道不阻塞、无等待态；零移动也消耗登记并产生事实；部分移动保留前缀；宿主与放闸共用同一路径，顺序与重放确定。
- 可改进点：
  1. `MovementChannelProcessor` 内逐个体移动顺序通过 `StableOrder` 保证（已满足重放要求），但单文件同时做 Jar 移动、液体整批、事实与 `MovementResult` 构造，职责偏多；可抽出 `MovementBatchExecutor`（纯执行）与 `MovementFactBuilder`。
  2. 结果取回 `MovementResult` 为内部结构，只服务 Execution 与提交投影；未来观察 DTO 扩展（如逐个体原因）需要新增字段，应推进 ADR-0015；当前不轻改。
  3. 宿主的“已登记”语义只靠文档与返回字段；可增加宿主侧 `PENDING` 语义展示，但无需改 Core。
- **替换评估**：核心语义正确，不需要推翻重来；只建议做内部类拆分（随 R6），不做行为替换。ADR-0016 方向保留。

### 3.3 功能：求解器（规则空间 → 数量求解 → 路径物化）

**现状拆解**
- `ModelFeasibilityRuleSpace`：按 `JarType` 生成单 Jar 可选来源/操作 lineage（原样交付、Fill/Drain/Reshape），再对每台工作台生成辅助 Drain 候选（`v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityRuleSpace.cs:181-248`）。
- `ModelWorld`：四区库存/占位/可用快照与路线边界；锁定的 Jar 与预留液按 blocked 计数（`ModelWorld.cs:37-138`）。
- `ModelFeasibilityQuantitySolver`：规范化状态空间（库存 + 工作台占位 + 液体操作计数）的代价搜索与剪枝（`v3/src/JarSystem.V3.Core/Solving/Model/ModelFeasibilityQuantitySolver.cs`）。
- `ModelPlanBuilder` + `ModelLiquidFlowAllocator`：物化为 `ModelAction`（放闸/工作台动作/阶段推进），并满足“倒出先于倒入”。
- 差分基准：`ModelFeasibilityMatcher`（逐副本）与 `ModelFeasibilityRulePathEnumerator`（完整枚举）只在测试/对照路径使用。

**可改进观察**
1. **求解入口分散**：Runtime 调 `Execution.PrepareForStart`，其内部直接调 `ModelPlanner.BuildRuleSpace` + `FindBestMatchingPath` + `BuildPlan`；`Monitor` 又从 `ModelPlanner` 取路径。可考虑在 Core.Solving 增加一个显式 `OrderPlanner` 外观（内部类型），统一“规则空间/求解/物化/校验”的组合，避免多个调用点重复编排。属于可维护性改进，非缺陷。
2. **一致性保证**：`PrepareForStart` 对 Monitor 提供的 `selectedPath` 会重新校验 `ContainsPath/MatchesOrder/Matches`（`Execution.cs:110-123`），这是“预测不是承诺”的关键；应保留并继续用契约测试固定。
3. **不要合并旧 Matcher**：其作为独立实现承担差分测试，删除会失去回归能力（`docs/02:62-72`）。
- **替换评估**：算法层没有更优的必须替换项；建议只做入口封装（低风险，不改变行为）。若未来订单规模显著增大，可评估“规则空间按 `RouteVersion` 缓存”，但当前单线程/规模下不构成必要项。

### 3.4 功能：Web 宿主（Dispatcher + Supply + Simulation Runner）

**现状拆解**
- `V3SessionDispatcher`：单 owner 线程 + 阻塞队列 + 同步等待；持有 Session 与 Supply 成对替换（`RecreateWorld` 先预检旧 Session 可关闭，再在旁构建新 Session/Supply，成功后切换；失败只销毁未发布候选）——这是较好的发布/回滚模式，避免“失败的切换却替换了状态”（`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs:135-173`）。
- `ResourceSupplyEngine`：生产者配置/累积/缓冲/背压/交付记录；Jar 身份来自 `(nonce, producerId, sequence)` 哈希，重建世界不会碰撞（`ResourceSupplyEngine.cs:94`）。
- `WorldSimulationRunner`：`BackgroundService` 周期循环，先供给周期再 `AdvanceTick`；`_running` 由 `Start/Stop` 控制（`WorldSimulationRunner.cs:63-117`）。
- `wwwroot/app.js`：1211 行控制台，包含宿主侧“订单草稿/监视列表/形状目录编辑/配置导入导出”等概念，真正进入世界仍只有 `StartOrder`（`docs/07:72-73`）。

**可改进点**
1. **同步阻塞 Dispatcher**（见 R4）：可改异步完成源，减少请求线程阻塞；控制台轮询读接口可用投影缓存。
2. **`ResourceSupplyEngine` 与 `WorldSimulationRunner` 并发边界**：Runner 通过 Dispatcher 串行化，正确；但 `Snapshot()/Start()/Stop()` 走自身锁，与 Runner 的 owner 线程执行并存，状态一致性依赖锁；尚可。建议为 Runner 状态变化增加结构化诊断事件或与 session `StateChanged` 区分（目前 `SimulationRunnerSnapshot` 足够）。
3. **控制台与宿主概念混在 `app.js`**：1211 行单文件同时做 API 封装、状态机视图、表单、配置导入导出；若后续 UI 继续增长，建议拆分为 `api client / projection store（按 JarId 绑定）/ view components / host-only draft store`（对应 ADR-0008 投影规则），不改变后端。属于前端可维护性改进，非架构阻塞。
- **替换评估**：后端架构无须推翻；异步化与投影缓存为可选增强。若目标是“控制台仅作调试样板”，现有实现足够；若作为真实客户端，建议按 R4 方案演进。

### 3.5 功能：交付/终态清理（过程契约的落点）

**现状拆解**
- `Execution.Deliver()` → `Zone.CheckDeliverJars/ApplyDeliverJars` + `ExecutionDeliveryPolicy`；交付边界移除 Jar、扣减预留液；`ExecutionTerminalCleanup` 处理中止/失败/交付后的锁、预留、队列项与待消费结果清理；`Faulted` 不经过终态清理（`v3/docs/03-三层契约.md:96-104`、`v3/src/JarSystem.V3.Core/Solving/WorldInvariants.cs:80-127`）。
- 设计合理：只有“交付”能永久移除 Jar；`Failed/Aborted` 不回滚已提交事实，仅清理本执行锁/预留/队列；`Faulted` 冻结残留并由不变量豁免（世界已故障不能继续写）。

**可改进点**：交付路径在 Zone 内部删 Jar，导致 Runtime 需要字符串对账（R2）。若采用 R2-A 的 Core 身份索引，交付过程应由 Core 统一发出“Jar 退出”的结构化事实（已有 `ExecutionDelivered` 事实，但可增加明确 `JarRetired`/`DeliveredJar` 结构化字段或内部回调），消除字符串依赖。

**替换评估**：语义无需改变；只改“身份索引维护方式”，属 R2 配套，低行为风险（需测试覆盖交付/中止/失败/Faulted 与不变量）。

---

## 4. 修正路线与优先级（建议，不替用户决策）

| 优先级 | 项 | 是否改公开契约 | 核心改动 | 预估风险 | 前置 ADR |
|---|---|---|---|---|---|
| P1 | R1 共享快照 + 延迟投影 + 字节预算 | 否（DTO 不变） | Core Domain 状态快照结构、Runtime OnCommitted/GetCommits | 中 | 新 ADR（观察内部实现） |
| P1 | R2 Core 身份索引 + O(1) 执行查找 + 去字符串对账 | 否 | Core World/Zone 索引、Runtime 注册表精简 | 中 | 新 ADR（内部所有权调整） |
| P1 | R3 投影诊断可见性（与 R1 同批） | 是（新增只读诊断成员，Minor） | Runtime/Core 诊断投影 | 低 | ADR-0015 版本记录 + 快照测试 |
| P2 | R5 Core 类型 internal 化 | 否（Core 非公开契约） | 可见性收紧 + 边界测试 | 低-中 | ADR 记录 |
| P2 | 3.1 预览结果类型化（去 Execution 候选耦合） | 否 | Core 新内部预览结果、Runtime 投影 | 低-中 | 可并入 R6 ADR |
| P2 | R4 Web 异步 Dispatcher + 只读投影缓存 | 否（Web 内部） | Dispatcher API、读端点、缓存新鲜度 | 低-中 | 宿主方案记录（非 V3 契约） |
| P3 | R6 World/Execution 内部拆分 | 否 | 纯结构重构，分步执行 | 中-高 | 重构 ADR + golden trace |
| P3 | 3.2 移动通道内部类拆分 | 否 | `MovementChannelProcessor` 拆执行/事实构造 | 低 | 可并入 R6 |
| 保持 | R7 两阶段跨区命令 / R8 1–9 约束 / 3.3 求解算法 | — | 不改语义，只补文档/示例 | — | 现有 ADR 已覆盖 |
| 流程 | R9 文档治理与一致性检查 | — | 本轮已修正；后续加校验 | 低 | 无 |

**落地顺序建议**：R2 先于 R1（R2 涉及身份所有权，改完投影器可简化；两者可并行但测试相互影响）→ R1 + R3 同批设计 → R5 可见性收紧（给后续内部重构上锁）→ 3.1/R4 → R6/3.2 内部拆分。每步遵循项目纪律：先 ADR/登记 → 失败测试 → 实施 → 同步文档。

**不建议的方向（与项目公理冲突）**
- 引入回滚/补偿事务或“失败即恢复初态”：违反 ADR-0006/0007 的不回滚公理。
- 合并提交历史与执行事件为单一全局时间线：ADR-0010 D7 明确两套视角并存，避免第二套事实权威。
- 给宿主跨区转移开同步后门或缓存结果：违反 ADR-0016 D4 单一移动路径与秩序列。
- 把 1–9 或阴阳混装之外的游戏规则塞进 Core 订单模型：违背宿主/引擎边界。
- 删除旧 `ModelFeasibilityMatcher` 或削弱差分测试：违反项目“断言替换而非删除”的纪律。

---

## 5. 本轮文档修正清单（基于代码事实）

| 文件 | 改动 | 依据 |
|---|---|---|
| `v3/docs/architecture/README.md` | ADR-0016 索引由“待迁移，已决策未实施”改为“H1–H5 已实施，待统一评审，不自行转正” | `MovementChannel*.cs`、`WorldCapabilityCatalog.cs`、preview.22/23 已落地 |
| `v3/docs/architecture/adr-0016-...md` | 状态由“待迁移”改为“已实现，待统一评审”，并说明与 ADR-0009 四态定义的关系；删除对 `codeworld/fixes/*` 的外部引用，改为 V3 内源码/测试引用 | `adr-0009-design-supersession-policy.md:45-50`；本目录“不引用 V3 之外工程”规则 |
| `v3/docs/07-运行与运维.md` | 测试数量由“602 个测试”改为“614 个测试方法（607 Fact + 7 Theory，含 29 条 InlineData）” | 源码属性计数 |
| `v3/docs/02-架构与分层.md` | `Execution.cs` 行数 1160 → 1244 | 当前源码行数 |
| `v3/docs/03-三层契约.md` | Check/Apply 表述改为“基准路径 + 实现中 AddJar 存在一次防御性重复复核”，并挂源码位置 | `World.cs:712-717`、`Zone.cs:497-502` |
| `v3/docs/architecture/adr-0006-physical-world-contract.md` | 增加“现状校正（2026-12-15）”注记：CommitExpanders 已不存在，放闸由通道处理器承担 | 当前文件清单与 `MovementChannelProcessor.cs` |
| `v3/docs/architecture/design-note-0002-commit-object-model.md` | 增加现状校正注记：`c-phase-implementation-log.md` 已删除，CommitExpanders/WorldCommitInfo 不存在 | `architecture/README.md:20`、当前 `WorldCommitObservation.cs` |
| `v3/docs/architecture/design-note-0005-host-runtime-api-boundary.md` | 增加现状校正注记：Jar 稳定 ID 已下沉 Core（ADR-0005），Runtime 由 Jar.Id 派生 V3JarId | `V3SessionIdentityRegistry.cs:118` |
| `v3/docs/architecture/supersession-register.md` | v0.2→v0.3：SUP-002 `World.cs` 行号 105-111→127-133；SUP-011 `OrderDemand.cs` 12-35→12-39，状态仍全部待重验 | 当前源码行号 |

---

## Phase 0 求证更新（2026-12-15 晚）

本节把上文“风险”改为“已求证状态”，数据与命令见 [`v3-risk-verification-2026-12-15.md`](v3-risk-verification-2026-12-15.md)，进度索引见 [`v3-architecture-correction-ledger.md`](v3-architecture-correction-ledger.md)。

- 基线：Debug/Release 构建 0 警告 0 错误；测试 Debug/Release 均 Total 636 / Failed 0；API `1.0.0-preview.23`。
- **已确认**：R1（8192 Jar 下每条提交保留约 3.1–3.6 MB，256 条约 0.9 GB）、R4（读请求被 400 ms 命令阻塞 402 ms）、R5（Core 导出 94 个公开类型）、R3（静态：`CommitObserverErrors` internal，未做故障注入）、R6（`World.cs` 1553 行 / `Execution.cs` 1244 行）、R9（ADR 状态标签混用）。
- **部分确认**：R2（结构债）；P-04 正常 RemoveJar 路径无残留，交付路径仍依赖 `ExecutionDelivered` 字符串对账。
- **非问题/不修**：R7（两阶段命令）、R8（订单 1–9 属模板层）。
- **待用户 Gate 0**：目标负载包线、R1–R9 裁剪、ADR-0017（双轴状态提案）与台账位置。未过 Gate 0 不写 0018+ ADR、不改源码。
