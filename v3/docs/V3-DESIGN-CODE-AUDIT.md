# V3 设计与代码差异审计（V3-DESIGN-CODE-AUDIT）

> 基线：`v3/event-model-contract` @ `9c40a67`（远程一致，工作区干净）
> 状态：**阶段 1 审计完成**（2026-12-05）
> 证据：Release 构建 0 error / 0 warning；测试 **218 / 218 通过**；代码与测试逐文件通读；对照 `docs/16`、`docs/17`、`docs/18`、`docs/19`、`docs/20`、`docs/21`、`docs/22`、`docs/23`、`design-note-0002`、`review-0002`、`c-phase-implementation-log.md`。

## 1. 审计方法

1. 以冻结基线 `9c40a67` 的工作树为准（不是 README 叙述）。
2. 对每个模块找四件东西：设计要求、源代码、测试、实际运行证据。
3. 证据不足即标 `Implemented-Unverified`，不用间接证据冒充直接证据。
4. 明确不承诺的能力标 `Deferred` 并写明依据，不补做。
5. 本阶段不修改生产代码。

## 2. 差异表

| # | 模块 | 设计要求 | 代码证据 | 测试证据 | 状态 |
|---|---|---|---|---|---|
| A01 | World 命令入口 | 公开写命令只能是 World 的 Try*/Bootstrap*/Seal | `World.cs`：`TryAddJar/TryRemoveJar/TryAddLiquid/TryRemoveLiquid/TryTransferJar/TryTransferLiquid/Seal/BootstrapAdd*` | `WorldMutationBoundaryTests.DirectMutationMethodsAreNotPublicApi` | Verified |
| A02 | World 访问面 | internal 写面是信任边界，不是编译期「仅 World 可写」 | `docs/22` §3、`audit-0002`；`Zone`/`Workbench`/`Queue` 写方法均 internal | `WorldAuthorityTests.CoreStateWriteSurfacesRemainInternal` | Verified（已裁定） |
| A03 | 提交生命周期 | 一次提交：body → 身份 → 事实 → 发布 → 观察；拒绝且已登记变更 = 程序错误 | `World.cs` `RunTransition` | `RejectedTransitionWithRegisteredChangeIsAProgramError`、`CommittedTransitionScopeRejectsFurtherChanges` | Verified |
| A04 | CommitId | 只在有效提交产生并单调递增；编号冲突进入故障而非普通拒绝 | `World.cs` `RunTransition` + `CommitExecutionId` 冲突分支 | `EnvelopeIdentifiesCommittedTransition`、`RejectedTransitionDoesNotProduceCommitIdentity`、`FailedTransitionDoesNotCommitPeekedExecutionId` | Verified |
| A05 | 发布语义 | 每区每次提交恰好一次通知；顺序固定 Resource→Main→Secondary→Order | `World.cs` `Publish` | `LockPublishesOneChangeForTheResourceZone`、`GatePublishesOneChangeForTheResourceZone`、`ObserverSeesCommitIdentityAndFacts` | Verified |
| A06 | 单区 Execute | 单区命令不产生信封、不通知提交观察者（设计性边界） | `World.cs` `Execute`；`c-phase log` 非宣称第 1 条 | `RejectedTransitionDoesNotProduceCommitIdentity`（用 Seal 产生首个信封） | Verified（已裁定） |
| A07 | 故障门 | Faulted 后拒绝新的普通提交与普通写命令 | `World.cs`：`_commitFaulted`、`Execute`/`RunTransition` 守卫 | `FaultedTransitionRejectsLaterOrdinaryCommands` | Verified |
| A08 | 队列 FIFO | 队首执行、失败停留至取消、取消压实队列 | `WorkbenchOperationQueue.cs` | `TwoExecutionsExecuteInEnqueueOrder`、`FailedHeadReportsAndStaysUntilCanceled`、`CancelExecutionCompactsQueue` | Verified |
| A09 | 队列版本 | QueueVersion 独立于 WorldVersion，变更需提交登记 | `WorkbenchOperationQueue.cs` `Version/Bump`；`WorldTransitionScope.MarkQueueChanged` | `QueueVersionMovesIndependentlyFromWorldVersion` | Verified |
| A10 | 队列提交边界 | 入队/取结果/取消都在转移内，并登记提交事实 | `Execution.cs` `StepOperation`/`Abort`/`Deliver`；`QueueEnqueuedFact` 等 | `QueueChangesAreCommittedWithOwnVersionAndFacts`、`AbortRecordsPerQueueCancellation` | Verified |
| A11 | 队列预留 | 只消费本执行预留；不触碰他执行预留 | `Zone.TryApplyWorkbenchOperation`/`CheckWorkbenchOperation` | `WorldQueueConsumesOnlyTheExecutingOwnersReservationAtomically`、`WorldQueueCanConsumeAvailableLiquidWithoutTouchingForeignReservation`、`WorldQueueCannotConsumeAnotherExecutionsReservation` | Verified |
| A12 | 结果缓存清理 | 结果被消费或取消后从缓存移除 | `WorkbenchOperationQueue.TryTakeResult/CancelExecution` | 间接：`ExecutionAbortCancelsItsQueuedEntries`、`SealRejectsUnconsumedQueueResultEvenWhenQueueIsEmpty` | Implemented-Unverified |
| A13 | 资源所有权 | Jar/液体预留只属于执行；外部命令不能动运行中资源 | `Zone` 各 Check/Apply + `World` 守卫 | `WorldCannotRemoveReservedLiquid`、`ReservedLiquidCheckRejectsWhenAllAvailableIsReserved`、`TransferCheckRejectsFullTargetWithoutSideEffects`、`AddJarCheckRejectsFullZoneWithoutSideEffects`、`RemoveLiquidCheckRejectsReservedWithoutSideEffects` | Verified |
| A14 | 工作台操作 | 只允许 EnabledOps；资源消费在预检时冻结 | `Zone.CheckWorkbenchOperation`/`ApplyCheckedWorkbenchOperation` | `WorkbenchOperationTests`（15）、`QueueHeadCheckIsReadOnlyAndApplyConsumesFrozenResult`、`QueueHeadCheckRejectsForeignJarWithoutSideEffects` | Verified |
| A15 | Execution Lock | Lock 两段（Peek 只读 / AssignExecutionId 提交）；失败不消耗编号、不留锁 | `Execution.cs` `Lock` | `RejectedLockDoesNotAdvanceExecutionId`、`PeekDoesNotAdvanceExecutionId`、`SuccessfulTransitionCommitsAssignedExecutionId`、`FailedTransitionDoesNotCommitPeekedExecutionId` | Verified |
| A16 | Gate Partial | 只有目标 Jar 容量不足可截断；液体/归属失败整体拒绝 | `Execution.cs` `GateTransfer` + `CommitExpanders.ExpandGate` | `GateCapacityTruncatesToFreeSlots`、`GateOpenedFactCarriesAcceptedPrefixAndStopReason`、`GateRejectsLiquidOverCapacity`、`GateRejectsLiquidTypeNotAccepted` | Verified |
| A17 | Deliver | SingleAttempt：需求匹配预检、一次移除、三事实同提交 | `Execution.cs` `Deliver` + `DemandMatches` | `DeliverPublishesThreeFactsInOneCommit`、`DeliverCheckRejectsForeignOwnershipWithoutRemoving` | Verified |
| A18 | Abort 终态 | 释放锁/预留/队列，登记取消事实，不伪造回滚 | `Execution.cs` `Abort`/`ReleaseLocked` | `ExecutionAbortCancelsItsQueuedEntries`、`AbortRecordsPerQueueCancellation`、`ExecutionTests` | Verified |
| A19 | Scheduler | 多执行推进、阻塞诊断、确定性 | `WorldScheduler.cs` | `WorldSchedulerTests`（9） | Verified |
| A20 | IntentLedger | 只记录意图/展开/事实草稿/读取依赖；冻结后不可追加；终态不可再拒绝 | `IntentLedger.cs` | `LedgerFreezesAndRejectsFurtherIntents`、`LedgerRejectsAfterApplied` | Verified（ReadDependency 无直接断言） |
| A21 | CommitEnvelope | 提交身份 + 事实 + 状态；只存不可变事实值 | `CommitEnvelope.cs` | `EnvelopeIdentifiesCommittedTransition`、`ObserverSeesCommitIdentityAndFacts`、`CommitContractTypesStayInternal` | Verified |
| A22 | CommitContext | 只读身份切片（IncarnationId/CommitId/Kind/ExecutionId/Phase），不扩职责 | `CommitEnvelope.cs` `CommitContext`；`World.cs` 构造点 | `ParticipantValidatesThenAppliesWithFacts`、`CommitContractTypesStayInternal` | Verified |
| A23 | CommitParticipant | 首提交前注册、事实种类唯一、按注册序 Validate→Apply、失败进故障 | `World.cs` 注册/管线；`CommitParticipant.cs` | `ParticipantsMustRegisterBeforeFirstCommit`、`DuplicateFactKindRegistrationIsRejected`、`ParticipantValidatesThenAppliesWithFacts`、`ParticipantRejectionBeforeMutationIsReturnedWithoutCommit`、`ParticipantRejectionAfterMutationEntersCommitFault`、`ParticipantApplyExceptionEntersCommitFault` | Verified（机制） |
| A24 | 真实业务域参与者 | 若设计要求真实业务域，必须有接入测试 | 无生产参与者（仅测试替身） | — | Deferred（C 阶段 Phase 1 边界外，`review-0002` C1-01/02） |
| A25 | FaultLedger | 设计稿：五维进度（意图/Primitive/参与者/事实/发布）+ 恢复流转 | `CommitFaultRecord`：FactKinds/AppliedParticipants/RequiresRecovery；无进度字段与恢复协议 | `FaultRecordIdentifiesFailedPhase`、`FaultRecordCarriesFactKindsAndAppliedParticipants` | **Mismatch**（进度字段）；恢复流转 Deferred |
| A26 | Observer | 只读、不可重入、异常隔离、诊断有界、跳过语义 | `World.cs` `NotifyCommitted` | `ObserverExceptionIsIsolatedAndLaterObserversStillRun`、`ObserverCannotReenterWorldOrMutateSnapshot`、`CommitDiagnosticsStayBounded`、`ObserverWhoseWantsSnapshotThrowsIsSkippedAndRecorded` | Verified |
| A27 | 快照 | 资源快照含队列版本；版本语义注明捕获时点 | `World.cs` `CaptureResourceSnapshot`；字段注释 | `SnapshotIncludesWorkbenchQueueAndReservationLedger`、`CommitParticipantTests` 快照用例 | Verified（语义仅代码注释，文档待补） |
| A28 | Web | DTO 与 Core 隔离；运行时语义可视化闭环 | `Web/Program.cs`、`GameSession.cs`、DTO | `WebProjectionTests`（5）；`c-phase log` §8 run.bat 记录 | Verified |
| A29 | 全局事件日志/回放 | 未设计 | — | — | Deferred（`docs/21` §8、C1-26 非宣称） |
| A30 | 订单生命周期 | 设计稿列为后续域，Phase 1 不含 | 无 OrderInstance 类型 | — | Deferred（`review-0002` C1-01/02） |
| A31 | 崩溃恢复/多线程 | 明确不承诺 | — | — | Deferred（设计稿 §10） |

