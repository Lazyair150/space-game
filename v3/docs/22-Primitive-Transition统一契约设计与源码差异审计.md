# 22 - Primitive Transition 统一契约设计与源码差异审计

- 版本：v1.3（Stage 1–5 + Lock 提交边界 + 编号提交语义收敛）
- 日期：2026-12-04
- 基线：`v3/event-model-contract`，E2-I 合入 `98ee8f77b95783c0b9f034a9a12ad36a94e23563`，E2-J 合入 `9410d4bc`；审计起点为 `17a8cbf`
- 状态：**Stage 1–5 已实施；E2-I 补齐 `Execution.Lock` 提交边界与 PT-02/19/20 契约测试；E2-J 把执行编号推进推迟到 transition 成功提交；M23.1 后 170 tests，观察原型与 P0 边界测试后 185 tests / 0 warning**
- 范围：World / Zone / Workbench / WorkbenchOperationQueue / Execution / WorldScheduler / WorldMonitor
- 关联：`14-事件模型规范.md`、`15-事件模型实现审计.md`、`16-世界状态权威与修改事务设计.md`、`17-领域事件与执行生命周期设计.md`、`19-事件观察与故障边界设计.md`、`20-V3事件模型实施与验收计划.md`、`21-事件模型事实基线与差异表.md`

---

## 0. 结论先行

V3 已经完成了“外部命令进入 World”的第一轮收敛，但审计时（`17a8cbf`）**还没有把一次逻辑状态变化做成一个可命名、可验证、可计数的提交单元**。本轮已按本文 Stage 1–5 落地薄提交边界，并进一步把 `Execution.Lock` 的编号分配/资源锁定/预留收进同一提交范围；审计时的结构如下，保留作差异对照。

审计时的实际结构是：

```text
Execution / World 公共命令
        │
        ├── 直接改 jar.ExecutionId
        ├── Zone.TryReserveLiquid()          → 一次 Changed
        ├── Zone.TryTransferJarTo()          → 两侧各一次 Changed
        ├── Zone.TryApplyWorkbenchOperation()→ 一次 Changed
        ├── Zone.TryDeliverJars()            → 一次 Changed
        └── World.Touch()                    → 一次 Bump
```

这些内部方法各自都能保证局部正确，但一次 `Locked`、`Aborted`、`GateOpened` 或 `Delivered` 往往由多次上述调用拼成。结果是：

- 一个领域事件可能对应多次 `Changed` 和多次 `World.Version` 递增；
- 拒绝原因在 `bool`、`out string?`、`WorldCommandResult`、`WorkbenchHeadResult` 之间丢失；
- 预检与写入混在同一次循环里，失败路径依赖补偿；
- `NextExecutionId()` 和 `WorldMonitor.TryStart()` 仍然是可以绕过 World 命令边界的公开写入口；
- `Seal()` 不要求预留账本为空，初始化阶段可以封存一个带遗留预留的世界。

本设计的建议不是引入“万能事务管理器”，而是引入一个**很薄的提交上下文**：

> `World.RunTransition(kind, body)` 负责命令深度、观察者深度、预检、提交标记和统一发布；`TransitionScope` 只记录本次逻辑转移改了哪些区、是否已提交；Zone/Workbench 的 primitive 接受 scope，只写状态并 `MarkChanged`，不自行发布；Execution 的 Lock/Abort/Deliver/Gate 用一个 transition 包住全部原子步骤。

这样保持现有职责划分，同时让“一次逻辑变化 = 一次提交 = 每区一次通知”成为可测试的契约。

### 0.1 实施结果（v1.3，2026-12-04）

- 新增 `Domain/WorldTransitionScope.cs`：`TransitionKind` 与薄 `WorldTransitionScope`（changed zones、Commit、提交后禁止 MarkChanged）。
- `World` 新增 `RunTransition` 与固定顺序 `Publish`；`Seal` 走 transition；`ValidateForSeal` 增加零预留与队列结果缓存检查；`NextExecutionId` 收为 `internal`。
- `Zone` 的 primitive 接受可选 `scope`，只 `MarkChanged` 不直接通知；`TryAddLiquid/RemoveLiquid` 修掉工作台分支双重通知。
- `Execution.Lock/Abort/Deliver/GateTransfer` 各包在单个 transition 内；`Lock` 先预检 jar、操作关联与液体预留计划，再在 transition 内分配执行编号并登记到 scope；写入期异常在未提交 scope 内清理，不发布半提交状态。`GateTransfer` 每区只发布一次。
- `WorkbenchOperationQueue.TryExecuteHead` 接受 scope；`WorldScheduler.Tick` 的泵队首包在 `QueueExecute` transition 中。
- `WorldMonitor.TryStart` 已删除；Monitor 恢复只读，生产与测试都通过 Execution/Scheduler 启动。
- 新增/调整测试：`WorldAuthorityTests` 的 Seal 孤儿预留、拒绝锁不推进 id/版本、Lock/Gate 每区一次通知、Commit 后禁改、拒绝路径登记变更即程序错误、未取队列结果阻止 Seal；`ExecutionStepTests` 改为验证“通知只见已提交状态”；`WorldMonitorTests` 改为测试侧显式编排。
- E2-J：`PeekNextExecutionId` 只读取号，`RunTransition` 在 body 成功且 scope 登记编号后才 `CommitExecutionId` 推进计数器；预检失败、写入异常均不消耗编号。新增 PT-21/22/23 三个独立契约测试（`WorldAuthorityTests` 16 facts）。
- 全量：**185 tests / 0 failed / 0 skipped**（E2-J 时 168；M23.1 加 2 个 Web 投影测试；Stage 1 观察 10 个；P0/P1/P2 边界 5 个）；Release Build 0 warning。

---

## 1. 审计方法与基线

### 1.1 审计方法

1. 从 `World` 的公开命令出发，向下追踪每个调用最终写到的字段。
2. 对每个写入口记录：前置校验、写入对象、通知次数、拒绝方式、失败补偿。
3. 对照 `docs/16` 的 WSA-01..12、`docs/17` 的 Step/Event/Cost 区分、`docs/19` 的观察边界。
4. 区分“正常拒绝”“程序错误”“提交后不变量破坏”三类失败。
5. 只把有源码或测试证据的问题列为差异；推测项单独标注。

### 1.2 基线事实

- Release Build：0 warning / 0 error。
- 测试：170 Total / 0 Failed / 0 Skipped（xUnit v3 Exe）；审计起点为 155；Stage 1–4 新增 4 个行为测试，E2-I 新增 3 个（PT-02/19/20），E2-J 新增 3 个（PT-21/22/23），M23 新增 3 个、M23.1 新增 2 个 Web 投影测试，合计 170。
- 订单库 M21 已合入；本文不重复审计订单分类与模板校验。
- `space/` 是独立 JavaScript 工程，不在本文范围。
- E2-I 提交 `98ee8f77` 已通过 PR #1 CI（run `47179581272`）；E2-J 提交 `9410d4bc`；M23 已合入 `cb2b79b`；M23.1 是当前工作树变更。本文不把“PR CI 绿”表述为 Push/PR 双工作流都通过。

---

## 2. 入口与写入路径

> 本节记录审计起点（`17a8cbf`）的结构，用于和 E2-G/H/I/J 的修复结果对照；“问题”列是当时的差异，不代表 M23.1 工作树现状。现状态见 §0.1。

### 2.1 三层入口

