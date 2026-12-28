# ATB 攻防数值模型重构：差距分析与任务纲领

> **依据**：以代码为唯一事实依据，逐行读实际实现。本文所有「现状」陈述均带 `路径:行号`，可现场复核。
> **状态**：本文只做对照与规划，**未改动任何代码，未 commit**。
> **裁定**：§5 的 C1/C2/C3/C5/C6/C7 已由用户于 2026-12-28 裁定，任务纲领已据此改写；C0（基线分支）与 C4（分级百分比数值）仍待定。
> **基线**：`atb/design` @ `1deac42f`（当前工作区）。经 `git diff --name-only atb/design..atb/code-review-hardening -- src/AtbDuel.Kernel src/AtbDuel.Characters` 验证，**AtbDuel.Kernel 与 AtbDuel.Characters 两层在两个分支上逐字节相同**，本文数值模型结论对两者都成立；仅 Host / 前端 / Preparation 层有差异，已逐处标注。

---

# 第一部分 · 差距分析

## 1. 你的设计意图还原（可判定命题 D1–D11）

先把你的叙述拆成可判定的命题，后面每条都拿代码去对。

| 编号 | 命题 |
|---|---|
| D1 | **属性归属**：HP、物理 atk、法术 atk、以及各通道防御值，归属角色个体本身 |
| D2 | **武器分类**：按「伤害修正来源」把武器分为物理武器与法术武器 |
| D3 | **缩放公式**：面板伤害 `T = 基础伤害 + 缩放修正 × 角色(物理\|法术)属性值`，再按通道值分散 |
| D4 | **缩放分级**：修正用 S/A/B/C/D/E 分级，对应逐渐减小的百分比 |
| D5 | **连招**：一次普攻事件进行 N 次**独立**伤害结算（不是把一次切成 N 等分） |
| D6 | **类别默认**：武器分类给予默认连招次数与次数间倍率（斧 100%；小刀 60%/60%/40%） |
| D7 | **进攻方式与距离**：射程、群攻、随机分配，以及**直冲**——像一辆直冲的车，只碰到路径上第一个敌人就停下 |
| D8 | **技能同构**：技能与普攻共用同一条流程——同样有面板 T、通道分散、物理/法术修正对接、自身的进攻方式与次数语义 |
| D9 | **无拘束效果**：真实伤害与治疗可脱离通道约束 |
| D10 | **架构纪律**：新增设计必须归类复用，不得堆专属代码（「先行者」定理） |
| D11 | **规则参数化**：很多设计可以灵活变通，规则应参数化而不是写死成硬编码分支 |

## 2. 现有实现的权威公式（逐行）

代码里已经写死了口径，`WeaponDefinition` 的 XML 注释就是权威表述：

> 每段伤害来自 `DamagePanel`：其中各通道分量之和构成基础伤害 B，并按 `r_c = amount_c / B` 的比例分配，再乘以持有者对应的物理或法术攻击及相应基点系数进行缩放。
> — `src/AtbDuel.Characters/Content/ContentDefinitions.cs:145-151`

结算实现（`src/AtbDuel.Kernel/Combat/DamageSettlement.cs:139-175`）：

```csharp
var panel = profile.EffectivePanel;
var baseDamage = 0;
foreach (var component in panel) { baseDamage += component.Amount; }      // B = Σ amount_c
...
var kind = profile.EffectiveKind;                                        // Physical / Magic
var stat = kind == CombatWeaponKind.Magic ? attack.MagicAttack : attack.PhysicalAttack;
var coefficient = kind == CombatWeaponKind.Magic
    ? profile.MagicCoefficientBasisPoints : profile.PhysicalCoefficientBasisPoints;
var totalFixed = baseDamage * Scale + (long)coefficient * stat;           // T = B + k·P
...
var raw = FixedRound.Div(totalFixed * component.Amount, baseDamage);      // X_c = T·amount_c / B
raw = FixedRound.Div(raw * segmentMultiplierBasisPoints, Scale);          // × μ（连招段倍率）
```

连招（N 次独立结算，`src/AtbDuel.Kernel/Actions/BaselineActions.cs:201-214`）：

```csharp
for (var hit = 0; hit < profile.HitCount; hit++)
{
    ...
    ctx.ApplyWeaponAttack(actor, target, profile, profile.SegmentMultiplier(hit));
}
```

每次循环都是一次独立的 `ResolveWeaponAttack`（`ActionContext.cs:260-276`），各自消耗护甲、各自发一条 `DamageDealt`——这正是你说的「一次×N，而不是一次被分为几等」。

