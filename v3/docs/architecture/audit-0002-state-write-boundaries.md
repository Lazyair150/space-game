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

