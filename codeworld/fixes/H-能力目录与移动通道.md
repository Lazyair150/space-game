# 批次 H — 世界能力目录与区域间移动通道（ADR-0016 H1 / H2）

**状态**：H1/H2/H3/H4 已完成（H3 见 `H3-放闸改走通道.md`，H4 见 `H4-宿主命令改走通道.md`）。H5（文档与投影）**已完成**，见 `H5-文档与投影跟进.md`。

**测试**：606 → 624 全绿（新增 18 条）。Debug / Release 构建均 0 警告 0 错误。

**新增测试**：`tests/JarSystem.V3.Tests/MovementChannelContractTests.cs`（18 条）。

---

## H1 — 世界能力目录与意图补齐

**改前**：`TransitionKind` 有 19 种、`BusinessIntentKind` 只有 10 种，9 种转移不登记业务意图，因此不受 `WorldTransitionFactContract` 覆盖（缺口 A）；"世界能做什么、谁在做、谁在安排"没有任何声明式事实来源。

**改后**：

- `Domain/WorldCapabilityCatalog.cs`：每条 `TransitionKind` 一条 `WorldCapability`（`CapabilityId` / `Owner` / `Precondition` / `Atomicity` / `Granularity` / `Channel` / `ArrangedBy` / `IntentKind` / `ExpectedFactKinds`）。目录未覆盖某转移时 `For` 抛异常——目录不完整按程序错误处理，不静默放行。
- `BusinessIntentKind` 由 10 扩到 22：补齐 9 种此前不登记意图的转移 + 3 种通道转移。
- `PrimitiveOpKind` 补 `WorkbenchOperation`（缺口 B）。
- 转移体按目录登记意图：`World` 的公开命令、调度器泵队首、放闸提交器、通道三命令都改为 `WorldCapabilityCatalog.For(kind).ToIntent(...)`。

**测试**：`CatalogCoversEveryTransitionKindAndEveryIntentKind`（目录与 `TransitionKind` 等长、每条都能产出意图、意图种类与 `BusinessIntentKind` 一一对应，既不允许转移没有意图，也不允许意图无人使用）、`CatalogDeclaresWhoDoesAndWhoArrangesEachCapability`（移动相关能力位必须声明占用区边界通道）。

---

## H2 — 区域间移动通道

### 通道集合：12 条有向边界，不是 4 条

ADR-0016 A2 写的是四条订单路线边界（`R→M` / `M→S` / `M→O` / `S→O`）。但 D4 已决策"宿主跨区命令全部走通道，世界只有一条移动路径，不留后门"——只建四条边界等于给宿主命令留后门。因此 `MovementBoundary` 覆盖全部 12 条有向边界，通道与世界四区一一对应，边界身份由区身份决定（`World.TryResolveMovementBoundary`）。

**这一条是对 ADR 的补充，需回写 ADR A2。**

### 登记 / 处理 / 取回 / 取消

| 动作 | 入口 | 提交 | 事实 |
|---|---|---|---|
| 登记 | `World.RegisterMovement` | `MovementRegistered` | `MovementRegistered`（含通道位次） |
| 处理队首 | `World.ProcessMovementChannelHead` → `MovementChannelProcessor` | `MovementProcessed` | `MovementProcessed`（Requested / Moved / Partial / StopReason） |
| 取回结果 | `World.TryTakeMovementResult` | `MovementResultConsume` | `MovementResultConsumed` |
| 取消 | `World.CancelMovementRegistrations` | 调用方的转移（终态清理） | 无新增事实 |

处理在同一个转移内完成区状态变更、通道消耗、结果入缓存与事实登记。

### 处理器的语义（逐条对应 ADR 决策）