## 3. 差距对照表

| 命题 | 现状 | 证据 | 判定 |
|---|---|---|---|
| **D1** 属性归属个体 | 角色**模板**与**个体档案**都已有 `PhysicalAttack`/`MagicAttack`，个体档案经 `ApplyTo` 覆盖模板并进入战斗结算；**防御通道值完全不在个体上**，只在防具个体上聚合 | `ContentDefinitions.cs:374-375`；`CharacterInstanceProfile.cs:9-16`、`:99-123`（`:119-120` 覆写）；`ArmorConcepts.cs:124-157`；`AuthoritySession.cs:139-141` | **攻击部分已成立；防御部分未成立** |
| **D2** 武器按修正来源分类 | 已有 `WeaponAttackKind{Physical, Magic}`，它决定用持有者哪个属性、配哪个系数 | `ContentDefinitions.cs:37-41`、`:161`；`DamageSettlement.cs:151-158` | **已成立** |
| **D3** `T = 基础 + 修正×属性`，再按通道分散 | 与你的描述**逐字一致** | `DamageSettlement.cs:139-175` | **已成立** |
| **D4** S/A/B/C/D/E 分级 | 只有两个裸系数（基点），无等级概念、无「每个通道各自的来源」 | `ContentDefinitions.cs:162-163`；`WeaponInstanceProfile.cs:15-16` | **未成立**（数值待定，见 §5） |
| **D5** 一次×N 独立结算 | 一致：单次行动内循环 `HitCount` 次，每次独立结算 | `BaselineActions.cs:201-257`；`ActionContext.cs:260-276` | **已成立** |
| **D6** 类别默认连招次数与倍率 | 逐武器的 `HitCount` 存在（1–3）；**倍率表只有 `w19` 一把有**；没有任何类别级默认规则 | `content/base.v2.json`；`ContentValidation.cs:237-259` | **部分成立** |
| **D7** 进攻方式与距离 | `Single/Group/Random` + `range` + `maxTargets` 已有；**直冲不存在**——布局只提供无向邻接与标量距离，没有方向/射线 | `Profiles.cs:9-14`；`ActionContext.cs:375-409`；`BattlefieldLayout.cs:7-9`、`:24-26`、`:112`、`:144-153` | **部分成立** |
| **D8** 技能同构 | **技能伤害完全不接持有者属性**：`ResolveSkillEffects(effects, defense)` 没有 attack 参数，金额是固定值 | `DamageSettlement.cs:181-211`；`Profiles.cs:56-75`（`SkillProfile` 无任何 attack 字段） | **未成立 ← 最大缺口** |
| **D9** 真实伤害与治疗 | 一致：null 通道 = 直伤/治疗，绕过护甲与 k_c | `DamageSettlement.cs:231-238`、`:190-205`；`ContentDefinitions.cs:238-243` | **已成立** |
| **D10** 架构纪律 | 内容校验层已内置大量硬规则 | `ContentValidation.cs:170-262` | **已成立** |
| **D11** 规则参数化 | 现有阈值多数是**写死的常量**（倍率预算 1.30、单段 55%、群攻/随机必须单段、法术武器恰好一元素、面板 ≤3 通道） | `ContentValidation.cs:183`、`:214-219`、`:232-236`、`:247-258` | **未成立 —— 随本次重构一并整改** |

## 4. 需要纠正的两处前提

**前提一：「目前角色只有 HP，没有加入之前定义的物理 atk 与法术 atk」——不成立。**

- 角色模板 `RoleCoreDefinition` 有 `PhysicalAttack`/`MagicAttack`（`ContentDefinitions.cs:374-375`，默认 0）；
- 角色个体档案 `CharacterInstanceProfile` 同样有（`CharacterInstanceProfile.cs:14-15`），创建时从模板复制（`:18-34`），编辑时经 `ApplyTo` 覆盖模板（`:114-123`）；
- 它们**已经在战斗结算里生效**：`UnitState.PhysicalAttack/MagicAttack`（`KernelState.cs:57-58`）→ `CombatantAttack`（`ActionContext.cs:272`）→ `T = B + k·P`（`DamageSettlement.cs:151-158`）；
- 内容数据里 c01 是 `physicalAttack: 10 / magicAttack: 4`（`content/base.v2.json`）；
- 前端角色本体属性编辑面板已能编辑这两项（当前分支 `wwwroot/app.js:1367`；加固分支 `wwwroot/js/features/character-collection.js`）。

