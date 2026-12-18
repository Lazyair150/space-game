# 批次 A — 读数与契约泄漏

**状态**：完成。测试 554 → 560 全绿。

**新增测试**：`tests/JarSystem.V3.Tests/ReadoutContractTests.cs`（6 条，先于实现写入，逐条确认能复现）。

---

## H-05 — 提交快照的工作台预留/可用量硬编码为 0

**改前**（`Runtime/V3SnapshotProjector.cs` `CaptureCommitWorkbench`）：

```csharp
workbench.StoredLiquidCount, 0, workbench.StoredLiquidCount,
```

**改后**：

```csharp
workbench.StoredLiquidCount, zone.ReservedLiquidCount, zone.AvailableLiquidCount,
```

**为什么这样改**：`WorkbenchResourceSnapshot` 本身不带预留字段，而 `ZoneResourceSnapshot` 带区级 `ReservedLiquidCount` / `AvailableLiquidCount`。区级值与 `CaptureWorkbench` 走的 live `Workbench.ReservedLiquidCount` 同源（`Zone.ReservedLiquidCount => Workbench?.ReservedLiquidCount ?? ...`，`Zone.cs:245`）。两条路径因此同口径。

**复现证据**：工作台自带 3 份液、启动一个 Fill 订单后，实时快照 `reserved=1 avail=2`，提交快照 `reserved=0 avail=3`。

**测试**：`CommitSnapshotWorkbenchReservationMatchesLiveSnapshot`。

---

## H-06 — `BeforeType`/`AfterType` 来自 `JarType.ToString()`

**改前**（`Runtime/V3ExecutionEventProjector.cs`）：

```csharp
produced.Before?.ToString(),
produced.After?.ToString(),
```

**改后**：新增私有方法 `DescribeType`，经 `_mapper.ToApi(JarType)` 取 ShapeCatalog 名称后显式拼装：

```csharp
private string? DescribeType(V3Domain.JarType? type)
{
    if (type is not { } value) return null;
    var api = _mapper.ToApi(value);
    return $"{api.Shape}/{api.Liquid}";
}
```

**为什么这样改**：契约字段 `BeforeType`/`AfterType` 被 `ApiPublicSurfaceTests` 锁为 `String`，不能改类型；泄漏点在于值的来源。`JarType.ToString()` 是 `"{TypeId}/{Liquid}"`，其中 `TypeId` 是内部编号——形状名一旦不是数字，两种格式必然不同。

**复现证据**：改前投影值为 `"1/Yin"`（内部编号 1），改后为 `"圆/Yin"`。

**测试**：`QueueResultTypeFieldsAreExplicitlyMappedNotToString`。

---

## H-17 — `Enum.Parse` 跨枚举映射

**改前**（`Runtime/V3SnapshotProjector.cs` `CaptureExecution`）：

```csharp
Enum.Parse<V3ExecutionState>(execution.State.ToString()),
```

**改后**：新增 `ToApiState` 显式 switch，10 个成员逐一对应，兜底分支抛 `ArgumentOutOfRangeException`。

**为什么这样改**：`Enum.Parse` 按成员名字符串匹配。Core 新增成员而契约未同步时抛 `ArgumentException`（快照失败）；同名但语义不同的成员会静默错配。显式 switch 让两侧分叉变成编译期错误——`CS8524`（switch 不穷尽）在本项目的 `TreatWarningsAsErrors` 下直接阻断构建。

**测试**：`ExecutionStateProjectionCoversEveryCoreState`（两侧枚举成员集合相等）。

---

## H-03 — `WorldInvariants` 的终态判定缺 `Faulted`

**改前**：`var terminal = execution.State is Delivered or Aborted or Failed;`——`Faulted` 落入"非终态仍在运行"路径。

**改后**（`Solving/WorldInvariants.cs`）：在执行循环开头显式分流：

```csharp
// Faulted 是终态（与 Execution.IsTerminal / WorldScheduler.IsTerminal 一致），
// 但它不经过终态清理：世界已故障，不能再写世界，
// 因此它持有的锁与预留是设计意图的冻结残留，不作为不变量破坏报告。
if (execution.State == ExecutionState.Faulted) continue;
```

队列项检查同步加 `Faulted` 短路。

**为什么这样改**：`Faulted` 在其余三处定义里都是终态，但它**不经过** `Finish`/`ExecutionTerminalCleanup`（`FailAfterFault` 注释明确"世界已故障，不能再写世界"）。所以它既不能按"非终态"校验，也不能按"终态必须清理干净"校验——它是第三类：故障冻结。缺的不是把它加进 `terminal`，而是一条独立分支。

**测试**：`FaultedExecutionIsTreatedAsTerminalByInvariants`（故障执行既不报"终态执行"也不报"仍残留"）。

---

## H-04 — `OrderStatusMapper` 把 `Faulted` 映射为 `Active`

**改前**（`Solving/OrderStatus.cs`）：`_ => OrderStatus.Active` 兜底。

**改后**：
- `OrderStatus` 新增 `Faulted` 成员，注释写明"提交已冻结，等待恢复；既不是还在执行，也不是业务失败"。
- `Text` 增加 `OrderStatus.Faulted => "故障：提交已冻结，等待恢复"`。
- `Map` 的 switch 补 `ExecutionState.Faulted => OrderStatus.Faulted`，**删除兜底分支**，改为 `_ => throw new ArgumentOutOfRangeException`。

**为什么这样改**：兜底分支会掩盖新枚举成员的加入——这正是 `Faulted` 被显示成"执行中"的原因。删除兜底后，新增 `ExecutionState` 成员会触发 `CS8524` 构建失败，强制同步。

**测试**：`FaultedExecutionMapsToADedicatedOrderStatus`、`OrderStatusMapperHasNoSilentFallback`。

---

## H-24 — `World.Touch` 注释与代码分叉

**事实**：`Touch`（`Domain/World.cs:1158`）在 `src/` 中零调用点，唯一引用是 `tests/WorldCommitObservationTests.cs:217`。

**处理**：**保留方法，修正注释**。

- `Version` 属性的注释改为描述真实机制：`MarkLockedZones(scope) → scope.MarkChanged → Publish → zone.NotifyChanged → _versions.Bump`。
- `Touch` 的注释改为说明它的真实角色：绕过 scope 直接递增区版本，生产路径不使用，只用于核对"观察期内不允许写世界"这条守卫。

**为什么不删**：唯一引用是既有测试 `ObserverCannotUseInternalVersionOrExecutionIdMutators`，它断言观察期内 `Touch` 与 `CommitExecutionId` 都抛 `InvalidOperationException`。删掉方法会破坏这条既有断言——按项目纪律不得删测试或降断言。隐患的本质是"注释描述了一个不存在的机制"，修注释即消除分叉。

---

## H-22 — `Execution.cs` 两处方法声明与 `}` 同行

`Solving/Execution.cs` 原 `:712`、`:758` 两处 `}    private bool ...(` 改为独立成行。仅格式，无行为变更。

---

## 验收

```
dotnet build JarSystem.V3.slnx    → 0 警告 0 错误
dotnet JarSystem.V3.Tests.dll      → Total: 560, Failed: 0
```

基线 554 全部保持绿，新增 6 条全绿。
