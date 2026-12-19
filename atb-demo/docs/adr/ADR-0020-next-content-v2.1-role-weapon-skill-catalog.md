# ADR-0020 next 内容格式 2.1：角色牌、武器与技能的目录边界

- 编号：ADR-0020
- 状态：已接受（2026-12-19 用户确认；S1-b 的唯一实施依据）
- 日期：2026-12-19
- 相关决策项：S1-b 内容目录与新模型概念补齐；S1-c 前置条件；内容单一来源
- 上游/依据：ADR-0019（已接受）§3、§5 第 2 项、`docs/40`、`docs/41`
- 影响面：若接受，后续只扩展 `AtbDuel.Characters.Content` 的内容格式、校验、强类型、基础内容包与内容工具；不改 Authority/Kernel/v3 规则、Host 玩法或旧原型
- 替代/被替代：无；不替代 ADR-0001–0019，不改变 ADR-0018 的待评审状态

## 1. 背景与问题

S1-a 已让真实 Host 在启动时加载并校验 `next/content/base.v2.json`，但当前格式 2.0.0 只有角色核心、生产者、工作台与订单。它没有武器类别目录、武器目录、技能目录与角色牌文字，角色的 `weaponCategories` 只是无目录约束的字符串。`ContentRuleset` 虽已有 `CellsPerSide`、`UnitsPerSide`、`HandSize`、`WeaponsPerUnit`，也还没有表达这些概念所引用的对象。

因此 S1-c 无法只用 next 内容创建旧原型表现出的选角与编成体验；若 Host 自己再放一份武器/技能常量，就会恢复第二真相。

本 ADR 只决定 **next 自己的内容格式 2.1 与静态目录边界**。它不是把旧 `pack.json`、旧 `DuelContentContracts` 或旧 `DuelSession` 嵌入 next。旧原型只提供概念与可复用的参考数据来源。

提案前复核了冻结原型 `atb-demo/content/base/pack.json`：实际为 6 个类别、30 个角色、18 把武器、6 个技能；类别 id 与 §2.2 的 6 项一致，武器的命中/伤害/射程/目标方式/`tickModifier`/重量均有值，技能的目标方式/效果/目标侧/数值/最大目标数均有值。旧 `DuelWeaponDef.Weight` 类型可空，但基础数据全部非空；本提案据此只要求基础 2.1 目录中的 `weight` 非空，不据此宣称所有未来扩展都必须非空。该实查只验证数据形状，不把旧类型或旧规则代码带入 next。

## 2. 决策（已接受，2026-12-19）

### 2.1 版本与兼容

1. **必须**把内容格式版本从 `2.0.0` 升为 `2.1.0`。`ContentPackV2.SupportedContentVersion` 只接受 `"2.1.0"`；旧 `"2.0.0"` 仍按既有 `content.version.unsupported` 拒绝，不做隐式补默认值、不保留双版本解析分支。
2. **必须**把 `next/content/base.v2.json` 的 `contentVersion` 升为 `"2.1.0"`、`version` 升为 `"2.1.0"`；文件路径与 `ContentPackV2`/`ContentPackV2Codec` 类名暂保留（“V2”是内容家族名，不是格式版本号）。`AtbDuelApi.Version` 不变。
3. 内容规范哈希按新文件与规范序列化重算并写入测试/工具输出；旧哈希 `cd135c4c…d1e7` 只留作 2.0.0 历史。
4. 迁移仅为一次性、经审核的静态数据更新：按旧原型角色 id 给 `base.v2.json` 的 30 个角色补 `persona`，新增 6 类、18 武器、6 技能的 next 定义。内容数值是原型对齐的**结构基线**，不是配平定稿；next 运行时不读取旧 `pack.json`。

### 2.2 新增的必需顶层目录

`ContentPackV2` 必须新增三个非空、稳定排序的顶层数组：`weaponCategories`、`weapons`、`skills`。缺字段使用既有 `content.field.missing` 的可读路径错误；空目录作为语义错误拒绝。

1. **武器类别 `WeaponCategoryDefinition`**：`{ id, name, note? }`。
   - `id` 必须非空且在包内唯一；`name` 必须非空；`note` 可省略。
   - 它承接角色 `weaponCategories` 的含义；类别是数据定义，不硬编码在 Kernel、Host 或页面。
   - 基础包给 6 类：`axe_hammer`、`sword_blade`、`short_weapon`、`long_weapon`、`bow_crossbow`、`hidden_weapon`，名称与说明作为参考内容。

