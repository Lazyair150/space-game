# Audit 0002：V3 状态写入边界

- 日期：2026-12-04（P0/P1/P2 更新）
- 状态：P0 已修复；P1 决策完成；P2 已清理；P3 明确为公开 API 前的待办
- 范围：`src/JarSystem.V3.Core` 全部状态写入入口、生产调用点、版本发布路径
- 基线：`v3/event-model-contract`，185 tests / 0 warning
- 关联：[ADR-0001](adr-0001-post-commit-readonly-observation.md)、[Design Note 0001](design-note-0001-post-commit-observation.md)、[Review 0001](review-0001-commit-observation-contract.md)

## 结论

`World` 拥有**公开命令入口**和**版本权威**，但“World 是唯一物理写入路径”仍不成立。

准确的表述是：

- 公开 `World.Try*`、Bootstrap、Seal 都经过 `World.Execute` 或 `World.RunTransition`。
- `Execution` 的 Lock、Gate、Deliver、Abort、Apply、工作台队首执行都已包在 `World.RunTransition` 中。
- 但 `Zone`/`Workbench`/`Queue` 的 internal 写方法仍对整个 Core 程序集可见；这是**信任边界**，不是编译期授权。
- 工作台队列的 `Enqueue/TryTakeResult/CancelExecution` 仍不经过 `World.RunTransition`，也不发布 `World.Version`；它们是执行局部调度状态，但确实可通过 `Workbench.OperationQueue` 观察到。
- 提交观察只覆盖 `RunTransition`；单区公开命令（`World.TryAddJar` 等）走 `World.Execute`，会改变版本，但**不会通知提交观察者**。这是 Stage 1 原型的明确限制。

因此，**“公开 API 层唯一入口”成立，“所有可观察状态都经过提交观察”不成立。** 这也是当前观察机制不能公开的原因之一。

## 状态所有权

| 状态 | 唯一权威持有者 | 写入方式 |
| --- | --- | --- |
| `World._sealed` | World | `Seal()` 经 `RunTransition` |
| `World._executionCounter` | World | `PeekNextExecutionId` 只读；`CommitExecutionId` 由 `RunTransition` 提交时推进 |
| `World._changeCounter` / `_zoneVersions` | World | `Zone.NotifyChanged` → `Bump`；`World.Touch` 是内部便捷方法 |
| `World` 四区引用 / 路线 | World | 构造期只读 |
| `Zone._jars` / 液体 / `_liquidReservations` | Zone | internal 写方法；多数由转移调用 |
| `Workbench._jars` / 存量液 | Workbench | internal 写方法；由 Zone 或独立工作台队列调用 |
| `WorkbenchOperationQueue._entries/_results` | Queue | internal 写方法；不发布 `World.Version` |
| `Execution` 状态/锁集/计划/事件/计数 | Execution | 自身方法，生命周期写入包在转移中 |
| `Jar.Type` / `ExecutionId` | Jar（由 Zone/Execution 写入） | internal setter |

## 写入口清单（修复后）

### 1. World 公开门面

| 入口 | 可见性 | 授权/提交 | 版本发布 | 提交观察 |
| --- | --- | --- | --- | --- |
| `BootstrapAddJar` / `BootstrapAddLiquid` | public | `World.Execute`；Seal 前 | Zone `Changed` → `Bump` | **否** |
| `Seal` | public | `RunTransition(Seal)` | 无 changed zone | 是（成功时） |
| `TryAddJar` / `TryRemoveJar` | public | `World.Execute` | Zone `Changed` → `Bump` | **否** |
| `TryAddLiquid` / `TryRemoveLiquid` | public | `World.Execute` | Zone `Changed` → `Bump` | **否** |
| `TryTransferJar` / `TryTransferLiquid` | public | `World.Execute` | 源/目标各一次 `Bump` | **否** |

`World.Execute` 检查 `_commandDepth` / `_observerDepth`，拒绝时零副作用；但它不是 `WorldTransitionScope`，所以不汇总 changed zones，也不通知观察者。

### 2. Execution 公开入口

