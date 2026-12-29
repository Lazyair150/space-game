# ATB 攻防数值模型代码审查问题总档案

> 本文集中记录 ATB 攻防数值模型重构期间已经识别的代码问题、架构纠偏、已提交修复、回归覆盖和仍需审查的边界。它是持续维护的审查台账，不替代设计纲领或逐轮执行记录。
>
> **维护规则：** 每一轮审查开始前先核对分支 HEAD 与相关代码；每轮结束时，把新增问题、证据、修复提交、测试和遗留风险追加到本文。只有经代码和测试确认的事实才标记为“已修复”；未实际运行的测试必须标记为“已编写、未运行”。不要把待审查假设写成已发现缺陷。

## 1. 审查基线与验证约束

- 仓库：`Lazyair150/space-game`
- 分支：`atb/code-review-hardening`
- 本文首次建立时 HEAD：`69ce629fbd375fe61d41710d5e9f28206b246045`
- 本文首次建立日期：2026-12-28
- 当前执行环境未提供 .NET SDK；不能在此环境运行 `dotnet build` 或 `dotnet test`。
- 本轮以及此前多数轮次的回归测试均为源码层面新增，**未实际运行**。不能将其表述为测试通过或编译通过。
- 不主动触发或等待 GitHub Actions / CI。
- 每个完整任务切片只形成一个提交；提交前核对 HEAD，使用非强制 fast-forward 更新并带 expected SHA；提交后重新读取分支和提交差异确认。

## 2. 已确认问题与处理记录

### 2.1 伤害结算职责曾存在混淆风险

**问题/风险：** 攻击数值构成、攻击行动组织、目标防御结算和战斗状态提交如果混在同一层，会导致技能/武器各自重复实现公式，或让共享结算器承担目标选择、随机、阵营等不属于数值结算的职责。

**已确认架构：** 固定为四阶段：
1. **伤害包构成：** 攻击者依据武器/技能、属性来源、系数、通道面板、加成与倍率构成 `DamagePacket` / `AttackDamageProfile`。此阶段不读取目标防御、阵营和抗性。
2. **行动组织：** 武器/技能行动层组织攻击段、目标选择、Single/Group/Random 命中方式和顺序。攻击者侧输入不变时可复用伤害包；输入变化时重新构成。每个目标、每段结算时读取最新防御快照。
3. **共享结算：** 结算器只接收伤害包和目标防御快照，处理通道抗性、物理/法术护甲池、溢出和逐通道结构化结果；不负责角色对象、阵营、目标选择、随机或攻击段数。
4. **结果提交：** `ActionContext.ApplyDamagePacket` 捕获目标当前防御快照，调用结算策略，再由 `CommitDamageSettlement` 提交护甲/HP变化、死亡事实、预览效果和战斗事件。

**状态：** 已作为实现架构贯通；后续审查重点是新行动路径是否绕开统一入口或使用过期防御快照。

### 2.2 武器伤害面板通道数量与类型限制过严

**原问题：** 内容校验曾把面板限制为最多三个通道，并限制法术武器只能有一个元素通道、物理武器最多一个元素通道；这些不是共享结算内核的能力限制，也不是用户确认的玩法规则。

**处理：**
- 面板上限放宽为伤害通道总数 7。
- 法术武器允许多个元素通道，但不允许物理通道。
- 物理武器至少包含一个物理通道，并允许多个元素通道。
- 保留通道唯一性、金额为正等结构校验。
- 内核仍使用统一的通道面板分配和结算入口。

**回归覆盖：** 内容校验与内核测试覆盖多元素法术武器、物理武器多元素面板、最多七通道及统一结算。

**历史轮次：** T6 多元素武器面板切片（执行记录前期轮次）。

### 2.3 Random 多段攻击的目标分配语义需要逐段刷新

**原问题/风险：** 若 Random 只在攻击行动开始时抽取一次目标，多段攻击会错误地锁定目标；当前目标死亡后也可能继续尝试攻击已死亡对象，或无法让前排死亡后暴露的后排进入后续段候选。

**已确认语义与处理：**
- `TargetMode.Random + HitCount > 1` 时，每段都重新构造当前合法存活目标集合并抽取。
- 允许不同段重复命中同一目标。
- 已死亡目标不会进入后续候选。
- 前排目标死亡后，后续段重新筛选，后排目标可以成为候选。
- Group 语义不同：每段对全部合法目标结算，不把 Group 误作随机分摊。
- 预览分支不访问 RNG，也不实际抽取随机目标。

**回归覆盖：** 内核行动测试覆盖多段重复命中、死亡目标过滤、前排死亡后后排暴露；后续也覆盖技能 Random。

### 2.4 连招倍率上限属于未经确认的平衡限制

**原问题：** 旧校验强制总倍率不超过 13000，且单段不得超过总倍率的 55%，会拒绝用户明确认可的 60%/60%/40% 连招。该限制不是算法不变量。

**处理：**
- 删除总倍率 1.30 上限和单段 55% 上限。
- 保留段数与倍率列表数量匹配、倍率必须为正数等结构约束。
- 不擅自填入 S/A/B/C/D/E 等级系数；等待最终平衡阶段由用户提供。

**回归覆盖：** 内容测试覆盖 60%/60%/40% 配置。

### 2.5 角色基础防御与装备贡献必须独立、重新合成

**问题/风险：** 如果换装时把装备贡献累加写回角色基础防御，反复换装/卸装会重复叠加；若准备期预览与正式战斗使用不同合成路径，也会出现预览与实战防御不一致。

**处理：**
- `RoleCoreDefinition` 与 `CharacterInstanceProfile` 持有角色基础物理甲池、法术甲池和通道抗性。
- 个体档案从模板复制基础值；修改个体档案不会回写共享模板。
- `ArmorComposition.Evaluate` 从角色基础值开始，叠加当前装备贡献，每次重新计算完整结果。
- 准备期预览和 Authority 战斗种子使用同一组合入口。
- 换装/卸装只改变装备贡献，不修改角色本体基础值。
- 每次合成使用 checked 累加并检查总防御边界；溢出或超限抛异常，不静默 clamp。
- 旧 ContentPackV2 JSON 缺少新增字段时继续使用零甲池和默认 10000 抗性基线。

**回归覆盖：** 角色个体档案隔离、装备组合、替换物理/法术防具再卸装、预览结果与 Authority 编译结果一致，以及合成边界测试。

**仍需审查：** 角色档案和装备实例是否还有集合属性的外部可变别名；装备来源在创建对局后是否可能被延迟读取。

### 2.6 普攻与技能需要共享数值内核，但保留领域身份

**原问题/风险：** 武器与技能各自复制攻击属性公式会导致数值口径分叉；反过来把武器与技能强行合并为同一领域对象也会抹掉各自的内容语义和行动职责。

**处理：**
- 新增内核中立的 `AttackDamageProfile`，承载通道面板、物理/法术攻击来源和属性系数。
- 武器和技能分别适配为共享输入，统一调用伤害构成与防御结算。
- 武器/技能仍保留各自领域定义、目标组织和行动流程。
- 技能等级可选配置 `AttackKind`、属性系数、HitCount 和段倍率；开启属性缩放时 Effects 作为面板，通道金额合计必须与 Value 一致。
- 技能固定效果（包括真实伤害和治疗）保留原语义，并支持逐段倍率。
- 技能每段独立读取目标当前防御；目标在前一段死亡后停止对该目标后续结算。
- 旧内容缺少新字段时维持固定技能效果与单段默认行为。

**回归覆盖：** 技能内容校验、JSON 往返、法术属性缩放、固定效果、多段与 Authority 行为测试。

### 2.7 结构化伤害结果不能只依赖 Detail 字符串

**原问题/风险：** 只用拼接字符串表达逐通道结果，消费者难以稳定读取甲层、原始伤害、护甲消耗、溢出和击破语义。

**处理：**
- `DamageDealt` 事件增加逐通道 `DamageOutcomeSnapshot`。
- 字段包含 Channel、Layer、RawDamageFixed、ConsumeFixed、ArmorSpentFixed、OverflowFixed、BrokeArmor、BypassedArmor。
- Authority Projector 投影为 `ProjectedDamageOutcome`。
- 旧 Detail 字符串保留兼容；新消费者优先使用结构化 DamageOutcomes。
- 非结算事件和旧直接 ApplyDamage 路径不伪造通道信息，允许 DamageOutcomes 为空。
- 覆盖多个 Viewer、导出 Replay 与 JSON 往返。

**仍需审查：** 新增事件消费者、回放迁移和事实合并路径是否全部保留结构化载荷。

### 2.8 前排阻挡曾被错误建模为冲锋路径

**原问题：** 早期曾尝试用 `ChargeFirstEnemy` / 攻击路径枚举表达“前排阻挡后排目标选择”，把目标可选性误建模为移动/冲锋路径。

**纠正与处理：**
- 移除 ChargeFirstEnemy 与相关路径模型。
- 武器定义和技能等级分别配置 `CanSelectTargetsBehindUnits`。
- true 表示可越过前方单位选择后方目标；false 表示同目标阵营的前排存活、未冻结且符合目标选择条件的单位遮挡后方目标。
- 不根据 Range、AttackKind 或 Single/Group/Random 自动推断穿透能力。
- Group/Random 仅组织目标集合，不代表穿透。
- 遮挡规则统一用于 Single、Group、Random 与技能目标筛选。
- 每段随机重新筛选；前排死亡后后排开放。
- 旧 JSON 缺省 true，保持兼容；基础内容显式表达近战阻挡、远程/贯穿技能可穿透等已确认语义。
- Cell 有序位置按坐标处理，不依赖 Positions 数组存储顺序。

**适用边界：** 当前遮挡规则依赖 Cell 表达的一维前后顺序，不等于任意分叉/网格拓扑的通用视线或寻路算法。若未来需要复杂拓扑，必须先定义路径选择语义。

**回归覆盖：** 武器/技能 Single、Group、Random；目标阵营隔离；死亡/冻结前排；多段随机；自定义乱序 Cell；双方向 TraceLine；基础内容语义配置。

### 2.9 武器类别默认连招继承边界

**风险：** 类别默认 HitCount 与段倍率分别允许武器覆盖。若武器显式覆盖段数但继承了数量不匹配的类别倍率，最终配置会出现不一致；序列化还可能把继承值错误写成显式覆盖。

