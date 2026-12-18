# 批次 D — 过程世界语义缺口

**状态**：完成。测试 574 → 579 全绿。

**新增测试**：`tests/JarSystem.V3.Tests/ProcessSemanticsTests.cs`（5 条）。

---

## H-02 — 队列拒绝路径不出队，残留条目永久占据队首（A 级）

**改前**：`TryExecuteHead` 的五条拒绝路径都只写 `_results` + `AddFact` + `Bump()` 后 `return`，唯一出队点是成功路径（`_entries.RemoveAt(0)`）。`TryTakeResult` 只删 `_results`，不动 `_entries`。

链路：拒绝 → 执行 `TryTakeResult` 成功取走 rejected → `result.Executed == false` → `Skipped` → 清空 `_pendingOperation` → `SkipAction` 推进游标。条目成为**无人认领的残留**，而 `TryExecuteHead` 只看 `_entries[0]` → 该队列对**所有**执行永久阻塞，每 tick 还新增一条 `QueueResultProducedFact`。唯一出口是某执行进终态触发 `CancelExecutionDetailed`。

**设计意图与代码的缺口**：注释说"失败时队首保留，由执行实例决定取消范围"——但执行实例在拒绝后**跳过了动作、推进了游标、清空了 pending**，等于放弃了"决定取消范围"的机会。

**关键判断**：既有测试 `FailedHeadReportsAndStaysUntilCanceled` 明确断言"队首被拒绝时保留，直到 `CancelExecution`"。**队首保留是设计意图，不能改。** 缺口在于"执行取走结果"这个动作没有被当作决定。

**改后**（`Domain/WorkbenchOperationQueue.cs` `TryTakeResult`）：

```csharp
if (_results.TryGetValue((executionId, jar), out result))
{
    _results.Remove((executionId, jar));
    if (result is { Executed: false })
    {
        _entries.RemoveAll(entry =>
            entry.ExecutionId == executionId && ReferenceEquals(entry.Jar, jar));
    }
    Bump();
    return true;
}
```

取走**未被执行**的结果时同步移除对应队列项。队首保留的语义到此为止——执行取走结果就是它对取消范围的决定。已执行的结果不动（成功路径早已出队）。

**测试**：`RejectedHeadIsDroppedWhenItsResultIsTaken`、`DroppingRejectedHeadUnblocksTheNextExecution`（残留消失后下一执行可正常执行）、`AppliedResultDoesNotRemoveOtherEntriesOfSameExecution`（取走已执行结果不误删同执行的后续项）。

---

## H-01 — 闸门预留决策对同一未修改状态重复求值（B 级）

**改前**（`Solving/ExecutionGateTransferCommitter.cs`）：

```csharp
for (var index = 0; index < liquid.Count; index++)
{
    var check = liquid.Source.CheckTransferReservedLiquidTo(...);
    reservedDecisions.Add(check.ConsumesReservation);
}
sourceReservedConsumed = reservedDecisions.Count(value => value);
```

`CheckTransferReservedLiquidTo` 的判定是 `consumesReservation = ownedReservation > 0`（`Zone.cs`）——**只判正负，不判数量**。对同一未修改状态循环 `n` 次得 `n` 个相同 `true`。

当 `0 < k < n`（自有预留 k、请求搬 n、公共可用量补足差额）时：`sourceReservedConsumed = n` 而真实可消费只有 `k`；Apply 阶段后 `k` 次真实扣减、其余 no-op（**数值正确**），但 `ExecutionGateActionProcessor` 的后置条件 `source.ReservedLiquidCountFor(...) == sourceReservationBefore - commit.SourceReservedConsumed` 即 `0 == k - n` 恒为 false → `reservationsFollowed = false` → `stepStatus = "ObservedMismatch"`。

**改后**：Check 阶段按真实预留量逐份判定。

```csharp
var ownedReservation = liquid.Source.ReservedLiquidCountFor(liquid.ExecutionId, liquid.Type);
for (var index = 0; index < liquid.Count; index++)
{
    var check = liquid.Source.CheckTransferReservedLiquidTo(...);
    // …拒绝处理不变…
    // 前 ownedReservation 份消费本执行的自有预留，其余走公共可用量。
    reservedDecisions.Add(index < ownedReservation);
}
```