| 入口 | 是否经 World 转移 | 实际写入 | 结论 |
| --- | --- | --- | --- |
| `Execution.Create` → `Lock` | `RunTransition(ExecutionLock)` | 锁 jar、预留液体、写 `ExecutionId` | 完整 |
| `Step` → Gate | `RunTransition(GateOpened)` | Zone 转移 | 完整 |
| `Step` → Operation 入队/取结果 | **否** | Queue entries/results | 队列是执行局部状态；见 P3 |
| `Step` → Deliver | `RunTransition(ExecutionDeliver)` | Zone 交付、释放锁 | 完整 |
| `Abort` | `RunTransition(ExecutionAbort)` | 释放锁/预留、清队列 | 完整 |
| `Apply` | **是**（P0 修复） | 经 `World.ApplyWorkbenchOperation` → `Zone.TryApplyWorkbenchOperation` | 完整 |
| `Run` → `TryExecuteOwnHead` | **是**（P0 修复） | 经 `World.ExecuteWorkbenchQueueHead` → `Queue.TryExecuteHead` | 完整 |

`Apply` 与 `TryExecuteOwnHead` 现在都在 `RunTransition` 内，因此受 `_commandDepth/_observerDepth` 保护，也会触发提交观察。观察者回调中重入会返回 `ReentrantMutation`，不会写世界。

### 3. Scheduler

| 入口 | 是否经 World 转移 | 结论 |
| --- | --- | --- |
| `WorldScheduler.TryStart` → `Execution.Create` | 是（Lock） | 完整 |
| `WorldScheduler.Tick` 队列泵 | 是（`QueueExecute`） | 完整 |
| `WorldScheduler.Tick` 执行 `Step` | Gate/Deliver/Apply 是；Operation 队列写入否 | 与 Execution 相同 |

### 4. Zone / Workbench / Queue internal 写面

| 入口 | 调用方 | 是否总在 World 转移内 |
| --- | --- | --- |
| `Zone.TryReserveLiquid` / `ReleaseAllLiquidReservations` | Execution Lock/Abort/Deliver | 是 |
| `Zone.TryTransferJarTo` / `TryTransferReservedLiquidTo` | World 命令、Execution Gate | 是 |
| `Zone.TryApplyWorkbenchOperation` | `World.ApplyWorkbenchOperation`（Execution.Apply） | 是 |
| `Zone.TryDeliverJars` | Execution.Deliver | 是 |
| `Zone.TryAddLiquid` / `RemoveLiquid` | World 命令 | 是 |
| `Workbench.TryApply` / `TryAddLiquid` / `RemoveLiquid` | Zone，或独立工作台 Queue | 独立工作台不属于 World |
| `Queue.Enqueue` / `TryTakeResult` / `CancelExecution` | Execution | **否**，且不发布 `World.Version` |
| `Queue.TryExecuteHead` | Execution.TryExecuteOwnHead、Scheduler | 是；两者都包 `RunTransition(QueueExecute)` |

### 5. 其他写面

- `World.Touch`：internal，`GuardNotObserving`；调用方只有 `Execution.MarkLockedZones`。它没有 `_commandDepth` 检查，但调用点都在转移/清理内。
- `World.CommitExecutionId`：internal，`GuardNotObserving`；只在 `RunTransition` 成功提交时调用。
- `Jar.ExecutionId`：internal setter；写入点 `Execution.ApplyLockedJars`（Lock 转移）、`Execution.ReleaseLocked`（Abort/Deliver 转移或 Lock 失败清理）、`Zone.TryDeliverJars`（Deliver 转移）。
- `Zone.NotifyChanged`：internal；由 `Zone.Publish` 调用；`World.Publish` 在转移提交后按固定区序调用。
- `Workbench.Changed`：internal；由 Zone 构造时挂接；独立工作台写路径直接发布。

## P0：Execution 写旁路（已修复）

### 原问题

- `Execution.Apply` 直接调用 `Zone.TryApplyWorkbenchOperation`，不经过 `World.RunTransition`。
- `Execution.Run` → `TryExecuteOwnHead` 直接调用 `Queue.TryExecuteHead()`，不经过转移。

### 修复

- `Execution.Apply` 现在构造 `WorkbenchQueueEntry` 后，在 `RunTransition(WorkbenchOperation)` 内调用 `World.ApplyWorkbenchOperation(...)`；失败返回 `Reject`，观察者重入返回 `false`，正常失败走 `Fail`。
- `Execution.TryExecuteOwnHead` 在 `RunTransition(QueueExecute)` 内调用 `World.ExecuteWorkbenchQueueHead(zone, scope)`。
- `World` 新增 internal `ApplyWorkbenchOperation` / `ExecuteWorkbenchQueueHead`，Execution 不再直接触达 Zone/Queue 写方法。

