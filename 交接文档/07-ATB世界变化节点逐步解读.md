# 07 一次 ATB 对战中，世界变化节点都发生什么

> 面向接手者的可读解读。把"一个 tick 跳动后发生什么"和"进入行动回合后发生什么"拆到代码级。
> 依据：`next/src` 的 `AuthoritySession.cs`、`KernelMatch.cs`、`TimingReconciler.cs`、`TimingContext.cs`、`ActionPipeline.cs`、`ActionContext.cs`、`BaselineActions.cs`、`KernelEvents.cs`、`CharacterDomain.cs`、`V3DomainBackend.cs`、`AuthorityProjector.cs`、`LocalDuelService.cs`、`LocalDuelLoop.cs`。
> 只描述**当前代码事实**；数值与玩法（DG5）不在本文范围。行号是阅读时的定位提示，以源码为准。

---

## 0. 先建立一张地图：谁持有事实，谁在推进

一场对战里有四个角色，理解节点变化前先记住它们的分工：

| 角色 | 持有 | 不持有 | 代码 |
|---|---|---|---|
| **宿主驱动器** | 调度节奏（何时发 tick、何时催控制器） | 任何规则判定 | `LocalDuelLoop`（专用线程）、`LocalDuelService.DriveAi` |
| **权威会话** | 唯一意图入口、公开修订号 `_publicRevision`、全局累计 tick `_globalTick`、控制器绑定/窥视审计、投影事件游标 | 玩法规则本身 | `AuthoritySession`（979 行协调中心） |
| **内核** | 回合/tick/读条/行动锁/HP/伤害/胜负；命令日志、RNG、内部事件 | 角色域资源、v3、任何 IO | `KernelMatch`（internal）+ `TimingReconciler` + `ActionPipeline` |
| **角色域** | 私有 v3 世界壳、模块实例、生产运行、订单监视读数、装配版本 | ATB 回合/位置/HP/行动锁 | `CharacterDomain` → `ICharacterDomainBackend` → `V3DomainBackend` → v3 `V3WorldSession` |

贯穿全文的两条铁律：

1. **命令在工作副本上跑，成功才原子提交。** `KernelMatch.Run`（503-523）先 `_state.Clone()` + `_rng.Clone()`，失败直接丢弃，revision 与事件日志不动。
2. **公开修订号只在"公开可观察的权威转移"上 +1。** `AuthoritySession.OnPublicCommandAccepted`（572-577）：`_publicRevision++` → `ProjectNewEvents()` → 更新会话状态。被拒绝的意图、重复意图、装配变化都不动它。

**宿主为什么是一根专用线程**：v3 会话线程亲和，`LocalDuelLoop` 把所有权威/v3 调用串行到 `atbduel-local-session` 线程，HTTP 请求只入队等待（`LocalDuelLoop.cs:41-60`）。所以下面所有节点都在同一线程上顺序发生，不存在并发交错。

---

## 1. 战斗开始（BeginBattle）

**触发**：宿主 `BuildSession` 提交 `IntentKind.BeginBattle`（`LocalDuelService.cs:143-150`）。

**权威侧校验**（`AuthoritySession.ProcessIntent` 391-436）：版本匹配 → `PlayerSlot` 与席位一致 → 席位已绑定 → 会话非 Closed/Paused → 意图类型已知 → `ExpectedRevision == _publicRevision`（乐观并发）。任何一项失败都返回结构化拒绝，不改状态。

**内核执行**（`KernelMatch.BeginBattle` 311-326）：
- `Phase: Setup → Battle`，`Round = 1`
- `TimingReconciler.StartRound`（15-28）：内核 `WorldTick` 归零、`StopTick=null`、`PendingUnitId=null`、单位按 Id 排序；`Progress.OnRoundStarted` 给每个单位重置 `Acted=false`、`Progress=0`、`TickTarget=BaseTick+武器修正`（`TimingContext.cs:68-81`）；发 `RoundStarted` 事件。
- `Reconcile(RoundStarted)`：若有单位已就绪则选一个 pending（开局一般无）。