- **稳定顺序（D2 / 契约 3）**：类型编号 → 液性 → **处理开始时的源区槽位序快照** → Jar 身份 → 登记顺序。源区槽位序在处理开始时一次性取快照，移动过程中不重算，因此重放得到同一顺序。
- **逐个体前置条件（D5 / 契约 4）**：每个个体在紧贴自己的 Apply 之前做只读判定，独立检查码见 `MovementOutcomeCodes`（`SourceMissing` / `NotOwned` / `DeclaredJarCapacityReached` / `TargetCannotAcceptJar` / `SourceSlotClosed` / `TargetSlotClosed`）。前置条件不满足的个体不移动、记录原因，登记项不因此失败。
- **零移动也消耗（Q1 / 契约 5）**：一个个体都移不动时事件仍然发生，`Moved = 0`，登记项消耗。
- **液体整批（契约 6）**：整批前置条件全部成立才移动，否则一份都不移动；订单登记先消费本执行自有预留、不足部分走公共可用量（逐份判定 `index < ownedReservation`，即批次 D 修掉的 H-01 口径），宿主登记只能动公共可用量。
- **未移动个体不自动重试（Q3）**：处理器不产生任何重新登记。
- **不同边界互不争用（契约 2）**：每条边界一条独立 FIFO。

### 声明容量与实际容量都是前置条件

登记项携带"边界声明的 jar 容量 / 散装液容量 / 可接受液性集"。处理器同时要求**声明**与**实际**成立：声明先判、实际后判。这保持了既有放闸语义（`CommitExpanders.ExpandGate` 按声明容量截断，`CheckTransferJarTo` 按实际复核），H3 接入时不需要改变判定式。

### 提交被拒绝 vs 提交故障

- **普通拒绝**（重入、世界已处于提交故障态）：世界没有处理这条登记项，**没有事件发生**，队首保持不变留给后续 tick，返回 `null`。
- **提交故障**：转移体已完成则返回已缓存的结果；转移体中途故障则消耗登记项并缓存一条 `CommitFaulted = true` 的结果，避免通道里留下永远不会被处理的孤儿登记项。故障结果只声明"登记项已被消耗且提交故障"，实际已发生的部分移动以提交故障记录为准。

### 调度器与终态

- `WorldScheduler.Tick()`：每条边界每轮**至多**处理队首一条登记项，按边界声明顺序，位于工作台泵之前。通道不阻塞、无等待态、无死锁判定（Q1）。
- `ExecutionTerminalCleanup.Apply`：终态时取消该执行在所有通道里的排队登记与未取回结果（契约 7），与工作台队列取消同口径。

### 停止原因优先级

多种失败并存时取固定优先级：`IndividualPreconditionFailed` > `TargetJarCapacityReached` > `LiquidPreconditionFailed`。保证重放得到同一个上报值。

---

## 本批的设计判断与偏离（需知）

1. **12 条边界而非 4 条**（见上）：由 D4 推出，ADR A2 需回写。
2. **`MovementProcessed` 是新增的第三种通道转移**：登记、处理、取回各自独立提交，处理不能借用 `GateOpened`（那是订单放闸的能力位，事实契约也对不上）。
3. **移动记录里的 `SourceIndex` 是该个体真正移动那一刻的位置**，不是排序键快照。排序键用快照，移动记录用实际位置——同一登记内前一只移走后，后一只在源区的位置会前移。
4. **调度器通道泵位于工作台泵之前**：世界安排的工作先于驱动者动作。H3 接入后需复核这一相对次序是否仍符合预期事件顺序。

## 已知边界（本批不修，登记待办）

- **通道结果缓存无上限**：`_results` 只在驱动者取回或执行终态取消时收缩。H2 尚无驱动者登记，测试里由测试自己取回；H3/H4 接入后必须保证"每条登记的结果都有人取回或被取消"，否则会单调增长（同 H-11 的口径）。
- **故障路径在转移外修改通道**：世界已处于故障终态、不再接受任何提交，此时消耗登记项只更新通道版本，不进提交信封。
- **尚无驱动者**：放闸仍内联执行（H3）、宿主跨区命令仍同步（H4）。本批只提供能力位与处理器，不改变任何现有执行路径——因此既有 606 条测试的行为完全不变。

## 验收

```
dotnet build JarSystem.V3.slnx            → 0 警告 0 错误（Debug）
dotnet build JarSystem.V3.slnx -c Release → 0 警告 0 错误
dotnet JarSystem.V3.Tests.dll             → Total: 624, Failed: 0
```

基线 606（临时移出本批测试文件实测）+ H1/H2 18 = 624，全绿。