**处理：**
- 武器类别可声明默认 HitCount 与默认段倍率。
- 武器显式字段优先；省略时按继承规则解析。
- 类别默认倍率数量与类别默认段数必须匹配。
- 武器显式覆盖 HitCount 且与类别默认倍率数量不匹配时，不套用不匹配倍率，使用既有每段 100% 默认倍率。
- 显式倍率始终优先。
- 继承状态在模型中保留；JSON 序列化继续省略继承字段。
- 对缺失倍率列表的手工构造内容进行空列表安全比较。

**回归覆盖：** 独立覆盖 HitCount/倍率继承、显式覆盖、不匹配边界及 JSON 往返。

**审查结论：** 类别默认值在内容编译后已解析进武器有效定义；没有发现每次战斗动态重解析类别默认值的证据。后续若修改解析生命周期，应重新验证。

### 2.10 S/A/B/C/D/E 等级映射必须独立于武器/技能重复数值

**风险：** 若每个武器/技能都重复保存等级百分比，平衡表难以统一调整；若等级标识在投影中丢失，UI 只剩数值，无法表达设计等级。

**处理：**
- 新增 `AttackAttributeGrade`（S/A/B/C/D/E）与独立 `AttackAttributeGradeDefinition` 映射表，置于 CharacterContentPack。
- 武器和技能等级可引用 Grade；内容解析时映射为共享内核使用的基点系数。
- JSON 保存等级名引用，不重复写映射系数。
- 校验等级唯一、系数为正、引用存在、系数一致；按 S→E 顺序要求系数不递增，允许暂时缺少部分等级。
- Grade 元数据保留到 Kernel Profile、Authority 与 ProjectedWeapon/ProjectedOrderSkill。
- 基础内容尚未填写真实 S/A/B/C/D/E 百分比。测试夹具的 2345 仅验证机制，不是游戏平衡值。

**未决事项：** 最终等级百分比必须由用户在平衡阶段提供，不能猜测或代填。

### 2.11 内容与内核边界数值需要防溢出

**已确认边界与处理：**
- 单项战斗数值、系数、抗性、段倍率上限为 1,000,000。
- HP 上限 1,000,000。
- HitCount 上限 64。
- ArmorComposition 累加使用 checked，并验证合成结果上限。
- DamageSettlement 对 long 运算使用 checked。
- FixedRound.Div 避免 long 边界的中间加法/取负溢出；分母必须为正；保持正负半数远离零的舍入规则。
- 多通道 fixed-point 伤害先聚合再统一舍入，不能逐通道独立舍入。
- 结构化通道 OverflowFixed 表示理论溢出；DamageDealt.Amount 表示实际扣除的整数 HP，HP 上限截断时两者可以不同。

**回归覆盖：** 合成边界、long 边界舍入、跨通道统一舍入与 HP 截断相关测试。

### 2.12 创建后的配置集合必须真正冻结，而不只是声明 IReadOnlyList

**原问题：** `IReadOnlyList<T>` 只限制接口表面，不保证底层集合不可变。若属性返回数组或 List，调用方可强制转换并写入，改变已经创建的战斗配置或预览结果。

**已完成冻结点：**
- `KernelMatch.Create` 冻结 WeaponProfile 的 SkillIds、DamagePanel、SegmentMultipliersBasisPoints。
- `KernelMatch.Create` 冻结 SkillProfile 的 Effects、SegmentMultipliersBasisPoints。
- `KernelMatch.Create` 冻结 UnitSeed 的 CharacterSkillIds、ChannelResistanceBasisPoints。
- `AuthoritySession.Create` 冻结技能等级定义、等级内 Effects/倍率、ExclusiveRoleIds、库存 Orders 与 Requirements。
- `PreparationSession.Create` 对任意输入 ContentPackV2 统一调用完整 FreezeSnapshot，避免仅 JSON Parse 路径具备深层快照保证。
- `WeaponInstanceProfile.FromDefinition` 与 `Validate` 复制后用只读包装器封装 DamagePanel 与 SegmentMultipliersBasisPoints；防止调用方把集合转回数组/IList 修改实例 Profile。
- 相关冻结均应保持输入集合后续变化不会影响快照。

**第四十六轮已修复问题：**
- 武器个体 Profile 原先虽复制了 DamagePanel 与 SegmentMultipliersBasisPoints，却以普通数组经 IReadOnlyList 暴露，调用方可强制转换并写入。
- 修复后使用 Array.AsReadOnly。
- 新增 `Weapon_instance_profile_collections_are_frozen_and_read_only`，检查外部源修改不影响快照、属性不是数组、通过 IList 写入抛出 NotSupportedException。

**仍需审查：**
- CharacterInstanceProfile、ArmorInstanceProfile、ArmorComposition、RoleInstance 及 Authority/Preparation 边界的所有集合字段。
- 区分真正会被延迟读取并影响对局/预览的别名，与只用于临时计算且不会逃逸的集合；不要为形式统一而无差别包装。
- 对象创建后，内容模板、装备定义、角色档案或库存集合的后续变更是否会改变既有会话行为。
- PreparationSession 预览与 AuthoritySession 初始化是否从同一冻结配置读取数据。


### 第四十七轮：角色与防具个体防御集合的可变别名

- **审查范围：** `CharacterInstanceProfile.FromDefinition/Validate`、`ArmorInstanceProfile.FromDefinition/Validate`、`ArmorComposition.Evaluate`，以及 Authority.Tests 中角色/防具档案测试。
- **发现：** 角色个体档案和防具个体档案虽把通道抗性声明为 `IReadOnlyList`，但复制后仍直接暴露普通数组。调用方可将其转回数组或 `IList<T>`，修改已经创建/验证的个体档案；这与第四十六轮修复的 WeaponInstanceProfile 问题相同。另一个相关边界是 `ArmorComposition.Evaluate` 返回的 `ArmorDefenseTotals.ChannelResistanceBasisPoints` 也直接暴露可写数组，调用方可改写已计算的防御快照。
- **根因：** 防御性复制只隔离了来源集合，却没有冻结复制结果；`IReadOnlyList<T>` 是接口约束，不是不可变保证。
- **修复：** CharacterInstanceProfile 的来源/验证快照将武器类别和通道抗性包装为只读集合；ArmorInstanceProfile 的来源/验证快照将通道抗性包装为只读集合；ArmorComposition 返回只读包装后的抗性数组。未对不相关的临时集合或可编辑输入模型作无差别改造。
- **回归测试：** `Character_and_armor_defense_profile_collections_are_frozen_and_read_only`（`ArmorAuthorityTests.cs`）覆盖来源修改隔离、档案集合不能强制转换为数组、通过 IList 写入抛出 NotSupportedException，以及 ArmorComposition 结果只读。
- **验证状态：** 测试代码已添加，但本执行环境无 .NET SDK，未实际运行 `dotnet test` / `dotnet build`。未触发或等待 CI。
- **提交：** 本轮代码与档案更新合并为一个提交；以分支本轮提交 HEAD 为准。
- **遗留风险：** `CharacterInstanceProfile.ApplyTo` 产生的有效 RoleCoreDefinition 会复制出新集合；需要在 Authority 创建边界继续确认该有效定义是否只在同步编译期间读取，或有集合逃逸。另需审查装备实例 Profile 在准备期与对局开始时的冻结时点；本轮没有据此推断额外缺陷。


### 第四十八轮：准备会话创建时冻结内容包快照

- **审查范围：** `ContentPackV2Codec.FreezeSnapshot`、`PreparationSession.Create/构造函数`、准备期角色防御预览与内容哈希。
- **发现：** `FreezeSnapshot` 原本只在 JSON Parse 路径调用；`PreparationSession.Create` 接受任意 `ContentPackV2`，却直接保留调用方对象并从其集合建立索引。对于调用方自行构造、仍由外部持有可变 List/数组的内容包，创建会话后修改嵌套角色抗性数组会改变该会话后续预览；修改角色列表虽不会替换已建字典中的项，但会造成 `ContentHash` 与原始输入后续内容不同步。因而会话的哈希和实际使用配置缺乏统一快照边界。
- **根因：** 内容冻结仅被当作解析器的实现细节，而不是所有消费入口都必须遵守的会话创建契约。
- **修复：** 将完整的 `ContentPackV2Codec.FreezeSnapshot` 暴露为公开快照工厂；`PreparationSession.Create` 在完成必要的空结构检查后立即冻结传入内容，再执行后续校验、建索引、初始化库存和计算 ContentHash。这样会话预览、编译和哈希均以同一份深层冻结内容为准。
- **回归测试：** `Preparation_session_freezes_mutable_content_inputs_at_creation`（`PreparationSessionTests.cs`）使用调用方持有的可变角色列表和通道抗性数组，在会话创建后修改二者；断言准备期预览仍采用创建时的物理甲池/抗性值，且会话 ContentHash 保持创建时摘要。
- **验证状态：** 测试代码已添加，但本执行环境无 .NET SDK，未实际运行 `dotnet test` / `dotnet build`。未触发或等待 CI。
- **提交：** 本轮代码、测试和两份文档合并为一个提交；以分支本轮提交 HEAD 为准。
- **遗留风险：** 本轮只冻结 ContentPackV2。调用方单独传入的 BattlefieldDefinition、PhaseGraphDefinition、TempoDefinition、VisibilityDefinition、RuleSetDefinition 等会话策略对象仍需按各自类型的构造/持有语义独立审查；不能把本轮结论扩大为所有 PreparationSession 输入都已快照化。

## 3. 仍待执行的审查方向

以下是审查计划，不代表已经发现缺陷：

1. **角色与装备实例生命周期：** 检查 CharacterInstanceProfile、ArmorInstanceProfile、ArmorEquipment、RoleInstance 及其集合属性的复制、只读性和延迟读取。
2. **预览/正式战斗一致性：** 追踪 PreparationSession 预览、装备替换/卸装、AuthoritySession 创建和战斗单位初始化的同一份配置来源。
3. **创建后快照边界：** 逐一检查外部可变集合能否在创建后改变战斗规则、伤害面板、防御、库存或订单解析。
4. **技能/武器内容编译生命周期：** 核对继承值和等级映射是否只在编译时解析，后续是否存在回读共享模板。
5. **结构化事件与 Replay：** 检查所有投影、序列化、导出和兼容读取路径是否保留数据语义。
6. **数值极值与失败原子性：** 检查 checked 溢出或校验失败是否会留下部分修改状态。
7. **跨层真实调用路径：** 从内容输入、个体档案、准备期、Authority、Kernel 到事件/Replay 追踪同一数值，优先修复会造成实际战斗差异的问题。

## 4. 后续审查追加格式

每轮新增内容按以下结构追加到本文末尾，保留旧条目，不覆盖历史结论：

### 第 N 轮：简短主题

