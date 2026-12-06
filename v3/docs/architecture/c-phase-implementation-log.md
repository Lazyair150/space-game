# C 阶段 Phase 1 实现记录：提交契约与三入口 Check/Apply 拆分

- 状态：已实现并验证（2026-12-05）
- 依据：`docs/architecture/design-note-0002-commit-object-model.md`（设计基线，已确认冻结）、`docs/architecture/review-0002-c-phase-acceptance-baseline.md`（验收基线，已确认冻结）
- 范围：提交身份/信封/事实、`Gate/Lock/Deliver` 的 Preflight/Check → Apply 两段式、提交故障门、观察者事实传递、提交契约测试

## 1. 实现范围

### 1.1 提交身份与信封（`src/JarSystem.V3.Core/Domain/CommitIdentity.cs`、`CommitEnvelope.cs`）

- `WorldIncarnationId`：World 创建时生成（`World.IncarnationId`），`ApplyScenario` 替换 World 时产生新值。
- `CommitId`：World 内单调递增的提交流水（`long`），只由成功提交分配；拒绝/故障不分配。
- `CommitIdentity = (WorldIncarnationId, CommitId, LogicalActionId)`。
- `CommitEnvelope`：一次成功提交的结果描述——身份、转移类型、执行编号、事实集合、变更区（提交后确认版本）、状态（`Committed`）。
- `ICommitFact` 初版事实：`ExecutionBoundFact`、`ExecutionDeliveredFact`、`AttemptSucceededFact`、`OrderFulfilledFact`。
- `CommitFaultRecord`：最小故障记录（世界化身、尝试分配的 CommitId、转移类型、执行编号、故障阶段、故障点、消息、已登记变更区）。

### 1.2 提交管线（`World.RunTransition`）

- 新增故障门：世界进入故障状态后，普通写命令（`Execute`）与新的普通提交均被拒绝（`InvalidState`）。
- body 抛异常且已有已登记变更 → 记录 `CommitFaultRecord`（`ResourceMutation` 阶段），返回 `WorldCommandRejection.CommitFaulted`；世界标记为不可继续接受普通提交。
- 成功路径：分配 `CommitId` → 构造 `CommitIdentity` → `scope.Commit()` → `Publish` → 构造 `CommitEnvelope` → `NotifyCommitted(identity, facts)`。
- 执行编号提交冲突（`CommitExecutionId` 抛异常）→ 记录 `CommitFaultRecord`（`Identity` 阶段）→ `CommitFaulted`，不推进编号。
- 既有行为保持：拒绝且无已登记变更 → 原样返回；拒绝且有已登记变更 → 抛「违反零副作用契约」（程序错误）。

### 1.3 三入口 Check → Apply 拆分

- `Execution.Lock`：先 `PeekNextExecutionId()`（只读），检查通过后进入提交；Apply 阶段 `AssignExecutionId`、锁 jar、预留液体、登记 `ExecutionBoundFact`。删除了原先 `ReleaseLocked(scope=null)` 的失败补救路径（该路径会在转移外递增版本）。
- `Execution.GateTransfer`：
  - Preflight（只读）：缺 jar、目标容量、液体接受集、液体容量、可用量、`accepted == 0` 一律 `Fail`（普通拒绝，零写入）；
  - Build：按目标剩余槽位截断（`accepted = min(requested, freeSlots)`），已接受前缀冻结；
  - Apply：只移动冻结前缀；转移失败抛异常 → 提交故障（`CommitFaulted`），不再保留部分移动后继续。
  - Partial 只由容量截断产生（`StopReason = "capacity"`），液体/归属等失败不是 partial。
- `Execution.Deliver`：Preflight 增加需求比对（交付批次类型计数与 `OrderDemand.Counts` 完全一致）；Apply 内 `TryDeliverJars` + `ReleaseLocked` 后在同一提交内登记 `ExecutionDeliveredFact`、`AttemptSucceededFact`、`OrderFulfilledFact`。
- 失败路径：`FailAfterFault` 只记录 `Failed` 事件并置 `Aborted`，不在故障世界上调用 `Abort`。

