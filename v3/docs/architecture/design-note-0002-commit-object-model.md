# Design Note 0002: 提交对象模型与 Intent Ledger（C 阶段设计基线）

- 状态：设计基线（C 阶段冻结，2026-12-05）；Phase 1 已按本稿实现（见 `docs/architecture/c-phase-implementation-log.md`）——实现细节与差异以实现记录为准，本文保持设计基线不改写
- 日期：2026-12-05
- 范围：IntentLedger、CommitEnvelope、CommitContext、CommitInfo 的职责、生命周期、字段、可变性与失败语义；Intent Ledger v1 语义（BusinessIntent / ExpansionResult / PrimitiveOp / Shadow / 状态机）；Apply 十条契约
- 非范围：实现与代码修改、Fault Ledger 字段、崩溃恢复协议、`FactTypeId`/`Fact` 类型体系、事件流图、Web 端改造

> **现状校正（2026-12-15）**：本文是 2026-12-05 的设计基线，按约定不改写正文。文中引用的 `docs/architecture/c-phase-implementation-log.md` 已在 2026-12-10 文档清理中删除；`Domain/CommitExpanders.cs` 与 `Domain/WorldCommitInfo` 当前也不存在（观察对象现为 `Domain/WorldCommitObservation.cs` 中的 `CommitInfo`）。文中的文件名与行号只作历史基线证据，不代表当前源码事实。

## 1. 目的

一次 Primitive Transition 必须满足"校验 → 修改 → 提交 → 发布 → 观察"的零副作用契约。决策时该契约是**调用方约定**，不是机制。具体缺口：

- Primitive 把“能否发生”与“实际改变状态”混在同一个方法里（`Zone.TryTransferJarTo`、`TryApplyWorkbenchOperation`、`Queue.TryExecuteHead` 等），提交层无法判断一次失败是正常拒绝还是部分修改后的故障；
- 无 CommitId、无跨域事实、无 Intent 级完成边界，`World.Version` 只是发布计数，不能表达“一次完整提交”；
- 多域状态（资源 / 执行 / 尝试 / 订单）没有共同的提交身份。

本设计给出 C 阶段的对象模型基线：**先证明一组操作可按预定顺序完成，再执行这组已经确定的操作。** 它不引入旧值保存、写集回滚或暂存式事务。

## 2. 术语

| 术语 | 含义 | 不是什么 |
|---|---|---|
| BusinessIntent | 域内登记的不可变业务意图（Lock/Gate/Deliver 等） | 不是底层操作清单 |
| PrimitiveOp | 展开器产出的、已定参的单一世界操作 | 不是业务决策 |
| ExpansionResult | Check 阶段对某意图的冻结展开结果 | 不是事实 |
| FactDraft | 通过验证、等待提交的事实候选 | 不是已成立事实 |
| Fact | Apply 后盖 CommitId 的不可变事实值 | 不是参与者内部对象 |
| CommitId | 一个 World 实例内一次提交的单调身份 | 不是 WorldVersion，不是全局事件序号 |
| WorldIncarnationId | 一个 World 实例的身份（GUID） | 不是持久化 ID |
| PreflightRejected | 修改之前被拒绝，零写入 | 不是 CommitFaulted |
| CommitFaulted | 修改开始后契约被违反，世界可能不完整 | 不是普通 Reject，不可盲目重试 |

## 3. 四对象总览

| 对象 | 是什么 | 创建者 | 生命周期 | 可见范围 |
|---|---|---|---|---|
| IntentLedger | 本次转移要做什么、Check 得到了什么 | World（`RunTransition` 入口） | 转移内；Rejected 即销毁；Faulted 冻结进 Fault Ledger | body、展开器、Check |
| CommitEnvelope | 一次提交的身份 + 结果 + 事实 | World（Check 成功后） | CommitId 分配到转移结束 | 参与者（经 Context）、World、Fault Ledger |
| CommitContext | 参与者 Validate/Apply 的只读视图 | World（每次调用构造） | 一次调用 | 参与者 |
| CommitInfo | 提交后的只读观察信息 | World（Publish 后由 Envelope 生成） | 通知期间 | 仅 `IWorldCommitObserver` |

