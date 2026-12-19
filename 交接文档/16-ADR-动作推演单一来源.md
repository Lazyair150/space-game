# ADR：动作推演单一来源（G2 / 决策点 B）

> **已迁入正式 ADR（P5，2026-12-18）**：权威版本为 [`atb-demo/docs/adr/ADR-0008-unified-action-simulation.md`](../atb-demo/docs/adr/ADR-0008-unified-action-simulation.md)。本文件保留评审当时的全文作历史快照，不再作为改动依据；状态以下方正式版本为准。

- 状态：**草案，待评审**（本对话整理产出，放 `交接文档/`，未并入正式 ADR 目录）。评审通过后改"已批准"，方可作为改动依据。
- 日期：2026-12-18
- 决策状态：**待评审**；实现状态：**未实施**（本 ADR 先于任何代码改动）。
- 关联：`15` §6.1 决策 B（用户裁决）、`08` D5（可回溯推演）、`09` 决策点 B、`10` §G2（单一纯转移函数先例）、`14` 工作线 G2、`13` 决策二（atb 只加约束不加规则）。

> 门禁说明：按 ADR-0009，本文批准前不得改源码；批准顺序为 评审契约 → 登记替代 → 写失败测试（先红）→ 实施 → 同步文档。

---

## 1. 背景

`ActionPipeline`（`AtbDuel.Kernel/Actions/ActionPipeline.cs`）有三个入口，各自写了一遍"检查 + 效果"逻辑：

| 入口 | 调用点 | 现状 |
|---|---|---|
| `CheckSubmission` | `KernelMatch.SubmitPlan`（提交门） | 把计划拆成 prep/combat 两个槽，**只在 prep 排在 combat 之前时**才把 prep 效果预演到 combat 检查前；反序不推演。 |
| `PreviewPlan` | `KernelMatch.PreviewPlan`（预览） | 先调 `CheckSubmission`，再在 `state.Clone()` 上按 index 严格逐步 `CheckLegality` + `Resolve`。 |
| `Execute` | `KernelMatch.SubmitPlan` 提交成功后（事实） | 在真实状态上按序逐步复核，任一步失效发 `ActionSkipped` 且不回滚。 |

**具体症状**（用户举的例子，也是 `08` D5 的贯穿案例）：武器技能 `combat.skill` 释放会消耗当前武器并晋升后备（`BaselineActions.cs:325-343`，后备清空）；计划 `[combat.skill, prep.switch]`（技能在前、切武器在后）：

- 提交门 `CheckSubmission`：combat 在前，不预演技能消耗 → prep.switch 见到仍有后备 → **判合法**；
- 预览 `PreviewPlan`：按序推演，第 0 步技能消耗武器、后备清空 → 第 1 步 `prep.switch` 见 `Reserve is null` → **判 `ReserveMissing` 拒绝**；
- 执行 `Execute`：按序，第 1 步同样失效 → **发 `ActionSkipped`**。

现有测试 `ActionPipelineTests.Combat_before_switch_skips_switch_at_resolution_while_plan_is_accepted`（264 行）把这个不一致固化为期望：提交门接受、预览第二步拒绝、执行跳过。三条结论对同一份计划不一致，正是 `08` D5 / `14` G2 记录的"同一规则在三个调用点各写一遍"，与 G1（投影硬编码）同病根：**规则没有单一来源**。

## 2. 决策（用户裁决 B：统一判定规则、不统一判定时机）

### 决策一：抽出唯一的按序推演器，作为判定规则的单一来源

在 `ActionPipeline` 内部抽出一个 `Simulate` 方法，它是**唯一**做"逐步合法性判定 + 按序效果应用"的地方：

```
Simulate(ctx, actorId, plan, isPreview) -> per-step 结果(通过 / 拒绝码 + effects)
  对每一步 i（严格按 index）:
    1. registry 查定义（UnknownAction）
    2. CheckAvailability（能力/模块门）
    3. 锁去重（LockAlreadyUsed）
    4. actor 死亡检查（ActorDead）
    5. definition.CheckLegality(ctx, actor, step)   ← 判定规则唯一来源
    6. 通过则 definition.Resolve(ctx, actor, step)  ← 效果应用唯一来源
  失败步骤在结果里记为拒绝，不抛异常、不写回真实状态（除非调用方传入真实 ctx）。
```