### 验证

`WorldAuthorityTests` 新增：

- `WorkbenchOperationPublishesOneChangeForTheWorkbenchZone`：Apply 后工作台区版本只 +1。
- `ObserverCannotReenterExecutionApply`：观察者回调中 Apply 返回 false，Jar 类型/Main 版本不变，无 `OperationApplied` 事件。
- `ObserverCannotReenterExecutionRunQueuePump`：观察者回调中 Run 不能推进队首；回调后正常 Run 可交付。
- `RejectedLockDoesNotAdvanceExecutionId` 仍覆盖预检失败不消耗编号。

## P1：internal 写面的授权模型（决策）

不引入“只读 token 参数”或把 Zone/Workbench 移入 World 内部类型；当前选择是：

- **保持 internal，明确它是 Core 信任边界**；
- 用架构反射测试防止写方法被意外公开：
  - `CoreStateWriteSurfacesRemainInternal` 检查 Zone/Workbench/Queue 写方法与 `Jar.ExecutionId` setter 均为 internal；
  - `RemovedWriteSurfacesStayRemoved` 检查已删除写面不再出现；
  - 检查 `World.TryAddJar` 返回 `WorldCommandResult`、`WorldMonitor.TryStart` 已删除。

这不能阻止 Core 内新增直接调用，但能在公开 API 前挡住“意外公开写面”。真正的编译期授权需要后续把 Zone/Workbench 变成 World 私有类型或引入 scope token，属于 Stage 2+。

## P2：无调用者写面（已清理）

- 删除 `Zone.TryAcceptJar`、`Zone.TryAcceptLiquid`、`Zone.ReleaseLiquid`。
- 删除 `WorkbenchOperationQueue.CancelAll`。
- `ZoneTransferTests` 改用 `ReleaseAllLiquidReservations`。
- 反射测试 `RemovedWriteSurfacesStayRemoved` 防止回归。

## P3：工作台队列与观察覆盖

### 队列状态

`Queue.Enqueue/TryTakeResult/CancelExecution` 仍直接修改 `_entries/_results`，不发布 `World.Version`，也不经过 `RunTransition`。决策：**明确排除出“World 领域状态提交”**，理由：

- 队列是执行局部调度状态，生命周期由 Execution 管理；
- 队列项不改变 Jar/液体状态；
- 当前 Web 投影把它作为 `WorkbenchResourceSnapshot.Queue` 只读快照，而不是事件提交。

但必须承认：`Workbench.OperationQueue` 是可观察状态，`World.Version` 不覆盖它。若未来需要“版本覆盖所有可观察状态”，应把 Enqueue/Cancel/Result 纳入转移并发布，而不是在 Web 层补丁。

### 单区命令的观察缺口

`World.TryAddJar` 等单区命令走 `World.Execute`，只 `Bump` 版本，不调用 `NotifyCommitted`。因此：

- 版本变了，但提交观察者不会收到；
- 不能声称“所有 World 命令都有提交观察”。

公开观察 API 前必须二选一：把 `Execute` 改成 `RunTransition` 并汇总 changed zones，或明确“观察只覆盖批量转移”。

### 错误列表

`CommitObserverErrors` / `CommitSnapshotErrors` 目前无上限。Stage 1 内部原型接受；公开 API 前需要：

- 设上限并暴露丢弃计数；或
- 暴露 `Clear...` 并由宿主负责；或
- 改为错误回调，不保留历史。

该项尚未实现，是公开 API 的门禁项。

## 未声称

本审计**不**声称：

- World 已拥有全部物理写入路径；
- `RunTransition` 是唯一版本递增路径（`World.Execute` 仍直接 `Bump`）；
- 队列状态已纳入 World 版本；
- 提交观察覆盖所有 World 命令；
- internal 写面已有编译期授权；
- 观察者错误列表有上限。

## 证据索引

- `World` 门面：`World.cs` 的 `Execute`、`RunTransition`、`Seal`、`BootstrapAdd*`、`Try*`
- `World` 观察：`WorldCommitObservation.cs`、`World.NotifyCommitted`
- `Execution`：`Lock`、`GateTransfer`、`Apply`、`TryExecuteOwnHead`、`Deliver`、`Abort`
- `Zone`：`Publish`、`TryApplyWorkbenchOperation`、`TryTransfer*`、`TryDeliverJars`
- `Queue`：`Enqueue`、`TryExecuteHead`、`TryTakeResult`、`CancelExecution`
- 测试：`tests/JarSystem.V3.Tests/WorldAuthorityTests.cs`、`WorldCommitObservationTests.cs`、`ZoneTransferTests.cs`