**提交与投影**：`Run` 成功后 revision+1、命令入日志；权威 `OnPublicCommandAccepted` 把 `_publicRevision` +1，并让投影器记录状态、投影新事件。会话状态从 Setup 变 Active（`UpdateStatusFromKernel` 587-603）。

**信息变化**：`RoundStarted` 是公开事件，三类观看者都收到。此时角色域的资源细节、后备武器、订单读数**不在任何公开视图里**——只有拥有者自己的 `OwnUnits` 才有（`BuildOwnerUnit` 714-767）。

---

## 2. 一个 tick 跳动后到底发生什么（核心问题）

**前提**：`AuthoritySession.ProcessAdvanceTick`（459-484）确认会话 Active、`PendingUnitId == null`（行动窗口未开），才调 `_match.AdvanceTick()`。

内核 `AdvanceTick`（`KernelMatch.cs:328-361`）按顺序做这些事：

### 2.1 内核内（一次工作副本上的原子提交）

1. `HasEligible` 检查——没有可 tick 单位（都死了或都行动过）就拒绝。
2. **`battle.WorldTick++`**（回合内相对 tick，回合结算会归零）。
3. **`Progress.Advance`**：对每个 `!Dead && !Acted` 的单位，`Progress = min(Progress+1, TickTarget)`（`TimingContext.cs:83-94`）。已行动单位不再涨进度。
4. 发 `TickAdvanced(WorldTick, 每个单位的 Progress)`。
5. **`Reconcile(TickAdvanced)`**（`TimingReconciler.cs:34-74`）——这是收束中心，三种走向：
   - **有 pending 且仍合法** → 直接返回（行动窗口期间不推进）；若 pending 已失效则清空并发 `PendingCancelled`。
   - **有可 tick 单位且有就绪者**（`Progress >= TickTarget`）→ `ReadySelection.GetReady` 按 Id 排序；`SelectPending` 若多人同时就绪，用种子 RNG 抽一个并记 `RandomResolved`，再发 `ReadySelected`。**`PendingUnitId` 被设置，这就是"进入行动回合"的标志。**
   - **没有可 tick 单位** → `StopTickAndSettleRound`，触发回合结算（见 §6）。
6. 提交：revision+1、事件编号入日志、命令记录 `AdvanceTick`。

### 2.2 内核提交后：权威的跨回合桥

`AdvanceTick` 成功后调 `_tickEndObserver.OnTickEnded`（`KernelMatch.cs:355-358`）。这个 observer 就是 `AuthoritySession.TickBridge`（910-913），落到 `OnKernelTickEnded`（796-820）：

- **`_globalTick++`**：因为内核 `WorldTick` 每回合归零，而角色域生产需要单调递增的时间坐标，权威维护自己的累计 tick（`AuthoritySession.cs:798-802` 的注释明确写了这个理由）。
- 按单位 Id 稳定顺序，对每个未冻结角色域调 **`domain.OnWorldTickEnd(globalTick)`**。

### 2.3 角色域内（每个单位一次，稳定顺序）

`CharacterDomain.OnWorldTickEnd`（198-223）：

1. 冻结则跳过；`worldTick <= _lastWorldTick` 抛异常（单调性硬校验）。
2. `_lastWorldTick = worldTick`。
3. **生产推进**：对每个已安装且启用的 `ProducerModuleInstance` 调 `AdvanceProducer`（406-454）：
   - `ElapsedTicks++`；到 `IntervalTicks` 就重置并往缓冲加 `AmountPerCycle`（受 `BufferCapacity` 上限）；发 `ProducerProduced`。
   - 把缓冲逐个通过 `_backend.AddJar` 或 `AddLiquid` 送进 v3 世界壳；容量满则 `blocked`，发 `ProducerDeliveryBlocked`，**缓冲留在域内等下个 tick**（这就是"挤压"的正常表现，不是 bug）。成功交付发 `ResourceDelivered`。
   - v3 侧 `V3DomainBackend.AddJar/AddLiquid`（82-105）把 atb 的形状/液性翻译成 `V3JarType`/`V3Liquid`，向 `V3Zone.Resource` 提交命令——**外部生成的资源只能走命令进 Core**。