2. **角色牌 `RoleCoreDefinition` 补充字段**：现有字段不放宽，新增必需非空字符串 `persona`。
   - `role.weaponCategories` 的非空/去重约束保留，并**必须**校验每个引用能在 `weaponCategories` 找到；不得出现孤立类别或空引用。
   - 基础包 30 个角色的 id/名称/数值/形状/液性/容量/可用类别保持原型对齐来源；只补角色牌文字，不把旧 `allowedCategories` 字段改名搬入。

3. **武器 `WeaponDefinition`**：`{ id, name, category, hitCount, damagePerHit, range, targetMode, tickModifier, weight, note? }`。
   - `id`/`name` 非空唯一；`category` 必须引用已登记的类别。
   - `hitCount > 0`、`damagePerHit > 0`、`range > 0`；`targetMode` 为 next 自有枚举 `Single | Group | Random`；`tickModifier` 是整数（允许负、零、正）；`weight` 是非空字符串（基础包可用旧原型“重/偏重/中/轻”）；`note` 可省略。
   - 基础包 18 把（`w01`–`w18`）按旧原型的类别/命中/伤害/射程/目标方式/速度修正/重量迁移为 next 字段；不得沿用旧 `DuelWeaponDef` 作为存储类型。

4. **技能 `SkillDefinition`**：`{ id, name, category, effect, targetSide, targetMode, range, value, maxTargets, allowSelf, note? }`。
   - `id`/`name` 非空唯一；`category` 必须引用已登记类别。
   - `effect` 为 next 自有枚举 `Damage | Heal`，`targetSide` 为 `Enemy | Ally`，`targetMode` 为 `Single | Group | Random`；`range > 0`、`value > 0`、`maxTargets >= 1`；`allowSelf` 为布尔；`note` 可省略。
   - 基础包 6 个技能（`sk_axe`、`sk_sword`、`sk_dagger`、`sk_spear`、`sk_bow`、`sk_hidden`）按旧原型概念迁移。Schema 允许一个类别对应零/多个技能；基础包目前每类 1 个，不把此数量写成通用约束。

### 2.3 编成边界：复用容量，不另造静态阵容表

1. **不**新增 `formations`/`squads` 预设章节；编成是玩家对目录的选择，不是内容目录本身。
2. 编成的数据前提由下一内容模型提供：角色可用类别 → 可用武器目录；每侧格位数、上阵单位数、起手牌数、每单位武器数继续由现有 `ContentRuleset` 的正整数语义承担。不得在 Host/UI 复制一套 `3/3/6/2` 常量。
3. “从手牌选 3 名、同侧武器卡互不重复、当前/后备不同、格位不重复、暗置/翻开交接”等**动态合法性与准备流程规则留给 S1-c 的独立 ADR**；本 ADR 不决定/实现它们。S1-b 只能提供校验所需的数据与引用完整度，不把旧原型这些规则称为 next 已实现。

### 2.4 强类型、编解码与工具

1. `AtbDuel.Characters.Content` 新增上述强类型及 next 自有枚举；不引用旧 `AtbDuel.Contracts` 的 `DuelWeaponDef`/`DuelSkillDef`/`DuelTargetMode`。
2. `ContentPackV2Codec` 必须对三个新目录做结构解析、稳定规范序列化与哈希；规范排序：类别按 `id`、武器按 `id`、技能按 `id`，角色继续按 `id`。枚举使用现有内容格式的稳定文本（建议 `Single/Group/Random`、`Damage/Heal`、`Enemy/Ally`，不引入第二个 JSON 大小写约定）。
3. `ContentValidation` 必须至少覆盖：目录缺失/空、重复 id、空文本、无效数值/枚举、角色引用未知类别、武器引用未知类别、技能引用未知类别、仅存在于目录但未被角色使用（仍允许，不报错）。错误必须含稳定 code 与 JSON 路径；不得仅靠反序列化抛异常。
4. `AtbDuel.ContentTool` 的 `validate`/`enumerate` 输出新增 `weaponCategories`、`weapons`、`skills` 计数并能通过 smoke；不把内容计数硬写为 authority/UI 行为。`ContentBalanceAnalyzer` 若扩展，只能做声明元数据统计，不宣称平衡结论。
5. 本次不改 Host 的 HTTP DTO/路由/UI；S1-c 需要时另提契约与版本。