**前提二：「武器伤害依然是写在表面的具体数值」——只对了一半。**
武器面板里的固定数值是**基础伤害 B**；实际出手伤害是 `T = B + k·P`，已乘过持有者属性并按通道比例分散。

所以真正缺的不是「把属性搬到个体上」，而是四件事：

1. **技能接入同一套缩放流程**，实现「武器+普攻=技能」的同构（D8，最大缺口）；
2. 缩放从「每把武器一个系数」升级为「**每个通道一个来源 + 分级**」（D4）；
3. **防御通道值搬到角色个体上**，并与防具**叠加**、随装备替换而变（D1 剩余部分，已裁定口径，见 §5）；
4. **直冲型进攻方式**（D7 剩余部分，已裁定语义，见 §5）。

## 5. 已裁定的设计口径（2026-12-28）

以下是你本轮的裁定，已全部写进第二部分的切分。**裁定优先于现有代码里的旧硬规则**；旧规则若与之冲突，改代码而不是改设计。

### C1 · 法术武器可多元素 —— 允许

- 旧规则：法术武器必须**恰好一个**元素通道（`ContentValidation.cs:214-219`）。
- 裁定：放宽。法术武器的普通攻击可以有多种元素属性伤害，各自占一份面板，按 `r_c = amount_c / B` 分散。
- 实现取向：放宽校验的**同时**把「一个元素通道」这条约束**参数化**，而不是删掉后无处安放。

### C2 · 飞刀式群攻 + 随机分配 —— 允许

- 旧规则：`Group` / `Random` 武器**必须** `HitCount = 1`（`ContentValidation.cs:232-236`）。
- 裁定：放宽。群攻/随机武器可以有多段（总次数），目标分配随机。
- 需要一并定义：**多段随机的目标选取次数**（每段各选一次 vs 一次选定多目标）——这直接决定 RNG 消耗次数，属于确定性契约，必须显式定下来（`ActionContext.cs:196-197` 禁止 Preview 访问 RNG）。

### C3 · 连招倍率预算 —— 放宽，且数值待定

- 旧规则：总倍率 ≤ 1.30（13000 基点），单段 ≤ 总和的 55%（`ContentValidation.cs:247-258`）。
- 裁定：这些是**武器之间的平衡分配**，不是通用上限。小刀 60/60/40（合计 1.60）是合法配比。
- 处理：**把预算从写死常量提升为参数**；具体数值在最终确定数值曲线、逐把配平的时候给定。
- 推论：新增「连招倍率预算」是**内容层/规则层参数**，不是一个全局常量。

### C5 · 防御口径 —— 叠加，且随装备替换而变

- 裁定原文：防御指各个通道的防御值；甲的 HP 与各通道防御值**都可以叠加**，并且**随装备替换而变化**。
- 落实：最终防御 = 角色个体持有的通道防御值 **+** Σ 已装备防具贡献；换装时旧件贡献移除、新件贡献加入，总值随之改变。
- 现状对照：防具聚合已经存在且**已经是叠加**（`ArmorComposition.Evaluate`：`ArmorConcepts.cs:124-157`，`physical += profile.PhysicalArmor`、每通道 `resistances[channel] += entry.BonusBasisPoints`）。缺的是**角色个体那一半**。
- 一致性要求：角色个体与防具必须用**同一种通道防御表示**（当前实现是百分比抗性 `k_c`，基线 10000=1.00），否则聚合会变成两套语义。

### C6 · 「直冲」—— 不是视线遮挡，是攻击的推进方式

- 裁定原文：像一辆直冲的车，**只有碰到路径上第一个敌人**才会停下。
- 这不是「视线/遮挡」（那会限制*能否看见*目标），而是**进攻方式**：攻击沿一条直线推进，穿过路径上的友方单位，在**第一个敌方单位**处停下并结算，**不继续穿透**。
- 射程即推进预算：直冲能走多远由武器 `range` 决定。
- 现有布局给不出这个语义：`BattlefieldLayout` 只有**无向邻接**（`BattlefieldPosition.AdjacentPositionIds`，`:7-9`）与**标量距离**（`_distance`，默认 `|cell 差|`，`:112`），**没有方向/射线概念**。直冲需要新增一个可插拔的「路径枚举」算子，并且必须并入 `Signature`（`:118`、`:189-215`），因为它改变战斗语义。
- 线性布局下的自然语义（`BattlefieldLayout.Linear`，`:161-186`）：Player0 占 cell 1–3、Player1 占 cell 4–6，同侧邻接只连同侧 slot；所以从 P0 出发沿 cell 递增推进，会先穿过己方 2、3 号位，**首个敌方即 P1-1**——正是「碰到第一个敌人才停下」。
- 仍待定的小项：方向由攻击方选（向前/向后）还是固定向前。