4. **监视刷新**：`RefreshMonitors(WorldTickEnd)`（456-485）。对每个已安装启用的订单模块调 `_backend.PreviewOrder`，得到一个读数 `OrderMonitorReadout`，带 `ReadoutStamp(_lastWorldTick, _assemblyVersion, backendVersion)`；发 `OrderMonitorRefreshed`。

### 2.4 权威收尾与信息变化

回到 `ProcessAdvanceTick`：`SyncLifecycle()`（779-794）检查内核中死亡/不存在的单位，把对应角色域 `Freeze("unit-died")`；然后 `OnPublicCommandAccepted()` → revision+1、投影新事件。

**投影后的信息差异**（`AuthorityProjector.cs`）：

| 事实 | Player0 | Player1 | 观战 |
|---|---|---|---|
| `TickAdvanced` / `ReadySelected` / `ActionConsumed` | 公开 | 公开 | 公开 |
| `RandomResolved`（RNG 细节） | **不投影** | **不投影** | **不投影** |
| 生产事件、订单读数刷新、资源数量 | 只在拥有者 `OwnUnits` 视图 | 只在拥有者视图 | 无 |
| `PendingUnitId`、`Progress`、`Horizon` | 快照公开字段 | 同 | 同 |

`ReadySelected` 只发"选中了谁、几个就绪、是随机还是顺序"（93-101），随机抽取的索引本身不泄漏。每个观看者的事件流独立连续编号（`Add` 316-324），隐藏事件不占序号，所以**无法从序号空洞推断隐藏事实**。

> 小结：一次 tick = 内核推进读条 + 收束选 pending；内核提交后权威用累计 tick 驱动每个角色域生产与监视刷新；最后统一投影。**v3 调度 tick 在这一步完全不出现**——它只在订单行动窗口内部运行。

---

## 3. 进入行动回合后：完整复杂链路

当 `PendingUnitId` 被设置，世界在外层**冻结 tick**，进入行动窗口。下面的链路比 tick 复杂得多，分六段。

### 3.1 谁能行动、谁能看到什么

宿主驱动控制器：`InvokeController(seat)`（`AuthoritySession.cs:165-193`）为席位构建**该席位的合法投影** `BuildView(SeatViewer(seat))`，若该控制器显式允许窥视则另建对手视图并记一条 `_peekAudit`（176-182）。控制器只看投影产出 `IntentEnvelope`，经 `SubmitIntent` 回到唯一入口。宿主 PvE 夹具里 AI 走的就是这条同款路径（`LocalDuelService.DriveAi` 254-278），循环最多 2000 次直到它等待人类或被拒绝。

> 玩家/AI/远程/回放控制器共用同一接口；区别只在绑的是谁，不在规则（`07` §7.4）。

### 3.2 提交合法性：权威侧 10 道门

`ProcessSubmitPlan`（486-547）依次校验：计划非空且步骤合法 → 会话 Active → `PendingUnitId` 存在（`NoPendingActor`）→ **pending 的单位属于提交席位**（`NotYourTurn`）→ 步骤结构完整。然后 `KernelMatch.SubmitPlan`（374-409）走 `ActionPipeline.CheckSubmission`。

### 3.3 行动管线：提交检查 → 预览 → 执行

`ActionPipeline`（`ActionPipeline.cs`）用**同一套注册动作定义**做三件事：