| 层 | 入口 | 可见性 | 当前职责 | 问题 |
|---|---|---|---|---|
| Bootstrap | `World.BootstrapAddJar` / `BootstrapAddLiquid` / `Seal` | public，Seal 前 | 初始装配 | Seal 校验不完整 |
| Runtime Command | `World.TryAddJar` / `TryRemoveJar` / `TryAddLiquid` / `TryRemoveLiquid` / `TryTransferJar` / `TryTransferLiquid` | public | 外部运行期修改 | 只覆盖资源命令，不覆盖执行生命周期 |
| Internal Primitive | `Zone.AddJar` / `RemoveJar` / `TryTransferJarTo` / `TryTransferLiquidTo` / `TryTransferReservedLiquidTo` / `TryApplyWorkbenchOperation` / `TryDeliverJars`；`Workbench.TryApply`；`Queue.*` | internal | 状态转移的实际写入 | 无统一 scope/结果/通知 |
| Execution Lifecycle | `Execution.Create` / `Lock` / `Step` / `Run` / `Apply` / `Abort` | public（Core API） | 订单执行过程 | 直接写 Zone、jar、队列，绕过 World transition |
| Observation | `Monitor` / `WorldMonitor` / `Execution.Events` | public 只读（除 TryStart） | 投影/记录 | `WorldMonitor.TryStart` 仍是写入口 |

### 2.2 一次 `Execution.Lock()` 的实际写入序列

源码位置：`src/JarSystem.V3.Core/Solving/Execution.cs:455-481`。

```text
Lock()
  _executionId = world.NextExecutionId()          // 修改 World 计数器，不经过 Execute
  LockInitialJars()                                // 直接 jar.ExecutionId = id
  LinkOperationTargets()
  ReservePlanLiquid()
      source.TryReserveLiquid(...)                 // 每个组一次 Changed
  TouchLockedZones()
      world.Touch(zone)                            // 每个区一次 Bump
  Emit(Locked)                                     // 一个领域事件
```

结论：一次 `Locked` 事件可能对应 `N` 次液体预留通知 + `M` 次区版本递增；`World.Version` 的增量与“一次锁定”没有稳定关系。

### 2.3 一次 `Execution.Abort()` 的实际写入序列

源码位置：`Execution.cs:350-367`、`:894-908`。

```text
Abort()
  CancelQueuedOperations()                         // 队列写入，无版本
  ReleaseLocked()
      jar.ExecutionId = null                       // 逐只
      TouchLockedZones()                           // 每区一次 Bump
      ReleaseLiquidReservations()                  // 每区一次 Changed
  Emit(Aborted)
```

结论：一次 `Aborted` 事件同样可能对应多次通知。

### 2.4 一次 `StepGate()` 的实际写入序列

源码位置：`Execution.cs:650-730`。

```text
GateTransfer()
  foreach jar:
      source.TryTransferJarTo(target, jar, id)     // 两侧各一次 Changed
  foreach liquid:
      source.TryTransferReservedLiquidTo(...)      // 两侧各一次 Changed
  EmitGate(Partial)                                // 一个 GateOpened 事件
```

结论：一个 `GateOpened` 事件可包含 N 个原子移动，但当前会发布 2N 次 Changed。若未来有 Zone 级观察者，它会看到中间态，违反 WSA-08“回调只能看见完整后状态”。

### 2.5 工作台与队列

- `Zone.TryApplyWorkbenchOperation` 在 `Zone.cs:139-170`：校验属主、工作台包含、所需液体；优先消费自有预留，不足只取 Available；`Workbench.TryApply(notify:false)`；最后统一 Changed。这个路径本身是原子的。
- `WorkbenchOperationQueue.Enqueue` / `CancelExecution` / `CancelAll` 修改队列，不发布 Changed，也不 Bump。
- `WorldScheduler.Tick()` 调用 `queue.TryExecuteHead()`，再经 `Zone.TryApplyWorkbenchOperation` 或独立 `Workbench.TryApply`；队列出队本身没有世界版本变化。

结论：队列是 Workbench 持有的可观察状态，但当前既不属于 World 资源提交，也没有独立版本号。需要明确它是“执行局部状态”还是“世界状态”。

---

## 3. 源码差异清单

### 3.1 P0：`Seal()` 不要求预留账本为空

证据：

- `World.ValidateForSeal()`，`src/JarSystem.V3.Core/Domain/World.cs:312-360`。
- 预留检查只有：`ReservedLiquidCount < 0` 或 `ReservedLiquidCount > StoredLiquidCount`（`:330-333`）。
- 没有检查 `ReservedLiquidCount != 0`。
- 没有检查每个 `ExecutionId` 是否对应一个有效执行实例。

可构造状态：

```text
Zone.StoredLiquidCount = 2
Zone.ReservedLiquidCount = 1     // 来自一个已不存在的 ExecutionId
Jars 为空
WorkbenchQueue 为空
→ Seal() 当前可以通过
```

影响：初始化封存后仍存在永远无法消费、也无法归属的预留；`Available = Stored - Reserved` 会长期偏低，且没有执行能释放它。

判断：这是 P0 边界缺口。生产路径中 `Lock()` 失败会 `ReleaseLocked()`，正常不会留下孤儿预留；但 `Seal` 是最后一道防线，不能依赖“正常路径不会发生”。

建议：

1. `Seal` 明确要求所有区的 `ReservedLiquidCount == 0`。
2. 可选地，在 `WorldInvariants` 中增加“每个预留 ExecutionId 都能在传入的执行列表中找到”的检查；`Seal` 时执行列表为空，因此等价于零预留。
3. 增加测试 `SealRejectsOrphanLiquidReservation`。

### 3.2 P0（已修复）：`NextExecutionId()` 的分配位置

审计时证据：

- `World.cs:426`：`public int NextExecutionId() => ++_executionCounter;`
- 唯一生产调用点：`Execution.cs:457`。
- 它不经过 `Execute()`，因此不受 `_commandDepth` / `_observerDepth` 保护。

影响：

- 观察回调中可以直接递增执行计数器；
- 任何 Core 代码都可以在不产生 transition、不产生通知的情况下修改 World 状态；
- 计数器与执行生命周期脱钩，`NextExecutionId` 被调用但 `Execution.Create` 失败时会跳号（本身可接受，但语义未被定义）。

建议：

1. 改为 `internal int AllocateExecutionId(TransitionScope scope)`，要求 `scope.Kind == ExecutionLock`。
2. 在 `Execution.Lock()` 的 `World.RunTransition` 内部调用，使分配与锁资源属于同一个提交单元。
3. 若未来需要只读预览，另加 `PeekNextExecutionId()`，不修改状态。
4. 现有测试没有直接调用它；`NextExecutionId` 只出现在 `docs/21` 的事实表，可同步更新。

E2-I 结果：`NextExecutionId` 已收为 `internal`，并且不再在 `Lock` 开头调用。`Execution.Lock` 先完成 `PlanLockInitialJars`、`LinkOperationTargets`、`PlanLiquidReservations` 三项预检，再在 `World.RunTransition(ExecutionLock)` 内取候选编号、登记到 `scope`、写 jar 锁、应用预留；写入阶段异常在未提交 scope 内清理，不发布。

编号语义最终收紧为“提交时推进”：`World.PeekNextExecutionId()` 只返回 `_executionCounter + 1`，不修改状态；只有 `RunTransition` 在 body 返回成功且 `scope` 登记了新编号时，才调用 `CommitExecutionId` 推进计数器。因此预检失败不消耗编号，写入阶段抛异常也不消耗编号；不再存在“只把编号记到 scope、计数器却已递增”的中间语义。

### 3.3 P1：Primitive Transition 没有统一类型与阶段

证据：

| 入口 | 返回 | 通知 | 失败语义 |
|---|---|---|---|
| `World.TryAddJar` | `WorldCommandResult` | Zone 一次 Changed | 结构化拒绝 |
| `World.TryTransferJar` | `WorldCommandResult` | 两侧各一次 Changed | 所有 false 映射为 `Capacity` |
| `Zone.TryTransferJarTo` | `bool` | 两侧各一次 Changed | 失败静默回滚 |
| `Zone.TryReserveLiquid` | `bool` | 一次 Changed | 调用方自行处理 |
| `Workbench.TryApply` | `bool + out string?` | 可选 notify | 字符串原因 |
| `Queue.TryExecuteHead` | `WorkbenchHeadResult` | 经 Zone/Workbench | 结果记录 |
| `Execution.Lock/Abort/Deliver` | `void`/`bool`/状态 | 多次 Changed | 异常/补偿 |

