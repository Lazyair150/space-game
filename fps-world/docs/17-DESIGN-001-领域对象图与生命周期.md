# DESIGN-001：领域对象图与生命周期

状态：**接手后的第一份设计门槛产物（本轮新写；对应 15 号 §7 DESIGN-001）**
日期：2026-12-07
分支基线：`v3/event-model-contract` @ `bfbfeb5`（接手时重新查询）
适用范围：V3 Core / Contracts / Runtime、FPS Host、FPS Presentation。
上游依据：`fps-world/docs/15-…主次设计决策.md`、`fps-world/docs/16-…跨项目AI接手任务书.md`。
性质：本文只画**领域对象、关系、生命周期与命令归属**，不画窗口。窗口是 DESIGN-004/IMPLEMENT-002 的事。

> 本文所有"当前源码事实"均带 `文件:行号`，接手者必须回源码复核；本文不是免检结论。

---

## 0. 一句话领域模型

> 玩家**拥有**资源个体、工作台实例与技能石；玩家把工作台实例**安置**到 V3 安置位置、把技能石**安置**到有效执行关系并绑定**输入入口**；每次触发技能生成一次 **OrderDemand**，V3 求解出 **Execution** 并**锁定/预留**它实际选中的资源个体，推进到 **Delivered** 才授权 FPS 产生 **ActiveSkillEffect**。

任何 UI 只是这条链上权威状态与命令结果的投影。

---

## 1. 对象清单与权威归属层

| # | 对象 | 含义 | 权威层 | 是否带稳定身份 | 当前源码事实（复核点） |
|---|---|---|---|---|---|
| O1 | ResourceZone | 持有散装液 + Jar，报告总量/可用/预留 | V3 Core | 区有位置身份，无个体无关 | `World.cs:57` `Resource = new Zone(...)` |
| O2 | **Jar（个体）** | 离散资源个体，有 Shape+Liquid（Element 属 FPS） | V3 Core | **缺（本设计要求补齐）** | `Jar.cs:5` 注释自陈"没有稳定业务身份"，仅 `Type`+`ExecutionId`（`Jar.cs:14-18`） |
| O3 | LiquidStock | 按液种计量的散装库存，与 Jar 不同类 | V3 Core | 按液种+Execution 记账 | `WorldCommitObservation.cs:71` `LiquidStocks` |
| O4 | WorkbenchTemplate | 配置模板/目录（Preset） | FPS Host | CatalogId | `WorkbenchCatalog.cs`；13 号 `13:55-57` |
| O5 | **WorkbenchInstance** | 可拥有的工作台实例，含容量/形状集/接受液性/内部存量/队列 | V3 Core | **有** WorkbenchId | `WorkbenchId.cs:11` Guid；`World.cs:43` `_knownWorkbenches` |
| O6 | **WorkbenchPlacement** | 实例→安置位置的安置关系 | V3 Core（位置）+ FPS（库→位置选择） | 位置身份 | 当前仅 Main/Secondary：`World.cs:986-987`；Runtime `V3WorldSession.cs:106-107` |
| O7 | SkillDefinition | 技能=可执行的需求模板 | FPS Host | 稳定 SkillId | 13 号 `13:13`；`SkillCatalog.cs` |
| O8 | **SkillStone（拥有权）** | 玩家是否拥有某技能 | FPS Host | 属 FPS，不入 V3 | FPS 现状仅有 `_ownsBeamSkillStone` 之类布尔（`GameSession.cs:130`），**缺独立拥有权对象** |
| O9 | **SkillPlacement** | 技能→承载的工作台/执行关系 | FPS Host（映射到 V3 路线） | 待定义 | 现状缺失，只有有序快捷栏 `GameSession.cs:22` `_skillSlotAssignments` |
| O10 | InputBinding | 快捷键→技能 的触发映射 | FPS Host/Presentation | 位置不是身份 | 现状 `_skillSlotAssignments` 混用了绑定与归属 |
| O11 | OrderDemand | 每次触发新建一次需求 | V3 Core | Execution 内含 | `OrderDemand.cs`；每次新建：13 号 `13:16-17` |
| O12 | **Execution** | V3 求解出的一次执行，锁资源、跑操作队列 | V3 Core | ExecutionHandle/Id | `Execution.cs`；`V3ExecutionHandle` |
| O13 | ActiveSkillEffect | Delivered 后才产生的战斗效果 | FPS Host | 效果实例 | 13 号 `13:18`；只有 Delivered 授权（`15:51`） |
| O14 | Character / RoleInventory | 角色、单激活液体槽等 FPS 规则 | FPS Host | 角色 Id | FPS 单液槽是 Host 规则，不得削弱 Core 多液种（`15:248`） |

