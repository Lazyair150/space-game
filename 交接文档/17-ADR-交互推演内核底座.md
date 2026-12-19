# ADR：交互推演内核底座（G3 / 决策点 C）

> **已迁入正式 ADR（P5，2026-12-18）**：权威版本为 [`atb-demo/docs/adr/ADR-0009-interactive-simulation-kernel-base.md`](../atb-demo/docs/adr/ADR-0009-interactive-simulation-kernel-base.md)。本文件保留评审当时的全文作历史快照，不再作为改动依据；状态以下方正式版本为准。

- 状态：**草案，待评审**（本对话整理产出，放 `交接文档/`，未并入正式 ADR 目录）。评审通过后改"已批准"，方可作为改动依据。
- 日期：2026-12-18
- 决策状态：**待评审**；实现状态：**未实施**（本 ADR 先于任何代码改动）。
- 关联：`15` §6.1 决策 C（用户裁决）、`08` D5（可回溯推演）、`09` 决策点 C、`10` §G3（结构共享快照 + Git 式分支参照）、`14` 工作线 G3、`16` G2 单一推演器、`13` 决策一/二（atb 只加约束不加规则；预测 vs 事实）。

> 门禁说明：按 ADR-0009，本文批准前不得改源码；顺序为 评审契约 → 登记替代 → 写失败测试（先红）→ 实施 → 同步文档。
> 本决策不废弃任何既有结论：`08` D5、`09` 决策点 C、`15` §6.1 C 原本就指向"内核底座"，本文只是把它固化为可执行的接口契约。

---

## 1. 背景

`08` D5 识别的 G3 差距是"可回溯 ≠ 可交互回退"：

- `PreviewPlan` / `SubmitPlan` 是**一次性**接口：一次提交整份计划、一次返回整份预览。
- 推演中间态（每步后的公共参数快照：武器 `Current`/`Reserve`、位置 `Cell`、HP、Dead、Acted、进度）不对外暴露。
- 用户描述的"尝试—看预变化—回退一步—基于未来再推演"只能由外部自己在克隆上重建；内核没有把它做成一等能力。

G2（`16`）已经把判定规则收敛到 `ActionPipeline.Simulate` 一个来源：提交门、预览、执行都是它的消费者，`isPreview` 只切事件/RNG。这使 G3 不再需要重写规则——**G3 的唯一缺口是"逐步可调用的推演态"，不是判定逻辑**。

同时，V 线（`11`/`13`）已确立三条边界，G3 必须继承：预览是预测、执行是事实；外部生成/时序分叉不改写规则；拥有者私有的读数不进对手/观战投影。

## 2. 决策（用户裁决 C：只做内核底座）

### 决策一：本批次只做内核能力，不做 UI、不做公开契约

- 交付物是 `AtbDuel.Kernel` 内的 `SimulationSession` / `SimulationFrame` / `SimulationSnapshot` 三个 internal 类型，以及 `KernelMatch.BeginSimulation()` 内核入口。
- **不进** `AtbDuel.Contracts`，不改 `AtbDuelApi`，不升契约版本（J7 未触发）；owner-only 的语义由"不进任何公开投影"保证，而不是靠新增 public 类型再配可见性开关。
- **不做** UI、宿主交互、假想状态的持久化。`15` §4 P4b 的"UI 不进本批次"照此执行；UI 侧若要接，须另立 ADR 走公开契约批次。

### 决策二：逐步推演是"从权威态重放前缀"的纯函数会话

- 会话以**真实状态的一份克隆**为不可变起点（`root`），持有 `UnitId` actor 与已选步骤序列 `steps`。
- `Advance(step)` / `Rollback(n)` / `Branch(depth)` 都返回**新的不可变会话**，不改原会话、不改真实 `MatchState`：
  ```
  Advance:   session(steps + [step])
  Rollback:  session(steps[0 .. count-n])
  Branch:    session(steps[0 .. depth])   // 从任意中间深度再推演
  ```