## 当前分支补充（2026-12-06）

本审计的 P3“单区命令观察缺口/公开 API 前待办”属于旧基线。当前分支已将 World Jar/Liquid Add、Remove、Transfer 及 Workbench 身份寻址命令统一接入 `RunTransition`，删除旧 `World.Execute` 写路径，并公开 `World.ObserveCommits`。观察 API 的边界见 `docs/19`、`docs/23`；不因此宣称持久化日志或 Event Sourcing。

## 当前清理轮补充（2026-12-07）

第二轮清理在既有写入边界基础上检查了 V3 全部 46 个生产 C# 文件与 47 个测试文件。此次没有改变 World/Zone/Workbench/Queue/Execution 的写入责任，也没有增加新的 Core 写入口。

- 保留既有结论：World 是公开命令门面；Zone、Workbench、Queue 的状态写入方法保持 internal；Execution 的 Lock/Gate/Apply/QueueExecute/Deliver/Abort 通过受控 World 转移路径；队列 Enqueue/Cancel/Result 仍是执行局部调度状态，按既有决策不计入 World Commit/Version。
- 既有反射测试仍锁定写入可见性：`WorldAuthorityTests.CoreStateWriteSurfacesRemainInternal`、`RemovedWriteSurfacesStayRemoved`、`WorldMutationBoundaryTests.DirectMutationMethodsAreNotPublicApi`。
- 复核发现 World 同时保留 Zone 地址、`ResourceRef` 地址和 WorkbenchId 专用资源命令。它们在语义上有重叠，但属于 Core 公开方法面；在 preview API 版本治理与调用者迁移策略确定前，不直接删除。
- 本轮的 `WorldMonitor` 与 `CommitEnvelope` 清理属于读模型/提交诊断内部成员收敛，不改变本审计所述状态写入口或提交边界。具体变更和 CI 证据见 [V3 项目清理记录](../48-V3项目清理记录.md)。
- CORE-AUDIT-001 仍未关闭：还需逐个列出全部 public/internal 写方法的生产调用者、构造/初始化 setter 路径、跨程序集引用和反射/序列化/动态访问，再将每项映射到测试证据。当前源文件清点不能替代 Roslyn 符号级调用图。



> **现状优先级说明（2026-12-07）**：上文 P3 与“未声称”段落记录的是早期阶段快照。当前分支的准确状态以本节“CORE-AUDIT-001 逐方法复核”为准；尤其是队列转移、单区命令观察和错误日志上限已经演进。

## CORE-AUDIT-001：逐方法复核（2026-12-07）

### 1. World 公开写入口矩阵

| 写入口 | 实际路径 | 提交边界 / 证据 |
| --- | --- | --- |
| `Seal`、`BootstrapAddJar/Liquid` | `World.RunTransition` | Seal / Bootstrap*；拒绝检查与变更登记在同一 scope |
| `TryAdd/RemoveJar`、`TryAdd/RemoveLiquid`（含液种重载） | `World.RunTransition` | JarAdd/Remove、LiquidAdd/Remove |
| `TryTransferJar/Liquid(Zone, Zone)` | `World.RunTransition` → 私有 Transfer* | JarTransfer / LiquidTransfer |
| `TryTransferJar/Liquid(ResourceRef, ResourceRef)` | `World.RunTransition` → 地址解析 → 同一私有 Transfer* | 与 Zone 重载共用实现，不是第二写入路径 |
| `TryAdd/RemoveJarTo/FromWorkbench`、`TryAdd/RemoveLiquidTo/FromWorkbench` | `World.RunTransition` → WorkbenchId 解析 → Add/Remove* | 与 Zone 命令共用资源写入实现 |
| `TryAttachWorkbench` / `TryDetachWorkbench` | `World.RunTransition` → Attach/Detach | 槽位身份、代次和依赖检查在提交边界内 |
| `ObserveCommits`、查询/快照方法 | 只读或订阅 | 不属于状态写入口 |

公开资源命令的 Zone、ResourceRef、WorkbenchId 三种寻址形式存在方法面重叠，但不是重复的底层写实现。它们属于已公开的 preview API；在 API 版本治理和调用者迁移前不删除。