- `CheckLegality` 与 `Resolve` 本就已按 `IActionDefinition` 注册、由各动作自己实现——它们是规则载体；本次改的是**编排逻辑**：把三处重复的"遍历 + 判定 + 效果"收进 `Simulate`。
- `isPreview` 只控制**事件/RNG 是否落盘**，不改判定：`ActionContext.Emit` 在 preview 抛异常，故预览用 `CreatePreviewContext`（记录 effects、禁 RNG）；事实用真实 `ActionContext`（发事件、允许 RNG）。判定结论（拒绝码/合法性）三处必须一致。

### 决策二：提交门按序跑完整计划再判定（消除"提交合法/预览拒绝"分叉）

用户裁决 B 选"提交门在克隆上按序跑完整份计划再判定"。因此：

- `CheckSubmission` 改为：在 `state.Clone()` 上调用 `Simulate(isPreview: true)`，**任一**步骤被拒 → 提交门拒绝（返回该步拒绝码）；全部通过 → 接受。
- 不再有"prep/combat 拆开、只对 prep 在前才预演"的特殊分支——`[技能, 切武器]` 在提交门即被判 `ReserveMissing`，与预览一致。
- `PreviewPlan` 复用同一 `Simulate`，不再前置调用旧的 `CheckSubmission` 两套逻辑；提交门与预览结论同源。

**这是语义变更**：旧期望（提交门接受反序计划）按 ADR-0009"旧测试断言替换而非删除"处理——替换 `Combat_before_switch_skips_switch_at_resolution_while_plan_is_accepted` 的断言为新契约，并在替代登记表登记。

### 决策三：执行期保留 ActionSkipped，守住预测/事实分离

用户裁决 B 明确"执行期条件变化仍发 `ActionSkipped`"。因此：

- `Execute` 仍用**真实** `ActionContext` 按序跑同一 `Simulate` 的判定；任一步在**执行时刻**失效（条件相对提交时刻已变）→ 发 `ActionSkipped`，**不回滚**已发生的步骤。
- `ActionSkipped` 不再是"提交门漏洞的补丁"，而是"预测与事实分离"的合法产物：提交门/预览是克隆上的预测，执行是真实状态上的事实；两者可能因外部注入、并发时序、容量上界而分叉（与 `13` 决策二、项目物理世界判据一致）。
- 因此"预测阶段被拒"与"执行阶段跳过"是两种不同情形，都要保留，不能合并。

**评审期发现的代码事实（如实记录，见 §7）**：当前 `KernelMatch.SubmitPlan`（383→391 行）里 `CheckSubmission` 与 `Execute` 紧邻、作用于同一 `_state`，之间没有状态变化窗口；统一判定后，经此公开路径 `ActionSkipped` 实际不可达。它是**防御性保留**：`Execute` 作为独立的事实推进器，必须对"执行时刻的真实状态"负责，若未来在门检与执行之间引入外部消费/并发，跳过语义立即可用。测试不造假触发路径——直接用 internal 可见的 `ActionPipeline.Execute`（`InternalsVisibleTo("AtbDuel.Kernel.Tests")` 已存在）构造"门检通过后状态变化"的场景来验证它。

## 3. 备选方案与否决理由

| 方案 | 描述 | 否决理由 |
|---|---|---|
| 维持现状，仅补提交门的反序预演分支 | 在 `CheckSubmission` 里再加一个"combat 在前也预演"的分支 | 仍是三套逻辑各写一遍，只是又打一个补丁；用户明确要"底层逻辑完备、规则涌现"，不接受补丁式。 |
| 提交即事实（取消 ActionSkipped） | 提交门判定即最终结论，执行不再复核 | 放弃预测/事实分离；执行期真实的外部变化无处表达，与 `13` 决策二和物理世界判据冲突。裁决 B 未选此项。 |
| 把规则抽成声明式规则集 + tick 末统一校验（Longtable 式） | 合法性独立于动作实现，引擎统一校验 | `10` 标注为 long-term、改造量大；本期目标是把三处编排收敛到单一来源，不引入规则引擎。可在 G3 之后另立 ADR。 |

## 4. 后果

### 4.1 正面

- 同一计划在三处得到一致判定；`[技能, 切武器]` 不再出现"提交合法/预览拒绝"分叉。
- 规则与编排各只有一份：新增动作只需实现 `IActionDefinition`，不必回头改 `ActionPipeline` 的三个分支（呼应 `ActionPipelineTests.Custom_registered_action_extends_pipeline_without_core_changes` 的开闭目标）。
- 预测/事实分离以结构性方式保留：`Simulate` 同一判定逻辑，`isPreview` 只切事件/RNG。