- 每次构造会话都用**整份 steps 前缀**重放：在 root 克隆上建 preview ctx，调用 G2 的 `Simulate`。计划最多 1 prep + 1 combat（J3 双锁），重放代价可忽略。
- 因此"回退—换一步—继续"天然得到分支，且分支与提交门/预览/执行**同源**：任何一步的拒绝码与效果都来自 `Simulate`，会话不写第二份规则。

### 决策三：中间态以只读快照暴露，且只对拥有者存在

- 每步产出 `SimulationFrame`：`StepIndex` / `ActionId` / `LockSlot` / `Reject` / `Effects`（复用 G2 的 `ActionStepPreview` 字段语义）+ `After`（该步之后的 `SimulationSnapshot`）。
- `SimulationSnapshot` 是公共参数的**值化只读视图**（相位、回合、tick、pending、每个单位的 Cell/HP/MaxHp/Dead/Acted/Progress/TickTarget/武器 id 与揭示位），不含可变引用、不回写。
- 快照是拥有者对自己意图的**假想态**，不是事实：它不进 `AuthorityProjector` 的任何视角、不进 `ReadoutProjection`、不占事件序号。`KernelMatch` 真实状态、revision、事件日志、RNG 在会话全程不变。

### 决策四：不引入结构共享快照 / 时间机器 / 执行期回滚

`10` 记录的 Longtable 结构共享与 Canwu fork/replay 只作参照，本批次不引入：回合内最多 2 步，全量克隆 + 前缀重放已足够，且更容易守住"与 G2 同源"。执行期 `ActionSkipped` 不回滚的既定语义（`16` 决策三）不受影响——推演态的"回退"是假想态重建，不是对已提交事实的 undo。

## 3. 备选方案与否决理由

| 方案 | 描述 | 否决理由 |
|---|---|---|
| 契约层直接暴露 `PreviewStep`/`Rollback` 接口 | 在 `AtbDuel.Contracts` 加 public 推演接口，宿主/UI 立即可用 | 用户裁决 C 明确"只做内核底座、不做 UI"；过早固定 public 形态会把假想态的可见性语义钉死，与 G1（事实自带语义）尚未落地冲突。 |
| 宿主侧自己维护假想状态、反复调 `PreviewPlan` | 不做内核改动，UI 层拼装 | `08` 差距 B 的现状正是如此；会让"逐步搭建—回退"散落在宿主，无法保证与提交门/执行同源，重演 G2 修复前的多套逻辑。 |
| 会话自己写单步 `CheckLegality`/`Resolve` | 复制 G2 判定到会话内 | 直接违反 `16` 单一来源；会出现第四份规则。会话必须调用 `Simulate`。 |
| 可变会话（Advance 原地改内部状态） | 少一次重放 | 不可变会话更贴合"可回溯"与纯函数契约；分支不需要额外机制；2 步重放代价可忽略。 |
| 结构共享/持久化快照 | 引入大状态表示替换 | 本期范围只有 1+1 步，`10` 标为高改造量；无收益。 |

## 4. 后果

### 4.1 正面

- "尝试—回退—基于未来再推演"成为内核一等能力，且判定与 G2 三入口逐字段一致。
- 推演态隔离在内核：真实状态零副作用，拥有者私有天然成立，不需要新的公开可见性机制。
- 后续 UI/宿主接入有稳定底座：只需在契约批次把快照映射成 owner-only 读数。

### 4.2 需要接受的代价

- 每次 Advance/Rollback 重放整份前缀（≤2 步），并克隆每步后的状态做快照；开销可忽略。
- 中间态快照是内核 internal 形态，宿主暂时不能直接消费；这是"只做底座"的必然结果。

### 4.3 兼容与风控

- 不改 `AtbDuel.Contracts` 形态 → **不升契约版本**（J7 不触发）；当前仍 `0.1.0-preview.2`。
- v3 pin `1.0.0-preview.24` 不动；本决策完全在 atb 内核，不触及 v3。
- 玩法根基冻结：J3 双锁、J4 意图私有、J5 公开信息=既定事实变化不受影响。
- 回归风险点：`PrototypeGoldenRegressionTests` / `PrototypePropertyRegressionTests` 与 G2 五测试必须实跑无回归；若 `Simulate` 为暴露快照而加可选回调，三入口的判定与副作用必须保持逐字段一致。

