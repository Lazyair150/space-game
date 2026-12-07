# V3 剩余任务清单（V3-REMAINING-TASKS）

> 基线：`v3/event-model-contract` @ `9c40a67`
> 依据：`V3-DESIGN-CODE-AUDIT.md`（A01–A31）
> 状态：阶段 1–3、阶段 5 完成；R-08 已推送并 CI 通过（run 47495784344 @ 8e97d7b，2026-12-05）
> 原则：只修审计确认的缺口；不改已冻结语义；不新增架构能力。

## 1. 依赖图

```
R-01 FaultLedger 进度字段（Mismatch）
R-02 队列结果缓存直接证据（证据缺口）      ┐
R-03 IntentLedger ReadDependency 证据（证据）├─ 可并行，均只改 tests/小字段
R-04 快照 QueueVersion 语义（文档）        ┘
        │
        ▼
R-05 跨模块集成测试（SC-09，依赖 R-01 完成后的契约稳定）
        │
        ▼
R-06 Web 验收（SC-10）
        │
        ▼
R-07 文档封版 + V3-Final-Acceptance-Report（SC-11）
        │
        ▼
R-08 最终 CI 与封版（SC-12，需推送授权）
```

## 2. 任务卡

### R-01 补齐 FaultLedger 进度字段（Mismatch A25） — 完成（2026-12-05）

- 设计条款：设计稿 §7.4「故障记录五维进度」；`review-0002` C1-19（最低要求：WorldIncarnationId/CommitId/FaultSite/故障阶段）。
- 根本原因：`CommitFaultRecord` 目前只有 `FactKinds`/`AppliedParticipants`/`RequiresRecovery`，缺少「意图进度」与「Primitive 进度」。
- 预期行为：故障记录能回答「故障发生在哪个意图、第几个 Primitive、哪些事实已登记、哪些参与者已应用」。
- 允许修改：`src/JarSystem.V3.Core/Domain/CommitEnvelope.cs`（`CommitFaultRecord` 字段）、`src/JarSystem.V3.Core/Domain/World.cs`（`RecordFault` 取值）、`tests/JarSystem.V3.Tests/CommitContractTests.cs` 或 `CommitParticipantTests.cs`。
- 必须保持：不回滚、不新增恢复协议、`RequiresRecovery` 语义不变、既有 218 测试全绿。
- 测试：故障发生在 Gate Apply 后，断言 `FaultRecord.Intents` 含 GateTransfer、`PrimitiveApplied < PrimitiveTotal`、`FactKinds` 非空、`AppliedParticipants` 正确；失败发生在 Apply 前时进度为 0。
- 验收：新增测试通过；`c-phase-implementation-log.md` 差异 3 更新为「进度可追踪，恢复协议仍 Deferred」。

### R-02 队列结果缓存清理的直接证据（A12） — 完成（2026-12-05）

- 设计条款：`docs/16` §6、`docs/22` Queue Primitive。
- 预期行为：`TryTakeResult` 成功后 `PendingResultCount` 减少；`CancelExecution` 同时移除 entries 与 results。
- 允许修改：仅 `tests/JarSystem.V3.Tests/WorkbenchQueueTests.cs`（必要时允许 `WorkbenchOperationQueue` 内部可见性不改）。
- 测试：执行队首 → `PendingResultCount==1` → 取结果 → `PendingResultCount==0`；执行后取消 → entries 与 results 均清空。
- 验收：测试通过，不改生产语义。

### R-03 IntentLedger 读取依赖断言（A20） — 完成（2026-12-05）

- 设计条款：设计稿 §5.4 `ReadDependencies`（ZoneVersion/ZoneJarCount/ZoneLiquidCount/JarLocation/JarOwner）。
- 预期行为：Gate/Lock/Deliver 展开后账本登记了对应依赖键。
- 允许修改：`tests/JarSystem.V3.Tests/CommitContractTests.cs`（账本内部可见）。
- 测试：Gate 展开后 `ReadDependencies` 含目标区 `ZoneJarCount` 与源区 `ZoneLiquidCount`；Lock 含 `ZoneJarCount`。
- 验收：测试通过，账本语义不变。

### R-04 快照 QueueVersion 语义（A27） — 完成（2026-12-05）