- **审查范围：** 文件/类型/调用链。
- **发现：** 描述可复现问题、触发条件和实际影响；若没有问题，明确写“本轮范围内未发现可确认缺陷”。
- **根因：** 说明所有权、生命周期、数值或跨层契约原因。
- **修复：** 生产代码改动；没有修复时说明原因。
- **回归测试：** 测试名称/文件，以及覆盖的外部行为。
- **验证状态：** 实际运行的命令和结果；未运行必须明确写出原因。
- **提交：** SHA 与链接。
- **遗留风险：** 只列本轮仍未解决或需要未来定义的事项。

## 5. 当前审查台账摘要

| 领域 | 已确认问题 | 当前状态 | 后续重点 |
|---|---|---|---|
| 伤害职责分层 | 构成、行动、结算、提交职责边界 | 已确立并贯通 | 检查新路径是否绕过 |
| 武器多通道 | 内容校验限制过严 | 已修复并有测试 | 内容兼容与边界 |
| Random 多段 | 候选集需逐段刷新 | 已修复并有测试 | 技能与特殊行动路径 |
| 连招倍率 | 未确认的全局上限 | 已移除 | 仅保留结构不变量 |
| 角色基础防御/装备 | 换装重算与预览一致性 | 已实现并有测试 | 生命周期与别名 |
| 武器/技能共享内核 | 公式重复或领域模型混同风险 | 已确立共享数值入口 | 新增行动路径一致性 |
| 结构化伤害事件 | 字符串表达缺乏结构 | 已实现并有测试 | Replay/消费者兼容 |
| 前排阻挡 | 错误冲锋路径模型 | 已纠正并有测试 | 非线性拓扑语义 |
| 类别默认连招 | 继承数量不匹配/序列化歧义 | 已修复并有测试 | 编译后快照 |
| 等级映射 | 系数重复与等级元数据丢失 | 结构已实现 | 等级实际平衡值待用户提供 |
| 数值边界 | 溢出、逐通道舍入偏差 | 已加固并有测试 | 失败原子性 |
| 配置不可变性 | IReadOnlyList 底层可变、内容包/战场/准备协议别名、距离委托闭包漂移 | 内容包、战场拓扑、准备协议、距离矩阵均在构造/会话边界冻结 | 距离矩阵 O(n²) 的规模边界 |
| 防具个体所有权 | Authority 注册未阻止跨席位重复 ID / 同 ID 更换定义 | 已修复：跨席位唯一、个体定义稳定、角色内槽位与身份唯一 | Host 库存与 Authority 双边界保持一致 |

---

**本档案的“已修复”表示代码与回归用例已提交，不表示在当前环境已成功编译或运行。** 在可用 .NET SDK 的环境执行构建与测试之前，验证状态始终保持“未实际运行”。


### 第四十九轮：冻结战场拓扑与准备协议节点集合

- **审查范围：** `BattlefieldDefinition` 的位置索引、位置邻接、HomeOrder、`PreparationProtocolDefinition` 的节点能力集合与签名；并静态核对 `PhaseGraphDefinition`、`TempoDefinition`、`VisibilityDefinition`、`RuleSetDefinition` 及其子定义。
- **发现：** `BattlefieldDefinition` 先把调用方传入的原始位置记录放入 `_byId` / `_byCell`，之后才创建带只读邻接列表的副本。调用方若保留原始邻接 List，可在构造完成后改变 `FindPosition` / `AreAdjacent` 的结果；公开的 `HomeOrder` 也只是以 `IReadOnlyDictionary` 暴露普通 Dictionary，可强制转换后替换阵位顺序。另发现 `PreparationProtocolDefinition` 虽然内部能力 HashSet 已复制，但公开 `Nodes` 中的 `PreparationNodeDefinition.Capabilities` 仍引用调用方集合；修改源集合会改变协议公开节点与 `Signature`，但不会改变内部 `Allows` 结果，形成配置身份与实际行为分离。
- **根因：** 只读接口被误当作不可变对象；部分构造路径在建索引前未先创建规范化节点快照，另有嵌套集合只复制外层列表。
- **修复：** `BattlefieldDefinition` 先创建带只读邻接集合的规范位置节点，再将这些同一节点放入 ID、Cell、Home 索引；`HomeOrder` 改用 `ReadOnlyDictionary`，其值仍为只读列表。`PreparationProtocolDefinition` 在保存节点前复制并只读包装每个节点的 Capabilities，内部能力索引与公开节点及签名统一基于冻结数据。PhaseGraph 的节点/转换均为标量 record，外层集合只读；Tempo、Visibility 与 RuleSet 子定义均为构造后只读标量属性，本轮未发现同类可变集合别名。
- **回归测试：** `Battlefield_definition_freezes_position_nodes_adjacency_and_home_order`（`BattlefieldConceptTests.cs`）在构造后修改来源邻接 List、位置列表、HomeOrder 字典及顺序列表，断言拓扑和公开顺序不变，并验证公开字典/列表不能写入。`Protocol_freezes_capability_lists_and_keeps_signature_consistent`（`PreparationProtocolConceptTests.cs`）在构造后修改来源能力列表与节点列表，断言 Allows、Nodes 和 Signature 保持同一快照，并验证嵌套能力列表只读。
- **验证状态：** 已静态核对构造、索引、查询、签名与回归测试代码；当前环境无 .NET SDK，未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- **提交：** 本轮代码、测试和档案更新合并为一个提交；以分支本轮提交 HEAD 为准。
- **遗留风险：** `BattlefieldDefinition` 接受调用方提供的距离委托；若该委托捕获外部可变状态，其计算结果仍可能随闭包状态变化。委托属于显式行为扩展点，不能通过普通集合快照复制其闭包；后续需明确要求该委托纯函数/稳定行为，或在构造时物化距离表。其余本轮检查的阶段图、节奏、可见性和规则定义未发现集合别名问题。


### 第五十轮：物化战场距离矩阵并将其完整纳入签名

- **审查范围：** `BattlefieldDefinition` 自定义距离委托、Authority 的 `BattlefieldCompiler` 适配，以及 Kernel `BattlefieldLayout` 的距离查询、TraceLine 和 Replay 配置签名。
- **发现：** 战场概念将调用方距离委托直接保存，闭包捕获的外部可变状态可在会话创建后改变距离。Authority 编译器又以闭包委托将概念距离查询传给 Kernel。Kernel 构造时仅在 `BuildSignature` 中计算一次距离摘要，但运行时 `Distance` / `TraceLine` 仍调用委托；这会造成 Replay 配置签名不变、实际攻击距离规则却已变化。另发现 Kernel 旧签名只记录按 ID 排序后 `i<j` 的单向距离，未覆盖反向距离，也未覆盖同位置查询值。
- **根因：** 将可执行委托当作稳定配置保存；签名与实际查询没有共同读取同一份不可变数据，且摘要只记录距离关系的一半。
- **修复：** `BattlefieldDefinition` 与 Kernel `BattlefieldLayout` 均在构造时对所有有序位置对（包含同位置）调用一次距离策略，将结果存入以 (fromId,toId) 为键的距离矩阵。之后所有距离查询、`TraceLine` 和 Kernel `Signature` 都读取矩阵，不再在对局生命周期内执行原始委托。Kernel 签名现记录全部有序距离，保留距离函数原有方向性，不擅自强制对称或非负；Authority 编译适配自然读取概念层冻结结果。
- **回归测试：** `Battlefield_definition_materializes_distance_operator_results_at_creation` 验证修改闭包外部变量不会改变已创建概念的距离；`Battlefield_definition_preserves_directional_distance_values` 验证正反方向距离均被保留。`Distance_operator_is_frozen_and_signature_covers_every_direction` 验证 Kernel 距离结果不会漂移，且只修改反向距离就会改变配置签名。
- **验证状态：** 已静态检查概念构造、Authority 编译适配、Kernel 距离查询、TraceLine 和 BuildSignature 全部改为读取冻结矩阵；当前环境无 .NET SDK，未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- **提交：** 本轮代码、测试和档案更新合并为一个提交；以分支本轮提交 HEAD 为准。
- **遗留风险：** 距离委托只在创建时执行一次，但其本身若依赖非确定性外部输入，构造结果仍可能因创建时环境而异；该差异现在会被 Kernel 完整距离签名捕获。距离矩阵占用 O(n²) 内存，适用于当前小规模战场位置模型；若未来战场规模显著扩大，应另行评估稀疏距离模型，但不能恢复运行时可变委托。


### 第五十一轮：统一 Kernel 战场位置索引与冻结节点身份

- **审查范围：** Kernel BattlefieldLayout 构造、Positions、_byId / _byCell、Home 索引、邻接查询；并复核概念层 BattlefieldDefinition 的规范节点构造方式。
- **发现：** Kernel 构造函数先把调用方传入的原始 BattlefieldPosition 放入 _byId 与 _byCell，随后才创建带只读邻接集合的副本并放入 Positions。因此 FindPosition、FindByCell、HomePositions 返回的并非公开 Positions 中的冻结节点；调用方保留原始邻接 List 并在创建后修改时，索引查询和按 ID 查询的邻接行为可能漂移，而 Positions 视图保持旧值。另有两个接收 BattlefieldPosition 的邻接方法直接读取调用方传入对象的邻接集合，绕开布局自身的规范节点。
- **根因：** Kernel 复制了位置节点，却没有把内部索引迁移到复制后的节点；部分查询 API 信任外部传入的 record，而不是以位置 ID 回到布局所有的规范节点。
- **修复：** 构造每个位置时先复制并只读化邻接列表，再将同一个冻结节点写入 _byId、_byCell 和 Positions 的构造集合。Home 索引继续从 _byId 取值，因此现在也共享同一节点身份。AreAdjacent(BattlefieldPosition, BattlefieldPosition) 与 HasAdjacentPositions(BattlefieldPosition) 改为按 ID 查询布局内规范节点，避免外部对象绕过冻结拓扑。
- **回归测试：** Layout_indexes_and_position_queries_share_the_frozen_position_nodes（EnvironmentBattlefieldTests.cs）在布局创建后清空来源邻接 List，验证 ID/Cell/Home/Positions 返回同一节点实例、邻接关系仍稳定、外部节点参数不会绕过冻结拓扑，且公开邻接集合不可写。同步校正 Distance_operator_is_frozen_and_signature_covers_every_direction 的距离委托，使两个布局仅在反向距离值上不同，避免同位置距离也变化造成测试描述不精确。
- **验证状态：** 已静态核对构造、索引、Home、邻接查询与新增测试；当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI，不宣称测试通过。
- **提交：** 本轮代码、测试与档案更新合并为一个提交；以分支本轮提交 HEAD 为准。
- **遗留风险：** Kernel 与概念层距离矩阵仍为 O(n²)；目前战场位置规模较小，暂不扩展稀疏模型。除本轮发现的索引节点别名外，本轮所审查的 Authority 编译适配继续使用概念层冻结距离值，未发现额外集合别名。