问题不在“缺少一个万能基类”，而在：

- 没有统一的“验证阶段”和“提交阶段”边界；
- 没有统一的“本次转移改了哪些区”的记录；
- 没有统一的“拒绝时零通知”的断言；
- 没有统一的“提交后一次发布”的机制。

建议：见第 4 节。

### 3.4 P1：`WorldMonitor.TryStart()` 仍是 Monitor 上的写入口

证据：

- `src/JarSystem.V3.Core/Solving/WorldMonitor.cs:46-77`：`TryStart` 构造 `Execution`、`Run()`、改 monitor 状态、`RunTick()`。
- 测试 `WorldMonitorTests.cs:39` 反射断言该方法存在；`:49/67/78/80/106` 使用它。
- 生产 Web 已使用 `WorldScheduler.TryStart`（`GameSession.cs:220`），不依赖 Monitor 写入口。

影响：Monitor 同时承担“观察”和“启动/运行”，与 `docs/19` 的只读投影原则冲突；未来开发者可能误以为 Monitor 拥有执行控制权。

建议：

1. 删除 `WorldMonitor.TryStart`，让 Monitor 只保留 `PlanFor` / `RunTick` / `Observe` 等只读能力。
2. 测试改用 `Execution.Create` + `Run`，或 `WorldScheduler`；不需要为测试保留生产写入口。
3. 若必须兼容旧代码，用独立 `LegacyExecutionRunner` 包装，并标 `[Obsolete]`，不要挂在 Monitor 上。

### 3.5 P1：通知扇出与“一个事件一个提交”不一致

证据：

- `Execution.Lock` 中每次 `TryReserveLiquid` 都 Changed（`Zone.cs:107-117`），每次 `World.Touch` 都 Bump（`World.cs:419-423`）。
- `Execution.Abort` 中 `ReleaseLiquidReservations` 每区一次 Changed（`Zone.cs:95-101`），`TouchLockedZones` 每区一次 Bump。
- `Execution.GateTransfer` 每个 jar/液体移动都两侧 Changed（`Zone.cs:240-270`、`:304-354`）。

影响：

- `World.Version` 是缓存失效计数器，不是 transition 计数；多次递增不会破坏现有 Monitor 缓存，但会让“版本变化次数”无法解释。
- 若未来添加 Zone 级 Changed 观察者，会看到中间态。
- 测试很难断言“一次 Locked 恰好通知一次/区”。

建议：引入 transition scope，一次逻辑转移内对每个区去重，提交后按固定顺序发布一次。

### 3.6 P1：拒绝原因在边界处丢失

证据：

- `World.TryTransferJar` 把 `source.TryTransferJarTo` 的最终失败统一映射为 `Capacity`（`World.cs:177-179`），无法区分“源区没有该 jar”和“容量不足”。
- `World.TryTransferLiquid` 把 `source.TryTransferLiquidTo` 的最终失败统一映射为 `InvalidState`（`World.cs:194-196`），无法区分同区、液性不接受、无存量等原因。
- `Zone.TryTransferJarTo` 对占用不匹配抛 `InvalidOperationException`（`Zone.cs:249-252`），而不是结构化拒绝。
- `Workbench.TryApply` 用 `out string?` 返回原因，调用方各自拼消息。

影响：调用方无法区分“容量不足”“不属于该区”“被锁定”“状态非法”，只能显示笼统错误；测试也难以精确断言拒绝原因。

建议：统一 `WorldCommandResult` 的拒绝枚举，并在 Zone/Workbench 内部返回同一个结果类型或可映射的内部结果；正常业务拒绝不抛异常，异常只用于程序错误。

### 3.7 P2：队列状态没有版本

证据：

- `WorkbenchOperationQueue.Enqueue`、`CancelExecution`、`CancelAll` 不调用 `Changed`/`Touch`。
- `World.Version` 只在 Zone/Workbench 资源变化时递增。

影响：当前 Monitor 不投影队列，所以没有实际缓存错误；但只要页面或诊断面板开始显示队列，就会出现“队列变了但版本没变”。

建议：

- 明确把队列归类为“执行局部协调状态”，不参与 `World.Version`；在 docs/21 中写明。
- 若未来要投影队列，增加 `Workbench.QueueVersion` 或 `Execution.QueueVersion`，不要复用 World.Version。
- 不建议现在为了统一而把队列塞进世界资源账本。

### 3.8 P2：`Seal` 不检查队列结果缓存

证据：

- `ValidateForSeal` 只检查 `workbench.OperationQueue.Count > 0`（`World.cs:354-359`）。
- `WorkbenchOperationQueue` 还有 `_results` 缓存（`WorkbenchOperationQueue.cs` 字段与 `TryTakeResult`）。
- 当前没有公开读取入口，但结果是可观察状态的一部分。

建议：`Seal` 同时要求没有待取结果；或在文档中明确“结果缓存是执行局部缓存，Seal 不负责清理”。前者更安全。

### 3.9 已确认不是问题

- `Zone.TryTransferLiquidTo` 明确拒绝同区转移（`Zone.cs:273-302`）。
- `TryTransferJarTo` 先目标后源、失败静默回滚（`Zone.cs:240-270`）。
- `TryTransferReservedLiquidTo` 迁移预留账本（`Zone.cs:304-354`）。
- `Zone.TryApplyWorkbenchOperation` 预留消费与工作台操作在同一路径（`Zone.cs:139-170`）。
- `Execution.Emit` 已隔离观察者异常（`Execution.cs:944-960`）。
- `World.Execute` 已有命令深度和观察者深度保护（`World.cs:270-304`）。

这些应保留，不要为了“统一”而重写。

---

## 4. 目标契约

### 4.1 术语

| 术语 | 定义 | 例子 |
|---|---|---|
| Atomic Step | 不可再分的单次资源写入 | 移动一只 jar；增减一份液体；设置一只 jar 的 ExecutionId |
| Primitive Transition | 一次逻辑提交单元，包含 0..N 个 Atomic Step，提交后按区发布一次通知 | 一次锁定、一次闸门过程、一次交付、一次中止 |
| Domain Event | 对一次已完成 Primitive Transition 的领域描述 | `Locked`、`GateOpened`、`Delivered`、`Aborted` |
| Step | Execution 的一次推进调用，可包含 0..N 个 Primitive Transition | `Execution.Step()` |
| Observer | 在提交后读取已提交状态的只读回调 | `Execution.Events` 订阅者、未来的 Zone 观察者 |

关键决策：**把“一次闸门过程”视为一个 Primitive Transition，内部包含 N 个 Atomic Step**。这样 `GateOpened` 一个事件对应一个提交单元、一次/区通知；不再把每只 jar 的移动当成独立 Primitive Transition。若未来需要逐件审计，保留 `JarMoves` 明细即可，不需要逐件通知。

这与 `docs/14` 的“闸门可包含多次单件转移、但订单层仍是一个领域事件”一致；需要把 docs/14/17 中“Primitive Transition 是单件转移”的措辞统一为“Atomic Step 是单件转移，Primitive Transition 是提交单元”。

### 4.2 阶段

每个 Primitive Transition 必须按以下顺序执行：