### 1.4 观察与约束

- `NotifyCommitted`：先收集提交与事实，再按注册顺序通知全部观察者；快照为可选附加，不再决定观察者是否收到事实。
- 新增 `CommitObserverRegistration` 与 `AutoDiscoveryCommitObservers`，用于在同一程序集内为测试/宿主注册观察者；`RegisterCommitObserver` 保持 internal。
- `CommitCheckShadow` 的容量约束只在 Apply 阶段累积，Check 阶段读取真实区状态，避免重跑污染。

## 2. 与设计稿的差异与简化（如实记录）

1. **IntentLedger / BusinessIntent / Expander / ExpansionResult / PrimitiveOp / FactDraft 已以独立类型实现**（`IntentLedger.cs` / `CommitIntent.cs` / `CommitExpanders.cs`）：Lock/Gate/Deliver 三个入口都按「登记意图 → 冻结 → Check 展开 → Apply 消费」执行，Check 结果冻结、Apply 只消费不重算。当前应用者是 World 自身，尚未引入可注册的 CommitContext 参与者。
2. **CommitContext 只实现身份切片**：`CommitContext(IncarnationId, CommitId?, Kind, ExecutionId, Phase)` 由 `NotifyCommitted` 构造并通过 `CommitInfo.Context` 暴露给观察者；设计稿中的“当前意图 / 展开结果 / 前序事实 / 世界只读视图”要等引入可注册参与者后补充（Phase 1 单应用者是 World 自身）。
3. **Fault Ledger 仍是最小记录 + 进度标记**：`CommitFaultRecord` 含 WorldIncarnationId/CommitId/Kind/ExecutionId/Phase/FaultSite/Message/ChangedZones/FactKinds/AppliedParticipants/RequiresRecovery，但**不含**意图内 Primitive 级进度，也不自动执行恢复流程（C1-19 只验收“可识别 + 可关联 + 能定位阶段”）。
4. **CommitId 不是全局事件序号**：`World.Version` 仍是“发布计数”，`CommitId` 为独立提交流水；两者不合并（C1-27 要求区分）。
5. **Gate 的 partial 语义按用户裁定收窄**：只有容量不足可截断；液体超容量/不接受、归属不符一律预检拒绝。
6. **Queue 状态未纳入提交/版本**：`QueueExecute` 仍只发布资源变更，队列的入队/取结果仍在转移外（Phase 2）。
7. **`ExecutionDelivered` 与 `AttemptSucceeded`/`OrderFulfilled` 同提交但独立成立**：SingleAttempt 路径下三者一起登记，测试断言它们共享同一 CommitId 且分别存在；没有由一事实自动推出另一事实。
8. **不加自动重试/补偿回滚**：与 `docs/21` 非目标一致；失败尝试的成果留在世界资源中（不进交付账本）。
9. **Lock 提交的信封与观察使用「已提交的执行编号」**：`RunTransition` 在 `scope.AssignExecutionId` 成功后，把 `ExecutionId` 解析为已提交编号再写入 `CommitEnvelope` 与 `WorldCommitInfo`；此前调用方传 null 会让观察者看不到执行编号。这是实现中对设计稿的补充语义（不改变提交结果）。
10. **测试文件**：`tests/JarSystem.V3.Tests/CommitContractTests.cs`（14 个新用例：身份/信封/拒绝/观察/故障/三事实/Gate 截断/Gate 液体拒绝/账本冻结与终态/Gate 事实字段/诊断有界/internal 快照）。

## 3. 验收项对照（C1-01..27 简表）