### 第五十二轮：Authority → Kernel 配置编译链路生命周期审查（未发现需修复的别名）

- **审查范围：** AuthoritySetup 的战场/阶段图/时序/可见性/规则配置；BattlefieldCompiler、PhaseGraphCompiler、TempoCompiler、VisibilityCompiler、RuleCompiler；KernelMatch.Create 的 UnitSeed、WeaponProfile、SkillProfile 快照及 Replay 初始配置持有方式。
- **审查结论：** 本轮未发现需要代码修复的 Authority → Kernel 配置集合别名。此结论仅覆盖本轮实际检查的编译路径，不代表所有 AuthoritySetup 子对象或资源域配置都已完成生命周期审查。
- **逐项证据：**
  - BattlefieldDefinition 在前轮已冻结位置、邻接、Home 顺序及有向距离矩阵。BattlefieldCompiler 将位置与 Home ID 顺序重新物化为 Kernel 输入；其距离委托仅在 BattlefieldLayout 构造期间读取概念层冻结距离，Kernel 随即物化全部有序距离，不保留该委托作为运行时策略。
  - PhaseGraphCompiler 将阶段节点与转换逐项转换为仅含标量的 Kernel record；PhaseGraphLayout 再复制外层集合并建立内部索引。节点/转换 record 不含可变集合。
  - TempoCompiler 将标量配置转换为新的 TempoTickProgressPolicy 与 TempoReadySelectionPolicy；两者只保存构造时的 int/bool/enum 值。VisibilityCompiler 将可见性配置转换为四个 bool 与 ID；没有保留 Authority 概念对象引用。
  - RuleCompiler 根据规则枚举创建新的内核策略对象。当前 Authority 编译路径生成的胜利、伤害结算、阵位压缩策略均无调用方可变集合；BasicStrike 的 Unarmed WeaponProfile 只含标量字段。
  - AuthoritySession.Create 先冻结延迟用于订单等级解析的 Skills / SkillInventory。KernelMatch.Create 对 UnitSeed 的 CurrentWeapon、ReserveWeapon、CharacterSkillIds、ChannelResistanceBasisPoints 以及注册的 SkillProfile 集合进行防御性快照；同一冻结 UnitSeed 集合被私有持有并用于 Replay 初始配置导出。
  - Authority 的武器投影索引持有 WeaponComposition，但该组合通过私有槽位固定两个 WeaponEquipment 引用与当前槽序；投影延迟读取的仅是 WeaponDefinition.Id 标量。武器战斗参数已在创建时编译为 WeaponProfile，并在 KernelMatch.Create 冻结，不会从 WeaponComposition 的模板集合动态重算。
- **边界说明：** KernelMatch.Create 仍允许内核内部调用方注入自定义 TimingPolicySet、ActionRegistry、CapabilityRegistry、ModuleKindRegistry、IOrderActionPort 与 ITickEndObserver。这些属于显式策略/运行时端口扩展点，不是 Authority 编译器传入的配置集合；本轮 Authority 组合根使用新建的标量策略对象和默认空 Hooks，没有发现外部集合别名。自定义策略对象自身的可变内部状态属于策略实现契约，不能通过复制配置 DTO 自动冻结，也不在本轮无差别包装。
- **代码改动：** 无。没有为形式统一而增加多余快照或包装器。
- **测试：** 本轮为跨层源码审查，没有新增回归测试；现有相关冻结测试仍未实际运行。
- **验证状态：** 已静态检查编译器转换、KernelMatch.Create 的快照步骤及 Replay 初始配置来源。当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。
- **后续审查方向：** 转向 AuthorityUnitSetup 中角色模板、CharacterDomainSetup、RoleInstance、ArmorEquipment 及后端工厂接收配置的生命周期；重点确认资源域创建后哪些嵌套集合会被延迟读取，而非把本轮“Authority → Kernel 编译链路无别名”扩大到资源域。


## 第五十三轮：冻结角色资源域创建配置及后端工厂输入

- 重新 fetch 分支并确认审查起点 HEAD 为 `10c8c0ffaf07c10fe373b4b1fdb0894b76f2f457`。
- 沿 CharacterDomain.Create → CharacterDomainBackendSpec → 后端工厂 → V3DomainBackend._spec → CreateForkCore 检查配置生命周期。发现 CharacterDomain.Create 原样保留调用方传入的 CharacterDomainSetup，并将同一对象交给可注入工厂；setup 中的 ResourceAcceptedLiquids、InitialJars，以及 RoleCoreDefinition 的 WeaponCategories、ChannelResistanceBasisPoints、RoleConstructDefaults 集合、角色内嵌 Workbench 的形状/液性集合均可被调用方持有并修改。V3 后端将 spec 保存到 _spec，事务分叉会在未来再次读取该配置，形成创建后配置漂移。
- 在 CharacterDomain.Create 的验证与工厂调用之前增加 FreezeSetup：冻结 setup 的外层集合，并深度复制角色模板中实际嵌套的可变集合；工厂收到的 CharacterDomainBackendSpec 与 CharacterDomain 自身统一持有该冻结快照。标量 RoleWorld/Producer 数据及不可变 ShapeCatalog 不做多余包装。
- 新增 `Create_freezes_setup_and_nested_role_configuration_before_backend_factory_receives_it`，覆盖调用方在创建后修改初始资源液性、初始 JAR、角色武器类别、通道抗性、默认生产器/防具 ID，以及角色内嵌工作台形状和液性集合；验证 Domain 与工厂持有同一份冻结配置，来源修改不再影响，并检查公开集合只读。
- 本轮未发现需要改写 ArmorEquipment/ArmorInstance 的运行时关系语义：ArmorEquipment 是指向独立 ArmorInstance 的穿戴关系，ArmorInstance.UpdateProfile 是显式运行时个体编辑入口；ArmorComposition 在每次求值时读取当前 Profile 并返回独立只读防御快照。它不同于资源域创建时应冻结的配置输入。本轮也未将可变装备槽状态误冻结为模板配置。
- 角色资源域路径中没有名为 RoleInstance 的运行时类型；持久化角色个体为 CharacterInstance，其 Profile 与角色资源域创建快照属于不同边界，后续可独立审查其验证/保存生命周期。
- 下一轮继续检查 CharacterDomain 的 CreateProducer/CreateWorkbench/CreateOrder 输入定义是否在创建模块个体时冻结嵌套集合，以及后端接口在安装/预览/执行时是否延迟读取调用方仍可修改的定义。
 
### 验证状态

- 已完成 CharacterDomain.Create、CharacterDomainSetup、RoleCoreDefinition 嵌套集合、CharacterDomainBackendSpec、V3DomainBackend._spec 和事务分叉配置读取链路的静态审查。
- 新增 Characters.Tests 回归测试；当前环境没有可用 .NET SDK，未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI，不宣称测试通过。
- 本轮唯一提交同时包含生产代码、测试与本档案更新；提交后 HEAD 以分支当前值为准。


### 第五十四轮：冻结角色资源域模块定义个体的嵌套集合

- **审查范围：** `CharacterDomain.CreateProducer`、`CreateWorkbench`、`CreateOrder`，模块个体持有的 Definition，安装时传给后端的工作台定义、订单预览/执行时传给后端的订单配方，以及 `CreateForkCore/CloneModule` 对模块定义的复用。
- **发现：** `CreateWorkbench` 与 `CreateOrder` 在校验后直接把调用方传入的 Definition 引用保存到模块个体。工作台定义中的 `MainShapes`、`ExtraShapes`、`AcceptedLiquids` 和订单定义中的 `Requirements` 都是 `IReadOnlyList`，但底层可由调用方持有普通 List。模块创建后修改来源集合，会改变已创建模块的公开配置，并影响后续安装、订单预览/执行及事务分叉克隆所使用的定义；创建时的校验结果因此不能保证后续行为仍使用同一配置。
- **根因：** 上一轮只冻结了 CharacterDomainSetup 创建输入，却遗漏了模块个体的独立创建边界。模块个体虽有独立 ID 和运行状态，但其 Definition 仍共享调用方的可变嵌套集合。
- **修复：** 在三个模块创建入口统一先建立定义快照再校验和创建实例。工作台定义深复制并只读化三组集合；订单定义深复制并只读化 Requirements。生产器定义仅含标量，执行同样的 record 副本以保持入口边界一致。CloneModule 可安全复用这些已冻结定义，不改变模块身份、运行时状态、安装语义或后端协议。
- **回归测试：** `Module_creation_freezes_workbench_and_order_definition_collections`（`CharacterDomainTests.cs`）在创建后修改调用方持有的工作台形状/液性列表和订单需求列表，断言模块定义保持创建时值，公开集合只读且无法通过 IList 写入。
- **验证状态：** 已静态检查创建、校验、模块持有、安装/执行读取和 CloneModule 的引用路径。当前环境未提供可用 .NET SDK；未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- **提交：** 本轮代码、测试与两份文档合并为一个提交；以分支最新 HEAD 为准。
- **遗留风险：** 本轮不扩张到 Host/Authority 的 SkillInstance 订单配置生命周期，也不冻结可编辑的运行时装备关系；这些拥有不同的所有权和编辑契约，后续独立审查。


### 第五十五轮：冻结 CharacterInstance.Validate 的嵌套 Profile

- **审查范围：** `CharacterInstance` 独立创建/验证边界，`CharacterInstanceProfile` 的武器类别、通道抗性、资源域初始 JAR 库存，以及 Host 持久化记录到公开 CharacterInstance 的投影。
- **发现：** `CharacterInstanceProfile.Validate` 会复制并只读化其集合，但 `CharacterInstance.Validate` 只做部分标量检查并直接返回原对象。直接构造 CharacterInstance 的调用方可以传入普通 List；验证后修改来源集合仍会改变返回实例中的 Profile。该入口不能依赖 Host 的 UpdateProfile/Load 路径总是先调用上下文验证器，因为 CharacterInstance 本身是公开领域模型，PlayerOwnedCharacterProfile.Instance 也以它作为投影边界。
- **根因：** 将上下文相关的 Profile 验证与角色个体本身的基础验证混为一谈，导致 CharacterInstance 的 Validate 没有履行自身的输入快照职责。
- **修复：** CharacterInstance.Validate 在基础标量/集合结构检查后返回新的记录实例，并防御性复制、只读化 WeaponCategories、ChannelResistanceBasisPoints 和 ResourceWorld.JarStocks。保留资源域库存可空的旧版兼容语义；不在缺少 RoleCoreDefinition/ShapeCatalog 上下文时重复执行上下文规则验证。
- **回归测试：** `Character_instance_validation_freezes_all_nested_profile_collections` 覆盖三类来源集合在验证后被修改、验证结果保持原始内容、返回对象/Profile 为快照，以及 IList 写保护。
- **验证状态：** 已静态检查 CharacterInstance.Validate、PlayerOwnedCharacterProfile.Instance、Create/UpdateProfile/Load 的调用路径。当前环境未提供可用 .NET SDK，未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- **边界说明：** 本轮只冻结角色个体 Profile 快照；不改变 Profile 的上下文校验规则、持久化 Schema、角色装备关系、武器/防具个体编辑语义或战斗编译行为。