```text
1. Guard
   - 命令深度/观察者深度/封存状态/对象归属
   - 不通过：返回结构化拒绝；零写入、零通知

2. Validate / Preflight
   - 检查所有参与对象的容量、归属、锁、预留、队列状态
   - 只读；不写状态；不调外部回调；不发通知
   - 不通过：返回结构化拒绝；零写入、零通知

3. Apply
   - 只写参与对象；不调外部回调；不发通知
   - 预期拒绝不应抛异常
   - 不做“写到一半再回滚”的常规路径

4. Assert
   - 检查本次转移涉及的后置条件与关键不变量
   - 失败：抛出/记录 InvariantViolation（程序错误，不是正常拒绝）
   - 不回滚已提交的 Atomic Step；进入故障处理

5. Commit
   - 标记 scope committed
   - 记录本次 changed zones（去重）
   - 此时状态对外可见

6. Publish
   - 按固定区序（Resource → Main → Secondary → Order）通知每个 changed zone 一次
   - 通知只读；不得写 World；异常隔离
   - 不在这里决定提交是否成功

7. Return
   - 返回结构化结果
   - 记录 LastCommand 诊断信息
```

禁止：

- 在 Validate 阶段发通知；
- 在 Apply 阶段调用观察者/外部回调；
- 在 Publish 阶段修改领域状态；
- 用异常表达正常业务拒绝；
- 在拒绝路径上留下任何写入或通知。

### 4.3 结果模型

保留 public `WorldCommandResult` 作为统一结果，不新增第二套公开枚举：

```csharp
public enum WorldCommandRejection
{
    None,
    NotOwner,
    InvalidArgument,
    InvalidState,
    WorldSealed,
    ReentrantMutation,
    Capacity,
    InvariantViolation,
    // 仅在调用方确实需要分支时增加：Locked, NotFound
}

public readonly record struct WorldCommandResult(
    bool Accepted,
    WorldCommandRejection Rejection,
    string? Message)
{
    public bool Rejected => !Accepted;
    public static WorldCommandResult Success();
    public static WorldCommandResult Reject(WorldCommandRejection reason, string message);
}
```

内部 primitive 可以返回同一个类型；`Zone`/`Workbench` 的 `bool` 重载逐步改为返回结果，或在内部转换为结果。对外不暴露 `Zone` 的内部结果类型。

拒绝分类：

| 类别 | 例子 | 处理 |
|---|---|---|
| 正常拒绝 | 容量不足、不属于该区、被锁定、已封存、重入 | 返回 `Rejected`，零副作用 |
| 程序错误 | null、非法枚举、内部调用顺序错误 | 抛 `ArgumentNullException`/`InvalidOperationException` |
| 不变量破坏 | Apply 后容量为负、jar 双归属 | `InvariantViolation`，记录并进入故障处理，不回滚 |

### 4.4 TransitionScope

```csharp
internal enum TransitionKind
{
    BootstrapJarAdd,
    BootstrapLiquidAdd,
    JarAdd,
    JarRemove,
    LiquidAdd,
    LiquidRemove,
    JarTransfer,
    LiquidTransfer,
    ReservedLiquidTransfer,
    WorkbenchOperation,
    JarDelivery,
    ExecutionLock,
    ExecutionAbort,
    ExecutionDeliver,
    QueueExecute,
    Seal,
}

internal sealed class TransitionScope
{
    private readonly HashSet<Zone> _changed = new(ReferenceEqualityComparer.Instance);

    public TransitionKind Kind { get; }
    public int? ExecutionId { get; }
    public bool IsCommitted { get; private set; }

    public IReadOnlyCollection<Zone> ChangedZones => _changed;

    public void MarkChanged(Zone zone)
    {
        if (IsCommitted) throw new InvalidOperationException("提交后不能再标记变更。");
        _changed.Add(zone);
    }

    public void Commit() => IsCommitted = true;
}
```

说明：

- `TransitionScope` 是内部类型，不进入公开 API。
- `ExecutionId` 用于预留迁移/交付时校验；不是所有转移都有。
- `MarkChanged` 只记录，不发布。
- `Commit` 之后禁止再写；由 `RunTransition` 调用。
- 不为 scope 引入回滚、日志、持久化或跨线程能力。

### 4.5 World.RunTransition

```csharp
internal WorldCommandResult RunTransition(
    TransitionKind kind,
    Func<TransitionScope, WorldCommandResult> body)
{
    if (_observerDepth > 0)
        return WorldCommandResult.Reject(WorldCommandRejection.ReentrantMutation, "观察回调中不能修改世界。");
    if (_commandDepth > 0)
        return WorldCommandResult.Reject(WorldCommandRejection.ReentrantMutation, "命令回调中不能嵌套修改世界。");
    if (_sealed && kind is TransitionKind.BootstrapJarAdd or TransitionKind.BootstrapLiquidAdd)
        return WorldCommandResult.Reject(WorldCommandRejection.WorldSealed, "世界已封存。");

    _commandDepth++;
    var scope = new TransitionScope(kind);
    try
    {
        var result = body(scope);
        if (result.Rejected)
        {
            if (scope.ChangedZones.Count != 0)
                throw new InvalidOperationException("拒绝路径不能产生已标记的变更。");
            return result;
        }

        scope.Commit();
        Publish(scope);
        return result;
    }
    finally
    {
        _commandDepth--;
    }
}

private void Publish(TransitionScope scope)
{
    foreach (var zone in CanonicalZones())
        if (scope.ChangedZones.Contains(zone))
            zone.NotifyChanged();   // 内部方法：Changed?.Invoke()
}
```

要点：

- `Publish` 在 `body` 返回后执行，确保观察者看到完整后状态。
- 每个区最多通知一次；跨区转移只通知两次（源、目标）。
- `Publish` 不修改领域状态；`Bump` 只递增版本/cache key。
- 拒绝路径断言零变更；若 body 已标记又拒绝，这是程序错误，直接抛。
- `World.Execute` 可以保留为 `RunTransition` 的薄包装，统一 `LastCommand` 记录。

### 4.6 Zone/Workbench primitive 的签名

目标是把“谁负责发布”从 primitive 中拿掉：

```csharp
// Zone
internal bool AddJar(Jar jar, TransitionScope scope);
internal bool RemoveJar(Jar jar, int? executionId, TransitionScope scope);
internal bool TryTransferJarTo(Zone target, Jar jar, int? executionId, TransitionScope scope);
internal bool TryTransferLiquidTo(Zone target, LiquidMark type, TransitionScope scope);
internal bool TryTransferReservedLiquidTo(Zone target, LiquidMark type, int count, int executionId, TransitionScope scope);
internal WorldCommandResult TryApplyWorkbenchOperation(WorkbenchQueueEntry entry, TransitionScope scope);
internal WorldCommandResult TryDeliverJars(IReadOnlyList<Jar> jars, int executionId, TransitionScope scope);

// Workbench
internal bool TryApply(Jar jar, WorkbenchOperation op, out string? error); // 只改状态，不发通知
internal bool TryAddLiquid(LiquidMark type, int count, out string? error);
internal bool RemoveLiquid(LiquidMark type, int count, out string? error);
```

`Zone` 内部不再调用 `Changed?.Invoke()`；改为 `scope.MarkChanged(this)`。`Workbench` 不再持有“通知回调”，它只改自己的状态；由 Zone 在操作完成后标记。

测试夹具可以直接构造 `TransitionScope`（InternalsVisibleTo），或通过 `World.RunTransition` 执行；禁止为测试保留生产可用的无 scope 重载。

### 4.7 Execution 生命周期接入

```csharp
internal void Lock()
{
    var result = _world.RunTransition(TransitionKind.ExecutionLock, scope =>
    {
        // Preflight：所有 jar 可锁、所有液体可预留；此时不分配 id
        if (!CanLockInitialJars()) return WorldCommandResult.Reject(...);
        if (!CanReservePlanLiquid()) return WorldCommandResult.Reject(...);

        // Apply：分配 id 后才写状态；此后不应再有正常拒绝
        _executionId = _world.AllocateExecutionId(scope);
        LockInitialJars(scope);
        ReservePlanLiquid(scope);
        return WorldCommandResult.Success();
    });

    if (result.Rejected) throw new InvalidOperationException(result.Message);
    Emit(Locked);   // 提交后、观察者回调前
}
```

关键：