- 设计条款：`docs/22` Queue 版本、`c-phase log` §7。
- 预期行为：明确 `WorkbenchResourceSnapshot.QueueVersion` 是「快照捕获时点版本」，`CommitInfo.ChangedQueues` 是「提交时点版本」；两者不要求相等，也不构成逐提交回放。
- 允许修改：`WorldCommitObservation.cs` 字段注释、`docs/architecture/c-phase-implementation-log.md`。
- 验收：字段注释与文档一致；不改行为。

### R-05 跨模块集成测试（SC-09） — 完成（2026-12-05）

- 设计条款：收尾指导书阶段 3；`review-0002` 场景要求。
- 场景（新建 `tests/JarSystem.V3.Tests/IntegrationScenarioTests.cs`）：
  1. 正常闭环：建世界 → 装资源 → Seal → 选订单 → Lock → 队列操作 → Gate → Deliver → 断言世界资源、队列、执行终态、信封三事实、观察者收到 Identity/Facts。
  2. Check 拒绝：容量/液体/归属拒绝，断言零副作用（版本不变、区不变）。
  3. Apply 故障：故障记录正确、世界进入故障态、后续普通命令被拒。
  4. 参与者拒绝：修改前拒绝返回普通拒绝且不产生信封；修改后拒绝进入故障。
  5. 参与者 Apply 异常：故障阶段=Apply、已应用参与者被记录。
  6. Observer 抛异常：提交成功、后续观察者继续、诊断有界。
  7. Observer 尝试重入：返回 ReentrantMutation。
  8. Abort 与终态清理：锁/预留/队列全部释放。
  9. 重复结算：Delivered 后再次 Deliver 被拒，不产生重复事实。
- 允许修改：仅测试目录。
- 验收：全部通过；不变量断言（资源守恒、预留≤存量、终态无占用）在场景内直接断言。

### R-06 Web 验收（SC-10） — 完成（2026-12-05）

- 步骤：Release 构建 → 启动 Web（端口 5080）→ `GET /api/state`、`/api/catalog`、`/` → reset → select → tick 至交付 → 断言 history/执行/事件/observerErrors → 关闭。
- 允许修改：无（如需修正脚本，写到 `.tmp-tests/`）。
- 验收：记录到 `c-phase-implementation-log.md` §8（命令、SHA、结果）；DTO 与 Core 隔离由 `WebProjectionTests` 承担。

### R-07 文档封版（SC-11） — 完成（2026-12-05）

- 文件：`README.md`、`docs/00-开工指导.md`、`docs/03-工程化推进.md`、`docs/15-事件模型实现审计.md`、`docs/20`（A–G 状态）、`docs/21`（差异表）、`docs/22`（结论）、`docs/architecture/*`。
- 新增：`docs/V3-Final-Acceptance-Report.md`（分支/SHA、范围、完成项、测试覆盖、构建/CI、保留差异、非目标、风险、验收结论）。
- 规则：`Deferred` 不得写成 `Completed`；数字以一键命令实测为准。
- 验收：文档中的测试数、状态、文件清单与代码一致；`grep` 无残留旧数字。

### R-08 最终 CI 与封版（SC-12） — 完成（2026-12-05）

- 前提：用户授权推送（当前不写 GitHub）。
- 步骤：推送分支 → 触发 workflows → 记录 Run ID/SHA/结果 → 更新 PR #1 描述与验证记录。
- 验收：CI 全绿且报告可追溯；否则记录为 `Blocked`。

## 3. 明确不作为任务（Deferred）

| 项 | 依据 |
|---|---|
| 真实业务域参与者接入 | `review-0002` C1-01/02 |
| 订单生命周期域进 Core | 同上 |
| 全局事件日志 / Event Sourcing / 回放 | `docs/21` §8、设计稿 §10 |
| 崩溃恢复 / RecoveryRequired 流转 / 回滚框架 | 设计稿 §10、`review-0002` C1-17 |
| 多线程 / 跨进程提交 | `docs/03`、设计稿 §10 |

如需变更上述裁定，先写决策记录并获批准，再修改 `V3-SCOPE-CLOSURE.md` 与本文。


## 当前分支状态补充（2026-12-06）

原 R-01..R-08 是 2026-12-05 的 V3 收尾任务快照。当前分支在收尾后追加了 M23.2 观察能力：资源命令统一 RunTransition、公开只读 WorldCommitRecord、逐提交后快照和 Web 时间线。该能力没有改变已裁定的 Deferred 项：全局事件日志、Event Sourcing、崩溃恢复、跨进程事务和历史状态恢复仍不属于当前范围。