### 第五十六轮：阻止同一防具个体在角色装配中重复占位

- **审查范围：** RoleInstance 防具装配、ArmorEquipment.Validate、ArmorComposition.Evaluate 与准备期防具实例身份去重。
- **发现：** RoleInstance 对防具关系只逐项 Validate，未检查 SlotId 和 ArmorInstanceId 唯一。公开构造入口可把同一防具个体（或两个 Profile 不同但 ID 相同的对象）放入两个槽；ArmorComposition 随后重复累加护甲与抗性，造成身份重复、状态分叉和战斗数值虚增。
- **根因：** 装配聚合只做元素级结构校验，未落实个体身份唯一性；准备期已有去重不能保护公开构造入口。
- **修复：** RoleInstance 构造时拒绝 null 关系、重复 SlotId 和重复 ArmorInstanceId；通过验证的关系列表复制并只读化。保留 ArmorInstance 引用，以维持显式 Profile 更新语义。
- **回归测试：** Role_instance_rejects_duplicate_armor_slots_and_individuals（SkillEquipmentTests.cs），覆盖重复个体 ID、重复槽位与 null 关系。
- **验证状态：** 已静态检查构造、准备期去重及 ArmorComposition 汇总调用链；未实际运行 dotnet build/test，当前环境无可用 .NET SDK。未触发或等待 CI。
- **提交：** 本轮代码、测试和两份文档合并为一个提交；以分支最新 HEAD 为准。
- **遗留风险：** 本轮约束单个 RoleInstance 内部唯一性；跨角色全局装备占用仍由准备期与玩家库存边界负责，本轮不增加第二套全局登记账本。


### 第五十七轮：准备会话防具个体注册的跨席位所有权与定义稳定性

- **审查范围：** `PreparationSession.RegisterArmorProfile`、Host `PlayerArmorInventory.Create/UpdateProfile` 的身份约束，以及准备编译按防具个体 ID 读取 Profile 的路径。
- **发现：** Host 防具库存已拒绝两个席位创建相同 ArmorInstanceId，但 Authority 的公开 `RegisterArmorProfile` 没有复核跨席位唯一性；直接调用 Authority API 可以让 Player0 与 Player1 注册同一防具个体 ID。另一个入口缺陷是同一席位可用相同 ID 重新绑定到不同 ArmorDefinition，导致身份不变但物品模板发生替换。
- **根因：** Host 库存边界与 Authority 准备会话注册边界的约束不一致；编译只按 ID 读取注册快照，因此注册层必须保证 ID 的唯一归属和定义稳定。
- **修复：** 注册时检查另一席位是否已占有该 ID；若当前席位已有该 ID，则只允许沿用原 ArmorDefinition 更新个体 Profile，不允许将同一身份重绑定到另一防具定义。相同席位、相同定义的 Profile 更新仍然允许。
- **回归测试：** `Armor_profile_registration_enforces_global_instance_ownership_and_stable_definition`（`PreparationSessionTests.cs`）覆盖跨席位重复注册拒绝、同席位更换定义拒绝，以及同席位同定义更新 Profile 允许。
- **验证状态：** 已静态核对 Host 库存已有跨席位 ID 检查、准备会话注册、SetSlot 的装配去重和编译阶段 Profile 解析；当前环境没有可用 .NET SDK，未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- **提交：** 本轮 Authority 代码、回归测试与两份文档合并为一个提交。
- **遗留风险：** 本轮修复的是防具个体注册边界；不改变跨席位转移工作流，也不改变战斗编译后防具实例快照与库存个体之间的生命周期隔离。


### 第五十八轮：防具库存、准备快照与正式战斗状态的生命周期隔离

- **审查范围：** Host PlayerArmorInventory 的创建/档案更新、PreparationSession.RegisterArmorProfile、准备编译的防具个体实例化、AuthoritySession 的防御合成、Kernel UnitSeed/UnitState 初始状态，以及 Kernel Replay 与 Host 转录重建路径。
- **审查结论：** 未发现正式战斗对防具库存个体的隐式写回，也未发现已编译战斗的防御池会被后续库存 Profile 编辑追溯修改。现有模型将可编辑防具 Profile 作为战前配置；战斗中被消耗的是每场对局独立的物理/魔法护甲池，而不是持久化 ArmorInstance 的耐久字段。
- **逐项证据：**
  - PlayerArmorInventory.UpdateProfile 创建同 ID、同 Definition 的新 ArmorInstance，再以新 ArmorLibrary 替换旧库存；持久化失败时恢复原库存。它不会就地修改已经被准备会话读取的旧个体对象。
  - RegisterArmorProfile 调用 ArmorInstanceProfile.Validate，该验证会复制并只读化通道抗性集合；准备会话保存 Definition/Profile 注册值，而不是 Host 库存中的可变 ArmorInstance 引用。
  - PreparationSession.Compile 为每个已装备防具创建新的 ArmorInstance，使用注册的稳定 ID、Definition 与 Profile。战斗装配因此不与 Host 库存中的 ArmorInstance 对象共享引用。
  - AuthoritySession 在构造时通过 ArmorComposition.Evaluate 一次性计算角色基础防御与已装备防具的合成值；传给 KernelMatch.Create 的 UnitSeed 只包含物理/魔法护甲数值和通道抗性数组。Kernel 再将这些值复制进每个 UnitState 的初始/最大护甲池及通道抗性状态。伤害结算只改变对局内护甲池。
  - KernelMatch 的 Replay 初始配置来自冻结后的 UnitSeed；Host 的转录回放则从起始角色集合恢复状态，再重放防具创建、删除、Profile 更新及准备操作。未发现战斗结束时把 UnitState 的剩余护甲池反写到 PlayerArmorInventory 的路径。
  - RoleInstance 会复制并只读化 ArmorEquipment 关系集合，但有意保留其中 ArmorInstance 的对象引用，以维持领域模型的显式 Profile 编辑语义。当前 Authority 不提供战斗中修改防具 Profile 的命令，Kernel 也不持有这些对象；因此这不构成库存回写或已编译战斗数值漂移路径。
- **回归测试：** 新增 Authority_session_freezes_equipped_armor_composition_into_match_defense_pools，在 AuthoritySession 创建后修改外部 ArmorInstance Profile 并清空来源装配列表，验证正式战斗初始/最大护甲池与通道抗性仍保持创建时快照。
- **代码改动：** 无生产代码修改。战斗护甲池与库存防具 Profile 是不同生命周期的数据；没有擅自增加战斗结束耐久回写，因为当前领域模型没有定义持久化耐久属性、损耗规则或回写事务。
- **遗留设计边界：** 若未来希望防具在多场战斗间保留磨损，需要新增明确的耐久/损耗模型，并定义战斗结果提交、失败回滚、Replay 确定性与并发库存版本校验；不能直接把当前对局护甲池剩余值当作 ArmorInstance.Profile 的更新值。
- **验证状态：** 已静态检查库存替换、准备注册/编译、Authority 防御合成、Kernel 初始快照与 Host/Kernel Replay 路径，并新增 Authority 回归测试。当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI，不宣称测试通过。
- **提交：** 本轮测试与两份审查文档合并为一个提交。


### 第五十九轮：防具删除后的准备会话注册释放

- **审查范围：** 防具库存创建/删除、PreparationSession 的席位级 ArmorProfile 注册、实时 Host 删除用例、Host 转录回放重建及回放应用路径；同时核对角色所有权移交时防具库存归属是否被错误转移。
- **发现问题：** Host 删除防具时只从 PlayerArmorInventory 删除个体，没有从 PreparationSession 的 `_armorProfiles` 注销。相同遗漏存在于两条转录回放删除路径。因 Host 库存允许在删除后重新创建相同文本 ID，旧注册会残留：若新个体绑定另一 ArmorDefinition，RegisterArmorProfile 会因“同 ID 不可更换定义”拒绝；即使库存中已不存在旧个体，Authority 仍错误保留旧身份占用。
- **修复：**
  - 新增 `PreparationSession.UnregisterArmorProfile`，校验 ID、席位准备阶段，并拒绝注销仍存在于该席位角色装配中的防具个体。
  - 实时 Host 删除成功后，立即注销对应席位 Profile 注册。
  - `ReplayArmorOperation` 的准备重建路径和 Host 转录应用路径在删除库存个体后执行同样注销，保持实时执行与 Replay 重建一致。
  - 角色移交语义复核：防具是席位库存个体，不随角色转移；移交角色时清除其装备关系，防具仍归原席位库存。没有将防具错误迁移到接收席位。
- **回归测试：** 新增 `Armor_profile_registration_can_be_released_before_reusing_an_instance_identity`，验证注销后相同文本 ID 可绑定新的 Definition；新增 `Armor_profile_registration_cannot_be_released_while_the_individual_is_equipped`，防止 Authority 入口绕过 Host 装备检查。
- **验证状态：** 已静态检查实时删除、两条转录删除路径和席位装备引用检查，并新增测试。当前环境没有可用 .NET SDK，未实际运行 `dotnet build` / `dotnet test`；未触发或等待 GitHub Actions / CI。
- **提交：** 本轮生产代码、测试与两份文档合并为一个提交。


### 第六十轮：拒绝的阵容候选不得泄漏防具库存个体