- 预检和写入分开；`ReservePlanLiquid` 不能“预留到一半失败再释放”，必须在 Apply 前完成全部可行性检查。
- `AllocateExecutionId` 放在 Preflight 之后、Apply 之前；否则预检失败也会推进执行计数器，破坏“拒绝零副作用”。
- `Emit` 在 `RunTransition` 返回后调用；此时状态已提交、Changed 已发布。
- `Emit` 内 `EnterObserver` 后，观察者再调用 World 命令会被 `_observerDepth` 拒绝。
- `Abort`/`Deliver`/`GateTransfers` 同理：整个逻辑动作包在一个 `RunTransition` 中；`Deliver` 内的 `TryDeliverJars`、锁清理、预留清理、队列取消都标记到同一 scope。
- `Execution.Step()` 不是 transition；它决定“这一步执行哪个 transition”。一次 Step 可以调用 0 次（阻塞）或 1 次（一个逻辑转移）`RunTransition`；不要在 Step 外层再包一层 transition，否则会出现嵌套。

### 4.8 通知与版本语义

- `Zone.Changed` 只在 `Publish` 中触发；primitive 不直接调用。
- `World.Version` 仍是“变更计数”，不是“transition 计数”：跨区转移会递增两次，单区一次。不要用 `Version` 推断发生了多少次逻辑转移。
- 每个区在 `Publish` 中最多通知一次；顺序固定 Resource → Main → Secondary → Order，保证确定性。
- `ZoneVersion` 与 `RouteVersion` 仍按区/路线递增；Monitor 的缓存键语义不变。
- 如果要统计“逻辑转移次数”，用独立的 `TransitionCount`（当前非目标），不要重载 `Version`。

### 4.9 Seal 契约

`Seal()` 必须满足：

1. 未封存；重复 Seal 返回 `InvalidState`，零副作用。
2. 四个区指针有效且互异；RouteA/RouteB 有效。
3. 所有 zone 的 jar 唯一、无跨区重复、无 `ExecutionId != null`。
4. 所有 zone 的 `StoredLiquidCount` 在 `[0, capacity]`，`AcceptedLiquids` 非空。
5. 所有 zone 的 `ReservedLiquidCount == 0`。
6. 所有工作台队列 `Count == 0`，且无待取结果缓存。
7. `WorldInvariants.Check(world)` 无违规。
8. 当前没有活动 transition/observer（`_commandDepth == 0 && _observerDepth == 0`）。
9. 通过后置 `_sealed = true`；失败保持 `_sealed = false`，零写入。

封存后：

- `BootstrapAddJar` / `BootstrapAddLiquid` → `WorldSealed`；
- `TryAddJar` / `TryRemoveJar` / `TryAddLiquid` / `TryRemoveLiquid` / `TryTransfer*` 仍是合法运行期命令；
- `Execution` 的 Lock/Abort/Deliver 仍可运行；
- `Seal()` 再调用 → `InvalidState`。

### 4.10 执行编号契约

- `PeekNextExecutionId()` 只读返回候选编号，不修改 `_executionCounter`。
- `Execution.Lock` 在全部预检后取候选编号，并在 transition body 内写入 jar 锁/预留。
- `RunTransition` 在 body 成功、`scope.HasAssignedExecutionId` 为真时调用 `CommitExecutionId`，把计数器推进到该编号。
- 预检失败或写入阶段抛异常时，body 不提交，`CommittedExecutionId` 不执行，编号不消耗。
- 观察回调中不能通过 `RunTransition` 取号；不再存在绕过路径。

### 4.11 WorldMonitor 契约

- `WorldMonitor` 只做只读投影：`PlanFor`、`RunTick`、`Observe`、`Feasible` 等。
- 删除 `TryStart`；测试改用 `Execution.Create` + `Run` 或 `WorldScheduler`。
- 若需要“一键跑完”的测试/宿主便利方法，放到独立 `ExecutionRunner`，不要放 Monitor。
- `WorldScheduler` 仍是生产环境的启动/推进协调者。

### 4.12 队列契约

- 队列是 Workbench 持有的**执行局部协调状态**，不进入世界资源账本。
- `Enqueue`/`Cancel` 不 Bump `World.Version`；docs/21 明确记录这个边界。
- 队列实际执行（`TryExecuteHead`）由 Scheduler 包在一个 `RunTransition(QueueExecute)` 中；该 transition 只标记被操作的工作台所属 zone。
- 若未来 UI 投影队列，增加独立的 `QueueVersion`，不复用 `World.Version`。
- `Seal` 要求队列为空且无待取结果；这是初始化边界，不是运行时队列语义。

---

## 5. 目标提交时序

### 5.1 单区资源命令

```text
World.TryAddLiquid(zone, type, count)
  → RunTransition(LiquidAdd)
      Guard: Owns(zone), !sealed?
      Validate: capacity, accepted, no observer
      Apply: zone.AddLiquidCore(...)
             scope.MarkChanged(zone)
      Assert: stored >= 0 && <= capacity
      Commit
      Publish: zone.NotifyChanged()  // 1 次
      Return Success
```

### 5.2 跨区 Jar 转移

```text
World.TryTransferJar(source, target, jar)
  → RunTransition(JarTransfer)
      Guard: Owns(source/target), source != target
      Validate: jar in source, target capacity, jar not locked
      Apply: target.AddJarCore(jar)
             source.RemoveJarCore(jar)
             scope.MarkChanged(source); scope.MarkChanged(target)
      Assert: 两侧容量、唯一归属
      Commit
      Publish: source.NotifyChanged(); target.NotifyChanged()  // 各 1 次
      Return Success
```

### 5.3 一次 Lock

```text
Execution.Lock()
  → RunTransition(ExecutionLock)
      Guard: execution not locked, world owns zones
      Validate: all jars unlockable; all liquid reservable
      Apply: allocate id; set jar.ExecutionId; reserve liquid
             scope.MarkChanged(each locked zone)
      Assert: reservations == plan, locks == plan
      Commit
      Publish: each locked zone once
  → Emit(Locked)   // 提交后
```

### 5.4 一次 Gate

```text
Execution.StepGate()
  → RunTransition(ExecutionDeliver/Gate)
      Validate: 所有待移动 jar/液体可移动
      Apply: 逐件移动（Atomic Steps），只标记 zone
      Assert: 请求量/移动量/剩余量一致
      Commit
      Publish: 每个 changed zone 一次
  → EmitGate(Partial)  // 一个 GateOpened 事件
```

---

## 6. 方案比较与决策

### 6.1 方案 A：全局 TransactionManager

- 所有对象注册到 manager，统一 begin/commit/rollback。
- 优点：概念统一。
- 缺点：V3 是单线程同步引擎，不需要回滚/2PC；会把简单路径复杂化；容易变成第二个 World。
- 结论：不采用。

### 6.2 方案 B：薄 TransitionScope + World.RunTransition

- World 只负责 guard/depth/commit/publish；Zone/Workbench 只负责局部写入；Execution 负责生命周期。
- 优点：保留现有分层；可增量迁移；可测试“拒绝零通知”“提交一次/区”。
- 缺点：需要改 Zone/Workbench 签名；测试夹具要适配。
- 结论：**采用**。

### 6.3 方案 C：保持现状，只补 Seal/NextExecutionId

- 优点：改动最小。
- 缺点：没有解决通知扇出、结果丢失、预检/写入混杂；下一次新增 primitive 仍会重复问题。
- 结论：不采用；可作为 Stage 1 的临时安全修复，但不是最终方案。

### 6.4 决策表

