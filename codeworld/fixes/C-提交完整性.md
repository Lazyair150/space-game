# 批次 C — 提交完整性

**状态**：完成。测试 567 → 574 全绿。

**新增测试**：`tests/JarSystem.V3.Tests/CommitIntegrityTests.cs`（7 条）。

---

## H-10 — 提交后阶段异常不被捕获

**改前**（`Domain/World.cs` `RunTransition` 尾部）：

```csharp
_commitLedger.ConsumeId();
scope.Commit();
Publish(scope);                      // ← 抛异常从这里开始逃出
var changed = ...;
var envelope = CommitEnvelope.Create(...);
_commitLedger.Append(envelope);      // ← 未执行：LastCommit 仍是上一次
NotifyCommitted(...);                // ← 未执行
return Record(result);
```

这一段在包住 `body(scope)` 的内层 `try/catch` **之外**，只被外层 `finally` 覆盖。后果：`scope.Commit()` 已执行、状态已改、`Publish` 可能已部分发布，但 `_commitLedger.Append` 未执行 → `LastCommit` 仍是上一次提交；`_commitFaulted` 不被置位 → 世界继续接受普通写命令。**状态与提交账本分叉，且世界不进故障态。**

**改后**：把 `Publish` / `Create` / `Append` / `NotifyCommitted` 整段包进 `try/catch`，异常转 `RecordFault(..., CommitPhase.Publish)`。

**测试**：`PostCommitStageFailurePutsWorldIntoFaultState`（注入 `zone.Changed` 抛异常 → 世界进故障态、后续写命令被拒）、`PostCommitFaultStillAppendsAFaultRecord`（故障记录 `Phase == Publish`）。

**中途的一次误判**：初版测试断言"故障后第二次 `TryAddJar` 返回 `CommitFaulted`"，实际返回 `InvalidState`——`RunTransition` 的 `_commitFaulted` 前置分支返回的是 `InvalidState`。断言已按代码事实改正。

---

## H-09 / H-25 — `ExecutionStampOp` 无复核、不登记 scope

**改前**（`Solving/Execution.cs`）：

```csharp
case ExecutionStampOp stamp:
    stamp.Jar.ExecutionId = stamp.ExecutionId;
    break;
```

两个问题：

1. **无复核**（H-25）：同一展开内的 `LiquidReserveOp` 在 Apply 时仍调 `TryReserveLiquid` 复核，失败则抛；`ExecutionStampOp` 无条件覆盖 `jar.ExecutionId`，会把另一执行已锁定的 jar 偷过来。
2. **不登记 scope**（H-09）：`MarkLockedZones(scope)` 在整个 op 循环**之后**才调用。若循环中途失败且此前无 `LiquidReserveOp` 成功，`scope.ChangedZones` 为空 → `RunTransition` 的异常过滤器 `when (scope.ChangedZones.Count > 0 || ...)` 不匹配 → 异常逃出。`Execution.Lock` 的 `catch` 把 `_executionId = null` 后重抛，但 N 只 jar 的 `ExecutionId` 已被写入且**没有任何区版本变化、通知、事实、故障记录**——幽灵锁。

**改后**：

```csharp
case ExecutionStampOp stamp:
    if (stamp.Jar.ExecutionId is not null)
        throw new InvalidOperationException($"jar {stamp.Jar.Id} 已被执行 #{stamp.Jar.ExecutionId} 锁定，…");
    stamp.Jar.ExecutionId = stamp.ExecutionId;
    // 立即登记 scope：RunTransition 的异常过滤器依赖"已登记变更"判断是否进入故障态。
    _resources.MarkJarZoneChanged(stamp.Jar, scope);
    break;
```

新增 `ExecutionResourceBindings.MarkJarZoneChanged(Jar, WorldTransitionScope)`——单只 jar 的区定位，与 `MarkLockedZones` 的批量版本同逻辑。

**验证**：诊断确认修正前故障记录的 `ChangedZones` 为空、异常逃出；修正后 `phase=ResourceMutation`、`changed=主工作台区`、`IsCommitFaulted=true`。