### C7 · 等级成长 —— 本轮不做

全仓没有任何 level / experience / growth 字段（`Level` 只出现在技能档位 `SkillPowerTierDefinition.Level`）。本轮不引入，避免与数值曲线同期变动。

### D11 · 规则参数化 —— 本次重构一并整改

「很多设计都是可以灵活变通的，而非写死规则。」落到代码上就是：**把现在写死的阈值从常量提升为内容层/规则层参数**。

| 现有写死规则 | 位置 | 参数化方向 |
|---|---|---|
| 连招总倍率 ≤ 1.30、单段 ≤ 55% | `ContentValidation.cs:247-258` | 内容层预算参数（默认值待数值曲线确定） |
| 群攻/随机武器必须 `HitCount = 1` | `ContentValidation.cs:232-236` | 放宽并参数化 |
| 法术武器恰好一个元素通道 | `ContentValidation.cs:214-219` | 放宽并参数化 |
| 武器面板 ≤ 3 通道 | `ContentValidation.cs:183` | 内容层参数 |
| 通道 → 护甲层映射（Strike/Slash→Physical，其余→Magic） | `DamageSettlement.cs:36-39` | 映射表参数化 |
| 抗性基线 10000 = 1.00、比例刻度 | `ContentDefinitions.cs:46-48` | **已经是参数，是正面先例** |

原则：**新增设计优先落在既有参数上，不新增专属分支**——这正是 D10 与 D11 合并后的落地口径。

## 6. 风险与不变量（改动时必须守住）

1. **回放摘要格式标签** `atb-duel.config.v6`（`KernelCanonical.cs:14-62`）。`WeaponProfile`/`SkillProfile` 形状一变，必须同时更新 `WriteWeaponProfile`（`:138-174`）/ `WriteSkillProfile`（`:176-197`）并升标签，否则历史转录全部失效。
2. **`DamageDealt.Detail` 是有损字符串**（`DamageSettlement.cs:88-101`，格式 `channel:spent:overflow:broke`，`;` 分隔），前端按文本解析。新伤害语义若要可观测，必须改成结构化载荷——这是一次破坏性变更。
3. **`ActionContext.ApplyDamage`（`:328-351`）当前零调用**，是一条绕过护甲与 k_c 的裸标量伤害通道。新增伤害源时它是隐患，建议本轮删除或改为走结算核心。
4. **定点数 scale 10000**（`CombatChannelRules.Scale`），四舍五入只做一次（`FixedRound`，`:103-121`）。
5. **Preview 不得访问 RNG、不得发事件**（`ActionContext.cs:196-205`）。
6. **`CombatantAttack` 只有物理/法术两个字段**（`DamageSettlement.cs:52`）。若要做到「每通道一个攻击属性」，这是类型变更，会连带 `IDamageSettlementPolicy`（`RuleSetLayout.cs:7-18`）、`KernelCanonical`、回放格式标签一起动。
7. **单一事实源**：`PreparationEffectiveAttributesView` 只是预览 DTO（`PreparationModels.cs:105-108` 明确「浏览器不重算有效属性」），战斗真值走 `CharacterInstanceProfile.ApplyTo` → `AuthoritySession.cs:137-141` → `UnitState`。新属性必须走编译路径，不能只加视图字段。
8. **当前武器恒为准备期当前槽**：`WeaponComposition.Of` 固定 `currentOrdinal = 1`（`WeaponConcepts.cs:105-110`）。
9. **分支基线**：当前分支 `atb/design` 落后 `atb/code-review-hardening`（`a7a37f58`）29 个文件 / 6090 行——后者含六项缺口修复、新增的 6 个前端 ES 模块、`PreparationCompilePlanBuilder.cs`/`PreparationRoleDefaults.cs` 等。实施前需决定：把设计工作做在 `atb/design` 上并先把 `a7a37f58` 合入，还是直接在 `atb/code-review-hardening` 上继续。**Kernel 与 Characters 两层不受影响。**

---

# 第二部分 · 任务纲领

## 切分原则

每一刀都必须：**能独立验收、能独立回滚、且不改变既有数值结果**。