### 4.2 需要接受的代价

- **语义变更**：反序且前置效果使后续失效的计划，从"提交接受、执行跳过"变为"提交拒绝"。依赖旧行为的测试断言须替换（见 §5）。
- 提交门多做一次完整按序推演（含 `Resolve` 副作用在克隆上），比旧的"静态检查 + 局部预演"略重；计划最多 1 prep + 1 combat（J3 双锁），一步到两步，开销可忽略。

### 4.3 兼容与风控

- 本改动在 `AtbDuel.Kernel` 内部（`internal`），不改对外 `AtbDuel.Contracts` 形态 → **不升 atb 契约版本**（J7 只在对外契约变更时触发）。
- v3 pin `1.0.0-preview.24` 不动；本决策完全在 atb 动作层，不触及 v3。
- 玩法根基冻结：J3 双锁、J4 意图私有、J5 公开信息=既定事实变化，全部不受影响。
- 回归风险点：`PrototypeGoldenRegressionTests` 的 21-case 黄金基线（含 `Assert.Empty(ActionSkipped)`）、`PrototypePropertyRegressionTests` 的随机对局 —— 必须用实跑确认无回归；若有失败，先判断是黄金序列里确有反序失效计划（则应更新基线并登记），还是实现缺陷。

## 5. 失败测试清单（批准后先红）

1. **T-G2-1 提交门按序判定**：`[combat.skill, prep.switch]`（技能消耗武器使后续切武器失效）→ `SubmitPlan` 拒绝，`Reject.Code == ReserveMissing`，且 `StepIndex == 1`；无状态变更、无事件、pending 不变。
2. **T-G2-2 三处结论一致**：同一计划 `PreviewPlan.Accepted == SubmitPlan.Accepted`（均 false），且预览的拒绝码/步骤索引与提交门一致。
3. **T-G2-3 正序仍合法**：`[prep.switch, combat.skill]`（切远程武器后再技能）→ 提交接受、预览接受、执行用新武器（保护 `Prep_switch_first_changes_combat_view` 的既有语义）。
4. **T-G2-4 执行期 ActionSkipped 保留**：因公开 `SubmitPlan` 路径下门检与 Execute 紧邻、无状态变化窗口（见 §2），直接调用 internal `ActionPipeline.Execute`：先在状态 S 上确认计划判定通过，再改变状态使某后续步骤失效（如移除后备使 prep.switch 失效，或令 actor 死亡），直接 Execute，断言该步发 `ActionSkipped`、前序已执行步骤不回滚、事件按序。
5. **T-G2-5 无副作用**：预览与提交门拒绝均不写回真实状态（`DumpState` 前后相等）、不推进 RNG、不改 revision。

测试先红要求：编译通过、断言失败在"缺失的统一判定行为"本身，而非 setup 或编译错误。

## 6. 实施步骤（批准后）

1. 在 `ActionPipeline` 抽出 `Simulate`（单一判定 + 效果编排），三入口改为它的消费者。
2. `CheckSubmission` 改为克隆上按序判定；`PreviewPlan` 改复用 `Simulate`；`Execute` 复用判定但用真实 ctx、保留 `ActionSkipped`。
3. 替换 `Combat_before_switch_skips_switch_at_resolution_while_plan_is_accepted` 的旧断言（`14`/登记表记录替换理由）。
4. 跑 Kernel 全量 + next 九程序集回归，确认 T-G2-1..5 转绿且黄金/属性测试无回归。
5. 在交接文档记录旧语义→新语义的替代（不删旧断言，只替换）；正式 `supersession-register`（v3）与 atb `09` 决策台账的迁移由用户定，本批不污染主干门禁文档。

## 7. 评审记录

**2026-12-18 技术评审：通过，状态改「已批准」。**（依据用户"确认，开始落地"的预授权；评审未发现阻断项。）