## 5. 失败测试清单（批准后先红）

1. **T-G3-1 逐步推进与中间态**：从 pending actor 开会话，`Advance(prep.switch)` 产生 1 帧，`After` 快照中 actor 的当前武器变为后备武器、`Reserve` 互换，`Effects` 含 `SwitchWeapon`。
2. **T-G3-2 连续两步同源**：先 `prep.switch` 再 `combat.skill`，会话两帧的拒绝码/效果与 `PreviewPlan` 同计划的两步逐字段相等。
3. **T-G3-3 回退与分支**：推进两步后 `Rollback(1)` 得到深度 1 的会话，其快照等于第一步之后；从该会话 `Advance(另一 combat 步)` 得到与原始第二步不同的分支，原两步会话不变。
4. **T-G3-4 拒绝步保持态**：`[combat.skill, prep.switch]` 在第二步 `ReserveMissing`，该帧 `After` 与第一步之后逐字段相同（拒绝步不写回假想态），与 G2 的 reject 语义一致。
5. **T-G3-5 零副作用**：会话全程真实 `MatchState` dump、revision、事件数、pending、RNG 状态完全不变；推演不 emit、不推进 RNG。
6. **T-G3-6 结构检查同源**：同锁两步在会话中于第 2 帧报 `LockAlreadyUsed`，优先于第 1 步的 situational 错误（保持 G2 的"结构优先"契约）。

测试先红要求：编译通过、断言失败在"缺失的逐步推演接口/中间态快照"本身，而非 setup 或编译错误。

## 6. 实施步骤（批准后）

1. 在 `ActionPipeline` 给 `Simulate` 加**可选**的每步快照回调参数（默认 null，三入口行为不变），并加 internal 的 `PreviewWithSnapshots`，复用 `PreviewPlan` 的同一映射。
2. 新增 `SimulationSnapshot` / `SimulationFrame` / `SimulationSession`（`AtbDuel.Kernel`，internal），会话构造时重放前缀、收集每步快照。
3. `KernelMatch.BeginSimulation()` 绑定当前 pending actor，返回会话；无合法回合返回 null。
4. 写 T-G3-1..6 失败测试，先红；再实施转绿。
5. 跑 Kernel 全量 + next 九程序集回归，确认 G2 五测试与黄金/属性基线无回归。
6. 在本文记录实施结果；`15` §6.3 与 `交接文档/README.md` 同步进展。正式 `supersession-register`（v3）与 atb 决策台账的迁移由用户定，本批不污染主干门禁文档。

## 7. 评审记录

**2026-12-18 技术评审：通过，状态改「已批准」。**（依据用户本次"G3 先建 ADR…然后落实"的预授权；评审前逐条核对了 `ActionPipeline` / `KernelMatch` / `Contracts` / 现有测试的代码事实。）

| 评审项 | 结论 |
|---|---|
| ① 是否只做底座、不碰公开契约 | 通过。交付物全在 Kernel internal；`Contracts` 与 `AtbDuelApi` 不改，版本不动。UI/宿主接入被明确推到后续 ADR。 |
| ② 是否复用 G2 单一来源 | 通过。会话重放前缀只调用 `Simulate`；对 `Simulate` 的改动是可选回调，不改变三入口判定。禁止在会话内复制 CheckLegality/Resolve。 |
| ③ 拥有者私有如何保证 | 通过。快照是 internal 值化视图，不进 `AuthorityProjector` / `ReadoutProjection` / 事件序号；"私有"靠不公开而非新增可见性开关。 |
| ④ 回退 vs 事实不回滚 | 通过。回退只重建假想态；执行期 `ActionSkipped` 不回滚的既定语义（`16` 决策三）不变。 |
| ⑤ 快照字段与 G2 对齐 | 通过。`SimulationFrame` 复用 `ActionStepPreview` 的字段语义，新增的只有 `After` 快照。 |
| ⑥ 版本与回归边界 | 通过（附条件）。不升契约版本、不动 v3 pin、玩法根基冻结；黄金/属性/G2 基线须在转绿后实跑确认，不得为绿降断言。 |