- **T0 → T1 → T2** 是主链。缺 T2，D8（技能同构）不成立，后面都是锦上添花。
- T3 / T5 / T6 / T8 依赖 T1–T2 建立的结构，但**裁定的口径已定，可以直接动手**；只有「具体数值」待定，不阻塞机制落地。
- T4 与 T3 相互独立，可并行。
- T7 是可观测性改造，可以推迟到新语义稳定后再做；但越晚做，解析旧格式的前端代码越多。
- **D11 贯穿每一刀**：每一刀在改规则时，必须把写死的阈值顺手提升为参数，而不是留一个新的硬编码分支。

## T0 · 基线固化（不改任何行为）

**目标**：把现有公式与硬规则钉成回归基线，让后续每一刀都有对照物。

**交付**
- 补齐 `DamageSettlement` 单测：武器 `T`/`B`/`X_c`/`μ` 的边界；技能固定值行为；null 通道真伤与治疗；护甲池顺序消耗；`k_c` 除法；`B = 0` 与 `μ ≤ 0` 的空结算路径。
- 内容校验回归测试：面板通道 ≤ 3、通道不重复、法术武器恰好一元素、群攻/随机 `HitCount = 1`、倍率预算（总量 1.30 / 单段 55%）、角色属性非负。**这些用例在 C1/C2/C3 放宽后需要同步改写**，所以要在 T0 就标好「哪些断言将被裁定推翻」。
- **数值快照基线**：为 `content/base.v2.json` 的 22 把武器 × 11 个角色 × 代表性目标防御，生成一份「出手伤害期望表」（T0 产出，后续每一刀都要能对表）。
- **参数清单**：把 `ContentValidation.cs` 与 `DamageSettlement.cs` 里所有写死阈值列成一张表（数值、位置、谁依赖它），作为 D11 整改的施工单。

**验收**：现有 1,119 项 .NET 测试保持全绿；新增基线用例全绿；快照表可复现。

**不做什么**：不改公式、不改内容数据、不改任何类型。

## T1 · 抽出共享缩放内核（不改数值）

**目标**：把「面板 → T → 按通道分散」从 `ResolveWeaponAttack` 里抽成与武器/技能无关的共享函数，让技能可以复用同一段流程。

**触及**
- `src/AtbDuel.Kernel/Combat/DamageSettlement.cs`：新增 `ResolvePanelScaling(panel, attack, scalings)`；`ResolveWeaponAttack` 改为调用它，**数值结果必须逐位相同**。
- `src/AtbDuel.Kernel/Definitions/Profiles.cs`：抽出「缩放描述」载体（承载 T2 需要的每通道来源与百分比）。

**不做什么**：不动内容数据、不改系数语义、不碰技能路径、不改 `CombatantAttack` 类型。

**验收**：T0 快照逐位一致；`DamageSettlement` 全部单测通过；回放摘要不变。

## T2 · 技能接入属性缩放（核心，D8）

**目标**：技能与普攻同构——技能同样有「面板 + 缩放来源 + 通道分散」，走 T1 建立的同一段缩放内核。

**设计要点**
- `SkillPowerTierDefinition` 增加缩放描述：要么每个 effect component 带自己的缩放来源与百分比，要么 tier 级带一个缩放描述。
- **不要复用 `SkillEffectComponent.Amount`**：现有 `Amount` 是「固定值」语义，复用会破坏既有内容与语义。建议新增独立字段，让「固定值」与「参与缩放的面板值」显式区分。
- `ResolveSkillEffects` 增加 `CombatantAttack` 参数并走 T1 的缩放内核；**治疗与 null 通道不参与缩放**。
- 与 D11 对齐：缩放来源与百分比都用**显式字段**表达（来源是枚举、百分比是基点整数），不引入「按武器类别猜来源」的隐式推导。

**触及**
`ContentDefinitions.cs`（`SkillEffectComponent` / `SkillPowerTierDefinition`）→ `ContentValidation.cs`（技能校验）→ `ContentPackV2.cs`（读写，`:231-275` 技能写入段）→ `AuthoritySkillCatalog.cs`（`ToKernelEffects:54-60`、`ResolveOrderSkillSpec:172-216`）→ `Profiles.cs`（`SkillProfile:56-75`）→ `DamageSettlement.cs` → `BaselineActions.cs`（`ApplyEffect:292-298`）→ `KernelCanonical.cs`（技能序列化 + **格式标签升级**）。

**必须同步**：内容 schema 版本、回放格式标签、历史转录的兼容策略（明确「不再可导入」或提供 v6→v7 迁移）。

**验收**
- 技能伤害随持有者属性单调变化的用例；
- 物理专精角色用物理技能、法术专精角色用法术技能的对照用例；
- 既有 22 个技能在「关闭缩放」开关下数值逐位不变。