- **审查范围：** SetSlot 的 Host 应用流程、PrepareLoadout 的防具个体规范化、Authority 拒绝路径、库存持久化时机及候选 Profile 注册生命周期。
- **发现问题：** Host 在调用 PreparationSession.SetSlot 前先执行 PrepareLoadout；后者会为缺少个体 ID 的防具创建库存个体并立即保存。若 Authority 随后因未知武器、重复角色、无效技能等原因拒绝，防具库存已经持久化，但没有被任何角色装配引用。另一个局部异常安全问题是 EnsureArmorInstances 在 PrepareLoadout 的 try/catch 之外执行；若处理多个防具时中途失败，之前已添加的个体不会回滚。
- **修复：**
  - PrepareLoadout 增加可选的延迟持久化模式，并将规范化与保存统一放入回滚保护范围；失败时恢复原始不可变 ArmorLibrary 快照。
  - SetSlot 在创建角色或规范化装配前先验证修订号，避免过期命令先创建角色/防具再被 Authority 拒绝。
  - Host 将防具规范化作为内存候选；仅在 Authority 接受 SetSlot 后，才由 SaveLoadout 持久化防具库存和装配关系。
  - Authority 拒绝或接受前发生异常时，恢复原防具库存快照，并注销本次候选新建的 ArmorProfile 注册。
- **回归测试：** 新增 Rejected_set_slot_does_not_persist_candidate_armor_individuals，提交一个包含有效防具模板但引用不存在武器模板的阵容候选，验证 Authority 拒绝后防具库存 ID 集合及重启后的持久化 ID 集合均保持不变。
- **剩余边界：** 本轮解决的是 Authority 拒绝/候选构建失败导致的防具个体泄漏。SetSlot 接受后，技能库存保存与 SaveLoadout 仍是两个独立持久化调用；磁盘写入失败时 Authority 内存状态与跨库存文件提交的原子性仍需单独审查，本轮不将其描述为已解决。
- **验证状态：** 已静态检查候选创建、Authority 拒绝、异常回滚和成功后保存顺序，并新增 Host HTTP 回归测试。当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test；未触发或等待 GitHub Actions / CI。
- **提交：** 本轮 Host 生产代码、回归测试与两份审查文档合并为一个提交。


### 第六十一轮：阵容提交合并席位技能库存与装配档案

- **审查范围：** Authority 接受 SetSlot 后的 Host 持久化顺序、席位技能库存验证/替换、武器技能槽登记、角色装配与库存 JSON 档案。
- **发现问题：** Host 在 SetSlot 接受后先调用 SaveSkillInventory，再调用 SaveLoadout。两次调用分别原子替换同一个 JSON 档案；第一次可能已将新的技能库存写盘，第二次才写角色装配、武器/防具个体及武器技能槽。第二次失败时，档案会留下“新技能库存 + 旧装配关系”的中间状态。SaveLoadout 原有回滚也没有恢复技能库存，因为它假定技能库存已经由前一调用提交。
- **修复：**
  - PlayerSkillInventory 提取无持久化的 Replace：完成实例验证、定义/类型校验、跨席位身份唯一性检查后，返回旧库存快照并暂存新库存。
  - PlayerCharacterCollectionStore.SaveLoadout 增加可选的 SkillLibrary 参数，在同一个回滚边界内暂存 Authority 接受后的技能库存、武器技能槽、武器/防具个体和角色装配，最后只执行一次 Save。
  - 若验证或档案写入失败，恢复旧技能库存、武器库存、武器技能登记表、防具库存和原角色装配。
  - Host SetSlot 成功路径改为单次 SaveLoadout 聚合提交，不再先行单独保存技能库存。
  - 清理第60轮遗留的重复修订号检查。
- **回归测试：** 新增 Accepted_set_slot_persists_inventory_and_composition_in_one_archive_snapshot，设置包含防具的阵容槽位，关闭并重启 Host，验证角色装配引用的防具个体和武器个体均存在于同一持久化档案。
- **剩余边界：** 本轮保证角色集合档案内各库存/装配数据以单次原子文件替换提交，并在写入失败时回滚 Store 内存数据；Authority PreparationSession 已接受的草稿状态在磁盘提交失败时如何回滚仍需独立处理。当前 Host 错误响应不会自动撤销 Authority 已接受的 SetSlot，本轮不宣称已解决这一跨层事务边界。
- **验证状态：** 已静态检查 SaveLoadout 的快照、暂存、单次写入和失败回滚路径，并新增 Host 重启回归测试。当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test；未触发或等待 GitHub Actions / CI。
- **提交：** 本轮技能库存、集合 Store、Host 用例、回归测试和两份文档合并为一个提交。


### 第六十二轮：准备会话与 Host 归档提交失败时恢复同一前状态

- 发现 SetSlot 在 Host 写盘前已修改 Authority 的角色组合、部署槽、Revision；若 SaveLoadout 失败，Host Store 自身虽恢复库存和组合快照，Authority 却保留已接受的新状态。此前候选防具注册、自动创建角色 Profile 也发生在该提交边界之前。
- 新增 PreparationSession.Checkpoint：捕获并可恢复两个席位的角色组合（包括各嵌套安装列表）、部署与阵位、技能库存引用、角色/武器/防具 Profile 注册、锁定状态、协议节点和 Revision。Checkpoint 绑定创建它的会话；RestoreCheckpoint 拒绝跨会话使用。
- Host SetSlot 在创建角色、注册 Profile 和规范化防具之前捕获 Authority checkpoint。新建角色改为暂存创建（不提前写盘），仅由 SaveLoadout 的单次归档替换一起持久化；拒绝或异常时恢复 Authority、候选防具库存并移除未提交角色。
- 同步修复 ClearSlot 与 ConfigureSkillOrders：它们此前也会先修改 Authority，再调用持久化操作；若写盘失败，现分别恢复 Authority checkpoint。
- LocalDuelService.ApplyPreparation 在 _gate 锁内调用 use case；因此 checkpoint capture、Authority 变更、归档写入和恢复期间没有其他 Host 命令能观察到临时 Revision。Checkpoint API 的文档明确要求调用方维持聚合锁。
- 新增 Preparation_checkpoint_restores_composition_profiles_inventory_and_revision，覆盖清槽后的部署/阵位/技能装配/Revision 恢复，以及候选防具注册回滚。
- 本轮未建立可控的 Host 文件写入故障注入；跨层持久化异常路径通过源码控制流审查，Authority checkpoint 有新增回归测试但尚未运行。后续仍需补充 Host 级 Save 失败测试，并继续审查其他会改变 Authority 再持久化的库存操作。
- 当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI，不宣称测试通过。


### 第六十三轮：库存与 Authority 的技能/装备 Profile 变更顺序

- 发现删除技能的原流程先调用 Host Store 删除并持久化，再调用 Authority RemoveSkillInstance。若 Authority 拒绝，补偿代码只把 SkillInstance 加回库存，没有恢复 Store 已经清除的角色技能安装引用、武器技能槽和重建后的 SkillInstallationRegistry；失败请求可能改变归档装配。
- 删除技能改为 Authority 先变更：先捕获 PreparationSession checkpoint，再调用 Authority RemoveSkillInstance；拒绝时 Host Store 完全不动。Authority 接受后才调用 Store 删除。Store 写盘失败时其内部恢复技能库存、所有角色组合、武器库存和原 Registry，Host 同时恢复 Authority checkpoint（含技能库存、组合和 Revision）。
- 新增技能改为先在 Authority 暂存新 SkillLibrary，再调用 Host Store 持久化；写盘失败恢复 Authority checkpoint，避免归档失败但 Authority 已保留新技能。
- 武器/防具 Profile 更新改为先在 Authority 注册候选 Profile，再调用具备内部回滚能力的 Store 更新；持久化失败时恢复 Authority checkpoint。Revision 只在两层都成功后递增。
- 武器/防具删除改为先从 Authority 注销 Profile，再由 Store 删除并持久化；Store 删除失败恢复 Authority checkpoint。新增 Authority 的 UnregisterWeaponProfile，并阻止仍装配在角色当前/备用武器槽的武器个体注销；防具沿用已有的装配检查。
- 武器个体创建现在也注册其 Profile；若 Authority 注册失败，通过 Store 删除新建个体进行补偿。
- 新增两项 Authority 测试：武器 Profile 注销后可复用个体 ID；仍装配的武器 Profile 不可注销。Host 现有技能新增/删除 HTTP happy-path 测试继续覆盖正常路径。
- 尚未实现 Host 归档写入故障注入测试；本轮异常恢复依赖 Store 已有的本地快照回滚实现和 Authority checkpoint，测试未实际运行。武器/防具新建仍是“先保存个体、再注册 Authority Profile”的补偿式两步流程，进程在两步之间突然终止仍可能留下未注册个体；这是下一轮待解决的原子提交边界。
- 当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI，不宣称测试通过。


### 第六十四轮：武器/防具创建与 Authority Profile 的单次归档提交

- **审查范围：** 武器/防具库存创建、武器技能安装 Registry 重建、Authority Profile 注册、Host 创建用例、JSON 原子替换及失败恢复。
- **发现问题：** 第63轮虽已在武器/防具创建后注册 Authority Profile，但库存 Create 会立即 Save；两步之间进程异常终止时，磁盘可能留下尚未注册到 Authority 的个体。先保存再补偿删除不能消除该崩溃窗口。
- **修复：**
  - PlayerArmorInventory.Create 和 PlayerCharacterCollectionStore.CreateArmorInstance 增加可选延迟持久化。
  - 武器创建增加可选延迟持久化；暂存重建武器库时同时重建其技能安装 Registry，保留既有武器技能槽映射。
  - RemoveWeaponInstance / RemoveArmorInstance 增加不写盘的回滚模式；武器回滚通过重建库存与 Registry 恢复一致性。
  - Store 增加 SavePendingChanges，只在 Authority Profile 注册成功后执行一次档案原子替换。
  - Host 创建用例先捕获 Authority checkpoint，再暂存库存个体、注册 Profile、单次 Save；任何注册或写盘异常都在内存中撤销候选个体并恢复 Authority checkpoint。Revision 仅在归档提交成功后推进。
- **持久化语义：** PlayerCharacterCollectionFileAdapter.WriteAtomic 先写同目录临时文件，再用 File.Move(..., overwrite: true) 替换目标档案。创建流程在唯一一次替换前不写入新个体；替换失败时 Store 回滚内存库存，旧档案保持不变。成功替换后个体与 Profile 注册已在同一 Host 命令的临界区内完成。
- **剩余边界：** 本轮没有引入可注入的文件写入器，尚无 Host 级“强制 Save 失败”测试；异常路径已按 Store 原子替换及库存回滚控制流静态审查。进程在原子替换成功后、HTTP 响应/转录记录前崩溃仍属于命令确认与转录持久化的一致性问题，需单独审查。
- **验证状态：** 复核现有武器/防具创建 HTTP happy-path 覆盖；未实际运行 dotnet build / dotnet test，当前环境没有可用 .NET SDK。未触发或等待 GitHub Actions / CI。