原则：**CommitEnvelope 是提交身份与结果的权威记录，不是参与者共享的工作台。** 参与者不能修改 Envelope；参与者通过 CommitContext 获得受限能力；World 收集参与者结果并更新 Envelope；CommitInfo 是 Envelope 的只读发布视图；Faulted Envelope 进入 Fault Ledger，不产生 CommitInfo。

## 4. 生命周期时间线

```text
RunTransition(kind, body)
│  Ledger: Describing                 ← 只登记意图，不写世界
│  body 登记 BusinessIntent
│  Ledger: Frozen                     ← 意图不可变
│  Expand + Check
│    ├─ 任一意图展开/校验拒绝 → PreflightRejected
│    │     → 返回 Reject；Ledger 销毁；无 CommitId、无 Envelope、零写入
│    └─ Checked                       ← ExpansionResult + FactDrafts + ReadDependencies 冻结
│  CommitId 分配；Envelope 创建（身份字段）
│  Apply：逐业务意图执行 PrimitiveOps → 参与者 Apply → IntentCompleted
│    └─ 契约违反 → Envelope.Status=Faulted → Fault Ledger → 返回 CommitFaulted
│  Publish：scope.Commit + Publish；ChangedZones（预发布集合）回填 Envelope
│  Envelope.Status=Committed（seal）
│  NotifyCommitted：Envelope → CommitInfo
└─ 返回 Success
```

关键推论：

- 被拒绝的提交没有 CommitId——“没有发生提交”在结构上成立。
- Faulted 时没有 CommitInfo，但有 Envelope 冻结副本。
- ChangedZones 在 Envelope 中是“预发布变更集合”，在 CommitInfo 中是“Publish 后确认发布的集合”；两者类型相同、语义不同。
- 参与者 Validate 在所有相关 BusinessIntent 展开之后执行，避免只见局部就判断整单事实。

## 5. Intent Ledger v1 语义

### 5.1 BusinessIntent

```text
BusinessIntent
├── Kind: LockExecution | GateTransferPrefix | DeliverOrder | …
├── ImmutablePayload        // 各 Kind 的不可变 record
├── Policy                  // 第一版仅 StopWhenTargetFull | None
├── ExpectedFacts           // FactTypeId 列表
└── DomainExpander          // 域内受约束接口
```

BusinessIntent 在 `Frozen` 后不可变；`Kind` 只表达业务语义，World 不按 Kind 理解业务。

### 5.2 Expander 契约

- 只能读取当前 Shadow；只能更新本次 Check 使用的 Shadow；
- 不得修改 World、不得进行 I/O、不得分配 ExecutionId 或 CommitId、不得调用 Apply；
- 同样输入必须产生同样结果；
- 失败只能返回明确的 `PreflightRejected`，且不得留下半完成的 Shadow 变更——失败时丢弃该意图产生的 Shadow 变化，整个 Transition 最终仍是零世界写入（放弃一次未完成的规划，不是回滚）；
- 展开结果必须固定：Apply 消费 `ExpansionResult`，不得重新展开。

### 5.3 ExpansionResult

```text
ExpansionResult
├── PrimitiveOps: List<PrimitiveOp>     // 有序、已定参
├── FactCandidates: List<FactCandidate> // 业务事实候选（未经参与者验证）
├── Partial: bool
├── StopReason: TargetJarCapacityReached | None
└── ReadDependencies: Set<ReadDependency>
```

第一版 Gate 判定顺序：