**"缺"的三样（O2 Jar 稳定身份、O8 SkillStone 拥有权对象、O9 SkillPlacement）是本设计要求补齐的核心缺口。**

---

## 2. 关系：七个词必须严格区分（承 15 号 §2）

| 关系 | 作用对象 | 改变资源账本？ | 改变拓扑？ | 权威层 |
|---|---|---|---|---|
| 拥有 Own | Jar / WorkbenchInstance / SkillStone | 否 | 否 | Core(资源) / FPS(工作台库、技能库) |
| 安置 Place | WorkbenchInstance→位置；SkillStone→执行关系 | 否 | **是** | Core 位置事实 + FPS 选择 |
| 可用 Available | 单个 Jar / 液种 | 否（投影） | 否 | Core 投影 |
| 预检 Preview | 某 OrderDemand | 否 | 否 | Core 只读（`15:49`、`15:275`） |
| 锁定 Lock | **单个 Jar 个体** | 标记个体，不锁全库 | 否 | Core（`Execution.cs:661-667` 逐个 stamp） |
| 预留 Reserve | 散装液 按液种+数量+Execution | 记预留账 | 否 | Core（`Zone` 预留账本） |
| 消耗 Consume | Jar / 液 | **是** | 否 | 仅 V3 提交；仅 Delivered 触发效果（`15:51`） |

**硬约束（验收会逐条测）**：
- 一只 Jar 的需求只锁实际选中的那一只，其余仍可用（`15:69-70`）。
- 同一 Jar 不被两个 Execution 同时锁（`15:71`）。
- 液体预留 ≠ Jar 锁定，两套账（`15:73`）。
- 未 Delivered 不得产生效果（`15:51`/`15:276`）。

---

## 3. 三条主干生命周期

### 3.1 资源生命周期（Jar 个体）
```
生产(V3提交入账) → 在 ResourceZone 可用 → [被 Execution 锁定]
   → 终态：Delivered 消耗 / Canceled 释放 / Failed 释放（三者可区分，均不回滚已提交前缀）
                        │
                        └─ 输送带只是"入账后进入可取用区"的投影，不增减账本(15:28,98)
```
- 入账必须由 V3 成功提交驱动（`15:93`）；被拒/容量不足不得播放成功动画（`15:97`）。
- **Jar 稳定身份已落地（JAR-ID-001 / ADR-0005）**：Core `Jar.Id`（`JarId(Guid)`）权威持有身份，`JarResourceSnapshot.JarId` 使提交事实能指名"哪一只"，Runtime `V3JarId` 由该身份 1:1 派生，钉入身份后重放可复现（`JarIdentityTests`）。本文写作时记录的"Core 无 Jar 身份 / V3JarId 重放漂移"已被该实现推翻，保留此句作为变更痕迹。
- **剩余缺口**：FPS 仍直连 Core 而非经 Runtime（`FpsWorld.csproj` 只引用 Core），投影尚未完全按身份寻址 → PROJ-02。

### 3.2 工作台生命周期
```
创建实例(得 WorkbenchId, 进 KnownWorkbenches) → 属于"工作台库"(未安置仍存在)
   → 安置到某位置(Core AttachWorkbench, 改拓扑) → 被 Execution 占用 → 不可移动
   → 卸下(Detach, 不销毁实例与内部库存) → 回到库(身份与存量保留)
```
- 未安置仍存在：`World.cs:84-90` 身份查重不删除，`Zone.cs:192-199 Unbind()` 只清归属。
- 被占用不得经 UI 强移：Core 已拒绝被执行占用的 Detach（`World.cs:1125-1126` 依赖登记用于拒绝 Detach）。
- 现状缺口：安置位置只有 Main/Secondary（`V3WorldSession.cs:106-107`），"工作台库"在 Core 有实例集合但在 FPS 只是启动期全量拥有（`GameSession.cs:60-70`），无玩家级库管理命令 → GAP-WB-LIB。

