# 05 对外 API

**契约版本**：`V3ApiVersion.Version = 1.0.0-preview.24`
**程序集**：`JarSystem.V3.Contracts`（DTO）、`JarSystem.V3.Runtime`（会话）
**唯一公开的 Runtime 类型**：`JarSystem.V3.Runtime.V3WorldSession`

公开面由 `tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs` 逐条快照锁定。增删公开成员会让该测试失败，强制走 [ADR-0015](architecture/adr-0015-api-version-governance.md)。

---

## V3WorldSession

一个可独立运行的世界会话。**创建线程是唯一读写线程**；宿主负责显式推进，会话不启动后台线程。

### 生命周期

| 成员 | 说明 |
|---|---|
| `static V3WorldSession Create(V3WorldOptions? options = null)` | 创建并封存世界。`options` 为空时是一个空世界（两个槽位都空）。 |
| `void Dispose()` | 释放。通知回调中不能调用。 |
| `bool IsDisposed` | |
| `V3WorldId Id` | 本会话身份；世界被替换后旧身份不再沿用。 |
| `static string ApiVersion` | 契约版本。 |

### 工作台

| 成员 | 说明 |
|---|---|
| `V3WorkbenchId CreateWorkbench(V3WorkbenchDefinition)` | 创建工作台实例（不安装）。`Identity` 为空时由 Runtime 生成。 |
| `V3CommandResult AttachWorkbench(V3Zone slot, V3WorkbenchId)` | 装入 `Main` / `Secondary` 槽位。 |
| `V3CommandResult DetachWorkbench(V3Zone slot)` | 卸载。只允许空闲时；允许保留未被锁定的 jar 与未被预留的存量液。 |

### 资源

| 成员 | 说明 |
|---|---|
| `V3CommandResult AddJar(V3ResourceAddress target, V3JarType type, out V3JarId jarId)` | 由 Core 生成身份。 |
| `V3CommandResult AddJar(V3ResourceAddress target, V3JarType type, Guid? identity, out V3JarId jarId)` | 宿主指定稳定身份，用于存档恢复与命令日志重放。身份冲突按重复身份拒绝。 |
| `V3CommandResult RemoveJar(V3ResourceAddress source, V3JarId jarId)` | |
| `V3CommandResult TransferJar(V3ResourceAddress source, V3ResourceAddress target, V3JarId jarId)` | 单件跨区转移**登记**：返回登记号与位次，实际移动在后续 tick。 |
| `V3CommandResult AddLiquid(V3ResourceAddress target, V3Liquid type, int count)` | |
| `V3CommandResult RemoveLiquid(V3ResourceAddress source, int count)` | 按**区内当前液种**移除。区内含多种液性时拒绝（`InvalidArgument`）——用下一个重载。 |
| `V3CommandResult RemoveLiquid(V3ResourceAddress source, V3Liquid type, int count)` | 按指定液性移除。`type` 为 `Empty` 或数量超过该液性可用量时拒绝。 |
| `V3CommandResult TransferLiquid(V3ResourceAddress source, V3ResourceAddress target, V3Liquid type)` | 单份散装液跨区转移**登记**：同上。 |

`V3ResourceAddress` 必须且只能指定 `Zone` 或 `Workbench` 之一（`IsValid`）。

图：[`diagrams/movement-channel.puml`](diagrams/movement-channel.puml)

**跨区命令的两阶段**：`TransferJar` / `TransferLiquid` 接受时只完成登记，`V3CommandResult.MovementRegistrationId` 与 `MovementChannelPosition` 指向通道中的稳定位置；资源尚未移动。后续任意一次 `AdvanceTick()` 会按边界顺序处理通道队首，实际移动由 `GetCommits()` 中的 `MovementProcessed` 与 `JarTransferred` / `LiquidTransferred` 事实、以及快照表达。目标区满时命令仍可登记，处理时零移动并如实记录。

### 订单与执行

| 成员 | 说明 |
|---|---|
| `V3OrderPreview PreviewOrder(V3OrderRequest)` | **只读**：不创建执行、不锁 jar、不预留液体、不改世界。 |
| `V3CommandResult StartOrder(V3OrderRequest, out V3ExecutionHandle)` | 创建执行并锁定资源。 |
| `V3CommandResult AbortExecution(V3ExecutionHandle, string reason)` | 中止。 |
| `bool TryGetExecution(V3ExecutionHandle, out V3ExecutionSnapshot?)` | 终态执行仍可查询。 |
| `IReadOnlyList<V3ExecutionEvent> GetExecutionEvents(V3ExecutionHandle)` | 一次执行的全部过程事件；终态后仍可读。 |

### 推进

| 成员 | 说明 |
|---|---|
| `V3SchedulerTick AdvanceTick()` | 一个调度轮次：移动通道队首 → 工作台队首 → 执行实例步进。 |
| `IReadOnlyList<V3SchedulerTick> AdvanceTicks(int count)` | |
| `V3SchedulerRun RunUntilIdle(int maxTicks = 10_000)` | 推进到没有可推进的工作或达到上限。 |