- **提交检查 `CheckSubmission`（54-152）**：逐步查动作是否注册、能力/模块是否可用、锁槽是否重复（`LockAlreadyUsed`）；再在**状态克隆**上做合法性检查——准备步（Prep）先查，交战步（Combat）会在克隆上先跑前置准备步的效果再查（128-134），保证"先换位再攻击"这类计划按序复核。返回第一个拒绝。
- **预览 `PreviewPlan`（154-218）**：在克隆上逐步 `CheckLegality` + `Resolve` 记录 `PreviewEffect`。**预览禁止访问 RNG、禁止发内核事件**（`ActionContext.Rng` 40 行、`Emit` 42-50 行），所以预览不会消耗随机性、不污染事件流。
- **执行 `Execute`（220-274）**：在真实工作副本上逐步再校验一次；每一步合法才发 `ActionStepExecuted` 并 `Resolve`。**执行期条件已变就发 `ActionSkipped` 跳过该步，整份计划不回滚**（这是"预测 vs 事实"的落点）。

### 3.4 五个基线动作各自改变什么

`BaselineActions.cs`：

| 动作 | 锁槽 | 执行效果 | 发的内核事件 |
|---|---|---|---|
| `prep.swap` | Prep | 与相邻友军换位 | `UnitsSwapped` |
| `prep.switch` | Prep | 当前/后备武器互换，更新 `WeaponTickModifier`，揭示单调 | `WeaponSwitched` |
| `combat.attack` | Combat | 按武器模式（单体/群/随机）逐个 `ApplyDamage`；随机模式用 RNG 选目标 | `DamageDealt`、可能 `UnitDied`、`RandomResolved` |
| `combat.skill` | Combat | 按技能效果伤害/治疗，**消耗当前武器、后备晋升** | `DamageDealt`/`Healed`/`UnitDied`、`WeaponConsumed` |
| `combat.order` | Combat | **无目标、不绑武器**，通过 `IOrderActionPort` 触发内嵌 v3 订单宏 | `OrderActionResolved` |

伤害/治疗由 `ActionContext.ApplyDamage/ApplyHeal`（87-129）统一处理：HP 裁剪、置死亡标记、发事件。

### 3.5 订单行动：行动窗口内的 v3 宏（最复杂的一段）

`combat.order` 是全链路里唯一跨到 v3 的动作，走一条多层复核链：

1. **内核侧合法性**（`CombatOrderAction.CheckLegality` 359-393）：必须无目标、`IOrderActionPort` 存在、`OptionId` 给出订单实例、`OptionVersion` 给出读数令牌；调 `port.PreviewOrder`。任何不满足映射成 `OrderSelectionRequired` / `OrderReadoutRequired` / `OrderReadoutStale` / `OrderInfeasible` 等拒绝码。
2. **桥接**（`AuthoritySession.OrderBridge` 915-977）：`PreviewOrder` 调 `CharacterDomain.PreviewOrderAction`（286-335）——这里做**读数令牌一致性复核**：
   - 令牌解析出的 `ReadoutStamp` 必须等于当前该订单读数的 stamp，否则 `ReadoutStale`；
   - 再用后端 `PreviewOrder` 权威重查，`BackendVersion`/可行性/总罐数/成本任一与读数不符也算 `ReadoutStale`。**派生读数永不被盲目信任。**
3. **执行**（`ExecuteOrderAction` 342-371 → `ExecuteOrderMacro` 230-279）：冻结/模块/生命周期状态复核 → 后端预览 → `_backend.ExecuteOrder(order.Definition, maxSchedulerTicks)`。
4. **v3 内部宏**（`V3DomainBackend.ExecuteOrder` 192-292）：`StartOrder` → 循环 `AdvanceTick()` 至多预算次 → `Blocked`/预算耗尽则 `AbortExecution` 清理锁、预留、队列（已提交的物理变化不回滚）→ 映射成 atb 的 7 种 `OrderMacroOutcome`。
5. **回到角色域**：`_lifecycle.RecordOutcome` 记录终局；发 `OrderMacroCompleted` 内部事件；`RefreshMonitors(OrderExecuted)` 重算读数（资源已被消耗，可行性/成本会变）。
6. **回到内核**：`CombatOrderAction.Resolve`（395-424）发 `OrderActionResolved` 内核事件。

