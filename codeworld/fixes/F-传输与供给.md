# 批次 F — 传输与供给（W7 / W4）

**状态**：完成。测试 583 → 591 全绿。

**新增测试**：
- `tests/JarSystem.V3.Tests/SupplyHostContractTests.cs`（4 条，H-15 / H-16）
- `tests/JarSystem.V3.Tests/ModelSolverOccupancyTests.cs`（4 条，H-18）

---

## H-15 — `ResourceSupplyEngine.CreateIdentity` 跨世界重建后产生相同 `Guid`

**改前**（`Web/ResourceSupplyEngine.cs`）：

```csharp
var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{producerId}:{sequence}"));
```

身份是 `(producerId, sequence)` 的纯函数。`V3SessionDispatcher.RecreateWorld` 会新建一个 `ResourceSupplyEngine`，`producer.Sequence` 从 0 重新开始——重建前后的前 N 个供给产物拿到**完全相同**的 Guid。

**改后**：引擎实例持有一个随机数参与哈希。

```csharp
private readonly Guid _engineNonce = Guid.NewGuid();
…
private static Guid CreateIdentity(string producerId, long sequence, Guid engineNonce)
{
    var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{engineNonce}:{producerId}:{sequence}"));
    return new Guid(bytes.AsSpan(0, 16));
}
```

**取舍**：没有改成 `Guid.NewGuid()`。同一引擎内 `(producerId, sequence) → Guid` 仍确定可复现，重建之间不再碰撞。这是"可复现"与"跨重建唯一"两个诉求里唯一能同时满足的落点。

**测试**：`SupplyJarIdentitiesDoNotRepeatAcrossWorldRecreation`（重建前后 Guid 集合无交集）、`SupplyJarIdentitiesStayUniqueWithinASingleEngine`（引擎内仍唯一）。

**先失败验证**：临时把 `CreateIdentity` 改回不含 nonce 的版本后运行，`SupplyJarIdentitiesDoNotRepeatAcrossWorldRecreation` 失败，冲突集合为 3 个完全相同的 Guid。

---

## H-16 — `V3SessionDispatcher` 公开无参构造硬编码 demo 配置

**改前**：`public V3SessionDispatcher()` 调 `CreateDemoOptions()`；接受自定义 options 的构造是 `internal`。外部程序集只能拿到演示世界。

**改后**：把 `(V3WorldOptions, Func<V3WorldOptions, V3WorldSession>)` 构造改为 `public`，并在无参构造上写明演示配置是本项目自带的样例、不是默认配置。

**不改无参构造**：它是 `run.bat` / 演示宿主的现成入口，删掉会破坏既有调用方。隐患的实质是"外部程序集无法注入"，公开第二个构造即可消除。

**测试**：`DispatcherExposesAPublicConstructorThatAcceptsCustomWorldOptions`（反射断言该构造是 public——**先失败验证**：改回 `internal` 后 `GetConstructor(BindingFlags.Public | BindingFlags.Instance, …)` 返回 null）、`DispatcherRunsOnTheInjectedWorldConfigurationInsteadOfTheDemoConfiguration`（注入自定义 `ShapeCatalog` 后快照里是"六边形/星形"，没有演示配置的"圆"）。

---

## H-18 — 数量求解器剪枝不计入工作台区已占位的 Jar

### 口径分叉

最终判定（`ModelFeasibilityPathEvaluator.Matches`）：

```csharp
var incoming = path.Jars.Count(jar =>
    jar.SourceZone < zoneIndex &&
    (!jar.IsHelper || jar.OperationZone!.Value >= zoneIndex));
if (zone.Jars.Count + incoming > zone.JarCapacity) return false;
```

`zone.Jars.Count` 是**区内现有全部 Jar，含被其它执行锁定的**。

剪枝（`ModelFeasibilityQuantitySolver`）只数本订单自己规划的 Jar：