| 决策 | 选择 | 理由 |
|---|---|---|
| 是否引入全局事务管理器 | 否 | 单线程、无回滚/持久化需求；避免第二个 World |
| Primitive Transition 粒度 | 一次逻辑动作 = 一个提交单元；内部 N 个 Atomic Step | 匹配 GateOpened/ Locked/Aborted 的事件语义，避免中间态通知 |
| 是否新增公开结果类型 | 否，复用 `WorldCommandResult` | 减少 API 分裂；内部 primitive 返回同类型 |
| 是否保留 `NextExecutionId` public | 否，改 internal | 消除绕过命令边界的公开写入口 |
| 是否保留 `WorldMonitor.TryStart` | 否，删除 | Monitor 只读；测试改用 Execution/Scheduler |
| 是否给队列加 World.Version | 否，队列为执行局部状态 | 避免把执行协调状态混入世界资源账本 |
| 是否增加 TransitionCount | 否，当前非目标 | docs/17 明确“没有就不凑字段”；EventCount/StepCount 已够用 |
| 是否保留 `World.Version` 语义 | 是，变更计数 | 不重载为 transition 计数；跨区两次递增是预期 |

---

## 7. 迁移计划

> 原则：每一步独立可回滚、可测试；不一次性重写。先修边界缺口，再引入 scope，最后迁移 Execution/Queue。

### Stage 0：文档与测试基线（已完成）

- 新增本文档。
- 在 docs/15 增加“E2-H 设计审计”链接。
- 审计轮保留 155 tests 基线；实施后本文档与 docs/21 的事实一致（M23.1 后 170 tests；观察原型与 P0 边界测试后当前 185 tests）。

### Stage 1：安全边界小修（已完成）

1. `ValidateForSeal` 增加 `ReservedLiquidCount != 0` 拒绝。
2. `ValidateForSeal` 增加队列结果缓存检查（若无公开读取，至少加内部 `HasPendingResults`）。
3. `NextExecutionId` 改 `internal`；`Execution.Lock` 在 transition 内、全部预检后分配。
4. `World.TryTransferJar` / `TryTransferLiquid` 返回更精确的拒绝原因（区分 NotOwner/Capacity/InvalidState）。
5. 测试：`SealRejectsOrphanLiquidReservation`、`SealRejectsPendingQueueResult`、`TransferReportsNotOwner`、`TransferReportsCapacity`。

实施结果：`ValidateForSeal` 已要求零预留并检查 `HasPendingResults`；`NextExecutionId` 已收为 `internal`，`Execution.Lock` 在预检后、transition 内取候选编号，成功提交时由 `World.CommitExecutionId` 推进；测试新增 `SealRejectsWorldWithAnOrphanLiquidReservation`、`RejectedLockDoesNotAdvanceExecutionId`、`SealRejectsUnconsumedQueueResultEvenWhenQueueIsEmpty`、`PeekDoesNotAdvanceExecutionId`、`FailedTransitionDoesNotCommitPeekedExecutionId`、`SuccessfulTransitionCommitsAssignedExecutionId`。`TryTransferJar/TryTransferLiquid` 的粗粒度拒绝原因仍未细分（保留差异）。

验收：170 tests 全绿；无公开 API 破坏（`PeekNextExecutionId`/`CommitExecutionId` 仅 Core 使用）。

### Stage 2：引入 TransitionScope 与 World.RunTransition（已完成）

1. 新增 `TransitionKind`、`TransitionScope`、`RunTransition`。
2. `World` 的六个运行期命令改为 `RunTransition`；保留 `WorldCommandResult`。
3. `Zone` 的 primitive 接受 scope；删除 primitive 内的 `Changed?.Invoke()`，改为 `MarkChanged`。
4. `Workbench.TryApply` 不再通知；由 Zone 标记。
5. 测试：转移成功每区一次通知、拒绝零通知、跨区两次通知、scope 提交后禁止写入。

实施结果：新增 `WorldTransitionScope`/`TransitionKind`/`RunTransition`/`Publish`；Zone primitive 接受可选 scope 并只 `MarkChanged`；单区 World 命令仍走 `Execute`（它们只写一个区，已满足“每区一次”），跨对象批量路径走 `RunTransition`。`World.Version` 在一次 Gate/Lock 中对同一区只递增一次。

验收：170 tests 全绿；新增 transition 测试通过；`World.Version` 增量符合“每区一次”。

### Stage 3：Execution 生命周期批量化（已完成）

1. `Lock`：预检所有 jar/液体 → 一次 transition → Emit。
2. `Abort`：清理队列/锁/预留 → 一次 transition → Emit。
3. `Deliver`：`TryDeliverJars` + 锁清理 + 预留清理 + 队列取消 → 一次 transition → Emit。
4. `GateTransfer`：逐件移动但只标记 zone → 一次 transition → EmitGate。
5. 测试：Locked/Aborted/Delivered/GateOpened 各只产生一次/区通知；Partial 明细不变；拒绝零副作用。

实施结果：`Lock/Abort/Deliver/GateTransfer` 已各自包在单个 transition；`Lock` 先完成 jar、操作关联、液体预留三项预检，再在 transition 内分配 id 并应用写入；`GateTransfer` 的 Partial 路径仍保留（已移动部分提交后转失败）。测试新增 `LockPublishesOneChangeForTheResourceZone`、`GatePublishesOneChangeForTheResourceZone`，`ExecutionStepTests` 的 Partial 注入测试改为“通知只见已提交状态”。

验收：170 tests 全绿；新增通知计数测试；`World.Version` 增量稳定。

### Stage 4：Scheduler/Queue/Monitor 收口（已完成）

1. `WorldScheduler.Tick` 的 `TryExecuteHead` 包在 `RunTransition(QueueExecute)` 中。
2. 删除 `WorldMonitor.TryStart`；测试改用 `Execution.Create` 或 Scheduler。
3. 明确队列不参与 World.Version；docs/21 更新。
4. 测试：调度器每轮最多一个提交动作；队首应用一次/区通知；Monitor 只读。

实施结果：`WorldScheduler.Tick` 的 `TryExecuteHead` 已包在 `RunTransition(QueueExecute)`；`WorldMonitor.TryStart` 已删除，测试改由 `WorldMonitorTests.TryRun` 显式编排（生产由 Scheduler 启动）；队列明确为执行局部协调状态，不参与 `World.Version`。

验收：Scheduler 测试全绿；`WorldMonitor` 无写方法；grep 无 `TryStart` 生产调用。

### Stage 5：核心契约测试与文档封版（已完成）

1. 在 `WorldAuthorityTests` 中补契约断言：拒绝零通知、一次提交/区、观察者重入、异常隔离、Seal 边界、NextExecutionId 仅在 transition 内分配。
2. 更新 docs/14/15/16/17/19/20/21：
   - 统一 Atomic Step / Primitive Transition 术语；
   - 标记 E2-H/E2-I/E2-J 实施状态；
   - 记录未实施项（TransitionCount/WorldSequence/全局日志）。
3. 最终验证：Release 0 warning、全量 tests、Web 冒烟、`git diff --check`。

实施结果：契约断言集中在 `WorldAuthorityTests`（Seal 孤儿预留、拒绝锁不推进 id/版本、Lock/Gate 每区一次通知、观察者重入、计数、PT-02 未取队列结果、PT-19 Commit 后禁改、PT-20 拒绝路径已登记变更即程序错误、PT-21 Peek 不推进、PT-22 异常不提交编号、PT-23 成功才提交）；文档同步到 14/15/20/21/00/03/README。保留差异：`World` 单区命令仍走 `Execute` 而非 `RunTransition`、拒绝原因细分未做、Partial 只保留防御性代码路径。

验收：所有阶段证据可追溯；不再有“CI 试错代替设计”的记录。

### 7.6 E2-I：Lock 提交边界收敛（2026-12-04）

基线问题（对应 §3.2 与用户复核）：

- `Execution.Lock` 在进入 `RunTransition` 之前就调用 `NextExecutionId()`，失败锁会消耗编号；
- `LinkOperationTargets()` 在 `ApplyLockedJars()` 之后才执行，异常时已写 jar 锁；
- `ReservePlanLiquid()` 在循环中边计算边写入，失败路径依赖 scope 外的 `ReleaseLocked()` 补偿，可能产生额外区版本/通知。