### 2.5 明确不做什么

- 不把武器/技能变成 Kernel 新动作，不实现命中、治疗、范围、技能消耗或目标选择规则；不改 `AtbDuel.Kernel`、`AtbDuel.Authority`、`AtbDuel.Transport`、`AtbDuel.V3Integration`、`v3/`。
- 不改变现行 3v3 Host 夹具、`play.bat` 玩法或 `/api/intent`；不改旧原型、旧 `run.bat` 或旧内容文件。
- 不把旧 `pack.json` 当运行内容来源，不将旧 `weaponCategories/weapons/skills` 原样嵌入 next 类型；不声称选角/编成/热座 UI 已做好。
- 不决定 Q20、F4 全量、PVP、真实联机、数值配平或最终手牌/抽牌机制。

## 3. 未决与边界

- `weight`/`note`/`persona` 是展示/元数据语义，不参与规则；`tickModifier` 的最终战斗结算含义未由本 ADR 固定。
- `maxTargets` 与 `targetMode` 的组合、`allowSelf` 的精确目标候选集、技能次数/资源代价、武器卡是否跨角色共享、起手 6 张如何抽取，均由 S1-c 或规则 ADR 决定。
- 规范哈希变化会使旧 `ContentToolV2Tests` 的 version/count/hash 断言更新；不保留 2.0.0 兼容解析分支。
- 本 ADR 不新增 ADR-0018 的接受状态，也不把 ADR-0019 的已接受范围扩大到未经本 ADR 批准的 schema。

## 4. 替代方案与取舍

1. **保留 2.0.0，三新目录可选。** 否决：会让不完整内容继续合法，Host/运行时必须到处判空，版本不能表达“S1-c 依赖的目录已存在”；旧包默认值会形成第二规则源。
2. **新开 ContentPackV3 类/文件并立即改名。** 否决：当前所有消费者都在仓内，新增第二 codec/类型只会产生迁移重复与双轨；2.1.0 清晰表达同族内扩展。若未来出现不兼容重构再另立 ADR。
3. **本轮一起实现编成校验器、准备协议或技能效果。** 否决：会跨越 S1-b 的静态目录范围，需要先决定目标模式、准备/交接协议、Kernel 新动作与平衡，超出本轮可独立验收边界。
4. **直接复用旧 `DuelContentContracts`。** 否决：旧类型属于冻结原型，混入 next 会违背 ADR-0006 依赖方向与 ADR-0019 的新模型基底原则。

## 5. 影响与迁移

- `ContentPackV2` 增加三目录与角色 `persona`；`ContentPackV2Codec`/`ContentValidation`/`ContentTool` 和现有 `ContentToolV2Tests` 同步。
- `next/content/base.v2.json` 升内容/包版本并补目录与角色文字；`ComputeHash` 改变，所有固定 hash 文档与 smoke 更新。
- 现有 Host 仅经 `HostContentRuntime` 调 codec，需随新内容格式一起实测启动与 `/api/meta` 新 hash；不改变固定角色/战斗逻辑。
- 旧文档与 ADR 不改写历史；后续实现记录另设 `docs/42` 并同步索引、`docs/09`、`docs/29`、根说明书。

## 6. 验证与验收判据

若用户接受本 ADR，实施时必须：

1. 增加内容目录的正反例测试，至少覆盖：2.0.0 被拒、缺失/空目录、重复 id、未知类别引用、角色空类别引用、非法数值/枚举、规范序列化 round-trip/哈希稳定、工具 smoke 计数。
2. 用 `ContentTool validate` 校验新版 `base.v2.json` 成功，输出新版本、6 类/18 武器/6 技能及新 hash；`ContentPackV2Codec.Parse` 能加载并确定性重放。
3. 更新并跑通 Characters/ContentTool/Host 现有测试，再跑 `atb-demo/verify.bat --no-pause`，Debug/Release 全绿；记录新 next 总数，旧原型仍为基线。
4. 生产改动只限 Characters 内容层、基础内容与工具/测试；不得改 Authority/Kernel/Transport/V3Integration/v3/Contracts 或 Host 行为来“顺带”实现 S1-c。

接受判据：用户确认 §2 的 2.1.0 版本、三目录与角色 `persona`、编成仍复用 ruleset 且动态规则留给 S1-c、以及 §6 的验收范围后，本 ADR 转已接受并作为唯一 S1-b 实现依据。