### 2. Execution / Scheduler / Queue 写入矩阵

| 写入口 | 生产调用者 | 转移种类 | 说明 |
| --- | --- | --- | --- |
| Jar 的 `ExecutionId` 锁定 | `Execution.Lock` | ExecutionLock | 候选编号仅在提交成功时由 World 推进 |
| Zone 液体预留 / 释放 | `Execution.Lock` / `ReleaseLocked` | ExecutionLock / ExecutionAbort / ExecutionDeliver | 预留账本由 Zone 或其 Workbench 持有 |
| 跨区 Jar / 液体 / 预留液转移 | `Execution.GateTransfer` | GateOpened | 先复核，再由 Zone Apply 原语写入 |
| 工作台操作 | `Execution.Apply` → `World.ApplyWorkbenchOperation` → Zone | WorkbenchOperation | Execution 不直接调用 Workbench 写原语 |
| 队列入队 | `Execution.StepOperation` | QueueEnqueue | Queue.Changed 由 World 接入当前 scope |
| 队首执行 | `Execution.TryExecuteOwnHead` → `World.ExecuteWorkbenchQueueHead`；或 `WorldScheduler.Tick` | QueueExecute | 附着于 World 的工作台经 Zone Check/Apply；调度器不成为第二写入权威 |
| 取走队列结果 | `Execution.StepOperation` | QueueResultConsume | 队列结果的删除也形成提交事实 |
| 取消执行队列项 | `Execution.Finish` / `Deliver` | ExecutionAbort / ExecutionDeliver | 取消项数写入 QueueCancelledFact |
| Jar 交付、释放锁 | `Execution.Deliver` / `ReleaseLocked` | ExecutionDeliver / ExecutionAbort | `Zone.ApplyDeliverJars` 清空 Jar.ExecutionId |

World 构造时通过 `WireQueue` 订阅每个已装配工作台的 Queue.Changed；队列变更发生在 `RunTransition` 时由 `OnQueueChanged` 登记到 `WorldTransitionScope.QueueChanges`，提交身份、参与者 Validate、CommitEnvelope 和 CommitInfo 都携带队列版本。

**队列版本与 World.ZoneVersion 是两套版本**：队列变化参与 World Commit/观察，但不会伪装成 Zone 资源变化，也不增加 ZoneVersion。队列仍保有自己的 `WorkbenchOperationQueue.Version`。旧版“队列不经过提交观察”的结论已不适用于当前分支。

### 3. Zone / Workbench 写原语与调用归属

| 类型 | 写原语 | 生产调用归属 | 测试证据 |
| --- | --- | --- | --- |
| Zone | Attach/DetachWorkbench | World Attach/Detach 转移 | WorldSlotCommandTests、WorkbenchSlotTests |
| Zone | Add/RemoveJar、ApplyAdd/RemoveJar | World 资源命令；Execution 的 Gate/Deliver 路径 | WorldMutationBoundaryTests、ZoneTransferTests、ExecutionTests |
| Zone | ApplyTransferJarTo / ApplyTransferLiquidTo / ApplyTransferReservedLiquidTo | World Transfer 或 Execution Gate | ZoneTransferTests、ExecutionTests |
| Zone | TryReserveLiquid / ConsumeReservedLiquid / ReleaseAllLiquidReservations | Execution Lock、Apply、Abort、Deliver | WorkbenchReservationAtomicityTests、ExecutionTests |
| Zone | ApplyAddLiquid / ApplyRemoveLiquid(OfType) | World 液体命令、Execution 转移 | WorldMutationBoundaryTests、ZoneTransferTests |
| Zone | Check/ApplyWorkbenchOperation | World.ApplyWorkbenchOperation；队列附着 World 时的队首执行 | WorldAuthorityTests、WorkbenchQueueTests |
| Zone | ApplyDeliverJars | Execution.Deliver | ExecutionTests、WorldSchedulerTests |
| Workbench | AddJar / RemoveJar / RemoveJars | Zone 对工作台槽的资源委托；RemoveJars 由 Zone.ApplyDeliverJars 批量交付调用 | WorldMutationBoundaryTests、ExecutionTests、ZoneTransferTests |
| Workbench | TryApply / TryAddLiquid / RemoveLiquid | Zone.ApplyCheckedWorkbenchOperation；独立 Workbench 队列的无 World 场景 | WorkbenchOperationTests、WorkbenchQueueTests |
| Workbench | Reserve/Consume/ReleaseAllLiquidReservations | Zone 对工作台账本的委托 | WorkbenchReservationAtomicityTests |
| Queue | Enqueue / TryExecuteHead / TryTakeResult / CancelExecution | Execution 的 QueueEnqueue/QueueExecute/QueueResultConsume/Abort/Deliver 转移 | WorkbenchQueueTests、WorldAuthorityTests、WorldSchedulerTests |