## T3 · 分级缩放与通道级来源（D4）

**目标**：把「裸系数」升级为「分级缩放」，并允许**每个通道有自己的来源**（物理武器的火焰通道走法术属性）。

**已定**：机制要做；**S/A/B/C/D/E 的百分比数值待定**，在最终数值曲线阶段给定。实现上分级应是一层**可覆盖的便捷写法**，默认映射到当前既有系数，**保证旧内容数值逐位不变**。

**触及**
`ContentDefinitions.cs`（新增缩放等级类型 + 通道级缩放描述）→ `ContentValidation.cs` → `ContentPackV2.cs` → `WeaponInstanceProfile.cs` → `WeaponCompiler.cs`（`ToKernelProfile:31-73`）→ `Profiles.cs` → `DamageSettlement.cs` → `KernelCanonical.cs` → Host DTO（`HostDtos.cs:353-355` catalog）与前端展示（`domain.js` 的 `describeDamagePanel`）。

**不做什么**：先加字段、默认映射到现状系数，**不改动已发布内容的任何数值表现**。

**验收**：旧内容在新结构下产出逐位相同伤害；分级单调性用例；通道级来源用例（`w19` 炎纹刀的 Fire 通道改走法术属性）。

## T4 · 防御归属角色个体，叠加且随装备替换而变（D1 剩余部分，C5）

**目标**：角色个体持有各通道防御值；最终防御 = 角色个体基础值 **+** Σ 已装备防具贡献；换装时随之重算。

**已定口径**
- **叠加**，不是替换。
- 角色个体与防具使用**同一种通道防御表示**（当前实现是百分比抗性 `k_c`，基线 10000=1.00），保证聚合仍是「每通道一个值」的单一求和。
- 甲的 HP（物理/法术甲池）同样参与叠加；现有 `ArmorComposition.Evaluate` 已经是叠加语义，**要补的是角色个体那一半**。

**触及**
`CharacterInstanceProfile`（新增通道防御字段 + 甲池字段）→ `ApplyTo` → `RoleCoreDefinition`（可选默认）→ `ArmorConcepts.cs`（聚合口径：个体基础 + 防具贡献）→ `AuthoritySession.cs:137-141`（种子）→ `KernelState.cs`（`UnitState` 防御字段）→ `KernelCanonical.cs` → `PreparationSession.Views.cs:230-252`（预览）→ 前端角色本体属性编辑面板 → **档案 schema 与迁移阶梯**（`PlayerCharacterCollectionFileAdapter.cs`、`PlayerCollectionMigrator.cs`，schema 11 → 12）。

**验收**：个体防御 + 防具防御的叠加用例；**换装后防御值正确重算**的用例（换一件甲 → 总量随旧件移除新件加入而变化）；档案迁移用例；前端可编辑并持久化；旧档案仍可读。

## T5 · 类别默认连招规则 + 预算参数化（D6、C3、D11）

**目标**：武器分类给予默认连招次数与次数间倍率；连招倍率预算从写死常量提升为参数。

**已定**
- 小刀 60/60/40（合计 1.60）是合法配比 → 旧的「总倍率 ≤ 1.30 / 单段 ≤ 55%」不再是通用上限。
- 具体预算数值在最终数值曲线、逐把配平时给定。

**触及**
`WeaponCategoryDefinition`（内容层增加类别默认连招规则）→ `ContentDefinitions.cs` → `ContentValidation.cs`（武器倍率缺省继承类别；预算改为读参数）→ `ContentPackV2.cs` → `WeaponInstanceProfile.FromDefinition`（`:19-30`）。

**不做什么**：不改变已有 22 把武器的连招表现。

**验收**：类别默认值在缺省时生效；显式覆盖优先于类别默认；**超预算组合在预算参数收紧时仍会被拦截**（用参数化后的规则跑同一批用例）。

## T6 · 进攻方式扩展：多元素法杖 + 多段随机飞刀（D7、C1、C2）

**目标**：法术武器可多元素；群攻/随机武器可多段。

**已定**
- 法术武器多元素：放宽面板约束，各元素按 `r_c = amount_c / B` 分散。
- 飞刀式群攻 + 随机分配：允许多段。
- **仍待定的小项**：多段随机的目标选取次数（每段各选一次 vs 一次选定多目标）——它决定 RNG 消耗次数，属确定性契约，必须显式定。