### 第六十五轮：归档写入故障注入与装备创建跨层回滚验证

- **审查范围：** PlayerCharacterCollectionStore 的归档写入边界、武器/防具创建用例、Authority checkpoint、Host 转录追加顺序。
- **发现问题：** 第64轮创建流程已经采用“暂存库存 → 注册 Authority Profile → 单次归档替换”，但 Store 直接调用静态文件适配器，无法在 Host 测试中可靠地令唯一写入点失败；库存、Authority 与旧档案是否同步恢复只有静态推演，没有可执行证据。
- **修复：**
  - Store 增加内部可注入的归档写入委托，默认仍委托给 PlayerCharacterCollectionFileAdapter.WriteAtomic；生产调用路径和 JSON schema 不变。
  - 增加显式 archivePath 的内部构造入口，测试不再依赖进程级环境变量修改；原有公开构造保持兼容。
  - Host 测试程序集获得对 Host 内部应用用例与 Store 的可见性，仅用于直接驱动真实 LocalDuelEquipmentUseCases。
  - 新增武器创建与防具创建两项写入失败测试。注入点在单次 SavePendingChanges 调用处抛出 IOException，并捕获即将写入的候选 ID。
  - 测试断言：写入尝试恰好一次；库存不残留候选；Authority Revision 不推进；候选 Profile 已被 checkpoint 回滚；转录没有记录未提交命令；磁盘归档字节与失败前完全一致。
- **转录边界审查：** RecordWeaponCreate / RecordArmorCreate 位于归档替换成功、Revision 推进之后。HostTranscript 当前是进程内命令历史，不是第二份持久化日志；写入失败不会记录操作。归档成功后进程崩溃、但 HTTP 响应未送达的“提交结果不确定”仍需命令幂等键或持久化 outbox 才能消除，本轮不把内存 transcript 误作崩溃恢复日志。
- **验证状态：** 已添加可执行的 Host 级测试，但当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。



### 第六十六轮：角色个体创建与 Authority Profile 的单次归档提交

- **审查范围：** `LocalDuelCharacterUseCases.CreateCharacter`、`PlayerCharacterCollectionStore.Create/RemoveUncommittedCharacter/SavePendingChanges`、`PreparationSession` checkpoint 与角色库存归档。
- **发现问题：** 角色创建路径与第64轮之前的装备创建路径相同：`collection.Create` 默认立即写盘，随后才向 PreparationSession 注册角色 Profile。若 Authority 注册失败，或进程在两步之间退出，归档可能留下未注册个体；若后续流程抛错，原路径也没有跨层回滚。
- **修复：** 角色创建先捕获 Authority checkpoint，以 `persist:false` 暂存角色库存个体；注册 Authority Profile 后调用一次 `SavePendingChanges`。注册或归档写入失败时，移除未提交角色并恢复 checkpoint。成功路径仍只执行一次原子归档替换，未改变档案 Schema。
- **回归测试：** 新增 `CharacterCreationArchiveFailureTests.Character_creation_archive_failure_restores_inventory_authority_and_archive`，注入唯一归档写入点异常，验证一次写入尝试、候选库存个体撤销、Authority Profile 不残留、Revision 不推进且旧归档字节不变。
- **验证状态：** 已静态核对创建、暂存、提交和异常回滚顺序；测试代码已添加但未实际运行。当前执行环境未提供可用 .NET SDK，未执行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- **提交：** 本轮生产代码、Host 回归测试与两份审查文档合并为一个提交。
- **遗留风险：** 角色创建 Revision 保护已在第六十七轮补齐；响应丢失后的持久化命令幂等仍待独立设计。


### 第六十七轮：角色创建纳入 Preparation Revision 保护

- **审查发现：** 角色创建是当前角色/装备库存写命令中唯一未携带 Preparation Revision 的入口。旧页面或并发客户端可在会话已推进后继续创建角色，且服务端没有办法识别该命令基于过期状态。
- **修复：** `HostCharacterCreateRequest` 增加可空 Revision 契约；HTTP 入口要求提供 Revision；UseCase 在任何库存/Authority 修改前核对当前 Revision，不匹配返回 HTTP 409。浏览器创建角色请求携带当前准备 Revision。
- **回归：** Host HTTP 测试先提交过期 Revision 的角色创建请求，断言 HTTP 409，再以当前 Revision 创建；其他角色创建测试同步提供 Revision。
- **命令幂等审查结论：** 这项 Revision 检查只能拒绝过期命令，不能解决“命令已提交但响应丢失”的重试问题。当前 API 没有 CommandId，HostTranscript 仅在进程内记录操作且不包含角色创建事件，也没有将命令收据与库存归档一起持久化。因此本轮不把 Revision 冒充幂等键，也不引入易在重启后失效的内存去重缓存。可靠幂等仍需持久化命令收据、结果快照和归档事务边界的整体设计。
- **验证状态：** 已静态核对 DTO、HTTP 校验、UseCase、浏览器请求及现有 Host 测试调用点；新增/调整测试尚未实际运行，当前环境没有可用 .NET SDK，未执行 `dotnet build` / `dotnet test`。未等待 CI。


### 架构盘点：当前边界与结构性缺口（2026-12-28）

- **审查范围：** 当前分支项目引用与依赖测试、Kernel 伤害包/结算/事件、AuthoritySession/AuthorityDomainStore/PreparationSession、Characters 的 CharacterDomain 后端端口、V3Integration、Host 会话/用例/库存 Store/归档适配器/HostTranscript、Contracts 投影与 Replay、浏览器 ES Modules。
- **架构基线：** 系统是模块化单体。Kernel 负责战斗模拟；Characters 负责角色资源域和中立端口；V3Integration 连接 ResourceWorld；Authority 管理准备/战斗权威状态；Host 提供 HTTP、会话串行化、玩家集合档案与用例编排；Browser 只消费投影并提交命令。
- **已确认结构性缺口：**
  1. Authority 项目直接引用 V3Integration，AuthoritySetup 默认具体 V3DomainBackendFactory。权威层当前并非完全只依赖 Characters 端口；这是依赖倒置缺口，不是已确认的战斗运行故障。
  2. LocalDuelService 仍拥有会话、准备/战斗切换、库存、转录和回放重建协调；静态用例抽取降低了方法集中度，但未形成独立应用服务/会话上下文边界。
  3. PlayerCharacterCollectionStore 的主文件、Archive、Composition 虽分文件，仍是同一 partial Store；业务聚合、库存子域、schema 迁移、归档保护尚未完全分离。
  4. PreparationSession 已有 Views、Checkpoints、Compiler 等协作者，但聚合仍持有核心状态与命令；继续拆分时必须保证所有写操作经聚合根。
  5. 浏览器已有原生模块、Store、API、多个 Feature；app.js 约2,663行，preparation.js/domain.js 仍较大，不能视为拆分完成。
  6. Kernel Replay、HostTranscript、只读 Replay、ResourceWorld 内部提交/事件记录是不同机制，必须明确各自覆盖范围，不能把 HostTranscript 当作持久化事件日志。
- **不作为本轮缺陷的边界：** 持久化命令幂等、响应丢失后的原结果重放暂时列为后续可靠性专项；当前优先收口架构职责与依赖方向。Revision 只处理准备状态并发，不等同 CommandId。
- **处理：** 本轮不改生产代码；新增 `docs/ATB当前架构总览与查漏补缺.md`，并校准架构设计文档的当前实现状态。原有审查档案与执行记录追加本次盘点结果。
- **验证状态：** 已静态读取项目引用和核心源码；未运行 .NET build/test（当前环境无 SDK），未触发或等待 CI。没有声称测试通过。


### 架构行动方案制定（2026-12-28）

- 将架构盘点结果转为可执行的 A–H 阶段纲领：基线核验、Authority 依赖解耦、Host 会话协调、玩家集合聚合、Preparation 聚合、Replay/Transcript 语义、Browser 模块边界、架构验证门禁。
- 明确单一权威状态所有者、依赖向内、快照/提交边界、Viewer 信息分级和测试证据分级等不变量。
- 明确当前优先顺序：先 A1–A3 核验项目引用和真实创建链，再实施 B 阶段 Authority/V3Integration 解耦。
- 持久化 Command Receipt、CommandId、响应丢失原结果重放暂缓；不引入内存幂等缓存，不把 Revision 当作幂等键。
- 本轮仅制定文档纲领，未修改生产代码；未运行 .NET build/test；未等待 CI。

### 架构问题：Authority 直接依赖具体 V3 资源适配器（2026-12-28）

- **原问题：** AtbDuel.Authority.csproj 引用 V3Integration；AuthoritySetup 默认创建 V3DomainBackendFactory.Default。Authority 因此既拥有权威协调职责，也替外层应用选择具体资源后端。
- **根因：** Characters 已经提供 ICharacterDomainBackendFactory，但 AuthoritySetup 没有把组合根选择的工厂作为配置输入；默认实现将具体集成适配器倒灌进权威层。
- **处理：** 移除 Authority→V3Integration 项目引用和直接类型使用；AuthoritySetup 接收中立工厂端口；PreparationSession 将注入工厂带入编译配置；Host Program 注册真实 V3 工厂；LocalDuelLoop/LocalDuelService/HostFixtureFactory 仅传递端口。增加架构依赖门禁和工厂注入测试。
- **结果：** 生产依赖方向已收敛为 Host→V3Integration→Characters/ResourceWorld，Authority→Characters Ports。没有搬移 V3 类型，没有改变资源域事务与战斗行为。
- **遗留：** A4–A6 基线核验未完成；本地缺少 .NET SDK，测试未实际运行。该问题标记为代码已修改、静态检查待最终构建/测试，不标记为运行验证通过。

### 架构/持久化问题：受保护档案仍可被部分暂存入口静默修改（2026-12-28）

- **原问题：** _archivePreserved 只在部分 Store 写入口检查；Create（包括 persist:false）、TransferOwner、SaveLoadout、ClearLoadout、SavePendingChanges 等路径未统一检查。Save 在 _archivePreserved 时直接返回，因此部分调用会修改内存却不落盘。
- **影响：** 当前进程内存库存可能与保留的原始档案分叉；Host 用例可能误把未持久化的暂存修改视为成功。
- **修复：** 在 PlayerCharacterCollectionStore 增加统一 EnsureArchiveEditable；所有业务写入口和 SavePendingChanges 在修改前执行，受保护状态抛 HostConflictException。直接 Create 的持久化失败也回滚新建记录。
- **测试：** 扩展 ArchiveProtectionTests，覆盖 persist:false 暂存创建、SavePendingChanges、武器/防具 persist:false 创建/删除、技能删除，以及原始档案保持不变。测试已写入，尚未运行。
- **状态：** 代码与测试已修改；因本地缺少 .NET SDK，待可运行环境完成 build/test，不标记为验证通过。