**推进不生产资源**，但会执行已登记的移动、工作台操作与执行动作，因此资源位置/形状会随 tick 改变。资源生产由宿主侧供给引擎驱动。

### 观察

| 成员 | 说明 |
|---|---|
| `V3WorldSnapshot CaptureSnapshot()` | 调用时的当前状态。 |
| `IReadOnlyList<V3CommitRecord> GetCommits(long afterCommitId = 0, int maxCount = 128)` | 提交完成瞬间的记录，**不是**调用时的当前状态；`MovementRegistrations` 结构化暴露登记号、边界、来源与通道位次。只覆盖最近 256 条。返回空列表表示没有更新的提交，不表示世界没有变化——宿主可用 `CommitId` 间隙判断。**每条记录携带提交瞬间的完整区快照**，因此保留量是 `256 × 世界规模`：世界很大时用小 `maxCount` 轮询，不要一次取满。 |
| `long LastCommitId` | 最近一次成功提交的编号；无可读记录时为 0。 |
| `IReadOnlyList<string> ObserverErrors` | 观察回调抛出的异常文本；包含提交快照投影/捕获失败时的降级诊断文本（最多保留最近 32 条）。 |
| `event EventHandler<V3StateChangedEventArgs> StateChanged` | 状态变化通知。**回调中不能重入写命令，也不能关闭会话。** |

---

## 枚举

| 枚举 | 成员 |
|---|---|
| `V3Zone` | `Resource` / `Main` / `Secondary` / `Order`（固定四区，不是任意动态身份） |
| `V3Liquid` | `Empty` / `Yin` / `Yang` |
| `V3OrderType` | `A` / `B`（决定路线） |
| `V3ExecutionState` | `Created` / `Locked` / `Ready` / `WaitingBench` / `Operating` / `Gate` / `Delivered` / `Aborted` / `Failed` / `Faulted` |
| `V3OrderActionKind` | `Gate` / `WorkbenchOperation` / `PhaseAdvance` |
| `V3ErrorCode` | `None` / `InvalidArgument` / `NotFound` / `NotInstalled` / `NotFeasible` / `RuleRejected` / `Capacity` / `WorldSealed` / `ReentrantMutation` / `WrongThread` / `Disposed` / `WorldFaulted` / `InternalError` |

## 标识

`V3WorldId` / `V3WorkbenchId` / `V3JarId` / `V3ExecutionHandle` 都是 `readonly record struct (Guid Value)`。

**这些是会话内句柄，不参与重放等价比较。** 跨会话稳定关联由宿主自己维护映射（见 `samples/JarSystem.V3.HostSample/HostIdentityRegistry.cs`）。

## V3CommandResult

```
bool Accepted
V3ErrorCode ErrorCode
string? Message
string? DetailCode
Guid? EntityId
```

`EntityId` 在成功时携带被操作实体的身份（例如新建的 jar）。

## 主要 DTO

| DTO | 用途 |
|---|---|
| `V3WorldOptions` | 启动装配：`MainWorkbench` / `SecondaryWorkbench` / `InitialJars` / `ShapeCatalog` / 资源区容量与接受液性 / 初始散装液 |
| `V3WorkbenchDefinition` | 工作台定义；`Identity` 可显式指定 |
| `V3ShapeDefinition` | `Id`（稳定领域身份）+ `Name` / `Symbol` / `Color`（展示语义） |
| `V3InitialJar` | 装配阶段的初始 jar；`Identity` 可显式指定 |
| `V3WorldSnapshot` | 四区、工作台、执行、形状目录 + `Version` / `SessionRevision` / `SchedulerTick` / `IsFaulted` / `IsSealed` |
| `V3ZoneSnapshot` | jar 列表、液体库存、预留、容量、版本、槽位代次、接受液性（`AcceptedLiquids`，订单区为空列表） |
| `V3WorkbenchSnapshot` | 容量、形状集、存量/预留/可用液体、队列 |
| `V3ExecutionSnapshot` | 状态、阶段、代价、交付进度、事件数 |
| `V3OrderPreview` | 可行性、路线、jar/液体需求、动作列表、预测代价 |
| `V3ExecutionEvent` | 一次路径事件：jar 移动/改写/锁变化、液体移动、预留变化、队列变更、阶段检查 |
| `V3CommitRecord` | 一次提交：编号、转移种类、事实、提交瞬间的区/工作台快照、移动登记列表。投影或快照捕获失败时仍保留记录，`Zones/Workbenches` 为 `null` 且 `SnapshotCaptureFailed=true`，错误文本进 `ObserverErrors`（ADR-0020）。 |
| `V3CommandResult` | 命令结果；跨区登记时携带 `MovementRegistrationId` / `MovementChannelPosition` |
| `V3MovementRegistration` | 提交观察流中的一次移动登记：登记号、边界、来源、执行编号、位次、载荷 |

`V3WorldSnapshot.Version`（世界版本）、`SessionRevision`（会话修订）、`SchedulerTick`（调度轮次）、`CommitId`（提交编号）、`V3ExecutionHandle`、`StepCount` 是**六个不同的量**，不要互相冒充。