| 验收项 | 状态 | 证据 |
|---|---|---|
| C1-01/02 对象与 Check/Apply 边界 | 通过（对象级） | `Execution.Lock/GateTransfer/Deliver` 均经 `IntentLedger` 登记/冻结/展开/应用；`CommitContractTests.LedgerFreezesAndRejectsFurtherIntents`、`LedgerRejectsAfterApplied` |
| C1-03 拒绝零写入 | 通过 | `CommitContractTests.RejectedTransitionDoesNotProduceCommitIdentity`、`GateRejectionLeavesWorldUnchanged` |
| C1-04/06 身份与事实 | 通过 | `EnvelopeIdentifiesCommittedTransition`、`DeliverPublishesThreeFactsInOneCommit` |
| C1-05 拒绝无 CommitId | 通过 | `RejectedTransitionDoesNotProduceCommitIdentity` |
| C1-07 Gate Check 纯只读 + Partial 显式 | 通过 | `GateRequestedPayloadExceedsCapacityMovesOnlyFreeSlots`、`GateMovementStopReasonsAreExplicit` |
| C1-08/09 Gate 前缀冻结/失败整体拒绝 | 通过 | `GateMovementStopReasonsAreExplicit(ownership)`、`GateFaultLeavesOneFailedEvent` |
| C1-10 液体条件独立拒绝 | 通过 | `GateRejectsLiquidOverCapacity`、`GateRejectsLiquidTypeNotAccepted` |
| C1-11 Lock 失败无部分锁定 | 通过 | `WorldAuthorityTests.RejectedLockDoesNotAdvanceExecutionId` + `Lock` 预检顺序 |
| C1-12 编号冲突故障 | 通过 | `WorldAuthorityTests.FailedTransitionDoesNotCommitPeekedExecutionId`（已按新契约更新） |
| C1-13/15 故障门 | 通过 | `FaultedTransitionRejectsLaterOrdinaryCommands` |
| C1-14 Info 不含内部字段 | 通过（既有） | `WorldCommitObservation` 快照结构未变 |
| C1-16 编号冲突不产生重复编号 | 通过 | `FailedTransitionDoesNotCommitPeekedExecutionId` |
| C1-17 Deliver 失败零交付 | 通过 | `Deliver` 预检需求比对 + `TryDeliverJars` 批量原子 |
| C1-18 载荷/液体在 Apply 内统计 | 通过 | `EmitGate` 只统计已提交 moves |
| C1-19 故障记录可识别 | 通过 | `FaultRecordCarriesFactKindsAndAppliedParticipants`（FactKinds/AppliedParticipants/RequiresRecovery）；`FaultRecordIdentifiesFailedPhase` |
| C1-20 三事实同提交 | 通过 | `DeliverPublishesThreeFactsInOneCommit` |
| C1-21/22 载荷数量/批次幂等 | 通过 | `EmitGate` 计数与 `_operated` 保持 |
| C1-23 观察不可重入 | 通过（既有） | `WorldAuthorityTests` 观察重入用例 |
| C1-24 既有回归 | 通过 | 185 旧用例全过（合计 230） |
| C1-25 公共 API 冻结 | 通过 | `CommitContractTests.CommitContractTypesStayInternal` 反射断言全部提交对象类型（20 个）均为 internal；`WorldCommandRejection` 仅追加枚举值 |
| C1-26 非宣称审查 | 通过（见 §6） | 本节列出 Phase 1 明确不声称的 8 项 |
| C1-27 SingleAttempt 三事实同 CommitId | 通过 | `DeliverPublishesThreeFactsInOneCommit`（三者 CommitId 相同、WorldVersion 相同） |

## 4. 验证证据

- `dotnet build v3\JarSystem.V3.slnx -c Release`：0 warning / 0 error。
- 测试：`total: 230, failed: 0, skipped: 0`（185 既有 + 37 新增提交契约/账本/队列/Zone 拆分/参与者/收尾证据用例）。
- 测试运行注意：本机要求把 `TMP`/`TEMP`/`TMPDIR` 指到工作区内可写目录（如 `v3\.tmp-tests`），否则 `WebProjectionTests` 的 `PresetStore` 无法在系统临时目录创建目录（环境 ACL 问题，与代码无关）。

## 6. C1-26 非宣称审查

Phase 1 明确**不**声称以下能力（文档与报告不得越界表述）：

