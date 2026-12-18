# 批次 B — 物理层 Check 族一致性

**状态**：完成。测试 560 → 567 全绿。

**新增测试**：`tests/JarSystem.V3.Tests/ZoneCheckContractTests.cs`（7 条）。

---

## H-07 — `Zone.RemoveJar` 用拒绝文案决定控制流

**改前**（`Domain/Zone.cs`）：

```csharp
if (check.Reason is { } reason && reason.Contains("占用", StringComparison.Ordinal))
    throw new InvalidOperationException(reason);
return false;
```

控制流由**拒绝原因的文案**决定——改词、换语言、加前缀都会改变行为。

**改后**：新增 `ZoneRejectKind` 枚举，`ZoneCheck` 增加 `Kind` 字段：

```csharp
internal enum ZoneRejectKind
{
    None,
    JarOccupiedByOtherExecution,
    Other,
}

internal readonly record struct ZoneCheck(bool Accepted, string? Reason, ZoneRejectKind Kind = ZoneRejectKind.None)
```

`RemoveJar` 改为按 `check.Kind == ZoneRejectKind.JarOccupiedByOtherExecution` 判断。

**兼容性**：`ZoneCheck.Reject(string)` 保留（默认 `Kind = Other`），22 个既有调用点无需改动。行为不变——既有测试 `OccupiedJarCanOnlyBeRemovedByItsExecution` 与 `RejectsJarOwnedByAnotherExecution` 保持绿。

**测试**：`RejectionKindIsStructuralNotTextual`、`OccupiedJarStillThrowsFromRemoveJarRegardlessOfReasonText`、`NonOccupiedRejectionStillReturnsFalse`。

---

## H-23 — `CheckTransferJarTo` 抛异常而 `CheckRemoveJar` 返回拒绝

**改前**（`Domain/Zone.cs:527`）：

```csharp
if (jar.ExecutionId is not null && jar.ExecutionId != executionId)
    throw new InvalidOperationException($"jar {jar.ExecutionId} 正被占用，只有属主事务可以移动它。");
```

同一个语义条件（"jar 不属于本次执行"）在两个 Check 方法里有两套处理。

**改后**：三层分工明确——

| 层 | 约定 |
|---|---|
| `Check*`（纯只读复核） | 一律返回结构化 `ZoneCheck`，不抛异常 |
| 组合入口 `RemoveJar` / `TryTransferJarTo` | 按 `Kind` 决定：占用 → 抛异常；其它 → 返回 false |
| `World.TryTransferJar` | 已前置拦截 `jar.ExecutionId is not null` → `InvalidState` 拒绝 |

`CheckTransferJarTo` 现在返回 `ZoneCheck.Reject(reason, ZoneRejectKind.JarOccupiedByOtherExecution)`。

**为什么组合入口仍抛异常**：`Zone.TransferJar`（`Zone.cs:558`）与 `World.TryTransferJar`（`World.cs:332`）两个调用方原本就分别处理——闸门提交器把异常路径当不可达，World 走 `CheckTransferJarTo`。保留组合入口的异常语义使既有测试 `RejectsJarOwnedByAnotherExecution`（断言 `TryTransferJarTo` 抛异常）无需改动；被统一的是 **Check 族本身**。

**测试**：`TransferCheckRejectsOccupiedJarInsteadOfThrowing`、`RemoveAndTransferChecksAgreeOnOccupiedJarKind`。

---

## H-13 — 双参预留重载对普通区解析为 `LiquidMark.Empty`

**改前**（`Domain/Zone.cs`）：

```csharp
internal void ConsumeReservedLiquid(int executionId, int count) =>
    ConsumeReservedLiquid(executionId, Workbench?.StoredLiquidType ?? LiquidMark.Empty, count);

internal void AddReservedLiquid(int executionId, int count) =>
    AddReservedLiquid(executionId, Workbench?.StoredLiquidType ?? LiquidMark.Empty, count);
```

对普通区（`Workbench is null`）解析为 `LiquidMark.Empty`：
- `ConsumeReservedLiquid`：`remaining <= 0` → `_liquidReservations.Remove((id, Empty))`，键不存在 → **静默 no-op**，真实预留不被扣减。
- `AddReservedLiquid`：`_liquidReservations[(id, Empty)] += count` → **插入一条永不匹配任何真实液种的预留**。`LiquidReservationSnapshot()` 按 executionId 聚合会把它算进总量，压低 `AvailableLiquidCount`。

`LiquidMark.Empty` 在 `Zone` 其它位置被明确当作非法值（`TryReserveLiquid` 拒绝、`World.AddLiquid` 拒绝）。

**改后**：新增 `RequireSingleLiquidType()`，普通区调用双参重载时抛 `InvalidOperationException`：

```csharp
private LiquidMark RequireSingleLiquidType() =>
    Workbench?.StoredLiquidType ??
    throw new InvalidOperationException(
        $"区 {Name} 不是工作台区，没有单一液种；预留操作必须显式指定液性。");
```

**为什么抛异常而不是静默**：双参重载的语义是"按本区当前液种"，普通区没有单一液种——调用前提不成立。此前它静默破坏账本（`C` 级，当前不可达），现在前提不成立时立即可见。

**兼容性**：唯一 `src` 调用点 `Zone.cs:410`（`ApplyCheckedWorkbenchOperation`）此时区必有工作台，不受影响。

**测试**：`TwoArgumentReservationOverloadsRejectPlainZone`（断言账本不被污染、无 Empty 预留）、`TwoArgumentReservationOverloadsStillWorkOnWorkbenchZone`。

---

## 验收

```
dotnet build JarSystem.V3.slnx    → 0 警告 0 错误
dotnet JarSystem.V3.Tests.dll      → Total: 567, Failed: 0
```

基线 554 + 批次 A 6 + 批次 B 7 = 567，全绿。