**信息变化的关键**：`AuthorityProjector.ProjectOne` 的 `OrderActionResolved` 分支（211-237）——所有观看者都看到"某角色执行了订单、结果是什么"，但**订单实例 Id、交付罐数、总成本、事件数只在拥有者视图里**（220-230）。对手只知道发生了订单行动及其大类结局，不知道具体订单与产出细节（除非 Q3/Q11 的可见性玩法后续改变它）。

### 3.6 行动收尾

`KernelMatch.SubmitPlan`（389-398）：执行完效果管线后，`Consumption.CompleteAction` 把行动者 `Acted=true`、`Progress=TickTarget`（`TimingContext.cs:151-158`），发 `ActionConsumed`，清 `PendingUnitId`，再 `Reconcile(ActionResolved)`——可能选出下一个 pending，或进入回合结算。权威侧 `SyncLifecycle` + `OnPublicCommandAccepted` 收尾。

> 小结：行动回合 = 唯一入口校验 → 管线提交复核 → 克隆预览 → 真实执行（逐步复核、失效跳过）→ 效果事件 → 行动消耗 → 收束。**订单行动把 v3 宏整段塞进这个窗口内，宏的 tick 不推进外层 WorldTick。**

---

## 4. 装配变化（不是动作）

装载/卸载/启用/禁用模块走 `AuthoritySession.InstallModule` 等（298-320），不是 player intent：

1. `CharacterDomain.Install`（108-140）：工作台模块会调 `_backend.InstallWorkbench` 在 v3 里创建并挂载（`V3DomainBackend.cs:107-155`，先查槽位占用，避免不可回滚的孤儿工作台）；生产器重置累积；`CommitChange`（487-495）让 `_assemblyVersion++`、记变更、发 `AssemblyChangedDomainEvent`，并**立即 `RefreshMonitors(AssemblyChanged)`**。
2. `KernelMatch.CommitAssemblyChange`（463-479）：内核让装配版本 +1、发 `AssemblyChanged` 事件。**注意它不触发 `Reconcile`**（456-462 注释）——装配变化不占行动、不占锁、不改时序。
3. 投影（`AuthorityProjector.cs:239-251`）：`AssemblyChanged` **只发给拥有者**，其他观看者连占位事件都没有、也不占序号。权威 `ApplyAssemblyChange`（357-387）里明确不增公开修订号（384 行注释）。

---

## 5. 死亡与冻结

- 行动中 `ApplyDamage` 置 `Dead` + 发 `UnitDied`（`ActionContext.cs:103-108`）。
- 权威 `SyncLifecycle`（779-794）在每个命令后把死亡单位对应的角色域 `Freeze("unit-died")`；`CharacterDomain.Freeze`（377-393）停生产/刷新/装配，但**不改写内嵌 v3 世界**（ADR-0002/Q8 默认）。
- 单位真正从战场移除发生在回合结算的 `DefeatCleanup` 阶段（见下）。

---

## 6. 回合结算（五个固定阶段）

当 `Reconcile` 发现没有可 tick 单位，`StopTickAndSettleRound`（`TimingReconciler.cs:76-86`）设 `StopTick=WorldTick`，`RoundSettlementPipeline.Execute`（118-190）按固定顺序跑五阶段：

1. **TickStopped**：先发 `RoundEnded`，再按注册顺序跑该阶段 hooks。
2. **DefeatCleanup**：移除所有死亡单位，发 `UnitRemoved`。
3. **Compaction**：存活单位向敌方补位（P0→格 3/2/1，P1→格 4/5/6，保持相对顺序），发 `UnitAdvanced`（141-164）。
4. **VictoryResolution**：`DefaultRoundOutcomePolicy.Resolve`（`TimingContext.cs:166-184`）判胜负；非 Ongoing 则 `Phase=GameOver`、发 `GameEnded`，管线终止。
5. **NextRoundStart**：`Round++`、`StartRound`（重置世界 tick 与进度）、跑 hooks，返回后调用方再 `Reconcile(RoundStarted, allowSettlement:false)` 选一次 pending，且**不再连锁结算**（83-84）。