## 3. 差异汇总

- **Mismatch（1 项，需修）**：A25 FaultLedger 缺「意图进度 / Primitive 进度」字段。恢复流转按 Deferred 处理，不扩为回滚框架。
- **证据/文档缺口（3 项，需补）**：
  - A12 队列结果缓存清理：补一个直接断言 `_results` 被移除的测试（或在现有测试中加断言）。
  - A20 IntentLedger 的 `ReadDependency`：补一条断言（展开时登记、检查时可读出）。
  - A27 快照 `QueueVersion` 的「捕获时点 vs 提交时点」语义：补字段注释与文档说明。
- **Deferred（5 项，已裁定）**：A24 真实业务域参与者、A29 全局事件日志/回放、A30 订单生命周期、A31 崩溃恢复/多线程，以及 A25 中的恢复流转。
- **Blocked：0 项。**

## 4. 审计结论

1. 已冻结设计范围内的**运行时契约**（提交身份、零副作用拒绝、故障门、队列版本/提交边界、Lock/Gate/Deliver 两段、观察者边界、参与者机制、Web DTO）均有代码与测试证据，状态为 Verified。
2. 唯一实质性 Mismatch 是 FaultLedger 进度字段，属「原设计范围内未兑现」，可按最小改动补齐，不涉及架构扩展。
3. 所有 Deferred 项均能指回冻结文档的原文边界，不存在「未解释的冲突」。
4. 审计未发现绕开统一提交机制的**运行期写路径**（单区 `Execute` 是已裁定的设计边界，不视为缺陷）。


## 当前分支后续补充（2026-12-06）

本报告的审计基线为 2026-12-05 的 `9c40a67`，不是当前 HEAD。当前 `v3/event-model-contract` 在该基线之后又完成 M23.2：公开 World Commit Observer、资源命令统一 RunTransition、每次提交后的资源快照和只读 Web 时间线。原报告中的测试数量和“公开观察 API 待决定”描述均为历史快照，不应当作当前状态。