```csharp
// CanAddHelper
var occupancy = current.Count(jar =>
    !jar.IsHelper && jar.SourceZone <= bench.Zone ||
    jar.IsHelper && jar.SourceZone <= bench.Zone &&
    jar.OperationZone!.Value >= bench.Zone);
if (occupancy + 1 > bench.JarCapacity) return false;

// PartialCapacityAllows
if (benchOccupancy[index] > rules.Workbenches[index].JarCapacity) return false;
```

两处都不含"区内已有但本订单不用"的 Jar。结果是剪枝偏乐观，不可行分支被保留到完整候选才被兜底丢弃。**结论不会错**（兜底在），但搜索做了无用功。

### 改后：与 `Matches` 同口径

引入两个量：

```csharp
// 规划开始时区内的物理占用：槽内全部 Jar，含被其它执行锁定的。
var benchExisting = rules.Workbenches
    .Select(bench => ZoneAt(world, bench.Zone).Jars.Count)
    .ToArray();
// 规划新增的占位：只数"来自上游"的 Jar。
var benchIncoming = new int[benchCount];
```

判定式统一为 `benchExisting[i] + benchIncoming[i] (+ added) > JarCapacity`：

- `ApplyDemandEffects`：`option.SourceZone <= bench.Zone` → `<`。来源等于本区的 Jar 已在 `benchExisting` 里，不能再算一次。
- `PartialCapacityAllows`：`benchExisting[index] + benchIncoming[index]`。
- `CanAddHelper`：抽出 `IncomingAt(zone)` 局部函数（与 `Matches` 的 `incoming` 同式），并按来源区分是否新增占位：
  ```csharp
  var added = helper.SourceZone < bench.Zone ? 1 : 0;
  if (benchExisting[index] + IncomingAt(bench.Zone) + added > bench.JarCapacity) return false;
  ```
  来源等于本区的辅助 Jar 已在槽内，不新增占位；来源在上游的才 `+1`。
- `SearchHelpers` 的 `maxHelpers` 上界：原先用 `JarCapacity - demandOccupancy`，会把本区来源的辅助 Jar 也算作占槽而**低估**上限。改为 `incomingRoom + localSupply`，其中 `localSupply` 是本区可用且液性匹配的 Jar 数——这仍是不漏解的上界。

`StateKey` 中的 `benchOccupancy` 同步改名为 `benchIncoming`；`benchExisting` 是常量，不进键。

### 为什么不会改变选中的路径

新剪枝条件与 `Matches` 的容量条件**逐字同式**，且剪枝作用在前缀上（`incoming` 只增不减）。因此"被新条件剪掉的分支"必然也过不了 `Matches`，最优路径不变。既有差分测试（`FactorizedMatcherMatchesCompleteOracleAcrossDeterministicInventoryVariants` 等 3 组共 136 个场景）全部继续通过，验证了这一点。

### 测试

`ModelSolverOccupancyTests.cs`：

| 测试 | 性质 |
|---|---|
| `CapacityPruningCountsJarsLockedByOtherExecutionsInTheWorkbenchZone` | **先失败**。主工作台 2 槽，1 槽被其它执行锁定；订单需 2 只资源区 Jar。改前 `CapacityPruned = 0 / CompleteCandidates = 2` |
| `CapacityPruningCountsUnusedJarsAlreadySittingInTheWorkbenchZone` | **先失败**。同上，但占用来自本订单用不到的 Jar——锁定与否不影响占槽 |
| `HelperSourcedFromTheWorkbenchZoneDoesNotConsumeAnExtraSlot` | 防回归。若本区来源的辅助 Jar 被重复计一次占位，订单会从"有解"变成"无解" |
| `LockedJarsDoNotMakeTheSolverOverPruneAFeasibleOrder` | 防回归。3 槽 1 锁定 + 2 上游进入 = 3，可行；结果必须与完整枚举 Oracle 一致 |

---

## 验收

```
dotnet build JarSystem.V3.slnx    → 0 警告 0 错误
dotnet JarSystem.V3.Tests.dll      → Total: 591, Failed: 0
```

基线 554 + A 6 + B 7 + C 7 + D 5 + E 4 + F 8 = 591，全绿。