每个阶段都有 `IRoundSettlementHook` 扩展点，按 `Order` 再按注册顺序执行（192-203）——这是"tick 末尾扩展管线"的落点（07 §5.2）。

---

## 7. 一条完整示例轨迹（宿主夹具，种子 20261218）

`LocalDuelService` 的夹具：P0 人类单位 Id1（格 3、BaseTick 2、HP6），P1 AI 单位 Id2（格 4、BaseTick 3、HP6），双方同构装生产器/工作台/订单（`LocalDuelService.cs:126-158,164-179`）。

```
BuildSession
  ├─ 创建 AuthoritySession → 两个角色域各建私有 v3 世界壳
  ├─ 安装起始模块（装配变化：只拥有者可见，不改公开 revision）
  ├─ 绑定 LocalHumanController / BaselineAiController
  └─ BeginBattle → RoundStarted(Round=1)，Phase=Battle，revision+1

AdvanceTick #1
  ├─ 内核 WorldTick=1；两单位 Progress 各 +1（1/2 与 1/3）
  ├─ TickAdvanced(1) 公开
  ├─ 权威 _globalTick=1 → 两域 OnWorldTickEnd(1)
  │    ├─ 生产器累积；到间隔则 AddJar/AddLiquid 进 v3 Resource
  │    └─ 订单 PreviewOrder → 新读数 stamp(1, asmVersion, backendVersion)
  └─ Reconcile：尚无人就绪（1<2、1<3）→ 无 pending

AdvanceTick #2
  ├─ WorldTick=2；P0 Progress=2（达标 TickTarget=2），P1=2(<3)
  ├─ ReadySelected(P0) 公开 → PendingUnitId=1 → 进入行动窗口
  ├─ 权威 _globalTick=2 → 两域生产+刷新（P0 读数 stamp 变 2）
  └─ 外层 tick 冻结，等待 P0 提交计划

P0 提交 combat.order（带订单 Id 与 stamp=2 的令牌）
  ├─ 权威 10 道门 → 内核 CheckSubmission → 管线逐步校验
  ├─ OrderBridge → CharacterDomain.PreviewOrderAction：令牌一致 + 后端重查一致 → Feasible
  ├─ Resolve → V3DomainBackend.ExecuteOrder：StartOrder → 内部 v3 tick 若干 → Delivered/Blocked/...
  ├─ 角色域记录终局 + 刷新读数（资源已消耗）；内核发 OrderActionResolved
  ├─ 投影：所有人看到"P0 执行订单+结局"，只有 P0 看到订单 Id/罐数/成本
  ├─ Consumption：P0 Acted=true，Pending 清空，Reconcile → 选下一个 pending 或结算
  └─ DriveAi：AI 经同一 InvokeController→SubmitIntent 路径行动

（重复 tick/行动，直到某方 HP 归零 → 回合结算 DefeatCleanup 移除 → VictoryResolution 定胜负 → GameEnded）
```

---

## 8. 读代码时最容易踩的三个坑

1. **内核 `WorldTick` ≠ 权威 `_globalTick`。** 前者每回合归零，后者跨回合累计并驱动角色域。把 `WorldTick` 当全局时间用会错（`27` §3.2）。
2. **读数令牌是派生缓存，不是事实。** 提交订单时必须 stamp 一致 + 后端重查一致才放行（`PreviewOrderAction` 303-324）；装配一变 stamp 就失效。
3. **拒绝/重复不产生任何副作用。** `SubmitIntent` 的幂等指纹（235-250）、内核的克隆提交（503-523）、`RandomResolved` 不投影——都是"预测不落事实"的具体实现，不要把预览的 RNG/事件当已发生。

## 9. 一个提醒

本文描述的是**单机夹具内的确定性内循环**。真实网络、点击动画、装配玩法（Q3/Q11）、数值（DG5）都未实现或未定；"投影已消费"目前只到 Host-1 最小页面与 HTTP 黑盒测试，不等于真实玩家界面。引用本文结论前请回源码核对行号与当前版本。