### 3.3 技能生命周期
```
拥有 SkillStone → 安置 SkillPlacement(选承载工作台/执行关系) + InputBinding(快捷键)
   → 触发 → 新建 OrderDemand → V3 预检(只读) → Start 重新预检 → 求解 → Execution 锁定资源
   → 推进 → 终态三选一：
        ├─ Delivered → 产生 ActiveSkillEffect
        ├─ Canceled(宿主主动终止) → 不产生效果，释放锁/预留
        └─ Failed(业务失败) → 不产生效果，释放锁/预留，**不回滚**已提交步骤
```
- 五个概念必须分离：定义 / 拥有权 / 实例化配置 / 安置 / 快捷键（`15:40`）。
- 快捷键只是触发入口，不是 SkillId/OrderDemand/Execution 身份（`15:44`/`14:219`）。
- 三种终态必须可区分（ADR-0007 S6–S8）。旧实现把失败写成 Aborted，已由 PROC-02 拆出 `Failed`；失败不回滚已提交前缀——世界是刚体容器，半成品态是正常结果。
- **代价两套口径（ADR-0008 V8，PROC-04 已落地）**：预测口径 = `OrderReadout.PredictedCost` / `V3OrderPreview.PlannerCost`（"若按计划走完要花多少"）；事实口径 = `Execution.ActualCost` / `V3ExecutionSnapshot.ActualCost`（已发生事件代价合计）。计划是预测、执行是权威，两条轨迹会因变数分叉，界面必须分别标注「预计 / 实际」。
- 现状缺口：FPS 只有 `_skillSlotAssignments`（有序 string，`GameSession.cs:22`）+ 硬编码 `"pulse"/"beam"`（`GameSession.cs:129`），缺 O8 拥有权对象与 O9 安置关系 → GAP-SKILL。

---

## 4. 命令与事件归属（谁下发、谁响应）

| 命令 | 发起 | 经手 | 改变哪个权威状态 |
|---|---|---|---|
| 生产 Jar/液 | FPS 生产策略 | FPS→Runtime 命令 | Core ResourceZone |
| 安置/卸下工作台 | 玩家 | FPS→`Attach/DetachWorkbench` | Core 拓扑 + Workbench 归属 |
| 安置/卸下技能、设快捷键 | 玩家 | FPS Host 权威命令 | FPS Host（不伪造 V3 状态） |
| 预检技能 | 玩家/HUD | Runtime `PreviewOrder`（只读） | 不改任何账本 |
| 启动技能 | 玩家 | Runtime `StartOrder` | Core 建 Execution + 锁定/预留 |
| 推进 | 时间适配 | Runtime `AdvanceTicks` | Core 执行推进 |
| 效果结算 | Core Delivered 事实 | FPS Host 监听提交事实 | FPS ActiveSkillEffect |

**禁止**：Presentation 层实现消耗/锁定/预留/可行性/Execution 生命周期（`15:274`）；Presentation 持有第二份库存/锁定/执行账本（`16:76`）。
**现状偏差**：FPS `_flowFrames` 把 Core 快照整份复制成历史副本并直接被 SmokeTest 断言（`GameSession.cs:747-801`、`SmokeTest.cs:212-231`）——这是"第二份执行进度账本"的雏形，迁移 Runtime 后应改为按提交事实增量投影，不得据副本反推权威。

---

## 5. 目标对象关系图（文字版，供 DESIGN-002 逐项对照）

```
Player
 ├── owns ──> WorkbenchLibrary : { WorkbenchInstance* }        [FPS 权威库 + Core KnownWorkbenches]
 │                 └── placed-at ──> PlacementNode            [当前=Main/Secondary；目标=玩家可编辑节点]
 ├── owns ──> SkillLibrary : { SkillStone* -> SkillDefinition } [FPS 权威]
 │                 ├── placed-on ──> (WorkbenchInstance | 执行关系)  [O9, 缺]
 │                 └── bound-to ──> InputBinding(快捷键)             [O10, 位置非身份]
 └── ResourceZone : { Jar*(个体, 需稳定ID) , LiquidStock* }     [Core 权威]

SkillStone 触发 ──> OrderDemand ──(V3求解)──> Execution ──锁──> 选中的 Jar* / 预留 液*
                                                    └── Delivered ──> ActiveSkillEffect
```

---

## 6. 本设计对下游的硬要求（写入 DESIGN-002/003/004）

1. **GAP-JAR-ID**：O2 的稳定身份必须存在于 Core 且在重放中可复现，Runtime `V3JarId` 应由 Core Id 派生而非自造，输送带据此一一对应提交事实。
2. **GAP-WB-LIB**：工作台库要有玩家级"列出/安置/卸下/移动"命令，且改变 Core 权威拓扑；被占用实例的移动必须被拒。
3. **GAP-SKILL**：技能要拆出拥有权(O8)与安置关系(O9)，快捷键(O10)退化为纯触发映射。
4. 安置拓扑若超出现有 Main/Secondary，必须先有 Core/Runtime 演进 ADR + 测试，再动 UI（`15:134-137`/`15:160`）。

> 本文不主张"V3 已支持任意拓扑"，也不在 Host 伪造无限槽位；它只锁定对象与关系，把能力差距交给 DESIGN-002。