### Host 架构问题：准备重建和完整转录导入存在重复回放解释器（2026-12-28）

- **原问题：** LocalDuelService 内部存在完整的准备重建 replay switch、库存/装备/技能回放辅助函数和完整 Transcript replay switch；与此同时 LocalDuelTranscriptReplayer 已经实现同样职责。
- **风险：** 两套 HostTranscriptOperation 解释规则会随功能演进产生语义漂移。实际差异包括角色 Profile 更新是否验证 Host 命令 Accepted，以及护甲删除是否同步清理 PreparationSession Profile。
- **修复：** 将概念切换后的准备重建、回放起点库存恢复和完整转录逐项执行统一委托 LocalDuelTranscriptReplayer。LocalDuelService 仅通过私有 ReplayTarget 适配器暴露已有会话能力。
- **附带修复：** 统一护甲删除的 Preparation Profile 注销；拒绝同 ID 不同定义的护甲创建冲突。
- **验证：** 现有 ConceptSelectionHttpTests 覆盖准备重建和转录导入往返；TranscriptReplayerTests 覆盖畸形操作。测试未实际运行（无 .NET SDK）。
- **状态：** 代码已修改；待具备 .NET SDK 的环境运行 Host.Tests。


## 14. 阶段 C 第三个切片：Reset 候选会话事务化与接管顺序修正（2026-12-28）

### 发现

- `LocalDuelService.Reset` 原先先清零活动服务的 intent counter、seed、concepts、AI note、draft 和 active seat，再构建新 AuthoritySession/PreparationSession。
- Fixture 构建、后端工厂创建、AI 驱动或最终 Snapshot 任一步失败，都可能使旧会话引用仍在、但 Host 元数据已部分切换到新一轮；转录 BeginReplay/EndReplay 也缺少异常安全的 finally。
- `AdoptSessionFrom` 已先验证候选库存持久化，但原先在替换活动引用之前 Dispose 旧 AuthoritySession。将释放移至候选引用接管之后，避免释放动作发生在提交点之前。

### 实施

- 增加私有候选构造路径：复用当前只读的 PlayerCharacterCollectionStore，不重新打开/初始化第二份持久化档案；候选拥有独立 gate、HostTranscript 和会话引用。
- 候选构造期间在自己的 Transcript 上 BeginReplay，并在 finally 中 EndReplay；Fixture AI 初始化不会污染活动转录。候选构造异常时释放候选 AuthoritySession，不触碰活动服务字段。
- Reset 在候选会话/准备状态完全构建后先生成候选 HostState 快照，再一次性接管 session、preparation、seed、concepts、intent counter、seat、draft 和 AI note，最后清空活动转录并释放旧 session。
- AdoptSessionFrom 保留 ResumePersistence 作为提交前失败点；成功后先替换并 detach 候选引用，再 Dispose 旧 session。
- 新增故障注入测试：固定夹具初始构建成功后，让候选重置的后端工厂创建失败；断言 Reset 抛错且前后 HostState 序列化内容完全一致。

### 验证与边界

- 静态核对候选构造路径不创建新的 PlayerCharacterCollectionStore、不触碰活动 Transcript；Reset 的所有可能抛错的构建和 Snapshot 工作均位于活动字段替换之前。
- 测试代码已添加，但当前执行环境无 .NET SDK，未实际运行 build/test；未等待 CI。
- 本切片不引入独立 SessionCoordinator，也不改变 Reset 默认 seed、fixture/non-fixture 的库存保留语义。


## 15. 战斗核心输入边界：单位防御、攻击属性与行动时间目标（2026-12-28）

### 发现

- `KernelMatch.Create` 原先只拒绝负护甲、非正抗性，没有复用 `TargetDefenseState` 的上限约束。超过 1,000,000 的护甲或抗性可进入有效对局，但第一次命中目标时会在构造防御快照处抛出异常，导致战斗命令无法完成。
- 单位负物攻/法攻可以通过对局初始化，直到对应武器实际组成伤害包才抛出异常。
- BaseTick、当前武器速度修正没有统一检查；非正或溢出的有效 TickTarget 可进入对局。备用武器在 `prep.switch` 后会影响下一轮 TickTarget，因此也必须在初始化时验证。

### 实施

- Kernel 对局入口统一拒绝护甲超出 0..1,000,000、通道抗性超出 1..1,000,000、负物攻/法攻。
- BaseTick 必须为正；当前武器（或无武器时的种子修正）与备用武器各自的 BaseTick + TickModifier 使用 checked 运算，且结果必须为正。
- 初始化后的 UnitState.TickTarget 复用已验证结果，避免重复执行未检查的整数加法。
- 新增 Kernel 测试覆盖超上限护甲/抗性、负攻击属性、非正 BaseTick、非正当前武器速度目标、加法溢出及非法备用武器速度目标。

### 验证与边界

- 这些边界与 `TargetDefenseState` 的现有合法范围保持一致；合法负武器速度修正仍允许，只要求最终 TickTarget 为正。
- 本轮没有改变伤害公式、抗性公式、行动排序或回合推进规则，只把原本会在战斗执行中失败的输入提前拒绝。
- 测试已添加但未实际运行：当前环境无 .NET SDK；未等待 CI。


## 16. ATB 高速进度与预计行动时间的整数溢出（2026-12-28）

### 发现

- `TempoTickProgressPolicy.Advance` 先用 int 计算 `Progress + ProgressPerTick`，再调用 `Math.Min`。当两者之和超过 int 上限时，中间结果先溢出为负数，`Math.Min` 无法挽救，单位进度会倒退，可能破坏行动顺序甚至令该单位无法就绪。
- `ProjectedReadyTick` 用 int 计算向上取整表达式 `TickTarget + ProgressPerTick - 1`。当目标和进度倍率较大时同样溢出，ComputeHorizon 可能返回负数或错误的预计行动时间。
- 这两个问题都能在合法正数参数下触发，不依赖非法单位配置。

### 实施

- 进度累加先提升到 long，再与 TickTarget 取最小值，最后安全转换回 int。
- 预计行动时间的向上取整中间值改用 long，结果仍返回 int；正 TickTarget 和正 ProgressPerTick 下，最终商不会超过 int 上限。
- 新增 TimingKernelTests：覆盖接近 int.MaxValue 的目标在第二次高速推进时不倒退，以及目标/倍率均为 int.MaxValue 时预计行动 Tick 为 1。

### 验证与边界

- 不改变速度倍率、行动目标、就绪判定或同 Tick 决胜规则，只修正中间算术的数值宽度。
- 测试代码已添加，但当前环境无 .NET SDK，未实际运行 build/test；未等待 CI。

## 分支收口：编译修复、迁移器接线、写契约与前端组装修复（2026-12-29）

- 分支 `atb/code-review-hardening` 上前一阶段留下了未完成的半成品：15 个编译错误、Authority 20 / Characters 3 / Contracts 1 / Kernel 16 / Scale 9 / Host 30 个失败用例，以及未提交的 HostWriteResponse / 档案锁 / 编译快照改动。
- 编译修复：测试引用了已删除的 `WeaponAttackPattern` 与旧的 `ShapeCatalog` 构造；补充可空标注、xUnit 断言重载与 CancellationToken；修正 `DamageSettlementTests` 护甲抗性类型；保留 `PreparationCompileSnapshot.Seats` 数组副本以满足快照隔离测试。
- 定义比较：`PreparationSession` 在创建时冻结内容（集合成员被重新克隆），record 自动相等按引用比较集合，导致 Host 的原始定义被误判为 `Unknown weapon/armor definition`。改为字段与集合内容的结构比较（武器/防具及已注册防具定义）。
- 档案迁移：`PlayerCollectionMigrator` 与 `Schema3ArchiveMigration` 已存在但 `Store.Load` 仍在执行旧的内联迁移（不含 schema 3）。Store 实现 `IPlayerCollectionMigrationTarget` 并将 `Load` 委托给迁移器，删除重复旧迁移实现；schema 3/6/9/10 迁移测试通过。
- Host 写契约与错误映射：测试助手统一识别并解包 `HostWriteResponse`；`HostApiEndpoints` 全部改用 `HostApiErrorMapper`（400 请求 / 409 冲突 / 500 并记录日志），修复 `HostConflictException` 未映射为 409 的缺口；`AppendStep` 缺少步骤时交由 Authority 判定为 `MalformedStep`；修正防具删除错误文案断言。
- 前端组装：`app.js` 补充缺失的 `createPreparationCommands` / `createBattleComposer` 导入与 `LOCK_SLOT_LABELS`；为 `domain` 注入 `$`；恢复时间线筛选后的 `renderEvents` 调用；集合写命令改为携带 revision 并按 HostWriteResponse 解包/提示拒绝；`preparation-commands.js` 技能卷轴写命令处理拒绝与最新投影；`preparation.js` 将 17 个纯辅助函数提升为模块导出；`battle.js` 返回对象移除未定义的 composer 方法；`host-api.js` 在 `requestJson` 错误中包含服务端 error 正文并新增 `writeRejectText`。
- 内容与数值测试对齐：`BrokeArmor = OverflowFixed > 0`、旧 Detail 字符串、`maxHp` / `hp`、tick target 校验后的夹具合法化、Random 技能允许重复目标、内容 Demo 版本 2.12.1、等级表测试保留其余等级映射、Contracts 公共表面快照补齐新字段。
- CI：前端检查改为对全部 `app.js` / `js/core` / `js/features` / `tests/browser/*.mjs` 做 `node --check`，并运行全部 `tests/browser/*.test.mjs`。
- 验证：`dotnet build AtbDuel.Next.slnx -c Debug` 0 errors；10 个测试项目共 1211 项全部通过；Node 模块测试 38 项通过；两套浏览器 E2E（战斗 / 准备）通过；ContentTool validate 2.12.0 / version 2.12.1。
- 遗留结构问题（未在本次改动）：`app.js` 仍保留单体 UI 实现，与新拆出的 `character-collection.js`、`preparation-editor.js`、`application-shell.js`、`session-*.js`、`battle-commands.js` 存在重复；目前组装根仅接入 `preparation-commands` 与 `battle-composer`，后续应完成组装根切换并删除重复实现。`LocalDuelService` 未显式释放共享的 Store 档案锁（依赖进程退出回收；Reset 候选与活动服务共享同一 Store，不能简单释放）。