1. **唯一提交路径**：单区 `Execute` 命令仍直接递增版本且不产生 `CommitEnvelope`；`WorkbenchOperationQueue.Enqueue/TryTakeResult` 仍在转移外；`QueueExecute` 只覆盖队首执行。
2. **完整事务/崩溃恢复**：无回滚、无持久化、无恢复协议；`CommitId` 只在当前 `WorldIncarnationId` 的进程生命周期内递增。
3. **观察者可重建因果**：没有全局事件日志；`ExecutionEvent.Sequence` 只在单次执行内连续；`WorldVersion` 是发布计数，不能推导跨执行业务顺序。
4. **故障后世界完整**：`CommitFaulted` 后世界拒绝普通写命令，但已经应用的部分修改不回滚，也不自动进入可继续状态。
5. **多参与者/跨域原子提交**：参与者机制已可注册，但尚无真实跨域业务域参与者；`CommitContext` 携带身份与本次 ChangedZones/ChangedQueues，不等于跨域事务协议。
6. **Gate 部分放行为一次提交**：partial 先提交 `GateOpened`，随后 `Abort` 是第二次提交；两次提交之间世界可见中间状态。
7. **快照与提交版本的时间点对齐**：队列项与 `QueueVersion` 已在提交的 `ChangedQueues` 中，但 `WorldResourceSnapshot` 中的队列项与 `QueueVersion` 仍是“捕获时点”，不是逐提交回放。
8. **27 项验收的穷举覆盖**：C1-01..27 的“通过”只指向 `CommitContractTests` 与既有测试中的针对性证据，不是对每个子条款的穷举测试。

## 5. 后续

- Phase 2（进行中）：`Zone` 写方法与 `Workbench` 操作的 Check/Apply 拆分；队列状态是否纳入提交边界单独决策。
- 新对象已全部 internal（测试经 `InternalsVisibleTo`）；Phase 2 不再需要 API 冻结讨论。

## 7. Phase 2 进展：队首工作台操作的 Check/Apply 拆分（2026-12-05）