Zone/Workbench/Queue 的写原语仍为 `internal`，而不是编译器强制的 World-only 权限。附着 World 的正式生产路径由 World/Execution/Scheduler 按上表使用；独立 Zone/Workbench 队列的单元测试可以通过 friend assembly 直接调用原语，不能把这些测试装配代码误报为生产宿主旁路。

### 4. 构造、setter 与跨程序集边界

- `World` 构造函数创建四个 Zone，并将初始 Workbench 绑定到 Main/Secondary；`Zone.Bind/Unbind` 是 `Zone.Workbench` 与 `Workbench.OwnerZone` 的实际赋值点。前者为 private setter，后者为 internal setter。
- `Workbench` 构造函数初始化容量、形状集、液种集和初始存量；`Jar` 构造函数初始化 Type/Id，ExecutionId 默认 null。没有发现属性初始化器或公开 setter 绕过 World 的运行期资源写入口。
- `Jar.Type` 的 internal setter 由 `Workbench.TryApply` 写入；`Jar.ExecutionId` 的 internal setter 由 Execution 锁定/释放和 Zone 交付写入。
- Core 的 `InternalsVisibleTo` 仅授予 `JarSystem.V3.Tests` 与 `JarSystem.V3.Runtime`。Runtime 因预览/投影需要拥有程序集级 internal 访问权限，但检查其生产代码后，资源变更仍调用 World 的公开命令、Execution/Scheduler 生命周期入口；未发现 Runtime 直接调用 Zone/Workbench/Queue 的 internal 写原语。Web 直接引用 Core，但其生产写操作也经 World/Execution/Scheduler 的公开入口。
- 测试程序集通过 friend access 直接构造状态、设置 ExecutionId 或验证原语；这些是测试夹具，不代表 Web/Runtime 生产宿主的调用路径。

### 5. 反射、序列化与动态访问检查

- 对 Core 生产源码进行反射、动态调用、序列化回调/自定义转换器等关键词检查，未发现生产反射或动态写入路径。
- Runtime/Web 生产源码未发现反射或动态调用；Web 的 `PresetStore` 使用 System.Text.Json 序列化 `ScenarioDto` 配置记录，不序列化 World/Zone/Workbench/Jar 领域对象，也没有自定义 converter 或反序列化回调。
- 测试中存在反射，这是为了断言 internal/public API 边界；不能据此推断生产代码依赖反射。
- 以上是源码级检索和人工逐方法复核，不是 Roslyn SymbolFinder 生成的全量符号图；无法据此证明任意未来动态代码不可绕过。

### 6. 候选无调用者成员复核（保留，不删除）

`Workbench.RemoveJars(IReadOnlySet<Jar>)` 初看像未使用的批量删除原语；CI 编译随后证明 `Zone.ApplyDeliverJars` 仍通过它完成交付批次的工作台 Jar 移除。因此该成员必须保留，`WorldAuthorityTests.CoreStateWriteSurfacesRemainInternal` 也继续断言它为 internal。此次没有据此删除任何源码成员。该结果作为审计反例记录：必须沿生产调用链检查调用者，不能仅凭测试文件中没有直接调用就判定死代码。

### 7. 剩余限制与结论

- World 是公开写命令门面，当前公开 World 写命令与正式 Execution/Scheduler 状态转移统一经过 `RunTransition`。
- Zone/Workbench/Queue internal 写面仍是 Core 程序集信任边界；Runtime 被授予 InternalsVisibleTo，虽当前没有直接写入旁路，但尚非编译期授权。若要做到“只有 World 能物理写入”，仍需独立设计 scope token 或类型封装。
- `World.Touch` / `CommitExecutionId` 是 internal 版本/身份保护原语，观察回调重入由 Guard 拒绝；保留相关反射/行为测试。
- 未完成 Roslyn 符号级调用图，因此 CORE-AUDIT-001 的“全量符号级证明”仍未关闭；本节已完成的是源码级逐方法写入口、生产调用归属、friend assembly 和测试证据矩阵。