| 评审项 | 结论 |
|---|---|
| ① Simulate 是否唯一判定来源 | 通过。三入口的 CheckLegality/Resolve 编排全部收进 Simulate，`isPreview` 只切事件/RNG；`IActionDefinition` 注册式扩展保持不变。 |
| ② preview 事件/RNG 分流 | 通过。`CreatePreviewContext`（禁 Emit/RNG、记录 effects）与真实 `ActionContext` 沿用现有机制，本 ADR 不改 `ActionContext` 的分流语义。 |
| ③ 语义变更的测试替换 | 通过（附条件）。`Combat_before_switch_skips_switch_at_resolution_while_plan_is_accepted` 旧断言已**替换**（非删除）为 `Combat_before_switch_is_rejected_at_submission_by_ordered_simulation`，断言提交门按序拒绝、零副作用；旧→新语义记录在交接文档，正式台账迁移由用户定。 |
| ④ 黄金/属性回归 | **未预先断言通过**——须在失败测试转绿后实跑 next 九程序集确认。若黄金序列含反序失效计划导致基线变化，先判断是合法语义变更（更新基线+登记）还是实现缺陷，不得为绿而降断言。 |
| ⑤ 兼容与版本边界 | 通过。改动在 `AtbDuel.Kernel`（internal），不动对外 `AtbDuel.Contracts` 形态 → 不升版本（J7 不触发）；v3 pin 不动；玩法根基 J3/J4/J5 冻结。 |

**评审期新增事实**：T-G2-4 原设想通过公开 `SubmitPlan` 触发 `ActionSkipped`，但核对 `KernelMatch.SubmitPlan`（383→391）发现门检与 Execute 紧邻、同状态、无变化窗口，统一判定后该路径下 skip 不可达。已修正测试方案为直接调用 internal `ActionPipeline.Execute` 构造状态变化，并如实标注 skip 是防御性保留（§2/§5），不制造假触发路径。

**生效条件**：本文件状态"已批准"，可作为改动依据；仍放 `交接文档/`，迁入正式 ADR 目录时机由用户定。下一步进入失败测试（先红）。

## 8. 实施结果（2026-12-18）

### 8.1 先红（实施前）

`UnifiedSimulationContractTests.cs` 5 个测试用公开/internal 内核 API 编译通过（0/0），断言先红：T-G2-1（提交门应拒绝反序计划，当前接受）、T-G2-2（预览/提交结论应一致）、T-G2-5（拒绝零副作用）红在缺失的统一判定；T-G2-3（正序保护）、T-G2-4（skip 保留）实施前即绿，符合各自定位。红在契约行为本身，非 setup/编译错误（过程中修正了 3 处测试自身 setup：技能 map、目标类型、capability 注册）。

### 8.2 实施

改 `AtbDuel.Kernel/Actions/ActionPipeline.cs` 一个产品源码文件：抽出 `Simulate`（唯一判定+效果编排）、`CheckStructure`（全计划结构检查，保留"锁冲突优先于合法性"的既有契约）、`FirstReject`、`EmitSkipOrIgnore`；三入口 `CheckSubmission`/`PreviewPlan`/`Execute` 全部改为 `Simulate` 消费者，`resolveLast` 参数让提交门只判定不执行末步效果（守住预测/事实分离，避免额外消耗外部 port 调用）。替换 `ActionPipelineTests` 旧断言一处（见 §7③）。

### 8.3 实跑证据（Windows/.NET 10.0.302，Debug）

- `next` 全解决方案构建 **0 警告 / 0 错误**。
- Kernel **73/73**（原 68 + 5 新测试；含 `PrototypeGoldenRegressionTests` 与 `PrototypePropertyRegressionTests` 黄金/属性回归，无回归）。
- next 九程序集全绿 **155/155**：架构 4 + 契约 2 + 内核 73 + 角色 29 + 集成 5 + 权威 20 + 规模 4 + v3 兼容 16 + Host 2。
- 过程中修复的 3 处实现缺陷（非降断言）：① `PreviewPlan` 的 `Accepted` 一度写死 false（改为按 reject 判定）；② 结构检查一度与合法性检查交错，破坏"锁冲突优先"契约（拆出独立 `CheckStructure` 首遍）；③ 提交门一度 Resolve 末步，额外消耗脚本 port 调用、破坏 stale-readout 跳过语义（加 `resolveLast`）。

### 8.4 边界确认

- 未改对外 `AtbDuel.Contracts` 形态 → 不升契约版本（J7 未触发）；当前仍 `0.1.0-preview.2`。
- v3 pin `1.0.0-preview.24` 未变；玩法根基 J3 双锁、J4 意图私有、J5 公开信息=既定事实变化均冻结未动。
- 未改正式 ADR 目录与主干决策台账（semantic 变更记录留在交接文档，迁移由用户定）。