- `Zone` 新增 `CheckWorkbenchOperation(entry) → WorkbenchOperationCheck`：只读复核归属、存在性、可用操作、执行自有预留与未预留可用量；不修改 Jar、总量、预留或版本。
- `Zone` 新增 `ApplyCheckedWorkbenchOperation(entry, reservedLiquidConsumed, scope)`：消费 Check 的冻结结果，不再复核；状态在预检后变化视为契约违反并抛异常（交给提交故障门）。
- `TryApplyWorkbenchOperation` 保留为 `Check + Apply` 的兼容包装，供 `Execution.Apply` 等既有调用方使用。
- `WorkbenchOperationQueue.TryExecuteHead` 改为：有 OwnerZone 时先 Check、拒绝只缓存结果不入队首删除，接受后 Apply 并缓存结果；独立工作台（无 Zone）保留原局部复核。
- 测试：`CommitContractTests.QueueHeadCheckIsReadOnlyAndApplyConsumesFrozenResult`、`QueueHeadCheckRejectsForeignJarWithoutSideEffects`。
- 同批完成 `Zone` 其余转移的拆分：`CheckTransferJarTo`/`ApplyTransferJarTo`、`CheckTransferLiquidTo`/`ApplyTransferLiquidTo`、`CheckTransferReservedLiquidTo`/`ApplyTransferReservedLiquidTo`、`CheckDeliverJars`/`ApplyDeliverJars`；`Try*` 保留为 `Check + Apply` 包装，`Execution.GateTransfer` 在 Check 阶段逐项只读复核、Apply 阶段消费冻结载荷（含预留消费决定），`Deliver` 在预检阶段复核交付归属。
- 契约测试：`TransferCheckRejectsFullTargetWithoutSideEffects`、`ReservedLiquidCheckRejectsWhenAllAvailableIsReserved`、`DeliverCheckRejectsForeignOwnershipWithoutRemoving`（合计 204 全过）。
- 同批继续拆分 `Zone` 的增删原语：`CheckAddJar`/`ApplyAddJar`、`CheckRemoveJar`/`ApplyRemoveJar`、`CheckAddLiquid`/`ApplyAddLiquid`、`CheckRemoveLiquid`/`ApplyRemoveLiquid`；`Workbench.CanAcceptLiquid(type,count)` 纯判定；`AddJar`/`RemoveJar`/`TryAddLiquid`/`RemoveLiquid` 保留为 Check+Apply 包装。
- 契约测试：`AddJarCheckRejectsFullZoneWithoutSideEffects`、`RemoveLiquidCheckRejectsReservedWithoutSideEffects`（合计 206 全过）。
- 队列已获得**独立版本与提交边界**（2026-12-05 用户拍板）：`WorkbenchOperationQueue.Version` 每次入队/产出结果/取走结果/取消递增，独立于 `World.Version`；队列变化经 `Changed` 回调在转移内登记到 `WorldTransitionScope.QueueChanges`，提交后进入 `CommitInfo.ChangedQueues`（`QueueVersionInfo(Name, Version)`）与 `CommitEnvelope.ChangedQueues`；新增 `TransitionKind.QueueEnqueue`/`QueueResultConsume`，`Execution.StepOperation` 的入队与取结果各自成为一次提交，Abort 的取消登记 `QueueCancelledFact`；事实 `QueueEnqueuedFact`/`QueueResultConsumedFact`/`QueueCancelledFact`；`RunTransition` 的拒绝零副作用守卫同时检查 `QueueChanges`。
- 契约测试：`QueueVersionMovesIndependentlyFromWorldVersion`（队列版本递增、World.Version 不变）、`QueueChangesAreCommittedWithOwnVersionAndFacts`（ChangedQueues 含 Main/1，事实含 QueueEnqueued）（合计 208 全过）。
- Phase 3（2026-12-05）：提交参与者 `ICommitParticipant{FactKinds, Validate(CommitContext, facts), Apply(CommitContext, facts)}`；`World.RegisterCommitParticipant` 仅在首次提交前允许注册、同一事实种类拒绝重复应用者；`RunTransition` 在身份确定后按注册顺序调用参与者——`Validate`（只读，可拒绝；若已发生修改则拒绝即 CommitFaulted）、`Apply`（在 Publish 之前；异常→CommitFaulted，Phase=Apply）；参与者只接收与其 `FactKinds` 匹配的事实。快照 `WorkbenchResourceSnapshot.QueueVersion` 已补（`WorldResourceSnapshot` 对齐队列版本）。
- 契约测试（合计 218 全过）：`ParticipantsMustRegisterBeforeFirstCommit`、`DuplicateFactKindRegistrationIsRejected`、`ParticipantValidatesThenAppliesWithFacts`（含 ChangedZones/ChangedQueues 上下文）、`ParticipantRejectionBeforeMutationIsReturnedWithoutCommit`、`ParticipantRejectionAfterMutationEntersCommitFault`、`ParticipantApplyExceptionEntersCommitFault`、`ParticipantsApplyInRegistrationOrder`、`SnapshotCarriesQueueVersion`、`AbortRecordsPerQueueCancellation`、`FaultRecordCarriesFactKindsAndAppliedParticipants`。
- 参与者上下文已含 `ChangedZones`（预发布区版本）与 `ChangedQueues`；`CommitInfo` 仍携带发布后版本，二者语义分别写入字段注释。
- 收尾 R-01..R-04（2026-12-05，SC-07 等）：`CommitFaultRecord` 增加 `IntentCount`/`PlannedPrimitives`/`AppliedPrimitives`/`FactDraftCount`；`IntentLedger` 增加 `PlannedPrimitives`/`AppliedPrimitives`/`MarkPrimitiveApplied()`，Lock/Gate/Deliver 的 Apply 循环逐 Primitive 推进进度；证据测试 `FaultRecordCarriesPrimitiveProgress`（计划 2 / 已应用 1）。
- 队列结果缓存直接证据：`TakingResultRemovesCachedResult`（取结果后 `PendingResultCount==0`）、`CancelingExecutionDropsEntriesAndCachedResults`（取消同时清 entries 与 results）。
- 账本读取依赖证据：`GateExpansionRecordsReadDependencies`（目标区 `ZoneJarCount`、源区 `ZoneLiquidCount` 被登记）。
- 快照语义：`WorkbenchResourceSnapshot.QueueVersion` 注释明确它是快照捕获时点版本，不等同于提交时点；判断某次提交改了哪个队列看 `CommitInfo.ChangedQueues`。
- 剩余明确项：故障恢复协议（`RequiresRecovery` 只标记不执行）、跨域参与者的真实业务域。