1. 验证所有候选 Jar 的源区、归属与转移资格；失败 = `PreflightRejected`；
2. 按目标 Jar 容量确定 Accepted Prefix（`StopWhenTargetFull`）；
3. 按 Accepted Prefix 确定伴随液体转移量；
4. 检查全部液体转移的接受规则与目标容量；液体容量不足 = `PreflightRejected`（`TargetLiquidCapacityExceeded`），不是 Partial；
5. 全部通过后冻结 `ExpansionResult`。

只有目标 Jar 容量不足可以触发合法的 Prefix 截断；归属错误、源区缺失、液体不兼容一律不允许被 Partial 掩盖。

### 5.4 PrimitiveOp

```text
PrimitiveOp
├── Kind: JarAdd | JarRemove | JarTransfer | LiquidAdd | LiquidRemove
│       | LiquidTransfer | ReservedLiquidTransfer | JarDeliver
│       | ExecutionStamp | ExecutionUnstamp | LiquidReserve | LiquidRelease
│       | QueueEnqueue | QueueExecute | QueueCancel | AssignExecutionId
└── Parameters: jar ref / zone ref / (type,count) / executionId   // 全部已定参
```

Apply 不得重新选择 Jar、重新计算 Prefix、重新决定预留数量；断言失败 = `CommitFaulted`。

### 5.5 ConstraintShadow（Phase 1 最小集）

```text
ConstraintShadow
├── JarLocation:  Dictionary<Jar, Zone>
├── JarOwner:     Dictionary<Jar, int?>
├── ZoneJarCount: Dictionary<Zone, int>
├── ZoneLiquidCount: Dictionary<(Zone, LiquidMark), int>
├── Reservations:    Dictionary<(Zone, LiquidMark, int), int>
├── OrderZoneJars:   Set<Jar> + DemandKeyByJar
└── QueueShadow（仅当 Abort 进入本阶段时）：EntriesByExecution / ResultsByExecution / CancellationEligibility
```

Phase 1 不实现完整队列调度模拟；Abort 不进 Phase 1 时，不得宣称 `ExecutionAborted + AttemptFailed` 同提交。

### 5.6 状态机

```text
Describing → Frozen → Checked → Applying → Applied
                └─ Rejected（销毁）        └─ Faulted（冻结进 Fault Ledger）
```

`PreflightRejected` 意味着本次 Transition 结束、账本不可再用，不是可以继续 Apply 的状态。

## 6. 字段表

### 6.1 IntentLedger

| 字段 | 类型 | 所有者 | 可变性 | 可见 | 失败语义 |
|---|---|---|---|---|---|
| WorldIncarnationId | Guid | World | immutable | internal | — |
| Kind | TransitionKind | World | immutable | internal | — |
| LogicalActionId | long? | World（由 Execution 传入） | immutable | internal | — |
| Phase | LedgerPhase（七态） | World | 仅顺序推进 | internal | 非法跃迁抛异常 |
| Intents | IReadOnlyList<BusinessIntent> | Domain 登记 | 追加至 Frozen，之后 immutable | internal | Frozen 后追加抛 |
| Expansions | IReadOnlyList<ExpansionResult> | Domain 展开器 | Check 期生成，Checked 后 immutable | internal | 展开拒绝 → 丢弃该意图 Shadow 变更，整单 Reject |
| FactDrafts | IReadOnlyList<FactDraft> | Domain 参与者 Validate | Checked 后 immutable | internal | 未 Apply 不得进入 Envelope |
| ReadDependencies | IReadOnlySet<ReadDependency> | 展开器/Validate | Checked 后 immutable | internal | 诊断 + Apply 前断言 |
| PlannedExecutionId | int? | World（Lock 展开器经 Peek） | Checked 后 immutable | internal | 不递增计数器 |
| Rejection | WorldCommandResult? | World | Rejected 时写入 | internal | 非 null ⇒ 销毁，零写入 |
| FaultRecordId | long? | World | Faulted 时写入 | internal | 指向 Fault Ledger 条目 |

### 6.2 CommitEnvelope