**评审期确认的代码事实**：`PreviewPlan` 已在 root 克隆上逐步 `Resolve` 并产出 `PreviewEffect`，但只返回效果与最终判定，不返回每步后的状态；因此 T-G3-1 的"中间态快照"确实缺失，红在契约本身而非 setup。会话必须让 `Simulate` 在每步后回调快照，不能靠外部读最终态伪造。

**生效条件**：本文件状态"已批准"，可作为改动依据；仍放 `交接文档/`，迁入正式 ADR 目录时机由用户定。下一步：写失败测试（先红）。

## 8. 实施结果（2026-12-18）

### 8.1 先红（实施前）

`SimulationTrailContractTests.cs` 6 个测试通过反射访问尚不存在的 `KernelMatch.BeginSimulation`，编译通过（next 解决方案 0 警告/0 错误），直跑内核 dll 得 **79 total / 6 failed**：T-G3-1..6 全部红在 "missing KernelMatch.BeginSimulation (G3 kernel base)"，即缺失契约本身，非 setup/编译错误。

### 8.2 实施

产品源码三处改动，全部在 `AtbDuel.Kernel`（internal，不进公开契约）：

1. `Actions/ActionPipeline.cs`：给唯一推演器 `Simulate` 加**可选** `onStep(index, state)` 只读回调（三入口 `CheckSubmission`/`PreviewPlan`/`Execute` 不传，行为不变）；抽出 `ProjectSteps` 让 `PreviewPlan` 与 G3 的 `SimulateTrace` 共用同一 step→preview 映射；新增 `SimulateTrace`——在克隆 + preview ctx 上跑**同一个 Simulate**，逐步抓 `SimulationSnapshot`。
2. `Simulation/SimulationSession.cs`（新增）：`SimulationUnitSnapshot` / `SimulationSnapshot` / `SimulationFrame` / `SimulationTrace` / `SimulationSession`。会话持有克隆 root + actor + 步骤前缀，`Advance`/`Rollback`/`Branch` 均返回新会话并从 root 重放，快照值化、无可变引用逃逸。
3. `KernelMatch.cs`：新增 `BeginSimulation()`，绑定当前 pending actor，非交战回合返回 null。

### 8.3 实跑证据（Windows/.NET 10.0.302，Debug）

- `AtbDuel.Next.slnx` 全解决方案构建 **0 警告 / 0 错误**。
- Kernel **79/79**（原 73 + 6 新 G3 测试；含 `PrototypeGoldenRegressionTests` / `PrototypePropertyRegressionTests` 黄金/属性回归，无回归）。
- next 九程序集全绿 **161/161**：架构 4 + 契约 2 + 内核 79 + 角色 29 + 集成 5 + 权威 20 + 规模 4 + v3 兼容 16 + Host 2。
- 6 个契约测试逐项覆盖：逐步中间态（T1）、与 `PreviewPlan` 逐字段同源（T2）、回退/分支互不污染（T3）、拒绝步不推进假想态（T4）、真实 match 与 RNG 零副作用（T5）、结构检查同源（T6）。

### 8.4 边界确认

- 未改 `AtbDuel.Contracts` 形态 → **不升契约版本**（J7 未触发），仍 `0.1.0-preview.2`；v3 pin `1.0.0-preview.24` 未变。
- 新增类型全在 `AtbDuel.Kernel` 且为 `internal`；`PublicSurfaceTests` / `ContractMirrorTests` 无需同步，公开面未动。
- 玩法根基 J3 双锁、J4 意图私有、J5 公开信息=既定事实变化均冻结未动；推演态不进 `AuthorityProjector` / `ReadoutProjection` / 事件序号。
- 未改正式 ADR 目录与主干决策台账；迁移由用户定。