本批修改：

1. `Execution.Lock` 的顺序改为 `PlanLockInitialJars()` → `LinkOperationTargets()` → `PlanLiquidReservations()` → `RunTransition(ExecutionLock)`。
2. `PlanLiquidReservations()` 只读计算每个区/类型的预留份额，验证类型与可用量；不写 Zone、不分配编号。
3. 编号在 transition body 内、首次写入前取候选值（`PeekNextExecutionId`，不递增）；`WorldTransitionScope.AssignExecutionId(id)` 把它登记到本次提交，成功提交时才由 `World.CommitExecutionId` 推进计数器。
4. `ApplyLockedJars(scope)` 写 jar 锁并 `MarkLockedZones(scope)`；`ApplyPlannedReservations(scope)` 应用预检过的份额。
5. 写入阶段异常在 body 内 `ReleaseLocked(scope)` 清理，`RunTransition` 不 Commit/Publish；外部看不到半提交。
6. 预检失败不消耗编号、不递增 `World.Version`、不通知；`RejectedLockDoesNotAdvanceExecutionId` 同时断言版本不变。
7. 编号在写入阶段异常时也不消耗：`FailedTransitionDoesNotCommitPeekedExecutionId` 直接让 body 抛异常，随后 `PeekNextExecutionId` 仍返回原编号；`SuccessfulTransitionCommitsAssignedExecutionId` 验证成功提交才推进。
8. PT-02/19/20 补独立测试：未取队列结果阻止 Seal；Commit 后 `MarkChanged` 抛；拒绝路径已 `MarkChanged` 触发零副作用程序错误。

保留边界：`WorldTransitionScope` 仍不是回滚机制；它依赖“可失败条件在写入前预检”的调用契约。`GateTransfer` 的 Partial 路径仍允许已移动部分提交，异常风险由“逐件转移 + 失败转失败路线”约束，后续如需更强保证应另立设计。

验收：Release Build 0 warning；170 tests / 0 failed；`docs/21` 与本节同步。写入阶段异常路径仍属防御性保证：单线程正常业务路径在预检后不再产生业务拒绝，测试覆盖的是“异常不提交编号/不发布”的 scope 契约，不是逐资源补偿的注入验证。

### 7.7 E2-J：执行编号提交语义收敛（2026-12-04）

基线问题（用户复核 E2-I）：

- E2-I 虽把取号移进 transition，但 `NextExecutionId()` 仍是 `++_executionCounter`，取号即递增；
- 写入阶段若抛程序异常，资源可在未提交 scope 内清理，但计数器已前进，编号出现不可解释的空档；
- 这使“提交原子性”只覆盖世界状态，不覆盖执行编号。

本批修改：

1. `World.NextExecutionId()` 拆为 `PeekNextExecutionId()`（只读返回 `_executionCounter + 1`）与 `CommitExecutionId(int)`（校验后推进计数器）。
2. `Execution.Lock` 在 transition body 内取候选编号并 `scope.AssignExecutionId(id)`，用该编号写 jar 锁/预留。
3. `RunTransition` 仅在 body 返回成功且 `scope.HasAssignedExecutionId` 为真时调用 `CommitExecutionId`，随后才 `scope.Commit()` 与 `Publish`。
4. 预检失败不取号；写入阶段异常不提交 scope，因而也不推进计数器。
5. 新增测试：`PeekDoesNotAdvanceExecutionId`、`FailedTransitionDoesNotCommitPeekedExecutionId`、`SuccessfulTransitionCommitsAssignedExecutionId`。

语义边界：

- 编号连续只承诺“成功提交的执行按 1,2,3... 递增”；失败/异常不消耗编号。
- `scope` 仍不是回滚机制；写入阶段异常的资源恢复来自 `Execution.Lock` 的 `ReleaseLocked(scope)`，编号回滚来自“未提交即不 CommitExecutionId”。
- 如果 `Publish` 在提交后抛异常，编号已提交；这是“已提交状态 + 观察失败”的边界，不属于编号回滚范围。

验收：当前 185 tests / 0 failed；零 warning；`WorldAuthorityTests` 21 facts（含 P0/P1/P2 5 个）；PT-21/22/23 独立通过。

---

## 8. 测试矩阵

| ID | 场景 | 期望 |
|---|---|---|
| PT-01 | Seal 时 zone 有孤儿预留 | `InvariantViolation`，`_sealed=false`，状态/通知不变 |
| PT-02 | Seal 时队列有 pending result | `InvariantViolation`，零副作用 |
| PT-03 | Seal 通过后 BootstrapAddJar | `WorldSealed`，零写入 |
| PT-04 | 观察者回调调用 `TryAddJar` | `ReentrantMutation`，外层提交完成 |
| PT-05 | 观察者回调抛异常 | 领域状态不变，ObserverErrors 记录，其他观察者继续 |
| PT-06 | 单区 `TryAddLiquid` 成功 | 该区 Changed 恰好 1 次 |
| PT-07 | 跨区 `TryTransferJar` 成功 | 源/目标各 1 次，顺序固定 |
| PT-08 | 跨区转移目标容量不足 | 两侧状态/版本/通知均不变 |
| PT-09 | 单区 primitive 拒绝 | scope 无 changed，零通知 |
| PT-10 | 一次 Lock | 每个锁定区 Changed 恰好 1 次；StepCount 不变 |
| PT-11 | 一次 Abort | 每个涉及区 Changed 恰好 1 次；预留清零 |
| PT-12 | 一次 GateOpened | 每个涉及区 Changed 恰好 1 次；Partial 明细正确 |
| PT-13 | 一次 Deliver | Order/源区 Changed 各 1 次；锁/预留清零 |
| PT-14 | 工作台操作应用 | 所属区 Changed 恰好 1 次 |
| PT-15 | 队列 Enqueue | `World.Version` 不变（明确边界） |
| PT-16 | 队列 TryExecuteHead | 所属区 Changed 恰好 1 次 |
| PT-17 | `WorldMonitor` 无 `TryStart` | 编译期/反射断言不存在写方法 |
| PT-18 | `PeekNextExecutionId` 不可从外部调用 | 编译期（internal）；Core 外不可见 |
| PT-19 | 提交后 scope 再 MarkChanged | 抛 `InvalidOperationException` |
| PT-20 | 拒绝路径 scope 已标记 | 抛程序错误（测试夹具构造） |
| PT-21 | `PeekNextExecutionId` 连续调用 | 返回同一编号，不推进计数器 |
| PT-22 | transition body 抛异常且已登记编号 | 不提交编号、不发布、下一编号不变 |
| PT-23 | transition 成功且已登记编号 | 提交后计数器推进到该编号 |

> 本矩阵是验收设计清单，不是“每行一个独立测试方法”的承诺。当前 `WorldAuthorityTests` 已定向覆盖 PT-01/02/03/04/05/10/12/17/18/19/20/21/22/23；PT-11/13/16 的单次通知由批量实现与既有生命周期/调度测试间接覆盖；PT-06/07/08/09/14/15 由 `WorldMutationBoundaryTests`、`ZonePrimitiveTransitionTests`、`WorkbenchReservationAtomicityTests` 等既有测试覆盖。文档不把间接覆盖表述为逐条已验证。

---

## 9. 风险与未决问题

### 9.1 风险

| 风险 | 影响 | 缓解 |
|---|---|---|
| 测试大量直接调用 Zone primitive | Stage 2 需要改很多夹具 | 提供 internal `TestTransition` 辅助；分批迁移 |
| 执行编号 API 可见性变化 | 目前只有 Execution 使用 | `PeekNextExecutionId`/`CommitExecutionId` 保持 internal；grep 确认无外部调用 |
| 通知批量化改变 `World.Version` 增量 | 现有测试可能断言次数 | 先补测试，明确“变更计数”语义；不承诺 transition 次数 |
| 预检与写入分离导致重复校验 | 代码量增加 | 提取 `Can...` 只读 helper；确保预检和 Apply 使用同一规则 |
| Gate 作为单个 transition 与 docs/14 术语冲突 | 文档不一致 | 本文明确 Atomic Step/Primitive Transition 术语；同步更新 14/17 |
| 队列不参与 World.Version | UI 未来显示队列时缓存不更新 | docs/21 明确边界；需要时加 QueueVersion |