| 字段 | 类型 | 所有者 | 可变性 | 可见 | 失败语义 |
|---|---|---|---|---|---|
| WorldIncarnationId | Guid | World | immutable | internal / observer | — |
| CommitId | long | World | immutable | internal / observer | Check 成功后分配；Reject 无此值 |
| Kind | TransitionKind | World | immutable | internal / observer | — |
| LogicalActionId | long? | World | immutable | internal / observer | — |
| ExecutionId | int? | World | 仅 AssignExecutionId Apply 时回填 | internal / observer | 回填后 immutable |
| AppliedFacts | IReadOnlyList<Fact> | World（来自参与者 Apply） | append-only | internal / observer | 只存不可变 Fact 值 |
| IntentProgress | IReadOnlyList<IntentProgress> | World | world-only | internal / fault ledger | PrimitiveOps 完成 ≠ 意图完成 |
| ChangedZones | IReadOnlyList<Zone> | World（Publish 前从 Scope 取） | world-only | internal / observer | 预发布变更集合，不是已发布版本 |
| Status | Committing / Committed / Faulted | World | world-only，单向 | internal / observer | Faulted → Fault Ledger，无 CommitInfo |
| FaultSite | FaultSiteRecord? | World | Faulted 时写入 | internal / fault ledger | 意图序号、Primitive 序号、参与者、异常、发布进度 |

### 6.3 CommitContext

CommitContext 每次参与者 Validate 或 Apply 调用分别构造，只读；不缓存给观察者。同一概念，按阶段提供不同内容——**Validate 阶段尚不存在 CommitEnvelope，因此不提供提交身份视图**。

| 字段 | Validate Context | Apply Context | 所有者 | 失败语义 |
|---|---|---|---|---|
| Envelope 身份视图 | 不存在 | 存在，只读 | World | Validate 阶段无提交身份，不得依赖 CommitId |
| CommitId | 不可见 | 可见 | World | — |
| ExecutionId | 不保证已分配，不可依赖 | 仅在已分配后可见 | World | — |
| CurrentIntent | 可见 | 可见 | World | — |
| Expansion | 可见 | 可见 | World | 不得重新展开 |
| FactCandidates | 允许参与当前业务验证的候选 | 不提供 | World | 候选不是事实，不得当作已成立事实 |
| PriorAppliedFacts | 不提供 | 此前成功登记的 AppliedFact | World | 不得看到未来结果 |
| WorldRead | 只读 | 受限只读 | World | 越界写 = 契约违反 |

### 6.4 CommitInfo

| 字段 | 类型 | 所有者 | 可变性 | 可见 | 失败语义 |
|---|---|---|---|---|---|
| WorldIncarnationId / CommitId / Kind / LogicalActionId / ExecutionId | 同 Envelope 身份 | World | immutable | observer | — |
| Facts | IReadOnlyList<Fact> | World | immutable | observer | 只读切片副本 |
| ChangedZones | IReadOnlyList<Zone> | World | immutable | observer | Publish 后确认集合 |
| WorldVersion | long | World（Publish 后填写） | immutable | observer | 不是提交序号 |
| ZoneVersions | IReadOnlyDictionary<Zone,long> | World | immutable | observer | — |
| Snapshot | WorldResourceSnapshot? | World | immutable | observer | 仅 WantsSnapshot 时捕获；失败则 null + SnapshotCaptureFailed |
| Diagnostics | CommitObservationDiagnostics? | World | immutable | observer | 独立对象，不进 Context；SkippedObserverCount 含 WantsSnapshot 抛异常者 |

CommitInfo 不包含 `PrimitiveOps`、`ReadDependencies`、`FactDrafts`、`Shadow`、`IntentProgress`。

## 7. 四项文字校准（相对字段表初稿）

