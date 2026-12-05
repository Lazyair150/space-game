# Review 0002 附录：C 阶段验收基线只读预检（2026-12-05）

- 状态：只读预检记录；不修改 `src/`、不写 GitHub；结论基于当前工作树（HEAD `4c029d86` 一侧的 v3/ 子树，与用户基准 `b2959df` 的 v3/ 子树一致）
- 对象：`docs/architecture/review-0002-c-phase-acceptance-baseline.md` 的 C1-01…C1-27
- 结论四档：
  - **已满足**：现有机制直接提供该契约，可作为回归护栏；
  - **部分满足**：存在语义相近的基础，但边界、失败模式或对象形态与验收项不同；
  - **缺失**：对象/机制不存在，需新建；
  - **无证据**：属过程性验收（API 冻结、非宣称审查），当前无记录。
- 行号基于本预检时的源码。

## 1. 汇总

| 结论 | 数量 | 项 |
|---|---|---|
| 已满足 | 3 | C1-14、C1-23、C1-24 |
| 部分满足 | 12 | C1-03、C1-06、C1-07、C1-09、C1-10、C1-12、C1-13、C1-16、C1-17、C1-18、C1-21、C1-22 |
| 缺失 | 10 | C1-01、C1-02、C1-04、C1-05、C1-08、C1-11、C1-15、C1-19、C1-20、C1-27 |
| 无证据 | 2 | C1-25、C1-26 |

## 2. 逐项预检

| ID | 结论 | 现有检查点 / 证据 | 差距 |
|---|---|---|---|
| C1-01 意图冻结 | 缺失 | 无 `BusinessIntent`/`IntentLedger`；`RunTransition` 直接执行 body（World.cs:527-580） | 需新建意图登记与 Frozen 冻结 |
| C1-02 Ledger 状态机 | 缺失 | 无 Ledger；`WorldTransitionScope` 只有 `IsCommitted` 二态（WorldTransitionScope.cs:51,76） | 需新建六/七态状态机 |
| C1-03 PreflightRejected 零写入 | 部分满足 | 拒绝且已登记变更 → 抛异常（World.cs:564-568）；`ZonePrimitiveTransitionTests.RejectedTransfersDoNotPublishOrChangeEitherZone`、`WorldCommitObservationTests.RejectedTransitionDoesNotNotifyObservers` | 无 CommitId/Envelope/Fault Ledger 概念；守卫只查已登记变更 |
| C1-04 展开器纯度 | 缺失 | 无展开器接口；`ModelPlanner` 是纯函数但与本题无关 | 需新建域内 Expander 契约 |
| C1-05 展开器归属 | 缺失 | 同上；`TransitionKind` 枚举（WorldTransitionScope.cs:7-25）是现有分派结构 | 需保证 World 不按 Kind 理解业务 |
| C1-06 Gate 判定顺序 | 部分满足 | `Execution.GateTransfer` 已按「候选校验 → Jar 容量 → 液体接受/容量」检查（Execution.cs:791-875）；`ExecutionTests.UserExampleDelivers`(24)、`ARouteDeliversPassJar`(269)、`SharedStoredLiquidDeliversBothTargets`(343) | 无 Accepted Prefix 冻结；液体容量不足走 Fail→Abort，不是独立 Reject |
| C1-07 Gate Partial 显式 | 部分满足 | Partial 存在：`EmitGate(..., partial: true)`（Execution.cs:869，注释 836） | 事实只有移动计数；无 accepted/StoppedAt/StopReason |
| C1-08 Gate 整体判定 | 缺失 | Gate 是一次 `RunTransition(GateOpened)`，但 jar 循环失败时保留已移动 jar 并 Abort（Execution.cs:836,869） | 与「任何部分失败均零写入」相反，需改为 Check 阶段整体判定 |
| C1-09 Lock 意图 | 部分满足 | AssignExecutionId/ExecutionStamp/LiquidReserve 语义存在于 Lock 体内（Execution.cs:~500-563、570、715-725）；Peek 只读（World.cs:752） | 无意图化；`ReleaseLocked(scope=null)` 外层 catch（Execution.cs:546-549）在转移外 Bump 版本 |
| C1-10 Deliver 意图 | 部分满足 | `Zone.TryDeliverJars` 一次性移除并清 ExecutionId（Zone.cs:383-415）；`Execution.Deliver` 只查数量（Execution.cs:1015） | 无需求匹配、无三事实、无 JarDeliver 单据 |
| C1-11 Apply 十条 | 缺失 | 无 `ExpansionResult`/`Apply` 契约 | 需新建 |
| C1-12 Envelope 生命周期 | 部分满足 | `WorldCommitInfo` 存在（WorldCommitObservation.cs:9-14） | 无 Envelope、无 CommitId、无 Status；Faulted 无记录 |
| C1-13 ChangedZones 双语义 | 部分满足 | Info 侧已发布 `ChangedZones` 存在（ZoneCommitInfo，World.cs:604-614 发布） | 无 Envelope 预发布集合 |
| C1-14 Info 不含内部字段 | 已满足 | `WorldCommitInfo` 字段仅 Kind/ExecutionId/WorldVersion/ChangedZones/SnapshotCaptureFailed（WorldCommitObservation.cs:9-14） | 新建 CommitInfo 时保持 |
| C1-15 事实三阶段 | 缺失 | 无 Fact/FactCandidate/FactDraft/Fact 类型 | 需新建 |
| C1-16 ExecutionId 归属 | 部分满足 | `PeekNextExecutionId`（World.cs:752）、`CommitExecutionId` 校验顺序（World.cs:755-765） | 无 AssignExecutionId primitive；不一致抛 `InvalidOperationException`，不是 CommitFaulted |
| C1-17 契约式原子性 | 部分满足 | 单线程 + 先查后写（Zone.cs:221-255）；Gate partial 注释 836 | 无契约强制；body 可部分写入后抛/Abort |
| C1-18 无自动补偿 | 部分满足 | 当前无自动重试/重规划；Abort 仅由 Fail/删单触发（Execution.cs:388-418、GameSession.cs:161,488） | 无 CommitFaulted 概念可满足「Faulted 后不自动 Abort」 |
| C1-19 Fault 记录（收窄） | 缺失 | 无 Fault Ledger、无 FaultSite | 需新建最小故障记录（三要素关联 + 阶段） |
| C1-20 Fault 后世界状态 | 缺失 | World 无 fault 态；`_commitObserverErrors`/`_commitSnapshotErrors` 仅为观察错误（World.cs:331-413） | 需新建 fault 门与拒绝语义 |
| C1-21 观察隔离 | 部分满足 | 观察者异常隔离（World.cs:331-413）；`WorldCommitObservationTests` 10 项 | 无 Diagnostics 对象、无计数、错误列表无上限 |
| C1-22 快照跳过 | 部分满足 | `WantsSnapshot` 抛异常 → skip + 记录（World.cs:355-365 附近）；`ObserverWhoseWantsSnapshotThrowsIsSkippedAndRecorded` | 无 `SkippedObserverCount` 字段 |
| C1-23 观察不可重入 | 已满足 | `EnterObserver/_observerDepth` → ReentrantMutation；`ObserverCannotReenterWorldCommandAndOuterCommitCompletes`、`ObserverCannotReenterExecutionStep`、`ObserverCannotReenterExecutionApply`、`ObserverCannotReenterExecutionRunQueuePump` | — |
| C1-24 既有回归 | 已满足 | 本会话实测：185/185 全过、Release 0 warning（需把 TMP 指到工作区内规避 `%TEMP%` ACL 问题） | 实现后须重跑 |
| C1-25 Public API 不变 | 无证据 | 基线护栏：`WorldAuthorityTests.CoreStateWriteSurfacesRemainInternal`(401-445)、`WorldMutationBoundaryTests.DirectMutationMethodsAreNotPublicApi`(256-266) | 无实现前后的公开 API 快照对比 |
| C1-26 非宣称清单 | 无证据 | 设计稿 §8 已声明非范围；基线 §3 列非验收项 | 需发布前审查记录 |
| C1-27 三事实 | 缺失 | Deliver 只产生执行事件（JarChange/…），无 ExecutionDelivered/AttemptSucceeded/OrderFulfilled | 需新建三事实与同 CommitId 关联 |

