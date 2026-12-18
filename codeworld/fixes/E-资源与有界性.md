# 批次 E — 资源与有界性

**状态**：完成。测试 579 → 583 全绿。

**新增测试**：`tests/JarSystem.V3.Tests/ResourceIntegrityTests.cs`（4 条）。

---

## H-11 — 四处集合无界增长

隐患登记列出四处：`WorldScheduler._trace`、`Execution._eventStream.Events`、`WorldScheduler._executions`、`V3SessionIdentityRegistry._executions` / `_executionHandles`。

**逐处判断**（不是四处都该机械加上限）：

### 1. `WorldScheduler._trace` — **已修**

`Tick()` 中每 tick 每 execution 无条件 `_trace.Add(new SchedulerStep(...))`，无裁剪。增长速率与 `tick 数 × execution 数` 成正比，**与执行是否推进无关**——这是唯一真正失控的一处。

**改后**（`Solving/WorldScheduler.cs`）：新增 `MaxTraceSteps = 4096` 常量，追加后裁剪最旧的记录：

```csharp
private const int MaxTraceSteps = 4096;
…
if (_trace.Count > MaxTraceSteps)
{
    _trace.RemoveRange(0, _trace.Count - MaxTraceSteps);
}
```

裁剪是确定性的，不影响既有测试 `SameStartOrderProducesSameTrace`（两次运行比较裁剪后的同一序列）。`Trace` 仍返回 `_trace.AsReadOnly()`，既有测试 `WorldMutationBoundaryTests` 断言的只读性不变。

**测试**：`SchedulerTraceStaysBoundedAcrossManyTicks`（6000 tick 后 ≤ 4096）、`SchedulerTraceKeepsTheMostRecentSteps`（裁剪保留最新）。

### 2. `Execution._eventStream.Events` — **不修，理由如下**

它是**权威执行历史**，不是诊断缓存：

- `Sequence = _events.Count + 1`（`ExecutionEventStream.Publish`）——裁剪会让 `Sequence` 回退或需要额外偏移。
- `Execution.RequireCommittedId` 读它做提交后断言。
- 投影层（`V3ExecutionEventProjector`）与宿主 `GetExecutionEvents` 读它。
- 既有测试用 `execution.Events[^1]`、`Assert.Single(execution.Events, …)`。

它的增长有界于**单次执行的生命周期**——执行必终止（`Delivered` / `Aborted` / `Failed` / `Faulted`）。这不是"无界增长"，是业务数据。

### 3 / 4. `WorldScheduler._executions`、`V3SessionIdentityRegistry._executions` / `_executionHandles` — **不修，理由如下**

增长与**订单数**成正比，不是"tick × 执行"的失控增长。

`WorldScheduler.RemoveExecution` 存在但 Runtime 从不调用——但这**不是缺陷**：宿主需要通过 `CaptureSnapshot().Executions` 看到终态执行（既有测试 `WebProjectionTests` 断言 `Assert.Contains(observation.world.Executions, item => item.Handle == observation.handle)`）。自动移除终态执行会破坏宿主对已完成订单的可观测性。

`V3SessionIdentityRegistry` 同理：`_executionHandles` 是 `GetExecutionHandle` 的反向索引，移除会让已注册句柄查不到。

**结论**：H-11 的实质是 `_trace` 的无条件追加。三处"不修"是判断，不是遗漏——机械给所有集合加上限会破坏权威历史与宿主可观测性。

---

## H-12 — 已卸载工作台的 jar 对世界级唯一性检查不可见

**改前**（`Domain/World.cs`）：

```csharp
private bool AnyZoneContains(Jar jar) =>
    Resource.Jars.Contains(jar) || Main.Jars.Contains(jar) ||
    Secondary.Jars.Contains(jar) || Order.Jars.Contains(jar);
```

`Zone.CheckDetach` 的策略 B 允许卸载时保留实例自带的 jar（`World.cs:494` 注释："卸载保留实例自己的 Jar/存量液体"）。这些 jar 只在已卸载的 `Workbench.Jars` 里，**不在任何 `Zone.Jars` 里**。因此 `AddJar` 的三重唯一性检查全部通过——同一只 jar 对象可以同时属于一个已卸载工作台与一个区。

**改后**：新增两个检查，纳入 `_topology.KnownWorkbenches`（覆盖已卸载实例）：

```csharp
private bool AnyDetachedWorkbenchContains(Jar jar) { … }
private bool AnyDetachedWorkbenchHoldsJarId(Jar jar) { … }
```

`AddJar` 的两处拒绝条件扩展：

```csharp
if (AnyZoneContains(jar) || AnyDetachedWorkbenchContains(jar))
    return … "jar 已经属于某个区或已卸载的工作台。";

if (AnyZoneHoldsJarId(jar) || AnyDetachedWorkbenchHoldsJarId(jar))
    return … "jar 身份 {jar.Id} 已被世界中另一只 jar 使用。", SlotRejectionCode.DuplicateIdentity;
```

**测试**：`DetachedWorkbenchJarCannotBeAddedToAZone`（卸载后加入区被拒）、`DetachedWorkbenchJarIdCannotBeReusedByAnotherJar`（冒用同一 `JarId` 被 `DuplicateIdentity` 拒绝）。

---

## 验收

```
dotnet build JarSystem.V3.slnx    → 0 警告 0 错误
dotnet JarSystem.V3.Tests.dll      → Total: 583, Failed: 0
```

基线 554 + A 6 + B 7 + C 7 + D 5 + E 4 = 583，全绿。