1. `ReadDependencies` 由 `IReadOnlySet<ConstraintKey>` 改为 `IReadOnlySet<ReadDependency>`；`ReadDependency { ConstraintKey Key; DependencyKind Kind; ExpectedValue Value; }`，同时支撑诊断与 Apply 前断言。
2. `ExpansionResult` 只产生 `FactCandidate`（业务事实候选）；参与者 Validate 产生最终 `FactDraft`；`IntentLedger` 统一持有 Checked 后的 `FactDrafts`，事实草稿只有一个权威收集位置。
3. `CommitContext` 每次 Validate 或 Apply 调用分别构造，保留同一概念但按阶段提供不同内容：Validate 阶段不提供 Envelope 身份视图、CommitId 不可见、ExecutionId 不保证已分配；Apply 阶段提供只读身份视图。`PriorFacts` 拆为两字段：Validate 用 `FactCandidates`（允许参与当前业务验证的候选），Apply 用 `PriorAppliedFacts`（此前已成功登记的事实）。
4. `CommitEnvelope.ChangedZones` 与 `CommitInfo.ChangedZones` 语义区分：前者是预发布变更集合，后者是 Publish 成功后确认的集合。

## 8. 已冻结契约摘要

**Apply 十条**

1. 不重做业务决策；2. 不重新选择 Jar；3. 不重新计算 Gate Prefix；4. 不重新计算液体预留数量；5. 不调用可能返回普通 Reject 的旧式 Primitive；6. PrimitiveOps 顺序固定；7. 同一 Intent 不得重复应用；8. PrimitiveOp 必须携带已确定的全部操作参数；9. 不得跨 BusinessIntent 重排 PrimitiveOps；10. 只能消费 Checked 阶段冻结的 ExpansionResult，不得消费原始 BusinessIntent 自行展开。

**其它**

- Gate Partial 第一版只实现 `StopWhenTargetFull`；只有目标 Jar 容量可触发截断；液体容量不足 = 独立 Reject。
- 数据一致性：SingleAttempt 下 `ExecutionDelivered / AttemptSucceeded / OrderFulfilled` 可同提交，但归属与验证责任独立，不得由一事实推导另一事实。
- ExecutionId：`PeekNextExecutionId` 在 Lock 展开器（Check 阶段）只读；`CommitExecutionId` 在 `AssignExecutionId` PrimitiveOp 的 Apply 中执行；不一致 = `CommitFaulted`。
- FactDraft 不是 Fact；只有参与者 Apply 成功后才成为 `AppliedFact`。
- Phase 1 完成后不得宣称完整 L2 或 `ExecutionAborted + AttemptFailed` 同提交成立。

## 9. 开放问题（保留，不展开）

1. `FactTypeId` 与 `Fact` 的具体类型体系。
2. Fault Ledger 字段（意图进度 / Primitive 进度 / 参与者进度 / 事实进度 / 发布进度五维）。
3. 恢复协议（不属 C 阶段）。
4. 既有 `WorldCommitInfo` → `CommitInfo` 的改名与兼容策略。

## 10. 与现有代码的映射

| 现有 | 将来位置 |
|---|---|
| `World.RunTransition`（World.cs:527-580） | 增加 Ledger/Envelope 阶段 |
| `WorldTransitionScope`（WorldTransitionScope.cs:6-8） | 仍只做区变更登记与发布，不承载事实 |
| `WorldCommitInfo`（WorldCommitObservation.cs:2-8） | 改名为 CommitInfo，定位不变 |
| `PeekNextExecutionId / CommitExecutionId`（World.cs:752-765） | 保留 World 所有权，改由 AssignExecutionId 意图驱动 |
| `Execution.ReleaseLocked(scope=null)` 外层 catch（Execution.cs:546-549） | Phase 1 移除；Lock 失败必须在 Apply 前排除，机制故障走 CommitFaulted |
| `Queue.TryExecuteHead` 内部预检+写入（WorkbenchOperationQueue.cs:77-140） | Phase 2 拆分 Check/Apply |