**关于 jar 的 `ExecutionId` 残留**：修正后 jar 仍带执行编号。这是**设计意图**——项目纪律明确"失败不回滚、资源停在半成品态"，且世界已进入故障态（`IsCommitFaulted`）并留下故障记录，与 `Faulted` 执行持有的锁同性质。H-09 的实质是"修改没有留下任何记录"，不是"修改必须被撤销"。测试断言据此写为"失败必须被世界记录"，而非"jar 不得带编号"。

**测试**：`LockFailureLeavesNoUnrecordedJarStamp`。

---

## H-08 — 事实契约只覆盖 19 种转移中的 3 种

**改前的结构**：`WorldTransitionFactContract.FindMissingExpectedFacts` 只读 `scope.Ledger.Intents`，而 `BusinessIntentKind` 只有 3 个成员。其余 16 种转移即使一个事实都不产出也会作为成功提交发布。

**第一次尝试（已推翻）**：在 `WorldTransitionFactContract` 里加一张 `TransitionKind → 期望事实` 的表，并在 `RunTransition` 里强制核对。

**为什么推翻**：这破坏了 3 条既有测试（`ParticipantRejectionBeforeMutationIsReturnedWithoutCommit`、`...DoesNotConsumeCommitId`、`SuccessfulTransitionCommitsAssignedExecutionId`）。它们用 `RunTransition(TransitionKind.ExecutionDeliver, ...)` 构造**合成转移体**，只验证参与者拒绝语义与编号推进，本就不声明业务意图。World 层按 kind 强制契约，等于把"合成转移体"判为非法。

**改后的落点**：契约由**真实转移体自己登记**，走既有机制。

1. `BusinessIntentKind` 从 3 个成员扩到 10 个：`ExecutionAbort` / `QueueEnqueue` / `QueueExecute` / `QueueResultConsume` / `WorkbenchOperation` / `AttachWorkbench` / `DetachWorkbench`。
2. 七个真实转移体各自调 `scope.Ledger.Register(...)`：

| 转移 | 声明的事实 |
|---|---|
| `ExecutionAbort`（`Execution.cs`） | `QueueCancelled` |
| `QueueExecute`（`Execution.cs`） | `QueueResultProduced` |
| `WorkbenchOperation`（`Execution.cs`） | `WorkbenchOperationApplied` |
| `QueueEnqueue`（`ExecutionWorkbenchQueueTransitions.cs`） | `QueueEnqueued` |
| `QueueResultConsume`（同上） | `QueueResultConsumed` |
| `AttachWorkbench`（`World.cs`） | `WorkbenchAttached` |
| `DetachWorkbench`（`World.cs`） | `WorkbenchDetached` |

3. `QueueCancelledFact` 的产出责任归到 **Abort 转移体**，而不是 `ExecutionTerminalCleanup`：
   - `ExecutionTerminalCleanup` 恢复为"只有真的取消过才产事实"——因为 `ExecutionDeliver` 也走同一函数，无条件产出会把交付提交的事实构成从 3 条变成 4 条，破坏既有断言 `DeliverPublishesThreeFactsInOneCommit`。
   - `Execution.Abort` 在清理后补一条空列表的 `QueueCancelledFact`（若清理未产出）。这样 Abort 的事实契约恒成立，而"取消过 / 没取消过"在账本上仍可区分。

**测试**：`EveryFactProducingTransitionDeclaresItsIntent`（声明的每个事实种类必须在 Core 中真实存在）、`AbortAlwaysPublishesQueueCancelledFact`。

---

## H-14 — `FactDraft.Kind` 与 `ICommitFact.Kind` 是两套字符串

**改前**：`new FactDraft(nameof(ExecutionBoundFact), bound)` → `"ExecutionBoundFact"`，而 `ExecutionBoundFact.Kind` → `"ExecutionBound"`。按 `Kind` 分组统计草稿与事实时两边对不上。

**改后**：`FactDraft` 增加以 `ICommitFact` 为参数的构造，强制 `Kind == Fact.Kind`；四处调用点改用 `new FactDraft(fact)`。

**测试**：`FactDraftKindMatchesCommitFactKind`、`LockRegistersFactDraftWithTheFactKind`。

---

## 验收

```
dotnet build JarSystem.V3.slnx    → 0 警告 0 错误
dotnet JarSystem.V3.Tests.dll      → Total: 574, Failed: 0
```

基线 554 + 批次 A 6 + 批次 B 7 + 批次 C 7 = 574，全绿。