### 9.2 未决问题

1. **Seal 是否必须零预留？** 建议是；初始化阶段不应存在任何执行预留。若未来允许“预置预留”，需要单独设计“初始化执行”概念，不应悄悄放开。
2. **Gate 是一个 transition 还是 N 个？** 建议一个；与 GateOpened 事件一致。若未来需要逐件审计，用 `JarMoves` 明细，不逐件通知。
3. **队列是否算世界状态？** 建议不算；它是 Workbench 持有的执行协调状态。只有 UI 投影时才需要独立版本。
4. **是否保留 `WorldCommandResult` 名称？** 建议保留；它已经是公开契约。内部 primitive 复用同一类型，不新增 `PrimitiveResult`。
5. **`WorldMonitor.TryStart` 删除还是标 Obsolete？** 建议删除；只有测试使用，生产已用 Scheduler。若外部有消费者，再加独立 Legacy runner。
6. **是否增加 `TransitionCount`？** 建议不加；docs/17 明确“没有就不应凑字段”。`StepCount`/`EventCount`/`Cost` 已能表达不同层次。
7. **`World.Version` 是否改为每 transition 一次？** 建议不；它是区级变更计数，Monitor 用它做缓存键。跨区两次递增是预期，不应重载为 transition 计数。

---

## 10. 验收标准

本轮（文档）验收：

- [x] 本文档记录基线、入口、写入路径、差异与行号。
- [x] 覆盖用户点名的四个问题：Seal 预留、NextExecutionId、Primitive Transition、WorldMonitor.TryStart。
- [x] 给出统一契约、阶段、结果模型、通知模型、Seal/NextExecutionId/队列/Monitor 边界。
- [x] 给出方案比较、迁移阶段、测试矩阵、风险与未决问题。
- [x] 审计轮未修改源码；155 tests 基线保持不变（实施后见 §0.1）。

实施验收（Stage 1–5）：

- [x] Seal 拒绝孤儿预留；待取结果缓存检查已实现，PT-02 已有独立夹具，失败零副作用。
- [x] `NextExecutionId` 不再是 public 写入口；`PeekNextExecutionId` 只读取号，`Execution.Lock` 预检后登记，`RunTransition` 成功提交时 `CommitExecutionId` 才推进；预检失败、写入异常均不消耗新 id。
- [~] 跨对象运行期写路径经 `World.RunTransition`；单区命令仍走 `World.Execute`（已满足每区一次通知），拒绝路径零写入/零通知。
- [x] 一次逻辑转移对每个 changed zone 最多通知一次，顺序固定。
- [x] Execution Lock/Gate 的通知次数可被测试精确断言；Abort/Deliver 由批量释放实现与既有生命周期测试间接覆盖，未建独立计数夹具。
- [x] `WorldMonitor` 无写入口；生产通过 Scheduler，测试通过显式编排。
- [x] 队列边界在 docs/21 明确；若投影则使用独立版本。
- [x] 全量 tests 全绿、Release 0 warning、Web 冒烟通过。
- [~] docs/14/15/16/17/19/20/21 已同步；`World` 单区命令仍走 `Execute`、拒绝原因细分与 Partial 防御路径保留为差异。

---

## 11. 附：关键源码索引

| 主题 | 文件:行 |
|---|---|
| `Seal` | `src/JarSystem.V3.Core/Domain/World.cs:61` |
| `ValidateForSeal` | `src/JarSystem.V3.Core/Domain/World.cs:376-441` |
| 预留零检查 / 结果缓存检查 | `src/JarSystem.V3.Core/Domain/World.cs:394-401`、`:431-434` |
| `PeekNextExecutionId` / `CommitExecutionId` | `src/JarSystem.V3.Core/Domain/World.cs:508-522` |
| `Execute` 重入守卫 | `src/JarSystem.V3.Core/Domain/World.cs:279` |
| `RunTransition` / `Publish` | `src/JarSystem.V3.Core/Domain/World.cs:310`、`:364` |
| `Zone.NotifyChanged` | `src/JarSystem.V3.Core/Domain/Zone.cs:25` |
| `Zone.TryReserveLiquid` | `src/JarSystem.V3.Core/Domain/Zone.cs:122` |
| `Zone.TryApplyWorkbenchOperation` | `src/JarSystem.V3.Core/Domain/Zone.cs:158` |
| `Zone.TryTransferJarTo` | `src/JarSystem.V3.Core/Domain/Zone.cs:261` |
| `Zone.TryTransferLiquidTo` | `src/JarSystem.V3.Core/Domain/Zone.cs:298` |
| `Zone.TryTransferReservedLiquidTo` | `src/JarSystem.V3.Core/Domain/Zone.cs:332` |
| `Zone.TryDeliverJars` | `src/JarSystem.V3.Core/Domain/Zone.cs:423` |
| `Execution.Lock` / `GateTransfer` / `ReleaseLocked` | `src/JarSystem.V3.Core/Solving/Execution.cs:468`、`:690`、`:978` |
| `Workbench.TryApply` | `src/JarSystem.V3.Core/Domain/Workbench.cs:192-239` |
| `Queue.Enqueue` | `src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:63` |
| `Queue.TryExecuteHead` | `src/JarSystem.V3.Core/Domain/WorkbenchOperationQueue.cs:73` |
| `Execution.Lock` | `src/JarSystem.V3.Core/Solving/Execution.cs:455-481` |
| `Execution.LockInitialJars` | `src/JarSystem.V3.Core/Solving/Execution.cs:487-559` |
| `Execution.ReservePlanLiquid` | `src/JarSystem.V3.Core/Solving/Execution.cs:561-603` |
| `Execution.GateTransfer` | `src/JarSystem.V3.Core/Solving/Execution.cs:650-730` |
| `Execution.Deliver` | `src/JarSystem.V3.Core/Solving/Execution.cs:855-892` |
| `Execution.Abort` | `src/JarSystem.V3.Core/Solving/Execution.cs:350-367` |
| `Execution.ReleaseLocked` | `src/JarSystem.V3.Core/Solving/Execution.cs:894-908` |
| `Execution.Emit` | `src/JarSystem.V3.Core/Solving/Execution.cs:944-960` |
| `WorldMonitor.TryStart` | `src/JarSystem.V3.Core/Solving/WorldMonitor.cs:46-77` |
| `WorldScheduler.TryStart` | `src/JarSystem.V3.Core/Solving/WorldScheduler.cs:47-63` |


## 12. 当前分支实现补充（2026-12-06）

本文原审计结论“单区资源命令仍走 Execute”属于旧基线结论。当前 `v3/event-model-contract` 已完成以下收敛：

1. World 的 Jar/Liquid Add、Remove、Transfer 及 Workbench 身份寻址命令统一经过 `RunTransition`。
2. 私有 `World.Execute` helper 已删除；运行期资源命令只有统一提交边界。
3. `World.ObserveCommits` 向外提供不可变 `WorldCommitRecord`，每个成功提交包含提交后资源快照。
4. Scheduler 的 QueueExecute 提交带 ExecutionId。
5. 观察帧是只读检查资料；它不意味着全局事件存储、Event Sourcing、历史恢复或时间回滚。

对应测试见 `WorldCommitStreamTests.ResourceCommandsAndTransfersArePublishedAsOrderedWorldCommits`、`WebProjectionTests.CommitFramesUseTheExactSnapshotCapturedAfterEachWorldCommit`。本文的历史设计过程保留，当前状态以本节和 `docs/19`、`docs/23` 为准。