`CheckTransferReservedLiquidTo` 仍然逐份复核"这一份能不能搬"（保留 `stepChecks` 的逐项可观测性），只有 `ConsumesReservation` 的决定改为按序号判定。

**测试**：`GateReportsOnlyTheReservationItActuallyConsumed`（真实执行路径，`StepStatus` 不得为 `ObservedMismatch`）、`GateReservationsFollowPostconditionHoldsWhenOwnReservationIsPartial`（物理层逐份消费语义）。

---

## H-20 — 交付后置条件失败后 `_state = Failed`，但交付事实已提交（B 级）

**改前**（`Solving/Execution.cs`）：

```csharp
if (!deliveryPostconditionsSatisfied)
{
    _state = ExecutionState.Failed;
    Emit(new ExecutionEvent(ExecutionEventKind.Failed,
        "交付事实已提交，但交付后的锁定/预留清理后置条件未通过。", …));
    return _state;
}
```

此时交付事实 `ExecutionDeliveredFact` / `AttemptSucceededFact` / `OrderFulfilledFact` 已提交、`_delivered` 已设、jar 已离开订单区、`UnregisterExecutionDependency` 已调用。但 `_state = Failed` → `OrderStatusMapper` 映射为 `OrderStatus.Failed`（"失败：执行未完成"）。**订单在物理上已交付、账本上已 `OrderFulfilled`，状态却显示失败。**

**改后**：交付已成立 → 终态保持 `Delivered`；清理残留作为可观测异常单独记录。

```csharp
if (!deliveryPostconditionsSatisfied)
{
    // 交付事实已提交，订单在物理上已交付、账本上已满足。此时把终态改成 Failed
    // 会让订单状态与提交账本互相矛盾。交付已成立 → 终态是 Delivered；
    // 清理残留作为可观测的异常单独记录。
    Emit(new ExecutionEvent(
        ExecutionEventKind.Failed,
        "交付已完成并提交，但交付后的锁定/预留清理后置条件未通过。",
        …, StepStatus: "DeliveryCleanupMismatch", …));
}
return _state;
```

`StepStatus` 用新的 `"DeliveryCleanupMismatch"`，与普通 `"Failed"` 区分——宿主能看出"交付成立但清理异常"，而不是"交付失败"。

**验证**：`src/` 与 `tests/` 中无任何测试依赖改前的 `Failed` 终态（`grep "交付事实已提交"` 只命中实现本身）。

---

## H-21 — `StepOperation` 的 `stepChecks` 在 Consume 分支构造但未使用（C 级）

**改前**（`Solving/Execution.cs`）：

```csharp
var stepChecks = new List<ExecutionStepCheck>(_stageChecks);
…
return _pendingOperation is null
    ? EnqueueWorkbenchOperation(operation, zone, queue, stepChecks)
    : ConsumeWorkbenchOperationResult();   // ← stepChecks 被丢弃
```

Consume 分支每次构造一个副本并丢弃；同时它直接把 `_stageChecks` 传给处理器，**不含** Enqueue 路径之前追加的 `WorkbenchAvailable` 前置检查。两条分支的 `StepChecks` 口径不同。

**改后**：`ConsumeWorkbenchOperationResult` 接受 `IReadOnlyList<ExecutionStepCheck> stepChecks` 参数并传给处理器，两条分支共用同一份检查集合。

---

## H-25 — `ExecutionStampOp` 无 Check 对

**已在批次 C 与 H-09 一并修正**：`ExecutionStampOp` 现在在 Apply 时复核 `jar.ExecutionId is null`，非空则抛——与同一展开内 `LiquidReserveOp` 的 Apply 时复核对齐。详见 `C-提交完整性.md`。

---

## 验收

```
dotnet build JarSystem.V3.slnx    → 0 警告 0 错误
dotnet JarSystem.V3.Tests.dll      → Total: 579, Failed: 0
```

基线 554 + A 6 + B 7 + C 7 + D 5 = 579，全绿。