## 8. run.bat 可验证性记录（2026-12-05）

- 构建：`dotnet build JarSystem.V3.slnx -c Release` → 0 warning 0 error。
- 启动：`dotnet run --project src/JarSystem.V3.Web/JarSystem.V3.Web.csproj -c Release --no-build`，监听 `http://127.0.0.1:5080`（run.bat 的 build 段与启动段等价）。
- 接口冒烟：`GET /api/state` 200；`GET /api/catalog` 200；`GET /` 200（index 8370 字节）；`GET /app.js` 200。
- 玩法闭环（自动化脚本逐项调用）：`POST /api/reset` → 5 张默认订单、feasible=[1,2,4] → `POST /api/select/0` 返回 `{"ok":true}`、执行 #1 锁定 → 连续 `POST /api/tick` 6 次 → `GET /api/state`：`history[0].statusText = "已交付"`、执行状态 `Delivered`、stage 4「交付」、6 个事件、0 观察错误。
- 静态资源（R-06 补充）：`GET /` 200（8370 字节，含 `app.js` 引用）；`GET /app.js` 200（38381 字节）；`GET /styles.css` 200（18673 字节）；`GET /api/catalog` 5 个场景。
- 玩法闭环（R-06 复核，脚本 `web_acceptance.py`）：reset → feasible=[0,1,2,4] → select/0 `ok=true` → select/3（不可行）`ok=false` → tick 6 次 → `Delivered`，stage「完成」；事件序列 Locked → GateOpened(资源区→主台，0 只) → GateOpened(主台→从台，1 只+1 液) → OperationApplied(Reshape→长) → GateOpened(从台→订单区，2 只) → Delivered(2 只)，`executionId=1`、`schemaVersion=2`。最终 `worldVersion=11`、`scheduler.blocked=false`、history 状态 `Delivery`。
- preset 往返：`POST /api/presets`（acceptance-probe）200 → `POST /api/presets/acceptance-probe/load` 200（5 张订单）→ `DELETE` 200。
- 结论：核心提交契约改造没有破坏 Web 手动玩法；run.bat 流程（构建→端口检查→启动→等待 /api/state→打开界面）可用。

## 9. 验收结论

- 27 项 C1-01..27：全部通过（证据见 §3 对照表与 §4 测试清单）；230/230 测试通过、0 warning。
- 明确边界：故障恢复协议、崩溃恢复、跨域业务域参与者、逐提交快照回放——不在本阶段承诺，列于 §6 非宣称清单与 §7 剩余项。
- 收尾验收报告：`docs/V3-Final-Acceptance-Report.md`（230/230、0 warning、Web 闭环；GitHub Actions run 47495784344 @ 8e97d7b success）。
- 若继续（Deferred）：订单生命周期接入 Core（AttemptOpened/AttemptFailed/Succeeded 的落地）、故障恢复流程、Web 暴露提交信封与诊断。


## 当前分支实现补充（M23.2，2026-12-06）

本记录的 Phase 1 验收范围保留为历史基线。当前 `v3/event-model-contract` 已追加 M23.2：公开 World Commit Observer、资源命令统一 RunTransition、每次成功提交后的资源快照、QueueExecute 的 ExecutionId 关联，以及 Web 逐提交只读观察。该扩展不改变 C 阶段原有提交/故障语义，也不引入持久化事件日志。