**触及**
`ContentValidation.cs`（放宽并参数化面板与 `HitCount` 规则）→ `DamageSettlement.cs` → `BaselineActions.cs`（`ResolveRandom:235-257` 多段随机）→ `ActionContext.cs`（RNG 调用点数量）→ `KernelCanonical.cs`（若 RNG 消耗序列进入摘要需确认）。

**验收**：多元素法杖的通道分散用例；多段随机的总次数与目标分配用例；**RNG 消耗次数可断言**（确定性要求，`ActionContext.cs:196-197`）。

## T7 · 事件载荷结构化

**目标**：让新伤害语义可观测——当前 `DamageDealt.Detail` 是有损字符串，前端按文本解析。

**触及**
`DamageSettlementResult`（结构化 outcome 其实已存在，问题在事件载荷）→ `KernelEvents.cs`（`DamageDealt:110`）→ `Facts/FactSemantics.cs` → `AuthorityProjector.cs` → `Contracts/Projection.cs` → 前端 `domain.js`（`formatDamageDetail`）。

**验收**：前端不再解析字符串；旧转录导入明确失败或提供迁移路径。

## T8 · 直冲型攻击方式（D7、C6）

**目标**：新增一种进攻方式——攻击沿直线推进，穿过路径上的友方单位，在**第一个敌方单位**处停下并结算，不继续穿透。射程即推进预算。

**这是新概念，不是补丁**
- 现有 `BattlefieldLayout` 只有无向邻接与标量距离，**没有方向/射线**（`BattlefieldLayout.cs:7-9`、`:24-26`、`:112`）。
- 需要新增**可插拔的路径枚举算子**（从某位置按某方向给出有序位置序列），并**并入 `Signature`**（`:118`、`:189-215`），因为它改变战斗语义、必须参与回放摘要。
- 需要新的进攻方式标识（不是 `TargetMode` 的取值——`TargetMode` 是「选谁」，直冲是「怎么推进」）；两者要分清，避免把新概念硬塞进旧枚举（D11）。

**触及**
`BattlefieldLayout`（路径算子 + 签名）→ 内容层战场定义（若路径需要随内容配置）→ `ActionContext`（合法目标集与推进求解）→ `BaselineActions`（新的结算分支）→ `ActionModels.cs:9-40`（新的拒绝码，如「路径上无敌人」）→ `KernelCanonical.cs`（签名/摘要）。

**仍待定的小项**：方向由攻击方选（向前/向后）还是固定向前。

**不做什么**：不碰伤害结算；不改动已有三种进攻方式的行为。

**验收**：直冲穿过友方、停在首个敌方的用例；路径上无敌人时的拒绝用例；**公开视角不得泄漏路径上被穿过的友方/敌方身份**（沿用现有 visibility 规则，`AuthorityProjector.cs:203-214`）；回放摘要随签名变化而变化且仍可校验。

## 仍待定清单

| 编号 | 问题 | 阻塞切分 |
|---|---|---|
| **C0** | 实施基线分支：`atb/design` 先合入 `a7a37f58`，还是直接在 `atb/code-review-hardening` 上做 | 全部切分 |
| **C4** | S/A/B/C/D/E 的百分比映射表；连招倍率预算的具体数值 | T3、T5（**不阻塞机制落地，只阻塞最终配平**） |
| **C8** | 多段随机的目标选取次数（每段各选 vs 一次选定多目标） | T6 |
| **C9** | 直冲方向由谁决定 | T8 |

## 建议执行顺序

```
C0 裁决 → T0 基线 → T1 共享内核 → T2 技能同构（核心）
        → T3 分级缩放（数值留空待配平）
        → T4 个体防御（叠加 + 换装重算）
        → T5 类别连招 + 预算参数化
        → （C8）→ T6 进攻方式扩展
        → T7 事件载荷结构化
        → （C9）→ T8 直冲型攻击方式
```

## 每刀的通用约束

- **失败原子性**：命令 / 编译 / 写盘失败不得留下半提交状态。
- **单一事实源**：新属性必须走「内容定义 → 个体档案 → 准备合成 → 编译 → 有效属性 → 内核单位」全链，不得只在视图层加。
- **窄接口定向装配**：新协作者经窄接口单向访问聚合根；禁止用 `partial` 隐藏行数。
- **D11 参数化优先**：改规则时顺手把写死阈值提升为参数，不新增专属分支。
- **每刀补针对性单测**，并做一次**变异验证**（把新逻辑改回旧行为，确认用例会红），防止写出恒真断言。
- **集中跑一轮验收**：Debug/Release 构建 0 警告；10 个 .NET 测试项目全量；前端模块测试；两组浏览器 E2E；`ContentTool validate`。
- **未经明确指示不 commit。**