## 3. 聚合差距

### 3.1 必须新建（对象/机制层）

- IntentLedger 与 BusinessIntent/Expander/ExpansionResult/PrimitiveOp（C1-01/02/04/05/11）。
- Fact 三阶段类型（C1-15），FaultSite 与最小 Fault Ledger（C1-19），World fault 门（C1-20）。
- CommitEnvelope 与 CommitId（C1-12），Envelope 预发布 ChangedZones（C1-13）。
- AssignExecutionId 作为 PrimitiveOp 的 Apply 步骤（C1-16）。
- SingleAttempt 三事实与同 CommitId 关联（C1-27）。

### 3.2 可改造现有机制

- 拒绝守卫（World.cs:564-568）升级为「Check 阶段整体判定 + 预检拒绝」。
- GateTransfer（Execution.cs:791-875）拆为 Check（含液体容量独立 Reject、Prefix 冻结）与 Apply。
- Lock 外层 `ReleaseLocked(scope=null)`（Execution.cs:546-549）移除，失败前移。
- `CommitExecutionId`（World.cs:755-765）失败路径改为 CommitFaulted。
- 观察错误列表（World.cs:331-413）改为有界 Diagnostics 计数。

### 3.3 语义冲突点（实现前须拍板或规范化）

- 当前 Gate 失败保留已移动 jar 再 Abort（Execution.cs:836,869）与 C1-08「整体零写入」相反——按冻结设计改为 Check 整体判定，Partial 只在 Check 结果中表达。
- 当前 Deliver 只查数量（Execution.cs:1015），不比较需求向量——需求匹配须进 Check。
- `World.Version` 是发布计数（World.cs:716），不是提交序号——CommitId 必须独立。

## 4. 结论

Phase 1 不是从零开始：3 项现有能力可直接复用为护栏，12 项可在现有机制上改造，10 项需新建。风险集中在 Gate 入口（Partial、液体容量、零写入三者叠加）与 Lock 的 `scope=null` 补救路径；对象模型骨架应先于入口改造落地，否则入口无从冻结意图与事实。