---

# 附录 · 证据索引

| 主题 | 主要位置 |
|---|---|
| 伤害结算核心 | `src/AtbDuel.Kernel/Combat/DamageSettlement.cs`（`:8-42` 通道/层/武器种类/比例常量；`:44-52` 分量与 `CombatantAttack`；`:88-101` 有损描述串；`:132-179` 武器；`:181-211` 技能；`:213-266` 护甲结算；`:268-281` 抗性查询与防御快照） |
| 内核战斗类型 | `src/AtbDuel.Kernel/Definitions/Profiles.cs`（`:9-14` 目标模式；`:23-52` 武器档案；`:56-75` 技能档案） |
| 行动与连招 | `src/AtbDuel.Kernel/Actions/BaselineActions.cs`（`:3-19` 动作目录；`:150-177` 普攻合法性；`:201-257` 单/群/随机连招；`:292-298` 技能效果；`:306-478` 技能订单动作） |
| 应用结算 | `src/AtbDuel.Kernel/Actions/ActionContext.cs`（`:196-205` 预览纪律；`:260-326` 结算与落血；`:328-351` 未使用的裸伤害通道；`:375-409` 合法目标集） |
| 内核单位状态 | `src/AtbDuel.Kernel/State/KernelState.cs:41-108`（`:51-58` 防御与攻击属性） |
| 回放摘要 | `src/AtbDuel.Kernel/Replay/KernelCanonical.cs`（`:14-62` 配置摘要与格式标签；`:138-197` 武器/技能档案序列化；`:277-296` 单位状态序列化） |
| 结算策略注入点 | `src/AtbDuel.Kernel/Environment/RuleSetLayout.cs`（`:7-18` 策略接口；`:36-58` 直伤策略；`:175-183` 空手档案） |
| 战场几何与直冲落点 | `src/AtbDuel.Kernel/Environment/BattlefieldLayout.cs`（`:7-9` 位置节点与邻接；`:24-26` 构造参数；`:112` 默认距离算子；`:118` 签名；`:161-186` 线性布局；`:189-215` 签名构造） |
| 内容定义 | `src/AtbDuel.Characters/Content/ContentDefinitions.cs`（`:20-93` 通道与层/规则；`:95-136` 通道分量/抗性/防具；`:140-196` 武器；`:211-243` 技能档位与效果分量；`:351-386` 角色模板与默认值） |
| 内容校验（硬规则） | `src/AtbDuel.Characters/Content/ContentValidation.cs`（`:44-95` 角色；`:170-262` 武器；`:317-377` 技能；`:819-865` 防具） |
| 内容编解码 | `src/AtbDuel.Characters/Content/ContentPackV2.cs`（`:185-229` 武器写入；`:231-275` 技能写入；`:379-411` 角色写入；`:1250-1299` 角色读取） |
| 个体档案 | `src/AtbDuel.Characters/Domain/CharacterInstanceProfile.cs`（`:9-16` 字段；`:18-34` 从模板复制；`:44` 校验；`:99-123` 覆盖模板） |
| 武器/防具/技能个体档案 | `src/AtbDuel.Characters/Concepts/WeaponInstanceProfile.cs:7-59`；`ArmorInstanceProfile.cs:7-11`；`SkillConcepts.cs:12-15`、`:23-28`、`:55-59`、`:163-190`、`:198-250` |
| 防具聚合 | `src/AtbDuel.Characters/Concepts/ArmorConcepts.cs:114-117`、`:124-157` |
| 武器/技能编译到内核 | `src/AtbDuel.Authority/Composition/WeaponCompiler.cs:31-107`；`AuthoritySkillCatalog.cs:18-28`、`:54-60`、`:68-118`、`:172-216` |
| 会话→内核种子 | `src/AtbDuel.Authority/AuthoritySession.cs:82-95`、`:99`、`:111-141`（`:137-138` 攻击属性；`:139-141` 防御） |
| 准备期有效属性（预览） | `src/AtbDuel.Authority/Preparation/PreparationSession.Views.cs:110-253`（`:118` 覆盖；`:190` 防具聚合；`:230-252` 输出）；`PreparationModels.cs:105-108`、`:126-148` |
| 投影契约 | `src/AtbDuel.Contracts/Projection.cs:205`、`:216-238`、`:410-423` |
| 内容数据 | `content/base.v2.json`（22 把武器、22 个技能、11 个角色、7 件防具、7 个武器类别） |
