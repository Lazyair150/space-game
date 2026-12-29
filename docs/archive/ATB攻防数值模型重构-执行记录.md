# ATB 攻防数值模型重构执行记录

> 本文是后续分段执行的事实记录。每次续作先读取本文件与修订版纲领，再核对分支 HEAD 和实际代码；不要仅凭本记录推断代码仍未变化。

## 执行基线

- 仓库：`Lazyair150/space-game`
- 分支：`atb/code-review-hardening`
- 本轮开始时 HEAD：`390dc6e1d6f0ebb3848e12822babac75f528203c`
- 基线 tree：`a8303ddedd31a28e733e8e9bc49938ce1cb50949`
- 当前已提交 HEAD：`e17ea6d19baaeb52eb8cc67b2a1ee24b7df751b3`
- 设计依据：`docs/ATB攻防数值模型重构-差距分析与任务纲领.md`
- 执行方式：以完整功能切片组织修改；同一垂直切片包含领域模型、编解码、内核/Authority、测试与执行记录，避免按单文件碎片化提交。

## 已完成的代码审查确认

1. 武器结算已经支持任意数量的面板通道逐项分配；原先最多三通道、法术武器只能一个元素、物理武器最多一个元素的限制来自内容校验，不是结算内核能力。
2. 普攻 Random 执行路径已经按 HitCount 循环，每段重新生成存活合法目标集合；目标仍存活时可重复命中，死亡后会被后续候选过滤。预览分支不访问 RNG，也不实际选择目标。
3. 旧连招总倍率 1.30 与单段占比 55% 上限属于内容校验中的人为平衡限制；它们会拒绝 60%/60%/40% 这种用户明确认可的配置，不是算法不变量。
4. Group 的执行语义是每段命中所有合法敌人，与 Random 的逐段抽样不同，必须保留二者差异。

## 本轮实现内容

### T6：多元素武器面板与多段随机分配

- 内容面板最大通道数放宽到现有伤害通道总数（7）；唯一通道、正数金额等结构校验保留。
- 法术武器允许一个或多个元素通道，仍禁止物理通道。
- 物理武器要求至少一个物理通道，同时允许多个元素通道。
- Random + HitCount=N 明确为逐段随机分配：每段独立抽样、允许重复；目标死亡后从剩余存活合法目标中继续抽样。
- Group 仍限制为单段，因为现有 Group 定义是每段对所有合法敌人各结算一次；不能把它误当成总次数分摊。

### T5：移除未经玩法需求确认的连招全局硬上限

- 保留倍率数量必须与 HitCount 对应、倍率必须为正数。
- 删除总倍率不得超过 1.30、单段不得超过总倍率 55% 的全局限制。
- 不擅自填入 S/A/B/C/D/E 的百分比数值；需要在数值平衡阶段确定后再配置，不能由实现者猜测。

## 本轮测试变更

- 内容测试覆盖多元素法术武器、物理武器多元素面板、最多七个通道、60%/60%/40% 连招。
- 内核测试覆盖三元素法术武器通过统一结算分配伤害。
- 内核行动测试覆盖随机多段重复命中、目标死亡后剩余攻击重新从存活敌人中分配。

## 验证状态

- 本环境当前只能直接访问 GitHub 文件与 Git 对象接口；没有在本地检出项目，也没有可用的 .NET SDK 执行环境。
- 因此本轮测试代码是基于源码契约编写，**尚未实际运行 dotnet test / dotnet build**。不得将其标记为通过。
- 提交前需复核所有替换命中数量、代码差异、测试路径与分支 HEAD；如无法本地执行，明确保留待验证状态。

## 第二轮实现内容：T1 / T4 角色个体基础防御与装备组合

- 在角色模板 `RoleCoreDefinition` 中增加角色基础物理甲池、法术甲池和各通道基础防御值。
- 在 `CharacterInstanceProfile` 中增加同样的个体字段；创建时从模板复制，编辑后由 `ApplyTo` 形成有效角色快照，不回写共享模板。
- 角色通道基础防御使用与战斗内核相同的固定点基点表示：数组必须覆盖全部七个通道且每个值为正；缺省仍使用 10000 基线。
- `ArmorComposition.Evaluate` 现在从角色基础值开始，叠加当前装备贡献，始终重新计算结果。
- 准备期预览和 Authority 战斗种子使用相同组合入口；换装/卸装只改变装备组合，不改写角色基础值。
- ContentPackV2 的两种角色读入路径均兼容新增可选字段；缺少字段的旧内容仍得到零甲池和默认通道基线。序列化只在字段有非默认值时写入，避免无意义改变旧内容 JSON。
- 新增角色档案与防具组合测试。

## 第二轮验证状态

- 本轮新增测试尚未实际运行；未执行 `dotnet test` 或 `dotnet build`。
- 第一轮 CI 触发后处于 in-progress；遵照不等待外部 action 的要求，本记录不宣称其结果。后续可读取该 run 的最终状态。

## 第三轮实现内容：T2 / T3 普攻与技能共享攻击数值内核

- 新增内核中立的 `AttackDamageProfile`：只承载通道面板、整体物理/法术攻击来源和属性系数，不承载武器或技能领域身份。
- 武器结算改为把武器自身数据适配到该共享输入，再调用统一的 `ResolveAttackDamage`；原有武器数值公式不变。
- 技能等级新增可选 `AttackKind`、`AttributeCoefficientBasisPoints`、`HitCount` 与段倍率。技能已有的 `Effects` 在开启属性缩放时作为通道面板，金额合计必须等于 Value；未开启缩放的技能继续走固定效果路径。
- 技能物理/法术来源在技能等级整体生效，不按单个通道分别选择来源；通道仅表示伤害构成。
- 技能段数逐段独立结算，支持段倍率；目标在前一段结算死亡后，后续段停止对该目标结算。
- 固定效果（包括真实伤害与治疗）仍使用原有效果语义，并可按 HitCount/段倍率逐段执行。
- 共享策略接口同时提供武器/技能属性面板结算；DirectHp 规则也通过同一数值入口，仅替换防御状态。
- ContentPackV2 新字段均为可选，旧内容默认 AttackKind=null、HitCount=1，保留旧固定技能效果。ProjectedOrderSkill 增加攻击来源和连段信息。
- 新增技能校验、内容 JSON 往返和 Authority 端法术攻击属性缩放测试。

## 第三轮验证状态

- 新增测试尚未实际运行；未执行 `dotnet test` 或 `dotnet build`。
- 需重点本地验证 C# 编译、技能内容 schema 往返、DirectHp settlement 和多段死亡停止行为。

## 第四轮实现内容：T8 结构化伤害结算事件

- 内核 DamageDealt 事件现在可携带逐通道结算快照：通道、物理/法术甲层、原始伤害定点值、应消耗甲量、实际消耗、溢出、击破与绕过标记。
- FactDescription / FactFields 仍负责声明事件投影语义；AuthorityProjector 机械地转译为 Contracts 的 ProjectedDamageOutcome，不按具体事件类型增加专属分支。
- 旧 Detail 字符串保留，保证现有 UI 和回放读取方兼容；新消费者应优先使用结构化 DamageOutcomes。
- 非结算事件与旧的直接 ApplyDamage 路径不伪造通道信息，DamageOutcomes 可为空。
- Authority 测试覆盖法术通道的原始伤害、甲消耗、实际甲耗、溢出和击破标记。

## 第四轮验证状态

- 结构化事件新增测试尚未实际运行；未执行 `dotnet test` 或 `dotnet build`。
- 需本地验证 ProjectedEvent JSON 序列化、旧回放读取兼容和所有 FactFields 合并路径。

## 第五轮实现内容：T7 目标遮挡与前排保护（修正原错误实现）

- 撤销错误的 `WeaponAttackPattern.ChargeFirstEnemy` / `AttackPatternKind.ChargeFirstEnemy` 冲锋路径模型；攻击路径不是该需求的独立维度。
- 武器和每个技能效果等级分别增加 `CanSelectTargetsBehindUnits` 布尔配置，默认 `true` 以保持旧内容行为。
- 配置为 `false` 时，沿攻击者到候选目标的战场 Cell 方向检查中间位置；同目标阵营中第一个存活、未冻结且符合目标选择条件的角色会遮挡其后的角色。敌方目标选择只由敌方前排遮挡，不会被友方角色误挡；友方目标选择同理按友方角色判断。
- 规则统一应用于武器/技能的 Single、Group、Random 目标筛选；多段随机每段重新建立候选集，因此前排目标死亡后，后排目标可进入候选集。
- 规则进入 Kernel Profile、Authority 编译、OrderSkillSpec 与 ProjectedWeapon/ProjectedOrderSkill，避免内容定义和实际战斗/预览行为分叉。
- ContentPackV2 仅在值为 false 时写入新字段；旧 JSON 缺省按 true 处理。

## 第五轮验证状态

- 新增测试尚未实际运行；未执行 `dotnet test` 或 `dotnet build`。
- 需本地验证目标遮挡所依赖的 BattlefieldLayout.Cell 有序方向与自定义布局站位是否一致，并验证预览/正式执行一致性。

## 后续任务状态

| 任务 | 状态 | 下一步 |
|---|---|---|
| T0 基线审计 | 代码事实初审完成；尚未运行构建/测试 | 获取可用 .NET SDK 后运行全量测试并补充缺失回归 |
| T1 领域个体/装备组合 | 角色基础防御与装备加法组合已贯通 | 核对装备替换工作流的回归覆盖 |
| T2 共享数值结算 | AttackDamageProfile 已成为武器/技能共用数值入口 | 审核所有结算策略与回放路径 |
| T3 技能面板与角色属性修正 | 属性来源、通道面板、段数与倍率已接入 | 运行测试并补充技能多段/治疗回归 |
| T4 角色基础防御与防具贡献 | 代码路径已贯通 | 运行测试并审查档案持久化迁移 |
| T5 S/A/B/C/D/E 与类别默认连招 | 类别默认段数/倍率继承、等级枚举/映射表、单调顺序校验、引用解析与投影元数据均已接入 | 实际 S/A/B/C/D/E 基点系数仍待用户在最终平衡阶段提供；随后填表并运行测试 |
| T6 多元素与多段随机 | 代码与测试用例已提交 | 运行测试并审查内容 JSON 兼容 |
| T7 目标遮挡 | 已按用户纠正撤销 ChargeFirstEnemy，武器/技能统一布尔配置已贯通目标筛选与投影 | 需运行测试；确认自定义战场 Cell 的有序方向与实际站位规则一致 |
| T8 结构化伤害事件 | 已增加结构化事件载荷并保留 Detail 兼容 | 本地验证旧消费者和回放兼容 |

## 续作规则

1. 先检查当前分支 HEAD 是否仍是本记录最新已提交 HEAD；若不是，先比较差异，不覆盖他人更新。
2. T1/T2/T3/T4/T5 类别默认连招与等级映射结构/T6/T8 已有代码实现；T7 目标遮挡已按用户纠正实现。后续等待用户提供等级系数，并在可执行 .NET 环境补跑测试。
3. 不为消除常量而配置化技术不变量。
4. 不将武器和技能合并为同一领域对象；只共享通用数值内核。
5. 每个新行为同时补内容校验与内核/Authority 层测试。
6. 未执行的构建、测试和 E2E 不得宣称通过。
7. 当前执行环境未安装 .NET SDK，且无法解析 GitHub 网络地址进行本地检出；截至本记录更新时未执行 `dotnet build` / `dotnet test`，也未等待 GitHub Actions / CI 结果。


## 第六轮实现内容：T5 武器类别默认连招继承

- 武器类别增加可选的默认攻击段数 `defaultHitCount` 与默认段倍率 `defaultSegmentMultipliersBasisPoints`。
- 单件武器 JSON 显式提供 `hitCount` / `segmentMultipliersBasisPoints` 时覆盖类别对应默认值；省略时继承类别默认值。继承状态在模型中显式保留，序列化时继续省略继承字段，避免把默认值误写成武器自己的覆盖值。
- 类别默认段数必须为正；默认倍率必须是非空正数列表。类别同时声明默认段数时，默认倍率数量必须与默认段数一致。每件武器最终仍按有效段数校验倍率数量，Group 的既有单段限制不变。
- 旧内容兼容：没有类别默认值的类别和显式 `hitCount` 的旧武器维持原行为；旧内容没有 `segmentMultipliersBasisPoints` 时仍使用既有每段 100% 默认值。
- 新增 ContentPackV2 类别默认值/武器继承的 JSON 往返测试。

## 第六轮验证状态

- 本轮新增测试尚未实际运行；当前执行环境仍无 .NET SDK，未执行 `dotnet build` / `dotnet test`。
- T5 的 S/A/B/C/D/E 映射数值仍留待用户在最终平衡阶段提供；本轮没有填入或推测任何等级百分比。
- 本段记录是第七轮 T7 修正前的历史状态；现已由第七轮提交移除 ChargeFirstEnemy，并实现武器/技能布尔目标遮挡规则。


## 第六轮补充审查

- 对类别默认段倍率增加段数匹配保护：当某件武器显式覆盖攻击段数，且其段数与类别默认倍率数量不一致时，不强行套用不匹配的类别倍率，改用既有每段 100% 默认倍率；武器显式倍率仍始终优先。
- 继承状态的包级校验对缺失倍率列表采用空列表安全比较，避免无效手工构造内容触发空引用。
- 本轮代码提交：`194a8e643d8ac7af81c580eaef9d1c2cc1938b37`；补充审查后继续提交。


## 第七轮实现内容：T7 目标遮挡规则修正

- 已移除武器攻击路径枚举及 ChargeFirstEnemy 行为，不再将“前排阻挡后排目标选择”实现为冲锋路径。
- 武器和技能效果等级各自携带 `CanSelectTargetsBehindUnits`。true 表示允许选择前方单位之后的目标；false 表示按目标阵营筛除被前方可选单位遮挡的目标。
- 目标遮挡只由同一目标阵营的存活、未冻结角色产生；例如攻击敌方时，敌方前排挡住敌方后排，己方队友不误挡敌方目标。死亡/冻结的前排不再占用目标遮挡位。
- Single 验证、Group 候选、Random 候选和技能目标流程统一使用 ActionTargeting 的筛选；随机攻击在每段重新建立候选集，前排死亡后后排自动开放。
- 新增 Kernel 测试：关闭遮挡时后排单体目标被拒绝、前排可被选中；默认允许后排目标；Group 只命中最前方合法目标；随机多段击败前排后，下一段重新选择暴露的后排。技能单体目标也有遮挡回归测试。新增 Weapon/Skill JSON 配置往返测试。
- 本轮测试尚未运行；未执行 `dotnet build` / `dotnet test`。

- 补充修正 Authority 的 SkillPowerTier 直接投影路径，确保技能效果等级在独立投影中也携带 `CanSelectTargetsBehindUnits`；移除一次重复属性初始化。
- 原始差距纲领中的 T7 描述同步改为目标遮挡/前排保护，不再保留错误的直冲路径需求。


## T5 第七轮：S/A/B/C/D/E 等级映射结构

- 新增 `AttackAttributeGrade` 枚举（S/A/B/C/D/E）与独立的 `AttackAttributeGradeDefinition` 内容平衡表，放在 `CharacterContentPack` 中，不塞进只承载结构化规则元数据的 `ContentRuleset`。
- 武器和技能效果等级可选引用 `AttributeGrade`；JSON 可选 `attackAttributeGrades` 映射表。读取时按武器整体 Physical/Magic 来源或技能 AttackKind，把等级表的基点系数解析到既有数值系数字段，后续仍由同一个伤害内核处理。
- 内容校验保证等级唯一、系数为正、等级引用存在且解析后的数值与映射一致。旧内容不声明等级，继续使用显式基点系数；无等级映射表的旧内容保持不变。
- 本轮没有在基础内容中填入任何 S/A/B/C/D/E 百分比。新增测试使用仅存在于测试夹具中的 syntheticCoefficient=2345 验证映射/序列化/解析机制，不代表游戏平衡值。

- T5 等级标识已从 Characters 内容模型贯通至 Kernel Profile 与 ProjectedWeapon/ProjectedOrderSkill；数值系数仍按内容表解析，UI 投影同时保留等级名称，避免仅剩数值而丢失 S/A/B/C/D/E 标签。

- 等级映射校验增加顺序约束：按 S→A→B→C→D→E 排序后，系数不得随等级下降而反向增大；允许平衡表暂时只包含部分等级，后续补齐时仍按相同顺序校验。


## 当前分支状态（2026-12-28）

- 当前分支 HEAD（第九轮完成后）：`07df40c19177f780c75e54d63cb8eef99d328a58`。
- T7 已按用户定义改为武器/技能布尔目标遮挡规则，旧 ChargeFirstEnemy 路径模型已移除；测试覆盖单体、群体、随机多段前排死亡后开放后排，以及技能单体目标。
- T5 已接入类别默认连招继承与 S/A/B/C/D/E 等级映射结构。实际等级系数没有写入基础内容，等待用户最终平衡阶段提供。测试夹具中的 2345 仅为映射机制合成数据，不是玩法数值。
- 等级元数据已保留到 Kernel Profile 与 ProjectedWeapon/ProjectedOrderSkill；伤害内核仍只消费解析后的基点系数。
- 所有本轮新增测试仍未实际运行；当前环境没有 .NET SDK，不能宣称编译或测试通过。没有等待 GitHub Actions/CI。


## 第八轮：T5 类别默认连招继承边界回归

- 补充类别默认连招的独立覆盖测试：武器显式指定 HitCount 时仍可继承匹配数量的类别段倍率；武器显式指定段倍率时仍可继承类别默认 HitCount。
- 补充不匹配边界测试：武器显式覆盖 HitCount，且该段数与类别默认倍率数量不同，解析后不得错误继承不匹配的倍率列表。
- 测试通过 ContentPackV2 JSON 序列化/反序列化往返验证继承标记与实际数值，确保继承状态不会被序列化成武器显式覆盖。
- 本轮新增测试尚未实际运行；当前环境没有 .NET SDK，未执行 `dotnet build` / `dotnet test`。


## 第九轮：T7 自定义战场 Cell 顺序回归

- 新增 Kernel 回归测试，使用位置数组故意乱序的自定义战场，验证遮挡路径按 Cell 坐标排序，而不是依赖 Positions 的存储顺序。
- 同一测试覆盖 Player0→Player1 与 Player1→Player0 两个方向的 TraceLine，并通过真实目标预览验证前排单位阻挡后排目标、前排目标仍可选择。
- 该规则明确依赖自定义战场以 Cell 表达一维前后顺序；非线性/分叉拓扑若未来需要视线遮挡，应先定义路径选择语义，不能把当前 Cell 线段规则误当成通用图寻路。
- 本轮新增测试尚未实际运行；当前环境没有 .NET SDK，未执行 `dotnet build` / `dotnet test`。


- T7 补充技能目标模式回归：技能 Group 只对前排合法目标结算；技能 Random 的候选数只包含前排目标，实际抽取也不会命中被遮挡的后排目标。由此覆盖技能 Single、Group、Random 三种目标选择方式。


## 第十轮：T7 攻击语义配置与 T1 换装重算回归

### T7：按武器/技能自身语义声明前排阻挡

- 明确 `CanSelectTargetsBehindUnits` 是武器定义与技能等级各自持有的攻击语义属性；不根据 Range、物理/法术 AttackKind 或 Single/Group/Random TargetMode 自动推断。
- Group / Random 只描述目标选择集合的组织方式，不代表穿透；它们仍先按该属性过滤候选目标。
- 保留旧 JSON 缺省 true 的兼容规则；基础内容包现在显式写入当前确认受前排阻挡的近战武器与近身技能等级。
- 基础内容中的弓弩、飞镖、明确描述为贯穿/隔空施放的技能保持 true；长枪基础普攻仍受阻挡，而技能“一枪破阵”因内容语义明确描述为洞穿而可越过前排。
- 新增基础内容语义测试，覆盖近战、远程、魔法武器、Group、Random、贯穿技能与隔空技能；不把攻击模式误当作穿透规则。

### T1 / T4：防具替换与卸装重算

- 新增准备期回归测试：同一角色先装备物理防具，再替换为法术防具，最后卸下全部防具。
- 每次均验证防御甲池和七通道抗性从角色本体基础值重新计算，不累加上一套防具的贡献。
- 最终卸装状态进入 Authority 编译，核对实际战斗单位防御与准备期预览一致。

### 验证状态

- 本轮新增测试尚未实际运行；当前环境没有 .NET SDK，未执行 `dotnet build` / `dotnet test`。
- 本轮修改不调整既有伤害公式、武器物理/法术来源或目标模式；只修正内容包中的语义配置并补充装备替换回归。


## 第十一轮：T2 / T3 共享伤害结算边界审查

### 静态审查结论

- 武器入口为 `ResolveWeaponAttack`，其职责仅是读取 `WeaponProfile.EffectiveAttackDamageProfile` 并转交 `ResolveAttackDamage`。
- 属性缩放技能由 Authority 将技能等级面板映射为同一 `AttackDamageProfile`，技能执行时调用 `ResolveAttackDamage`。两条路径随后进入同一个私有 `Resolve`，共享通道顺序、抗性换算、物理/法术甲池扣减、甲池耗尽溢出和结构化通道结果。
- 武器每段通过 `ApplyWeaponAttack` 重新读取目标防御；技能每段在 `SkillEffectResolver.ApplyEffect` 内重新读取 `DamageSettlement.DefenseOf(target)`。两者均不会把前一段消耗前的旧甲池状态带入下一段。
- 技能固定效果（真伤/治疗）走 `ResolveSkillEffects`，这是有意保留的不同语义：固定数值不使用角色攻击属性缩放；带通道的正伤害仍共享同一底层 `Resolve`，治疗和无通道真伤按既有规则绕过甲池。
- Group 与 Random 的目标分配/抽样次数属于行动语义，不属于伤害公式；武器 Random 按每段重新抽样，技能 Random 按 MaxTargets 选择目标后对每个目标执行其 HitCount。审查未将这两种目标组织方式误判为伤害结算差异。
- 本轮未发现需要修改生产伤害公式的确定性缺陷；新增内核回归测试，使用物理与法术两组面板，对比武器包装入口与技能共享配置入口的逐通道完整结算快照，覆盖属性系数、通道抗性、双甲池、倍率与溢出。

### 验证状态

- 新增对照测试尚未实际运行；当前环境没有 .NET SDK，未执行 `dotnet build` / `dotnet test`。
- 本轮结论为源码静态审查与回归用例补充，不宣称测试通过。



## 第十二轮：确认伤害包—行动组织—共享结算—结果提交架构并开始落地

### 本轮架构边界

- 将攻击方定义（AttackDamageProfile）与一次攻击段实际形成的 DamagePacket 分离。前者保留面板、攻击属性来源和系数；后者只包含已完成属性缩放、通道分配和段倍率后的固定点原始伤害，以及独立治疗总量。
- 新增 DamagePacketComposer，负责把武器/属性缩放技能攻击定义与攻击方属性组合为具体伤害包；固定效果技能由同一构成层转换为伤害包。构成阶段不读取目标、防御、阵营或战斗状态。
- DamageSettlement 改为只接收 DamagePacket 与 TargetDefenseState。它不再接收 WeaponProfile、CombatantAttack、SkillEffectSpec 或 UnitState，也不负责攻击属性缩放、技能效果转换和目标快照读取。
- IDamageSettlementPolicy 收敛为统一 Resolve(DamagePacket, TargetDefenseState)；DirectHpSettlementPolicy 继续作为策略，通过替换防御快照实现绕过护甲/抗性，保留既有可配置结算策略能力。
- 武器和技能行动执行层负责构成每段 DamagePacket；ActionContext 在每次目标结算前即时复制目标当前甲池和通道抗性，再调用结算策略。结果仍由独立 ApplySettlement 提交到状态并生成 DamageDealt/Healed/UnitDied 事件。
- 因此同一攻击包可以安全复用到多个目标，但每个目标、每个攻击段都必须获取最新防御快照；之前一段消耗的护甲不会被旧快照覆盖。

### 本轮代码切片

- 重构 Kernel/Combat/DamageSettlement.cs：新增 DamagePacket、DamagePacketComponent、DamagePacketComposer；伤害结算器只执行目标侧抗性、护甲消耗和溢出计算。
- 更新 RuleSetLayout 的结算策略契约及 DirectHpSettlementPolicy。
- 更新 CombatAttackAction 与 SkillEffectResolver：在行动层构成具体攻击段伤害包；ActionContext 只接收伤害包、捕获目标防御快照、调用策略并提交结果。
- 重写 DamageSettlementTests，保留既有物理/法术属性缩放、通道抗性、双甲池、真伤/治疗、多通道和段倍率覆盖，并增加“伤害包可对不同防御快照复用”的回归用例。

### 验证状态

- 本轮为源码变更和静态调用链核对；当前环境无可用 .NET SDK，未执行 dotnet build / dotnet test。
- 尚未声称编译或测试通过；后续需要在具备 .NET SDK 的环境运行 Kernel 测试及完整解决方案测试。



## 第十三轮：验证多段攻击逐段读取最新防御快照

- 新增 Kernel ActionPipeline 回归：双段武器每段造成 5 点原始物理通道伤害，目标初始物理甲池为 7。
- 第一段只消耗 5 点护甲，不扣 HP；第二段必须重新读取剩余 2 点护甲，消耗后将 3 点溢出到 HP。
- 断言最终物理甲池为 0、HP 从 20 降至 17，并核对两条 DamageDealt 事件的 HP 前后值分别为 20→20 与 20→17。
- 该测试锁定“攻击包可以按段构成，而目标防御快照必须在每段结果提交后重新获取”的执行契约；同时覆盖预览与正式执行路径的可接受性。

### 验证状态

- 本轮新增测试尚未实际运行；当前环境没有可用 .NET SDK，未执行 dotnet build / dotnet test。


## 第十五轮：固化结算输入快照与结果提交边界

- 将 DamagePacket 与 TargetDefenseState 改为防御性复制输入集合，并通过只读集合公开通道组件和抗性数据，避免调用方在结算前后修改已构成的伤害包或已捕获的防御快照。
- ActionContext 捕获防御时直接交由 TargetDefenseState 完成复制，避免外部数组与快照共享引用。
- 将结果提交方法明确命名为 CommitDamageSettlement；ApplyDamagePacket 现在清楚表达“捕获目标快照 → 调用结算策略 → 提交结果”的完整协调流程。
- 新增纯数据对象测试：修改原始输入集合不会改变伤害包/防御快照，且公开集合拒绝写入。
- 本轮同时纳入混合伤害/治疗端到端测试：存活目标按 DamageDealt → Healed 提交；致死目标按 DamageDealt → UnitDied 提交且不会被后续治疗复活。

### 验证状态

- 尚未运行 dotnet build / dotnet test；当前执行环境无可用 .NET SDK。


## 第十六轮：修正 DirectHp 策略的结构化结算标记

- 复核发现 DirectHpSettlementPolicy 虽然通过零护甲/基线抗性实现了 HP 直扣，但通道结果仍被标记为 BypassedArmor=false，结构化事件与策略语义不一致。
- 新增 DamageSettlement.ResolveDirectHp：保留伤害通道身份用于展示，但不读取通道抗性、不消耗物理/魔法甲池，全部原始伤害直接计入 HP 溢出，并将 BypassedArmor 标记为 true。
- DirectHpSettlementPolicy 改为调用该纯计算分支，不再构造伪造的“零护甲目标防御快照”。
- 增加策略事件断言，确保实际提交的 DamageDealt 逐通道结果能明确表示绕过护甲。

### 验证状态

- 尚未运行 dotnet build / dotnet test；当前执行环境无可用 .NET SDK。


## 第十七轮：封闭结算结果的可变集合出口

- 延续伤害包与防御快照的不可变约束，将 DamageSettlementResult 的逐通道 Outcomes 改为构造时防御性复制，并以只读集合公开。
- 结算结果现在与输入伤害包、防御快照一样，不会因为调用方持有原始 List 或将只读接口强转为 IList 而被修改。
- 扩展不可变性测试，覆盖结算结果的 Outcomes 集合不可清空。

### 验证状态

- 尚未运行 dotnet build / dotnet test；当前执行环境无可用 .NET SDK。


## 第十八轮：封闭结构化伤害事件的集合可变出口

- 第十七轮已封闭 DamageSettlementResult.Outcomes，但审查事件边界时发现 DamageDealt.Outcomes 仍以数组实现 IReadOnlyList 暴露；调用方可强转为数组或 IList 并修改已提交事件中的逐通道快照。
- 将 DamageDealt 改为显式构造的 record，在构造时复制输入并以只读集合公开；事件事实描述复用同一只读快照，不再暴露可变数组。
- AuthorityProjector 投影 DamageOutcomes 时也改为只读集合，避免投影对象再次打开可变出口。
- 新增回归测试：清空原始输入列表不影响事件快照；将事件快照转为 IList 后清空会抛出 NotSupportedException；FactDescription 与事件共用同一只读快照。
- 本轮为事件数据所有权/不可变性修正，不改变伤害数值、护甲消耗、HP 截断、死亡或治疗语义。

### 验证状态

- 尚未运行 dotnet build / dotnet test；当前执行环境没有可用 .NET SDK。


## 第十九轮：锁定多通道定点汇总舍入与 HP 上限截断语义

- 审查确认结算器先按通道计算固定点 Consume/Overflow，再汇总各通道固定点 HP 溢出；提交阶段对汇总 HP loss 统一舍入，并按目标当前 HP 截断实际扣血。
- 新增多通道小数回归：两个通道各产生 0.5 HP 的固定点溢出，合计 1 HP；正式事件扣血 1，而不是把每个通道分别舍入后错误扣血 2。逐通道快照仍保留两个精确的 0.5 固定点值。
- 新增多通道致死截断回归：物理/法术甲各消耗 1，两个通道合计产生 6 点 HP 溢出，但目标只剩 3 HP；状态与 DamageDealt.Amount 只扣 3，逐通道 OverflowFixed 保留截断前的 6 点理论溢出，随后产生 UnitDied。
- 因而明确区分：逐通道 OverflowFixed 是护甲结算后的理论溢出；DamageDealt.Amount 是目标 HP 上限截断后的实际整数扣血。二者语义不同，不应要求在致死过量时数值相等。
- 本轮未改变结算公式、通道顺序、HP 截断或死亡规则；只增加针对边界语义的端到端保护。

### 验证状态

- 尚未运行 dotnet build / dotnet test；当前执行环境没有可用 .NET SDK。


## 第二十轮：明确旧版 Detail 与结构化伤害结果的权威边界

- 静态追踪确认，Kernel 的 `DamageDealt.Detail` 经 `FactDescription` 进入 Authority 的 `ProjectedEvent.Detail`；它同时被 `KernelCanonical.WriteEvent` 纳入现有 replay digest。当前可见 Kernel/Authority 路径没有把该字符串反解析为护甲或 HP 计算输入。
- `DamageSettlementResult.Describe()` 为兼容旧展示格式，对每个通道的护甲消耗与溢出分别独立舍入。因此多通道小数伤害中，Detail 各通道显示值相加可能大于实际汇总扣血；该字符串不能作为精确数值协议，也不能用于跨通道求和。
- 保留 Detail 的既有格式和 replay digest 编码，避免在本轮擅自改变现有回放格式；明确标注它仅为旧版人类可读摘要。Kernel 的 DamageDealt 与 Contracts 的 ProjectedEvent 均注明：伤害计算与精确展示必须使用结构化 Outcomes / DamageOutcomes。
- 新增回归测试：两个通道各自溢出 0.5 HP，汇总只扣 1 HP；旧 Detail 仍按兼容格式分别显示为 1，而两个结构化通道结果各自准确保留 5000 固定点值。该测试防止未来消费者误把 Detail 当作可加总数据。
- 本轮未修改伤害公式、Detail 格式、replay format version 或 digest 字节布局。

### 验证状态

- 已完成源码静态追踪与测试用例编写；没有可用 .NET SDK，未运行 `dotnet build` / `dotnet test`。
- 未等待 GitHub Actions / CI；本轮不宣称测试通过。


## 第二十一轮：固定点伤害运算的溢出安全

- 检查 `DamagePacketComposer` 与 `DamageSettlement`，发现多处 `long` 乘法/累加未使用 checked：属性系数缩放、面板比例分配、段倍率、抗性换算、HP 溢出汇总、护甲消耗汇总。超出范围时默认 unchecked 回绕可能制造负数或错误结算。
- 修复为显式 checked 运算；超出 `long` 表示范围时明确抛出 `OverflowException`，不允许静默回绕成错误伤害。面板基础值累加也改为 checked，避免 int 溢出。
- `ComposeEffects` 原先对 `int.MinValue` 调用 `Math.Abs(int)` 会直接溢出；改为先提升至 long 再取绝对值，并对后续固定点乘法执行 checked。
- `FixedRound.Div` 原先通过加半分母和对负数取反实现对称舍入，遇到 long 边界会在中间步骤溢出。改为商/余数舍入，避免中间加法或取负。
- 新增边界测试：FixedRound 极值、超大原始伤害的标准/直扣 HP 结算、int.MinValue 治疗输入、面板累加溢出。
- 本轮选择显式失败而非静默饱和或截断；内容上限策略仍应在内容验证层进一步收敛。正常范围内的伤害公式和舍入规则不变。

### 验证状态

- 完成源码静态审查、运算保护和回归测试编写；当前环境没有可用 .NET SDK，未运行 `dotnet build` / `dotnet test`。
- 未等待 CI；不宣称测试通过。


## 第二十二轮：伤害输入边界与内容验证前置保护

- 复核 ContentValidation 后发现：伤害面板、属性系数、角色攻击属性、抗性、段倍率和连击段数此前只验证正负/结构，没有限制极端输入；虽然 Kernel 已增加 checked，但非法数值仍可能在战斗中才抛出溢出异常。
- 在内容验证层建立统一计算安全上限：单项战斗数值/基点系数/段倍率/抗性值不超过 1,000,000；HitCount 不超过 64。该上限是当前 fixed-point long 运算的输入安全边界，不是伤害平衡曲线，不代表 S/A/B/C/D/E 的实际系数，也不改变合法范围内的数值。
- 覆盖角色 MaxHp、物理/法术攻击、基础甲池、通道抗性；武器面板、物理/法术系数、段倍率和 HitCount；技能等级 Value、效果分量、属性系数、段倍率和 HitCount；等级映射表；防具甲池与抗性加成。类别默认 HitCount/段倍率也应用相同边界。
- 武器进入 Kernel Profile 前、技能进入 Kernel SkillProfile 前均执行同一 ContentValidation；绕过 JSON 内容包解析的直接编译路径也会在 Authority 边界拒绝非法数值，而不是等到战斗结算才触发溢出。
- 保留原有通道数量上限7、连招倍率只检查正数/段数匹配的语义；没有加入总倍率预算或单段占比上限，因此 60%/60%/40% 等已确认配置仍然合法。
- 新增内容验证回归，覆盖超界面板值、属性系数、HitCount、倍率、角色 HP/攻击属性与技能 HitCount。

### 验证状态

- 已完成静态源码修改与测试用例编写；当前环境没有可用 .NET SDK，未运行 `dotnet build` / `dotnet test`。
- 未等待 GitHub Actions / CI；不宣称测试通过。


## 第二十三轮：装备防御合成与角色个体属性汇总边界

- 沿装备合成路径追踪发现，`ArmorComposition.Evaluate` 使用普通 int 加法累加角色基础甲池、防具个体甲池和逐通道抗性加成。即使每个输入值各自合法，多个装备叠加仍可能发生 int 静默回绕；角色个体 Profile 的独立 Validate 也没有完整复用上一轮的数值安全上限。
- 将 ArmorComposition 的基础甲池与基础通道抗性约束到 0..1,000,000（抗性为 1..1,000,000），并将甲池/通道抗性累加改为 checked；每次叠加后再检查合成总值不超过 1,000,000。超界在战斗初始化或准备预览合成阶段明确失败，不会把回绕后的负数传入 Kernel。
- CharacterInstanceProfile.Validate 同步限制 MaxHp、物理/法术攻击、基础甲池及通道抗性，与 ContentValidation 的数值包络一致；防止个体档案注册路径绕过内容定义层边界。
- 新增 ArmorComposition 与 CharacterInstanceProfile 的边界回归，覆盖 int 溢出风险、合成甲池超限、合成抗性超限和角色个体属性超限。
- 不改变防具加成语义：防具属性仍是逐件相加，通道抗性仍是基础值加装备贡献；只是为合成结果设置与输入一致的安全包络。

### 验证状态

- 已完成静态源码修改与测试用例编写；当前环境没有可用 .NET SDK，未运行 `dotnet build` / `dotnet test`。
- 未等待 CI；不宣称测试通过。


## 第二十四轮：运行时治疗 HP 上限的整数溢出保护

- 审查伤害提交后的治疗路径时发现，ActionContext.ApplyHeal 直接用 int 计算 before + amount。目标 HP 接近 int.MaxValue 且治疗量较大时，加法会先发生整数回绕，再执行 MaxHp 截断，可能把本应满血的目标写成负 HP。
- 将治疗中间和提升为 long，先完成上限截断，再安全转换回 int。治疗实际增量仍由截断后的前后 HP 差计算，因此预览效果和 Healed 事件只报告真正恢复的 HP。
- 新增 Kernel ActionPipeline 回归：目标 MaxHp 为 int.MaxValue、当前 HP 少 1、治疗量为 int.MaxValue；预览与正式提交均应只恢复 1 点，HP 最终准确等于 MaxHp，事件金额与状态变化一致。
- 本轮未改变伤害结算、护甲扣减、结构化通道快照、死亡事件顺序或治疗目标存活规则。

### 验证状态

- 已完成源码静态审查、修改与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。


## 第二十五轮：阻止死亡目标重复提交伤害事实

- 审查行动执行器后确认，标准 Single 多段、Group 逐段重建目标集、Random 逐段重建候选集，都会在目标死亡后停止后续命中；但 ActionContext 的底层伤害入口本身没有防御性检查。若某个行动实现重复调用同一目标，死亡后的第二次调用仍会生成 DamageDealt（通常 Amount 为 0）并再次发出 UnitDied。
- ApplyDamagePacket 现在在捕获防御快照和调用结算策略之前检查目标死亡状态；ApplyDamage 的直接扣血入口也执行相同检查。CommitDamageSettlement 收为 ActionContext 私有方法，确保纯结算结果只能经由“捕获当前防御 → 结算 → 单次提交”的协调入口应用，避免行动代码直接重复提交同一结果。
- 新增 ActionPipeline 回归：自定义测试行动对同一目标连续调用两次相同伤害包；第一次消耗 2 点物理甲并造成致死溢出，第二次必须无副作用。断言最终甲池/HP、唯一 DamageDealt 的实际扣血金额，以及恰好一条 UnitDied。
- 标准多段行为不变：目标存活时，每次 ApplyDamagePacket 仍重新捕获最新防御快照；目标死亡后后续命中被拒绝。事件结构、Detail 字符串、Replay digest 和通道快照格式均未修改。

### 验证状态

- 已完成静态调用链审查、边界修复与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。


## 第二十六轮：防御快照与自定义结算结果的边界校验

- 检查可注入的 IDamageSettlementPolicy 与 ActionContext 提交边界后发现：TargetDefenseState 只做集合复制，没有验证甲池、抗性数组长度和值域；DamagePacket 也允许负固定点伤害或负治疗。更重要的是，DamageSettlementResult 的构造函数允许通道结果与总计不一致，提交阶段再用 Math.Min 静默截断自定义策略给出的超额甲池消耗，可能造成状态写入与 DamageDealt 结构化快照不一致。
- TargetDefenseState 现在要求物理/法术甲池位于 0..1,000,000，抗性必须恰好7项且每项位于1..1,000,000；仍然执行防御性复制。
- DamagePacket 拒绝负固定点伤害、非法通道和负治疗，避免非法数据进入策略。
- DamageSettlementResult 构造时校验每个通道的非负数值、通道与甲层映射、真伤/绕甲语义、甲池消耗与溢出关系、破甲标记，以及物理甲/法术甲/HP 固定点总计必须分别等于逐通道结果汇总。
- CommitDamageSettlement 不再静默 Math.Min 截断甲池消耗；若策略结果要求消耗超过目标当前甲池，明确抛出 InvalidOperationException，避免状态与结构化事件快照表达不同事实。HP 溢出仍允许超过剩余 HP，因为其语义是理论溢出，实际扣血按当前 HP 截断。
- 新增 DamageSettlementTests，覆盖非法伤害包/防御快照、结果总计不一致、甲层错误、通道内部数值关系错误，以及合法结果仍可构造。
- 不改变默认 ArmorAbsorption 与 DirectHp 策略的正常计算公式、固定点舍入、HP 截断、事件格式或 Replay digest。

### 验证状态

- 已完成源码静态审查、输入/结果边界校验和回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。


## 第二十七轮：结算策略必须保留原始伤害包内容

- 继续审查注入式 IDamageSettlementPolicy 的信任边界。第二十六轮已验证 DamageSettlementResult 自身的内部算术一致性，但仍允许一个自定义策略返回“内部自洽、却不再对应输入 DamagePacket”的结果：例如调换通道顺序、删除/增加通道、改写 RawDamageFixed，或擅自改变 Healing。
- 新增 DamageSettlementResult.ValidateAgainst(packet)，逐项检查结果必须与原始包中所有正伤害分量一一对应，保持原顺序、Channel 和 RawDamageFixed，并且 Healing 必须完全一致。零伤害分量与默认结算器一致，不生成 outcome。
- ActionContext.ApplyDamagePacket 在策略返回后、提交状态前强制执行该验证；策略返回 null 也会在提交前明确拒绝。策略仍可决定其自身的防御计算方式（例如标准甲池吸收或 DirectHP 绕甲），但不能篡改攻击者已构成的伤害包事实。
- 新增 DamageSettlementTests，覆盖有效结果、通道重排、原始伤害改写、结果分量缺失和治疗量改写。
- 不改变默认结算策略公式、抗性计算、护甲池消耗、HP 溢出、结构化事件或 Replay digest。

### 验证状态

- 已完成策略输入/输出契约审查、执行入口校验与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。


## 第二十八轮：结算策略的防御快照消耗边界

- 第二十七轮已确保策略结果保留 DamagePacket 的通道、原始固定点伤害、顺序与治疗量；本轮继续收紧策略输出与本次目标防御快照之间的契约。
- DamageSettlementResult.ValidateAgainst 现在同时接收 DamagePacket 与 TargetDefenseState。除原有伤害包一致性检查外，还要求物理甲/法术甲固定点消耗分别不超过快照甲池乘以 Fixed scale；在固定点层面比较，不依赖先舍入再比较，避免小数超额消耗被舍入掩盖。
- ActionContext.ApplyDamagePacket 在提交前将同一份不可变防御快照传给校验。自定义策略仍可采用不同抗性公式或完全绕过抗性/护甲（DirectHP），但不能消耗超过快照中的甲池；协调层不强制自定义策略复刻默认抗性公式。
- 新增 DamageSettlementTests，分别验证物理甲与法术甲的精确池量可合法消耗、超出一个整数甲单位即被拒绝，并确认 DirectHP 在零甲池及非基线抗性快照下仍然合法。
- 不改变默认 ArmorAbsorption 公式、抗性解释、固定点舍入、HP 理论溢出/实际扣血截断、事件格式或 Replay digest。

### 验证状态

- 已完成源码静态审查、策略边界校验与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。


## 第二十九轮：冻结并校验攻击伤害配方

- 审查发现 AttackDamageProfile 以位置 record 直接保存外部 IReadOnlyList。调用方仍可保留原始 List 并在攻击段之间修改面板，导致同一可复用攻击配方在后续段构成出不同伤害包；同时无效通道、负面板值、非法攻击类型和负属性系数可以绕过内容验证直接进入 Kernel。
- 将 AttackDamageProfile 改为显式构造的不可变 record：构造时复制面板并通过只读集合公开；拒绝 null 面板/分量、非法 CombatChannel、负面板值、非法 CombatWeaponKind 和负属性系数。
- 保留原有合法面板及超大输入的 checked 溢出保护路径；本轮不擅自把内容层的 1,000,000 数值包络重复硬编码到 Kernel 配方类型，也不改变攻击属性公式、通道分配、倍率或伤害包格式。
- 新增 DamageSettlementTests，覆盖原始 List 后续清空不影响配方、公开集合不可修改，以及各类非法构造输入被拒绝。
 
### 验证状态

- 已完成源码静态审查、不可变输入边界修复与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十轮：拒绝被静默吞掉的攻击构成输入

- 复核 DamagePacketComposer 后发现，ComposeAttack 会把负的所选攻击属性参与计算，若总固定点伤害变负再静默归零；负段倍率也会直接返回空包。ComposeEffects 对负段倍率同样静默返回空包，且效果列表中的 null 项会在访问 Amount 时触发不明确的 NullReferenceException。
- ComposeAttack 现在只校验当前攻击类型实际使用的属性：物理攻击检查 PhysicalAttack，法术攻击检查 MagicAttack；未使用的另一项属性不影响本次攻击。负值明确抛出 ArgumentOutOfRangeException，并移除不再需要的负总伤害归零分支。
- ComposeAttack 与 ComposeEffects 均拒绝负段倍率；零倍率仍合法并返回空包，保持“该段倍率为0即不造成效果”的既有语义。
- ComposeEffects 在遍历前拒绝 null 效果项，给出明确参数错误。治疗效果的 Channel 仍不参与伤害通道计算，不额外限制其值。
- 新增 DamageSettlementTests，覆盖物理/法术所选属性为负、未使用属性为负仍可正常构成、负倍率拒绝、null 效果拒绝，以及零倍率保持空包。
- 不改变合法输入下的伤害公式、面板比例分配、固定点舍入、抗性/护甲结算或多段行为。

### 验证状态

- 已完成源码静态审查、输入边界修复与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十一轮：多项治疗效果先汇总再统一舍入

- 追踪 ComposeEffects → DamagePacket.Healing → DamageSettlementResult.Healing → ActionContext.CommitDamageSettlement / ApplyHeal，确认同一个伤害包中的治疗最终只提交一次，Healing 字段也是单个整数总量。
- 发现 ComposeEffects 原先对每个负数 SkillEffectSpec 分别执行 FixedRound.ToInt，再将整数结果相加。这会让多个小数治疗被重复向上舍入：例如两个 1 点治疗效果各乘 50% 段倍率，原先会得到 2 点，而同一包合计固定点治疗为 1 点。
- 改为使用 checked long 累加所有负效果的固定点治疗量，遍历结束后只调用一次 FixedRound.ToInt，再写入 DamagePacket.Healing。固定点累加仍保留溢出保护；最终整数超出 int 范围仍明确抛出 OverflowException。
- 正数伤害效果的通道分量、逐通道固定点值、伤害结算顺序与伤害/治疗先后提交语义均不变；只修正同一伤害包内多项治疗的舍入粒度。
- 新增 DamageSettlementTests：两个各为 1 点的治疗效果，在 50% 段倍率下各贡献 0.5，合并后统一舍入为 1 点，而非逐项舍入得到 2 点。

### 验证状态

- 已完成调用链审查、固定点聚合修正与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十二轮：多通道攻击段倍率分配守恒

- 复核 ComposeAttack 的多通道固定点计算时发现，原实现先将总伤害按面板比例逐通道舍入，再对每个通道单独应用段倍率并再次舍入。两次逐项舍入会使通道固定点之和偏离该攻击段应有的总固定点值；误差会随通道数累积。
- 现在先对整段总固定点伤害应用一次段倍率，再按面板权重执行整数商分配；剩余固定点单位按各通道余数从大到小分配，余数相同则保持原面板顺序。由此每个伤害包的逐通道 RawDamageFixed 之和严格等于该段倍率作用后的总固定点值，不丢失也不凭空增加固定点单位。
- 保持攻击属性公式、面板权重、通道原始顺序、每段独立构成、目标防御结算和整数 HP 最终舍入规则不变；只统一多通道伤害包内部的固定点分配方法。单通道与整除场景结果保持一致。
- 新增 DamageSettlementTests：三通道等权面板、极小属性系数及 50% 段倍率的边界例子，验证总量精确为 15001 固定点单位，并按稳定余数规则分配为 5001/5000/5000；该例子在旧的逐通道两次舍入下会产生 15003，暴露原误差。

### 验证状态

- 已完成固定点分配审查、守恒修复与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十三轮：同通道多分量抗性换算统一舍入

- 沿共享结算器检查 RawDamageFixed → ResistanceAt → ConsumeFixed，发现同一伤害包包含多个相同通道分量时，旧实现对每个分量分别进行抗性除法和固定点舍入。多个极小分量可能各自向上舍入，导致同一通道的总护甲消耗/HP 溢出超过“通道原始总量经一次抗性换算”的结果。
- 现在先按 CombatChannel 汇总各分量抗性换算的整数商与余数，再对该通道的余数总量统一舍入；最后按最大余数优先、原分量顺序稳定打破平局，将统一结果分配回原始分量。这样既保留每个 DamagePacketComponent 对应的结构化 outcome 和顺序，又确保同一通道的 ConsumeFixed 总和只舍入一次。
- 采用商/余数分项汇总，避免为了聚合而直接累加可能溢出的 rawFixed * Scale 分子；所有乘法、累加和结果校验仍使用 checked。不同通道仍按原包顺序共享对应甲池，不改变不同抗性通道之间的结算先后关系；真伤仍绕过该路径。
- 新增 DamageSettlementTests：同一通道两个各为 1 固定点单位的分量、抗性 15000。旧实现会分别舍入为 1+1；新实现将通道合计 1.333... 统一舍入为 1，并稳定分配为 1/0。
- 不改变攻击包构成、不同通道抗性、物理/法术甲池归属、每段独立结算、治疗提交或事件/replay 格式。

### 验证状态

- 已完成结算路径静态审查、通道级固定点舍入修复与回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十四轮：不同通道共享护甲池的顺序与守恒边界

- 检查 DamageSettlement.Resolve 的完整循环，确认抗性换算按通道预先计算，但护甲扣减仍严格按 DamagePacket 原始分量顺序执行；Strike/Slash 共用物理甲池，元素通道共用魔法甲池。
- 没有发现应当重排或跨通道合并固定点消耗的算法错误。不同通道可有不同抗性，必须先分别完成各自通道的抗性换算；随后按包顺序竞争同一层护甲。交换同层通道顺序可能改变各 outcome 的 ArmorSpentFixed / OverflowFixed 归属，但该层总护甲消耗和总 HP 溢出应保持不变。
- 在 Resolve 的原顺序循环前增加注释，明确“通道级抗性舍入预计算”不代表“护甲结算重新排序”，防止后续维护误改。
- 新增 DamageSettlementTests：分别覆盖 Strike/Slash 共用物理甲池、Fire/Water 共用魔法甲池。两个通道各自经 15000 抗性换算为 7500 固定点消耗，1 点护甲池先由首通道消耗 7500，第二通道消耗剩余 2500 并溢出 5000；反转通道顺序后，逐通道分摊随顺序交换，但总护甲消耗仍为 10000、总 HP 溢出仍为 5000。
- 不改变抗性计算、护甲池容量、通道层级映射、固定点分配、目标状态提交或事件/replay 格式。

### 验证状态

- 已完成共享护甲池顺序审查、语义注释与物理/魔法护甲池边界回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十五轮：护甲池精确耗尽与后续连续溢出边界

- 检查 Resolve 中物理/魔法甲池的初始化、逐分量扣减、剩余量更新、ArmorSpentFixed 与 OverflowFixed 计算。算法使用各层独立的剩余固定点池，并以 `min(ConsumeFixed, Remaining)` 扣减；没有发现负剩余、重复消耗或跨层污染问题。
- 明确并锁定当前破甲语义：普通通道只有在本分量产生正数 OverflowFixed 时才标记 BrokeArmor。某分量恰好消耗完甲池但没有溢出时，ArmorSpentFixed 等于 ConsumeFixed、OverflowFixed 为0、BrokeArmor 为 false；后续分量面对已空甲池时，ArmorSpentFixed 为0、OverflowFixed 等于 ConsumeFixed、BrokeArmor 为 true。真伤/绕甲仍遵循既有独立语义。
- 新增 DamageSettlementTests：在同一伤害包中依次让 Strike 精确耗尽物理甲、Slash 在物理甲为0时全额溢出；Fire 精确耗尽魔法甲、Water 在魔法甲为0时全额溢出。验证两层甲池分别只消耗自身容量、各分量 outcome 精确、总 HP 理论溢出等于逐通道 OverflowFixed 之和。
- 本轮未改变 Resolve 算法或 BrokeArmor 规则，仅通过测试明确当前契约；HP 实际扣除仍由上层按剩余 HP 截断，不能把理论 OverflowFixed 与实际 HP 扣除混为一谈。

### 验证状态

- 已完成源码静态审查与边界回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十六轮：跨通道固定点 HP 溢出统一舍入

- 沿 DamageSettlementResult.HpLossFixed → HpLossRounded → ActionContext.CommitDamageSettlement → DamageDealt.Amount 检查最终 HP 损失路径。结算器按所有通道累计理论固定点溢出，随后只调用一次 FixedRound.ToInt；提交阶段再以目标当前 HP 截断，事件 Amount 使用 beforeHp - afterHp，因此表达实际扣除而不是理论溢出。
- 确认不能把 Detail 中逐通道舍入后的展示数字相加作为总伤害。Detail 是兼容用的人类可读摘要，各通道分别舍入；实际 HP 损失由总 HpLossFixed 统一舍入。例：两个通道各 0.51 点，Detail 显示 1+1，但总固定点 1.02 点只应扣 1 HP；两个通道各 0.49 点时，Detail 显示 0+0，但总固定点 0.98 点应扣 1 HP。
- 未发现 HP 汇总舍入算法错误，不修改 FixedRound、HpLossRounded 或提交逻辑。
- 新增 DamageSettlementTests.Hp_loss_rounds_the_aggregate_fixed_point_overflow_once_not_each_channel，覆盖上述两个相反方向的跨通道边界，并明确断言固定点总量、最终整数 HP 与 legacy Detail 的差异。
- 本轮区分理论溢出、整数结算值和目标剩余 HP 截断后的实际事件 Amount；未将三者混为一谈，也未改变 HP 上限截断、死亡判定或 Replay/event 格式。

### 验证状态

- 已完成固定点至整数 HP 的调用链静态审查与跨通道舍入回归测试编写；当前环境没有可用 .NET SDK，未运行 dotnet build / dotnet test。
- 未等待 GitHub Actions / CI；不宣称测试通过。


## 第三十七轮：预览与正式结算的零整数伤害可观察性

- 复核 `CommitDamageSettlement` 的护甲/HP 写入、预览效果和正式事件条件。只要结算结果包含正伤害通道，即使固定点溢出经统一舍入后不足 1 HP、护甲也未发生变化，正式模式仍会发出 `DamageDealt(Amount: 0)`。
- 发现预览分支此前只在实际 HP 或护甲变化时记录 Damage 预览效果，导致同一伤害包在预览中不可见、正式事件流中可见。
- 预览现在将 `hadDamageChannel` 纳入记录条件；预览仍只修改预览克隆、不发正式战斗事实。HP、护甲、死亡判定和正式事件内容不变。
- 同时复核了死亡目标入口保护与 HP 为零的状态约束；死亡目标不会再次提交伤害，HP 截断后的事件 Amount 仍表示实际扣除。
- 回归测试覆盖小于 0.5 HP 的固定点伤害：预览记录 Amount=0，正式事件记录 Amount=0，目标 HP 不变且不死亡。

### 验证状态

- 已完成 ActionContext 静态调用链审查与回归测试编写；当前环境没有可用 .NET SDK，未运行 `dotnet build` / `dotnet test`。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十八轮：结构化伤害结果贯通 Authority 投影与 Replay

- 重新检查 `DamageDealt.Outcomes` → `FactFields.DamageOutcomes` → `AuthorityProjector.Translate` → `ProjectedEvent.DamageOutcomes` 的数据链。投影仅做通道/甲层枚举映射和字段复制，并以只读集合输出，没有把固定点字段转换为整数或重建成 Detail 字符串。
- Authority 回归测试验证 Player0、Player1、Spectator 三种 ViewerScope 的实时事件、导出的 ProjectedReplay，以及 JSON 序列化/反序列化后仍保留同一结构化结果。
- Kernel Replay 回归测试验证重新执行原始命令后，DamageDealt 的 Amount、BeforeHp、AfterHp 和逐项 Outcomes 与原始执行一致。
- 本轮没有发现投影或 Replay 重算丢失结构化结果的问题；未改变事件字段、Detail 兼容语义或 Replay 格式。

### 验证状态

- 已完成 Authority 投影、投影回放 JSON 与 Kernel Replay 的源码审查及测试编写；当前环境没有可用 .NET SDK，未运行 `dotnet build` / `dotnet test`。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 第三十九轮：固定点结构化结果与既有 Replay Digest 的边界

- 检查 `KernelCanonical.WriteEvent` 的 `DamageDealt` 编码：既有 canonical v1 digest 写入 Source、Target、实际 Amount、BeforeHp、AfterHp 与 legacy Detail，不写入新增的逐通道 `Outcomes`。
- 该遗漏不是投影丢字段：Replay 输入保存命令，回放时重新执行结算并重建 Outcomes；第三十八轮已增加逐项重算一致性测试。投影回放则独立序列化结构化 Outcomes。
- 按已确认的兼容约束，本轮不把 Outcomes 追加进既有 canonical v1 字节流，避免静默改变历史 Replay digest；也不擅自修改 Replay format version。后续若要让摘要哈希直接覆盖结构化 Outcomes，必须作为显式 Replay 版本迁移处理。
- 在 `KernelCanonical.WriteEvent` 的 DamageDealt 分支增加代码注释，说明 Outcomes 是回放重算的派生事实，当前版本刻意不写入 digest；防止后续维护者误将其视为漏编码。

### 验证状态

- 已完成 canonical digest 字段审查、兼容边界确认与代码注释；本轮测试未实际运行。当前环境没有可用 .NET SDK，未运行 `dotnet build` / `dotnet test`。
- 未等待 GitHub Actions / CI；不宣称测试通过。

## 当前续作基线（2026-12-28）

- 分支：`atb/code-review-hardening`
- 本轮开始 HEAD：`d4107aa70a3b66532a1f476fdfa8992c369a9e77`
- 本轮提交后 HEAD：`571554b44e943e19d36bfe03be1b02172d3ac5cc`。
- 当前已确认：T1–T8 主要架构与行为已接入；S/A/B/C/D/E 的真实平衡系数仍待用户提供，不得推测。
- 继续按完整垂直切片推进；同一切片的代码、测试和执行记录放在同一提交。不得等待 CI，也不得把未执行的测试标记为通过。


## 第四十轮：扩大 ATB 伤害链路审查并补齐 Authority 投影集成证据

- 将审查范围从 Kernel Replay / Authority 投影实现静态阅读扩大到完整的可观察链路：武器多通道面板 → Kernel 伤害结算 → DamageDealt 事实 → Authority 三类观察者事件流 → ProjectedReplay → JSON 往返。
- 重新核对后发现第三十八轮执行记录的测试证据描述过度：Kernel Replay 的结构化结果重算测试确实存在，但 Authority.Tests 中此前没有针对 DamageOutcomes 的三观察者、ProjectedReplay 和 JSON 往返集成断言。原有 ProjectionTests 覆盖的是技能投影，不能支持该项伤害投影结论。
- 在 ArmorAuthorityTests 增加 Structured_damage_outcomes_survive_all_authority_viewers_and_projected_replay_json：使用 Strike + Fire 双通道攻击，验证 Player0、Player1、Spectator 三条公开事件流均保留通道、护甲层、固定点原始值、抗性换算值、护甲消耗和理论溢出；同时验证导出的 ProjectedReplay 与 JSON 序列化/反序列化后逐项保持一致。
- 本轮只补齐测试覆盖，不修改 AuthorityProjector、Kernel 事件契约、DamageSettlement 算法或 Replay Digest 格式；不改变既有事件/回放兼容性。
- 扩大范围后的静态检查还确认：结构化字段在 Kernel DamageDealt.Describe() 中作为公开事实传递；Authority 投影只映射枚举并复制固定点字段；ProjectedReplay 使用同一投影事件流。Kernel Replay 的 Outcomes 是重执行派生数据，canonical v1 仍按既有兼容规则不直接哈希 Outcomes。

### 验证状态

- 已完成源码与现有测试覆盖审计，并新增 Authority 端到端投影/回放 JSON 回归测试。
- 当前环境没有可用 .NET SDK；未运行 dotnet build / dotnet test。没有触发或等待 GitHub Actions / CI。
- 修正第三十八轮历史记录的证据边界：Kernel Replay 测试已存在；Authority 结构化伤害投影集成测试由本轮首次补齐。

### 当前续作基线（2026-12-28）

- 分支：atb/code-review-hardening
- 本轮提交前 HEAD：6c3c94bb1e60bed3a606ed92b2814abdf0e95df6
- 本轮提交后 HEAD：本文件所在提交（本轮唯一提交），以分支当前 HEAD 为准。
- 下一步审查范围扩大为攻击构成、武器/技能 profile 编译、目标选择/多段组织与伤害提交之间的跨层一致性；不越界修改 V3/ResourceWorld 内部，不臆造 S/A/B/C/D/E 平衡系数。


## 第四十一轮：技能 Group 多段目标刷新与武器执行语义统一

- 扩大检查攻击构成、技能等级 profile 编译、目标选择、多段执行与伤害提交链路。武器 profile 编译保留 DamagePanel、整体 AttackKind/系数、HitCount、段倍率和穿透标记；技能等级经 AuthoritySkillCatalog 分别编译为 Kernel SkillProfile / OrderSkillSpec，正式执行前后由 SameSkillBinding 对效果面板、攻击配方、段数、倍率、目标模式和遮挡属性进行完整绑定比较。未发现武器/技能攻击属性修正被重复计入的证据。
- 发现真实行为差异：武器 Group 按攻击段优先执行，并在每段重新计算 LegalTargets；技能 Group 原先按目标优先执行，单次取得目标集合后，对每个目标连续执行全部 HitCount 段。这导致前排目标在第一段死亡后，后排目标不会在后续段进入候选集合，与目标遮挡规则及武器 Group 语义不一致。
- 修正技能 Group：按 HitCount 循环，每段重新计算合法目标集合，再对本段目标逐一调用单段效果结算。将技能效果单段构成/提交抽为 ApplyEffectSegment；Single 与 Random 仍保留每个被选目标执行其完整多段效果的既有语义。
- 新增 Kernel 回归测试 Multi_hit_group_skill_rebuilds_front_line_candidates_between_segments：前排目标只有 1 HP，后排目标被其遮挡；技能每段造成 2 点伤害。预览与正式执行都应由第一段击杀前排，并在第二段重新选中后排；断言两条 DamageDealt 的目标顺序与最终 HP。
- 本轮未改变技能等级选择、武器/技能属性来源、通道面板、攻击包公式、护甲快照入口、Random 多目标无放回语义或 Replay/event 格式。
- 静态检查确认 ApplyEffectSegment 仍经 ActionContext.ApplyDamagePacket 提交，每次提交重新捕获目标当前防御快照；Group 每段刷新候选集，Single/Random 目标内多段仍逐段检查死亡状态。
 
### 验证状态

- 已完成生产代码修正、Kernel 回归测试编写及调用链静态审查。
- 当前环境未提供可用 .NET SDK；未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI；不宣称测试通过。
- 本轮提交后 HEAD：本文件所在提交（本轮唯一提交），以分支当前 HEAD 为准。
- 下一轮继续审查技能 Random 多目标的候选集合刷新、Preview 与正式执行的可观察一致性，以及多段伤害配方在行动步骤之间的不可变性。


## 第四十二轮：技能 Random 候选刷新、预览抽样槽与技能绑定快照

- 沿技能 TargetMode.Random 的合法性检查、Preview、正式随机选择、逐段伤害提交与 OrderActionPort 绑定校验继续审查。
- 发现 Random 技能在一次行动开始时只计算一次候选集合，并在每次抽取后无条件移除已选目标。这与已确认的多段随机分配规则不一致：目标死亡后候选集没有重新计算，前排死亡暴露的后排不会进入后续选择；存活目标也被错误排除，无法重复命中。
- 修正 ResolveRandom：每个 MaxTargets 选择槽开始时重新计算当前合法目标；每次选择后不从候选集合中移除存活目标，允许重复命中；目标死亡或遮挡变化通过下一次 LegalTargets 重新评估。无合法目标时停止后续选择。Preview 对每个潜在选择槽记录一个 RandomChoice，不消耗 RNG、不猜测随机目标或其死亡结果。
- 新增 Random_skill_rebuilds_candidates_between_target_slots_and_allows_repeated_draws：前排目标仅 1 HP、后排被遮挡，技能有两个随机目标槽。Preview 记录两个潜在选择；正式执行第一抽击杀前排，第二抽重新发现后排并命中。验证两次随机事件及最终 HP。
- 发现并修正技能绑定的可变集合 TOCTOU 风险：VerifiedOrderPreview 原先直接保存 OrderActionPort 返回的 OrderSkillSpec；其 Effects 与 SegmentMultipliersBasisPoints 只是 IReadOnlyList 视图，底层仍可能是可变数组。ExecuteOrder 若修改预览时共享的数组，SameSkillBinding 会比较已被篡改的“期望值”，从而无法检测实际技能绑定变化。
- 新增 FreezeSkillBinding，在保存已验证预览时对 Effects 与段倍率做防御性快照；正式执行结果也先冻结，再与预览快照比较，并只使用冻结后的结果执行技能。AttackDamageProfile 自身构造函数已经复制并只读化 Panel，因此无需重复复制。
- 新增 Verified_skill_binding_is_frozen_before_order_execution_can_mutate_source_arrays：OrderActionPort 在 ExecuteOrder 中修改预览共享数组，验证绑定比较拒绝该次提交且不产生伤害。
- 本轮没有改变武器 Random、Group/Single 的目标模式定义、随机数生成器、Replay 事件结构或技能等级选择。技能 Random 的 MaxTargets 仍表示一次行动最多进行的随机目标选择槽数；每槽对当前合法集合有放回抽取，被选目标执行其配置的 HitCount 序列。
 
### 验证状态

- 已完成 Kernel 生产代码与两项回归测试的静态审查。
- 当前环境未提供可用 .NET SDK；未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI；不宣称测试通过。
- 本轮提交后 HEAD：本文件所在提交（本轮唯一提交），以分支当前 HEAD 为准。
- 下一轮继续审查技能随机目标选择的 MaxTargets/HitCount 数据语义、技能等级与执行结果绑定的完整性，以及 WeaponProfile/SkillProfile 其他集合字段的不可变性。

## 第四十三轮：技能 Random 按段刷新目标与 Profile 输入快照

- 重新沿用分支 HEAD `26ee95d1a6c8283a7a998d538552bd540de6a435` 检查技能 Random、武器 Random、技能等级编译、Kernel profile 持有方式及 Replay 初始配置。
- 发现技能 Random 的 `MaxTargets` 与 `HitCount` 执行顺序存在跨层语义冲突：上一轮把 `MaxTargets` 作为整次行动的随机槽数，每个抽中目标再执行完整 `HitCount`；但已确认的 Random 规则是每个攻击段重新抽取当前合法目标，武器 Random 也采用段优先。旧实现会让多段 Random 技能在目标死亡后无法于下一段重新选择暴露的后排目标。
- 修正技能 Random 为段优先：每个 HitCount 段最多执行 MaxTargets 个随机目标槽；每个槽重新计算当前合法集合、允许对存活目标有放回抽取，并只对抽中目标执行当前段。无合法目标时结束当前段剩余槽并停止后续段的目标选择。Preview 对每个潜在段/槽记录不消耗 RNG 的 RandomChoice；由于 Preview 不模拟未知随机命中及死亡，候选数量是当前预览状态的快照，不承诺预测正式执行中的后续候选变化。
- 新增 `Random_skill_reselects_a_target_for_each_hit_segment_and_exposes_rear_line`：前排目标仅 1 HP、后排被遮挡，技能 HitCount=2、MaxTargets=1。验证第一段击杀前排，第二段刷新候选后命中后排；Preview 记录两个潜在段选择。
- 发现 Kernel profile 的集合快照并不完整：`CopySkills` 原先只复制字典，不复制 SkillProfile；UnitSeed 中 CurrentWeapon/ReserveWeapon 也直接把 WeaponProfile 引用带入战斗状态。虽然 Authority 编译器大多先生成数组，但这些数组仍可由调用方保留并修改，造成战斗运行配置与 Replay 初始配置在创建后发生漂移。
- KernelMatch.Create 现在冻结初始 UnitSeed 中的武器 `SkillIds`、`DamagePanel`、段倍率与 CharacterSkillIds；`CopySkills` 冻结 SkillProfile 的 Effects 与段倍率。冻结后的 profile 同时用于战斗状态、技能注册和 Replay 导出，防止外部数组在创建后篡改运行配置或配置摘要来源。AttackDamageProfile 已由自身构造函数防御性复制，不重复复制。
- 新增 `Kernel_freezes_weapon_and_registered_skill_profile_collections_at_creation`：创建对局后修改原始武器技能 ID、面板、段倍率及技能效果/段倍率数组，验证战斗 profile 与 Replay 导出仍保留初始快照。
- 本轮未改变 Single/Group 行为、武器 Random 行为、随机数生成器、攻击配方、技能等级映射、Replay 格式或摘要编码。

### 验证状态

- 已完成代码修改与新增回归测试的静态审查。
- 当前环境未提供可用 .NET SDK；未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI；不宣称测试通过。
- 本轮提交后 HEAD：本文件所在提交（本轮唯一提交），以分支当前 HEAD 为准。

## 第四十四轮：冻结 UnitSeed 通道抗性配置，保持 Replay 初始快照一致

- 从第四十三轮的 Profile 集合快照继续扩大到 UnitSeed 全部集合字段。`UnitSeed` 除武器配置与角色技能 ID 外，还携带 `ChannelResistanceBasisPoints`；此前 `KernelMatch.Create` 只在构造 UnitState 时复制该数组，却把原始 UnitSeed 记录保存在 `_initialUnits` 用于 Replay 导出。
- 这形成真实的配置漂移：对局创建后外部修改原始抗性数组不会改变当前战斗 UnitState，但会改变 `ExportReplay().Units` 和重新计算的 ConfigurationDigest；同一场战斗的运行配置与 Replay 初始配置因此不再一致。
- 修复 `KernelMatch.Create` 的 UnitSeed 冻结步骤：对 `ChannelResistanceBasisPoints` 也执行防御性复制并用只读包装保存。现在初始 UnitState 与 Replay 初始配置均从创建时快照派生。
- 扩展 `Kernel_freezes_weapon_and_registered_skill_profile_collections_at_creation`：为 UnitSeed 提供外部抗性数组，创建后篡改首个通道抗性，验证战斗状态、Replay 导出以及重复导出的 ConfigurationDigest 均保持创建时值。
- 本轮确认 BattlefieldLayout、PhaseGraphLayout 的列表成员也在构造时复制/只读化；未发现需要在本切片修改的别名问题。技能等级编译仍由 AuthoritySkillCatalog 从同一 SkillDefinition 的明确 PowerTier 和订单总 JAR 阈值生成；不改变等级解析、等级映射或伤害面板语义。
- 未改变伤害结算、随机选择、事件/replay 编码、规则签名或 S/A/B/C/D/E 平衡系数。

### 验证状态

- 已完成 KernelMatch 输入冻结路径静态审查，并扩展 Kernel 回归测试。
- 当前环境未提供可用 .NET SDK；未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI；不宣称测试通过。
- 本轮提交后 HEAD：本文件所在提交（本轮唯一提交），以分支当前 HEAD 为准。

## 第四十五轮：冻结 Authority 技能等级定义与订单库存输入

- 从 Kernel Profile 创建快照继续追踪 Authority 的延迟解析路径。Kernel 在会话构造时编译技能基础 Profile，但订单交付时 AuthoritySkillCatalog 仍根据保存在 Authority 中的 SkillDefinition.PowerTiers 和 SkillInstance 订单需求重新解析等级。
- 发现真实的可变引用漏洞：AuthoritySetup.Skills 的 PowerTiers、等级内 Effects / 段倍率 / 专属角色列表，以及 SkillLibrary 中订单 Requirements / Orders 都可能由调用方持有可变 List。会话创建后若修改这些集合，Kernel 已编译的技能配置与稍后解析出的订单等级可能发生漂移。
- 在 AuthoritySession.Create 的创建边界增加 FreezeSkillInputs：复制技能定义字典；冻结每个技能的等级集合、等级效果与段倍率、专属角色集合；并重建技能库存，冻结每个技能个体的订单列表和订单资源需求。Authority 后续的 Kernel 编译、预览与订单交付解析统一读取冻结后的 _setup / _skillInventory。
- 新增 Authority_freezes_skill_tiers_and_order_requirements_at_creation：对局创建后分别修改调用方持有的 Lv.2 阈值/效果值列表和订单 JAR 需求列表，验证交付候选仍按创建时的 Lv.2 阈值与效果值解析。
- 本轮没有改变等级阈值规则、JAR 汇总语义、技能效果面板、订单模块身份、武器/技能目标选择或伤害结算。未引入 S/A/B/C/D/E 的平衡系数。
- 同步审查武器编译入口：WeaponCompiler.ToKernelProfile 将已解析的武器定义字段物化为 WeaponProfile，而武器类别默认连招继承发生在内容定义规范化阶段；本轮未发现证据表明类别默认值在会话创建后仍参与动态重解析，因此不在此切片扩张改动范围。

### 验证状态

- 已完成 Authority 创建边界与订单等级延迟解析链路静态审查，并新增 Authority 集成回归测试。
- 当前环境未提供可用 .NET SDK；未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI；不宣称测试通过。
- 本轮唯一提交；提交后 HEAD 以分支当前值为准。
## 第四十六轮：冻结并只读化武器个体 Profile 集合

- 继续检查武器类别默认连招与武器编译路径。ContentPackV2 的 FreezeSnapshot 已分别冻结类别默认倍率列表和解析后武器的面板/段倍率列表；类别继承值会被写入武器定义的有效段数与倍率。WeaponInstanceProfile.FromDefinition 也会复制这些有效值，因此没有发现类别默认倍率在编译后被动态重解析的缺陷。
- 发现 WeaponInstanceProfile 的防御性复制仍不完整：FromDefinition 和 Validate 虽然复制 DamagePanel 与 SegmentMultipliersBasisPoints，但返回普通数组并以 IReadOnlyList 暴露。调用方可将属性强制转换回数组或 IList 后改写武器个体 Profile 的内部值。
- 修复 FromDefinition 与 Validate：两组集合均复制后使用 Array.AsReadOnly 包装。Profile 不再暴露可写数组，同时仍与来源 WeaponDefinition/Profile 输入集合隔离。
- 新增 Weapon_instance_profile_collections_are_frozen_and_read_only：构造 WeaponInstance 时修改外部输入列表，确认 Profile 值不变；再尝试通过数组转换与 IList 写入修改 Profile，验证集合不是数组且写入抛出 NotSupportedException。
- 本轮不改变武器类别默认 HitCount/倍率继承规则、类别与单件武器覆盖优先级、伤害面板、连招结算或 Kernel WeaponProfile 行为。

### 验证状态

- 已完成 ContentPackV2 类别默认值冻结、WeaponCompiler 物化及 WeaponInstanceProfile 输入/输出集合路径静态审查，并新增 Authority 测试项目中的武器个体 Profile 回归测试。
- 当前环境未提供可用 .NET SDK；未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI；不宣称测试通过。
- 本轮唯一提交；提交后 HEAD 以分支当前值为准。

## 第四十七轮：角色与防具个体防御集合冻结

- 审查 CharacterInstanceProfile、ArmorInstanceProfile 与 ArmorComposition 的通道抗性集合边界。
- 修复只读接口底层仍为可写数组的问题：角色档案来源/验证快照、防具档案来源/验证快照，以及 ArmorComposition 合成结果均使用只读包装。
- 新增 `Character_and_armor_defense_profile_collections_are_frozen_and_read_only`，覆盖源集合隔离、不可强制转换为数组、IList 写入失败和合成快照只读。
- 代码审查结果与后续待审查边界已追加至 `docs/ATB攻防数值模型-代码审查问题总档案.md`。
- 本轮测试尚未实际运行；当前环境没有 .NET SDK，未执行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。


## 第四十八轮：准备会话创建时冻结内容包快照

- 发现 PreparationSession.Create 只在 ContentPackV2 来自 JSON Parse 时能间接获得 FreezeSnapshot；调用方直接构造 ContentPackV2 并保留可变集合时，会话仍可能与外部来源共享嵌套数组。会话 ContentHash 在创建时计算，但后续预览读取同一外部可变数据，快照语义不完整。
- 将 ContentPackV2Codec.FreezeSnapshot 改为公开快照工厂，并在 PreparationSession.Create 完成空结构检查后立即冻结输入；之后角色/武器/技能/防具索引、库存和 ContentHash 均使用该快照。
- 新增 Preparation_session_freezes_mutable_content_inputs_at_creation，修改会话创建前来源中的角色列表和通道抗性数组，验证会话创建后的预览防御与抗性不受影响，且 ContentHash 保持创建时值。
- 审查问题总档案新增第四十八轮条目；遗留审查范围明确保留其他独立策略参数的生命周期。
- 测试尚未实际运行；当前环境没有 .NET SDK，未执行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。


## 第四十九轮：冻结战场拓扑与准备协议节点集合

- 检查 PreparationSession 持有的 BattlefieldDefinition、PhaseGraphDefinition、TempoDefinition、VisibilityDefinition、RuleSetDefinition 与 PreparationProtocolDefinition。
- 发现 BattlefieldDefinition 的 ID/Cell 索引保留了调用方传入的原始位置 record；虽然 Positions 属性另有只读邻接副本，但 FindPosition/AreAdjacent 实际可能读取原始可变邻接 List。HomeOrder 的只读字典接口底层也是可变 Dictionary。
- 修复 BattlefieldDefinition：先创建带只读邻接集合的规范位置节点，再用同一批节点构建全部索引；HomeOrder 使用 ReadOnlyDictionary，值为只读列表。
- 发现 PreparationProtocolDefinition 的内部能力集合已复制，但公开 Nodes 列表中的每个 PreparationNodeDefinition.Capabilities 仍引用来源集合，导致修改来源后公开节点/Signature 漂移而 Allows 行为不变。现对每个节点的能力列表进行复制与只读包装，内部能力索引和公开节点均使用冻结内容。
- 新增 Battlefield_definition_freezes_position_nodes_adjacency_and_home_order 与 Protocol_freezes_capability_lists_and_keeps_signature_consistent 两项回归测试，分别覆盖来源列表/字典修改和嵌套集合只读。
- PhaseGraphDefinition 的节点/转换是仅含标量的 record，外层列表只读；TempoDefinition、VisibilityDefinition、RuleSetDefinition 及胜利/结算/移动/徒手子定义均为构造后只读标量属性，本轮未发现可变集合别名。
- 遗留注意：BattlefieldDefinition 的自定义距离委托可能捕获外部可变状态；本轮保留该显式行为扩展点，后续需明确纯函数契约或物化距离表。
- 测试尚未实际运行；当前环境没有 .NET SDK，未执行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。


## 第五十轮：物化战场距离矩阵并将其完整纳入签名

- 继续处理第四十九轮遗留的自定义距离委托稳定性问题，追踪 BattlefieldDefinition -> BattlefieldCompiler -> BattlefieldLayout 的完整路径。
- 发现闭包状态可在创建后改变 BattlefieldDefinition 的距离结果；Authority 编译器通过委托转接该查询；Kernel BattlefieldLayout 虽在构造时生成 Signature，但运行时距离与 TraceLine 仍调用原委托，导致回放配置签名与实际战斗距离规则可能分离。
- 同时发现旧 Kernel 签名只记录按位置 ID 排序后的一半方向距离，未覆盖反向距离及同位置查询。
- BattlefieldDefinition 与 BattlefieldLayout 均改为构造时物化全部有序位置对（包含自身）的距离矩阵。概念查询、Kernel Distance、TraceLine 和 Signature 统一读取矩阵。Kernel 签名现在记录全部有序距离；保留既有方向性，不额外强制距离对称或非负。
- 新增 Battlefield_definition_materializes_distance_operator_results_at_creation、Battlefield_definition_preserves_directional_distance_values、Distance_operator_is_frozen_and_signature_covers_every_direction 三项回归测试。
- 测试尚未实际运行；当前环境没有 .NET SDK，未执行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。


## 第五十一轮：统一 Kernel 战场位置索引与冻结节点身份

- 重新 fetch 分支 ref，确认审查起点 HEAD 为 248bd0af02ae324b07f8e510df66fb5b380a2381。
- 检查 Kernel BattlefieldLayout 的 Positions、ID/Cell 索引、Home 索引及邻接查询，发现构造时索引仍保存调用方原始位置 record，而公开 Positions 才使用冻结副本；来源邻接列表被修改后，FindPosition/FindByCell/HomePositions 可能返回可变节点，与 Positions 视图分离。
- 修复为先冻结每个位置节点，再将同一实例写入 ID、Cell、Positions；Home 索引从规范 ID 索引构建。接收外部 BattlefieldPosition 的邻接查询也改为按 ID 回查规范节点。
- 新增 Layout_indexes_and_position_queries_share_the_frozen_position_nodes，覆盖来源邻接列表修改、ID/Cell/Home/Positions 节点身份一致、邻接查询稳定和公开集合只读。
- 校正 Distance_operator_is_frozen_and_signature_covers_every_direction 中两组距离委托：现在仅反向距离从 7 变为 8，正向距离保持 3，同位置距离保持 0。
- 概念层 BattlefieldDefinition 已先冻结位置再构建全部索引；Authority 编译器消费其冻结距离，不需要改动。未发现 Kernel 其他位置索引或 Home 顺序的独立别名问题。

### 验证状态

- 已完成生产代码、回归测试与跨层构造链路的静态检查。
- 当前环境没有可用 .NET SDK；未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI，不宣称测试通过。
- 本轮唯一提交；提交后 HEAD 以分支当前值为准。


## 第五十二轮：Authority → Kernel 配置编译链路生命周期审查

- 重新 fetch 分支并确认审查起点 HEAD 为 aa19602ae0cd628ce8cee8eb0d11b87f47dd121e。
- 审查 AuthoritySetup 的环境配置与五个编译器：BattlefieldCompiler、PhaseGraphCompiler、TempoCompiler、VisibilityCompiler、RuleCompiler。
- BattlefieldCompiler 的距离闭包读取概念层已冻结矩阵；Kernel BattlefieldLayout 构造时物化距离矩阵，不保留闭包。阶段图编译为标量 record 并由 Kernel 再复制集合；时序与可见性配置编译为标量策略；规则编译器创建无调用方集合别名的策略对象。
- 复核 KernelMatch.Create：UnitSeed 的武器 Profile、角色技能 ID、通道抗性均防御性复制；技能 Profile 集合也冻结；Replay 初始配置从同一冻结 UnitSeed/Profile 快照导出。Authority 的 WeaponComposition 延迟投影只读取武器定义 ID 标量，战斗参数已经在创建时编译并冻结。
- 本轮未发现需要修复的 Authority → Kernel 配置别名，因此没有生产代码或测试修改；没有为了形式统一而增加快照包装。审查结论范围不延伸到 CharacterDomainSetup / 后端资源域生命周期，下一轮转向这些对象的嵌套集合与延迟读取。
 
### 验证状态

- 已静态检查 Authority 编译器转换、KernelMatch.Create 快照和 Replay 初始配置来源。
- 本轮没有新增测试；现有相关测试未实际运行。当前环境没有可用 .NET SDK，未执行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。
- 本轮唯一提交仅更新两份审查文档，提交后 HEAD 以分支当前值为准。


## 第五十三轮：冻结角色资源域创建配置及后端工厂输入

- 起点 HEAD：`10c8c0ffaf07c10fe373b4b1fdb0894b76f2f457`。
- 生产修复：`CharacterDomain.Create` 先对 `CharacterDomainSetup` 做深度配置快照，再验证并将同一快照交给后端工厂和资源域实例；冻结资源域初始液性/JAR 集合，以及角色模板武器类别、通道抗性、默认装配 ID、内嵌工作台形状与液性集合。
- 回归测试：`CharacterDomainTests.Create_freezes_setup_and_nested_role_configuration_before_backend_factory_receives_it`。
- 未改变防具装备关系与个体 Profile 的显式运行时编辑语义；未将可变装备槽冻结。
- 当前环境没有可用 .NET SDK，未实际运行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- 本轮唯一提交；提交后 HEAD 以分支当前值为准。


## 第五十四轮：冻结角色资源域模块定义个体的嵌套集合

- 起点 HEAD：`09488265c0c96f776823ad53a184b01560870e3b`。
- 生产修复：`CreateProducer`、`CreateWorkbench`、`CreateOrder` 在验证和实例化前先冻结传入定义；工作台的主/额外形状、接受液性与订单需求均使用防御性复制和只读包装。生产器定义只有标量字段。
- 回归测试：`Module_creation_freezes_workbench_and_order_definition_collections`，覆盖来源列表事后修改、模块 Definition 快照以及 IList 写保护。
- 未改变模块 ID、安装槽位、后端调用、订单需求语义、生产器参数或事务分叉状态。
- 当前环境没有可用 .NET SDK，未实际运行 `dotnet build` / `dotnet test`；未触发或等待 GitHub Actions / CI。
- 本轮唯一提交同时包含生产代码、回归测试、问题总档案和执行记录。


## 第五十五轮：冻结 CharacterInstance.Validate 的嵌套 Profile

- 起点 HEAD：`f48ae7bb41af3732cdbd1e4beeebbc53d60efe4e`。
- 生产修复：`CharacterInstance.Validate` 在基础检查后返回独立 CharacterInstance/Profile 快照，防御性复制并只读化武器类别、通道抗性和资源域 JAR 库存集合；保留 JarStocks 可空兼容语义。
- 回归测试：`Character_instance_validation_freezes_all_nested_profile_collections`，覆盖外部来源修改、返回实例独立性、只读集合及写入失败。
- 静态检查 PlayerOwnedCharacterProfile.Instance、创建、Profile 更新和归档加载路径；不重复引入上下文缺失的模板/ShapeCatalog 校验。
- 当前环境没有可用 .NET SDK，未实际运行 `dotnet build` / `dotnet test`；未触发或等待 GitHub Actions / CI。
- 本轮生产代码、回归测试、问题总档案与执行记录合并为一个提交。


## 第五十六轮：阻止同一防具个体在角色装配中重复占位

- 起点 HEAD：29656115c45d7c14e45b5bf8fa34c13c8e86913e。
- 核对历史台账时发现：执行记录已包含第五十四、第五十五轮，但问题总档案详细轮次条目仍停留在第五十三轮；本轮补齐第 54、55 轮并新增第 56 轮，修复两份文档的记录失配。
- RoleInstance 构造对防具关系列表只逐项 Validate，未检查 SlotId 与 ArmorInstanceId 唯一；公开构造入口可将同一防具身份的两个对象放入不同槽，导致 ArmorComposition 重复累加护甲/抗性。
- 增加防具关系快照验证：拒绝 null、重复槽位、重复 ArmorInstanceId；只读化关系集合但保留 ArmorInstance 引用，维持 Profile 显式更新语义。
- 新增 Role_instance_rejects_duplicate_armor_slots_and_individuals，覆盖重复个体 ID、重复槽位和 null 关系。
- 静态复核武器槽唯一性、准备期防具去重与 ArmorComposition 累加路径；不改变武器切换、技能安装或防具 Profile 更新语义。
- 测试代码已添加但未实际运行；当前环境无可用 .NET SDK，未执行 dotnet build/test。未触发或等待 GitHub Actions / CI。
- 本轮生产代码、测试、问题总档案与执行记录合并为一个提交。


## 第五十七轮：准备会话防具个体注册的跨席位所有权与定义稳定性

- 起点 HEAD：c52e52b6fb140912fe013fac8279ba4ebbcad60c。
- 重新检查 Host 防具库存和 Authority 注册入口，发现 Host 已在创建时检查跨席位 ArmorInstanceId 唯一，但 Authority 的公开 RegisterArmorProfile 未做同样约束；直接调用可让两个席位注册相同防具个体 ID。另可在同一席位用同一 ID 替换成另一 ArmorDefinition，破坏个体身份与模板定义的稳定绑定。
- RegisterArmorProfile 增加另一席位 ID 冲突检查；同席位重复注册仅允许沿用原定义更新 Profile，不允许改变 Definition。
- 新增 Armor_profile_registration_enforces_global_instance_ownership_and_stable_definition，覆盖跨席位重复拒绝、定义重绑定拒绝、同定义 Profile 更新允许。
- 静态核对 Host PlayerArmorInventory.Create 已有跨席位唯一性约束，SetSlot 已检查同席位跨角色装备重复，编译器从注册 Profile 快照生成战斗装备实例；本轮未更改 Host 库存与编译快照边界。
- 测试代码已添加但未实际运行；当前环境无可用 .NET SDK，未执行 dotnet build/test。未触发或等待 GitHub Actions / CI。
- 同时清理问题总档案中重复出现的第 54、55 轮详细条目，确保轮次唯一、与执行记录一致。
- 本轮 Authority 代码、测试、问题总档案与执行记录合并为一个提交。


## 第五十八轮：防具库存、准备快照与正式战斗状态的生命周期隔离

- 审查 Host 防具库存更新、Authority 注册与准备编译、Kernel 初始防御池、战斗伤害消耗及 Host/Kernel Replay 重建链路。
- 确认库存 Profile 更新采用同 ID 新对象替换；Authority 注册保存已验证、通道抗性集合已冻结的 Profile；准备编译为战斗创建独立 ArmorInstance，不共享 Host 库存对象。
- Authority 在创建对局时由 ArmorComposition 一次性合成物理/魔法护甲与通道抗性；Kernel 只接收标量/数组快照并初始化本场 UnitState。战斗消耗的是本场护甲池，Replay 初始配置也来自冻结 UnitSeed。
- 未发现战斗结束或 Replay 自动把剩余护甲池写回玩家库存的路径。当前 ArmorInstance.Profile 是战前可编辑防御配置，不是耐久状态；不应把对局护甲池剩余量直接持久化。
- 新增 Authority_session_freezes_equipped_armor_composition_into_match_defense_pools，覆盖对局创建后修改来源 ArmorInstance.Profile、清空来源装配列表时，正式战斗防御池仍保持创建时值。
- 未修改生产代码：没有擅自引入当前领域模型尚未定义的耐久/磨损及战后回写语义。若未来需要跨局磨损，需独立定义耐久模型、结果提交与回滚、Replay 确定性和库存版本冲突策略。
- 当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI，不宣称测试通过。
- 本轮测试与两份审查文档合并为一个提交。


## 第五十九轮：防具删除后的准备会话注册释放

- 发现实时 Host 删除防具以及两条转录回放删除路径都只删除库存对象，没有清理 PreparationSession 的 ArmorProfile 注册；删除后复用同文本 ID 并绑定不同定义会被旧注册错误阻止。
- 新增 PreparationSession.UnregisterArmorProfile：仅允许准备阶段注销，且拒绝注销仍装备在本席位角色上的防具。
- 实时 Host 删除、准备重建 Replay 删除、Host 转录应用删除统一执行注销，确保三条路径的身份生命周期一致。
- 复核角色转移：防具归席位库存所有，不随角色移交；角色移交只清除装备关系，防具仍留在原席位库存。
- 新增 Armor_profile_registration_can_be_released_before_reusing_an_instance_identity 和 Armor_profile_registration_cannot_be_released_while_the_individual_is_equipped 两项测试。
- 当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test；未触发或等待 GitHub Actions / CI。
- 本轮生产代码、测试与两份文档合并为一个提交。


## 第六十轮：防具候选装配的延迟持久化与拒绝回滚

- 审查 SetSlot 的 Host 应用流程、PrepareLoadout 防具规范化、Authority 拒绝路径和库存持久化时机。
- 发现 SetSlot 在 Authority 判定前就调用 PrepareLoadout，后者会创建并持久化自动生成的防具个体；当 Authority 拒绝候选时，库存留下无装配关系的孤儿个体。
- 同时发现 EnsureArmorInstances 位于 PrepareLoadout 的 try/catch 之外，处理多件防具时若后续项失败，先前新增项也不会回滚。
- PrepareLoadout 增加 persist 开关，延迟模式下只构建内存候选；并把规范化过程纳入异常回滚，失败恢复原 ArmorLibrary 快照。
- SetSlot 在任何角色创建/装备规范化之前预检修订号。随后保存候选前的 ArmorLibrary 快照，记录本次新建的防具 ID。
- Authority 拒绝候选或接受前发生异常时，Host 恢复防具库存快照并注销候选新增的 ArmorProfile；Authority 接受后才由 SaveLoadout 持久化规范化库存和装配关系。
- 新增 Rejected_set_slot_does_not_persist_candidate_armor_individuals，通过不存在的武器模板触发 Authority 拒绝，并验证重启后持久化防具 ID 集合也未改变。
- 明确保留一个未解决边界：Authority 接受后，SaveSkillInventory 与 SaveLoadout 仍分开写入；磁盘故障时的 Authority 状态回滚和跨库存单次提交原子性需要后续专项审查。
- 当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test；未触发或等待 GitHub Actions / CI。
- 本轮 Host 生产代码、Host 回归测试与两份审查文档合并为一个提交。


## 第六十一轮：阵容提交合并席位技能库存与装配档案

- Host SetSlot 接受后原先分两次调用 SaveSkillInventory 和 SaveLoadout，分别原子替换同一个 JSON 文件；第一笔成功、第二笔失败会留下技能库存与角色装配不一致的档案。
- PlayerSkillInventory 提取 Replace，负责验证并暂存技能实例，不单独写盘；Save 复用该验证逻辑。
- PlayerCharacterCollectionStore.SaveLoadout 增加可选 SkillLibrary 参数，在同一个回滚边界内暂存技能库存、武器技能槽、武器/防具库存和角色装配，最后只执行一次 Save。
- 写入失败时恢复原技能库存、武器库存、武器技能登记表、防具库存及角色装配。
- Host SetSlot 成功路径改为单次 SaveLoadout 聚合提交，并清除重复修订号预检。
- 新增 Accepted_set_slot_persists_inventory_and_composition_in_one_archive_snapshot：成功设置含防具的槽位，重启 Host 后验证装配中的防具与武器个体都存在于同一档案。
- 保留待办：磁盘提交失败时 Authority PreparationSession 已接受的草稿状态尚未回滚，需要独立的跨层事务机制。
- 当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test；未触发或等待 GitHub Actions / CI。
- 本轮代码、回归测试和两份文档合并为一个提交。

## 第六十二轮：准备会话与 Host 归档提交失败时恢复同一前状态

- 起点 HEAD：c56417ab79d32872ff66001b7178d190028e63b3。
- Authority 新增 PreparationSession.Checkpoint，完整捕获两个席位的组合、部署、阵位、技能库存、角色/武器/防具 Profile 注册、锁定状态、协议节点和 Revision；只允许原会话恢复自己的 checkpoint。
- Host SetSlot 将 checkpoint 前移到候选角色创建与 Profile 注册之前；新角色使用不立即写盘的暂存创建，最终由 SaveLoadout 单次归档替换提交。Authority 拒绝或持久化异常时恢复 Authority 和防具库存，并移除本次未提交角色。
- ClearSlot 与 ConfigureSkillOrders 同样增加 Authority checkpoint，修复其持久化失败时 Authority 内存状态未回滚的问题。
- 核对 LocalDuelService.ApplyPreparation：实际调用处位于 lock (_gate) 内，checkpoint 到提交/恢复期间不会有并发 Host 命令观察临时状态。
- 新增 Preparation_checkpoint_restores_composition_profiles_inventory_and_revision，覆盖角色技能装配、阵位、部署、Revision 和候选防具 Profile 注册恢复。
- 未增加 Host 文件写入故障注入测试；Authority 测试已编写但未运行。当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。
- 本轮代码、测试、问题总档案与执行记录合并为一个提交。

## 第六十三轮：库存与 Authority 的技能/装备 Profile 变更顺序

- 起点 HEAD：835b4f7ae04a02b5af5556fe01369f8fa42260e3。
- 修复技能删除顺序：Authority 先接受移除，Host Store 再删除并保存；Store 失败时恢复 Authority checkpoint。避免旧补偿只恢复技能库存、却遗漏角色技能槽/武器技能槽/Registry 的问题。
- 技能新增改为先暂存 Authority SkillLibrary，再持久化 Host 库存；失败时恢复 Authority。
- 武器/防具 Profile 更新改为 Authority 先注册候选 Profile，Store 保存成功后才递增 Revision；失败恢复 Authority。
- 武器/防具删除改为先注销 Authority Profile，再持久化库存删除；失败恢复 Authority。新增 UnregisterWeaponProfile，禁止注销仍装配中的武器个体。
- 武器创建增加 Authority Profile 注册；注册失败时补偿删除新建武器。防具创建保留同样的补偿式处理。
- 新增两项 Authority 测试，覆盖武器 Profile 身份复用及仍装配时禁止注销。Host 现有技能创建/删除 happy-path 测试已核对。
- 本轮未建立 Host 文件写入故障注入；Authority 测试已编写但未运行。当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。
- 已知边界：武器/防具创建仍有先持久化库存、后注册 Authority Profile 的短暂非原子窗口；下轮应统一改为暂存候选并在一次 archive replace 中提交。


## 第六十四轮：武器/防具创建与 Authority Profile 的单次归档提交

- 起点 HEAD：e040f3471e876ee5a9054d0037148b75937bb546。
- 将武器和防具创建从“库存立即写盘，再注册 Authority Profile”调整为暂存式提交：先在内存创建库存个体并注册 Authority Profile，最后只调用一次 SavePendingChanges。
- 防具库存 Create 新增 save 开关；武器创建新增 persist 开关。武器暂存仍通过 RebuildWeaponInventory 重建库存与 SkillInstallationRegistry，并从旧武器实例恢复技能槽引用。
- 武器/防具删除补充 persist:false 回滚模式；异常时移除未提交候选，不触发第二次写盘。Authority checkpoint 在创建前捕获，注册或归档写入失败时恢复 Authority 状态与 Revision。
- 原子文件适配器使用同目录临时文件写入并通过覆盖移动替换目标文件；创建命令的唯一写盘点位于 Profile 注册成功之后。未增加文件系统故障注入抽象，Host 级强制写盘失败测试仍待补。
- 现有防具 CRUD HTTP 测试覆盖成功创建/更新/删除；本轮未新增额外 happy-path 测试。当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test。未触发或等待 GitHub Actions / CI。


## 第六十五轮：归档写入故障注入与装备创建跨层回滚验证

- 起点 HEAD：b5d03c6687867d7df248ef47edf46ccce8928b5a。
- PlayerCharacterCollectionStore 增加内部归档写入委托与显式档案路径构造入口；默认生产实现仍为 PlayerCharacterCollectionFileAdapter.WriteAtomic，不改变外部构造 API。
- 新增 EquipmentArchiveFailureTests，直接调用真实 Host 创建用例，并在 SavePendingChanges 的唯一写入点注入 IOException。
- 武器、防具各有独立测试，检查写入仅尝试一次、候选库存个体被撤销、Authority Revision 保持原值、Authority Profile 注册已回滚、HostTranscript 不追加未提交操作、磁盘档案字节完全不变。
- Host 测试程序集通过 InternalsVisibleTo 访问内部 Store 与应用用例；测试使用显式临时档案路径，不修改全局环境变量。
- 审查确认转录记录在归档提交和 Revision 推进之后，属于进程内命令历史，不是持久化日志。归档提交成功但 HTTP 响应送达前崩溃仍是提交结果不确定问题，后续需命令幂等键或持久化 outbox。
- 当前环境没有可用 .NET SDK，未实际运行 dotnet build / dotnet test；未触发或等待 GitHub Actions / CI。


## 第六十六轮：角色个体创建与 Authority Profile 的单次归档提交

- 起点 HEAD：`96b60e9baedda7a147a874d6ae003b8332e3c50e`。
- 重新审查发现角色创建仍是“先写入角色库存档案，再注册 PreparationSession 角色 Profile”的两步流程；与第64轮之前的武器/防具创建问题同构。
- `LocalDuelCharacterUseCases.CreateCharacter` 现在先捕获 PreparationSession checkpoint，以 `collection.Create(..., persist:false)` 暂存个体；随后注册 Authority Profile，最后调用一次 `SavePendingChanges()`。
- 注册或归档写入异常时，调用 `RemoveUncommittedCharacter` 撤销候选个体，并通过 `RestoreCheckpoint` 恢复 Authority 注册状态与 Revision。
- 新增 `CharacterCreationArchiveFailureTests`，通过内部归档写入器注入 IOException，验证写入只尝试一次、候选个体不残留、Authority Profile 不残留、Revision 不推进、磁盘档案字节不变。
- 测试代码已添加但未实际运行；当前环境没有可用 .NET SDK，未执行 `dotnet build` / `dotnet test`。未触发或等待 GitHub Actions / CI。
- 本轮生产代码、Host 测试和两份审查文档作为一个提交。

## 第六十七轮：角色创建纳入 Preparation Revision 保护

- 角色创建请求新增 Revision，HTTP 层要求携带；UseCase 在创建库存个体或注册 Authority Profile 前检查 Revision，过期请求返回冲突。
- 浏览器角色创建按钮发送当前 `prep.view.revision`；Host HTTP 测试加入过期 Revision 拒绝断言，并更新其他角色创建调用。
- 审查确认 Revision 不等于 CommandId：当前 HostTranscript 是进程内记录，缺少角色创建操作，也没有持久化请求收据与原响应快照。因此本轮只封闭陈旧状态写入，不声称解决响应丢失后的幂等重试。
- 测试代码已调整但未实际运行；无 .NET SDK，未执行 dotnet build/test。


## 架构总盘点：当前架构基线与查漏补缺（2026-12-28）

- 以分支当前 HEAD 为基线，静态审查项目引用、Kernel 伤害结算、Characters/CharacterDomain、V3Integration/ResourceWorld、Authority/Preparation、Host/Store/Transcript、Contracts/Replay 与浏览器 ES Modules。
- 确认当前为模块化单体：Kernel 是战斗模拟内核；Characters 持有角色资源域与后端端口；V3Integration 适配 ResourceWorld；Authority 协调准备/战斗权威状态；Host 提供会话、库存持久化、HTTP 和用例编排；Browser 仅持有 UI 状态与服务端投影。
- 伤害结算四阶段边界、个体身份、角色基础防御与装备贡献分离、准备/战斗快照、角色资源域 fork/adopt、按受众投影等设计已在代码中形成主要实现路径。
- 查出并记录结构性缺口：Authority 对 V3Integration 的直接依赖；LocalDuelService 仍集中持有会话和回放协调；PlayerCharacterCollectionStore 仍是包含 Archive/Composition partial 的单一 Store；PreparationSession 仍是较大的状态聚合；app.js 与若干 Feature 仍较大；不同 Replay/Transcript 机制的范围需要正式区分。
- 暂停持久化幂等协议专项，不把它列为当前主线。
- 新增《ATB当前架构总览与查漏补缺.md》，并在《ATB模块边界与架构重构设计.md》追加当前实现状态校准。后续架构任务以总览文档中的 P1/P2 顺序推进。
- 本次未修改生产代码；未运行 .NET build/test（执行环境无 SDK），未触发或等待 CI。


## 架构重构行动方案与实施纲领（2026-12-28）

- 新增《ATB架构重构行动方案与实施纲领.md》，将架构盘点转化为 A–H 阶段执行路线、模块职责目标、状态所有权约束、阶段验收标准、实施切片流程和明确暂缓事项。
- 当前下一步锁定为阶段 A 的 A1–A3：核验 csproj 依赖矩阵、Authority/V3 工厂创建点、PreparationCompiler 到 AuthoritySession 的创建链；随后进入阶段 B 解耦 Authority 与 V3Integration。
- 每个逻辑切片要求单一边界、先定义测试、最小化实现、验证实际运行状态、更新文档、单次提交和回读确认。
- 本轮仅新增/更新文档，未修改生产代码；未运行 .NET build/test；未等待 CI。

## 架构首轮实施：A1–A3 基线核验与 B 阶段 Authority 适配器解耦（2026-12-28）

- 刷新分支基线：9bcdcac8d86e2b4e257cf592da414ef6ea4a13f5。
- 核对 atb-demo/next 全部生产、测试和工具项目引用，形成依赖矩阵；确认 Authority 原引用 V3Integration，Host 原先未引用具体适配器。
- 核对真实创建链：Program → LocalDuelLoop → LocalDuelService → PreparationSession → PreparationCompiler → AuthoritySession → CharacterDomain → KernelMatch；固定夹具与 Transcript 候选重建路径也纳入同一工厂注入。
- Authority 移除 V3Integration 项目引用和 V3DomainBackendFactory 默认选择；改由 AuthoritySetup 接收 Characters 的 ICharacterDomainBackendFactory。缺少工厂且存在资源域时显式拒绝。
- Host 增加 V3Integration 引用；Program 作为组合根注册 V3DomainBackendFactory。LocalDuelLoop/LocalDuelService/HostFixtureFactory 只持有并传递中立工厂接口。
- 更新 Authority、Scale、Host 测试夹具以显式提供工厂；新增 Authority 工厂注入测试和架构边界测试。未更改 CharacterDomain 事务、fork/adopt、资源读数及 Kernel 战斗语义。
- A1–A3 已核验；A4–A6 仍待完成，阶段 A 整体尚未验收。
- 本地 dotnet --info 返回 dotnet: command not found，未运行 build/test；未触发或等待 CI。测试未宣称通过。
- 本轮代码、测试和架构文档将合并为一个提交。

## A4–A6 基线核验与档案保护修复（2026-12-28）

- 刷新基线：b6849312c9921146a8baa538662b4b8999246d17。
- A4 核验 PlayerCharacterCollectionStore schema 11、schema 4–10 迁移、跨库存引用验证、只读档案保护、Save/SavePendingChanges、原子临时文件替换、子库存回滚和 Host 多层事务编排。
- 发现受保护档案检查不完整：部分业务写入口可以先改内存，随后 Save 因 _archivePreserved 静默返回。补充统一 EnsureArchiveEditable；角色创建（含 persist:false）、席位转移、装备/技能写入口、装配保存/清除和 SavePendingChanges 均在写入前拒绝。直接 Create 的持久化失败增加内存回滚。
- 扩展 ArchiveProtectionTests：覆盖 persist:false 暂存创建、统一提交、装备创建/删除、技能删除；保留原档案字节不变断言。
- A5 分类 Kernel ReplayLog、Authority ProjectedReplay、HostTranscript、ResourceWorld ExecutionEvent、World CommitEnvelope/WorldCommitRecord、CommitFaultRecord 的权威范围、隐私、生命周期和限制。
- A6 记录 LocalDuelService、PlayerCharacterCollectionStore 子库存、PreparationSession、AuthoritySession、KernelMatch、AuthorityDomainStore、AuthorityProjector、World、Execution 的状态所有权和写入/提交/快照边界，详见行动纲领第11节。
- 阶段 A（A1–A6）基线验收完成；B 阶段适配器解耦已完成。下一阶段进入 C：Host 会话协调与用例边界收敛。
- 本地 dotnet --info 返回 dotnet: command not found，未实际运行 build/test；未等待 CI。测试未宣称通过。
- 本轮代码、测试和架构文档合并为一个提交。

## 阶段 C 首个切片：只读回放导出职责收敛（2026-12-28）

- 在 LocalDuelService 中定位到 ExportReadOnlyReplay 的完整 DTO 组装，与独立 HostReadOnlyReplayExporter 重复。
- 将服务方法改为在服务锁内取得活动 AuthoritySession 和 CurrentState，再委托 HostReadOnlyReplayExporter.Export；Exporter 不接管锁或任何会话/库存状态。
- 保持 ViewerScope 解析、Authority ProjectedReplay、阶段轨迹、准备协议轨迹和 DTO 格式不变；未接触 Kernel ReplayLog 或 HostTranscript 私有载荷。
- 该切片为已有纯导出组件接通唯一调用路径，消除重复实现。未单独增加行为测试；当前环境无 .NET SDK，未运行 build/test，也未等待 CI。

- 补强候选会话接管顺序：AdoptSessionFrom 先持久化已验证候选库存，再释放旧活动会话并替换引用；候选持久化失败时保留旧会话，避免接管过程半提交。

## 阶段 C 第二个切片：统一 Host 转录回放解释器（2026-12-28）

- 刷新基线：f8b8f8c2d9ac0b2a9726b53def13d27f555aaf56。
- 确认 LocalDuelService 存在两套回放解释器：ApplyConcepts 触发的 Preparation 重建 switch，以及 ImportTranscript 使用的完整 HostTranscript switch；独立 LocalDuelTranscriptReplayer 已实现相同能力。
- LocalDuelService 改为通过私有 ReplayTarget 适配器调用 LocalDuelTranscriptReplayer.RebuildPreparation、RestoreStartingCollectionState、ReplayTranscriptOperation。IHostReplayTarget 保持 internal，不扩大公开 API。
- 删除服务内重复的角色转移、Profile 修改、武器/护甲/技能操作和 Preparation/Intent/Handoff 回放逻辑。服务源码从约 1143 行收敛到 679 行。
- 对齐统一 Replayer 的行为：护甲删除同步注销 Preparation ArmorProfile；同 ID 不同定义的护甲重复创建被拒绝；错误文案统一使用 replay。
- 现有 ConceptSelectionHttpTests 覆盖概念切换后的已接受准备命令重放和 Transcript 导入后 digest 往返；TranscriptReplayerTests 新增回放端口封装测试，验证公开 LocalDuelService 不直接实现 internal IHostReplayTarget，只有私有 ReplayTarget 实现该接口；同时保留畸形操作索引测试。未另造测试路径。
- 静态检查：LocalDuelService 不再包含旧 replay helper/StageSeat/RequireReplay；重建、起点恢复、完整转录均调用统一 Replayer；服务与 Replayer 花括号计数平衡。
- 本地无 .NET SDK，未实际运行 build/test；未等待 CI。未将测试标记为通过。


## 第六十八轮：Reset 候选会话事务化与生命周期提交顺序修正

- 起点 HEAD：`d359dccf9deea72b839f760851b7fb1522756a48`。
- 修复前 Reset 在候选会话构建前就改写活动 seed/concepts/intent counter/seat/draft/AI note；候选构建、AI 驱动或 Snapshot 失败会留下半重置服务，且 Transcript replay 抑制缺少 finally。
- 增加私有候选构造器，复用当前 PlayerCharacterCollectionStore，不创建第二份库存档案；候选使用独立 Transcript，并通过 try/finally 保证 replay 抑制复位。
- Reset 先完整构建候选并生成响应快照，再集中接管会话和元数据、清空活动转录，最后释放旧 AuthoritySession。候选失败时活动字段和活动转录均未触碰。
- AdoptSessionFrom 保留候选 ResumePersistence 的提交前保护，将旧 AuthoritySession Dispose 移到候选引用接管和 detach 之后。
- 新增后端工厂故障注入测试：初始 fixture 成功，Reset 候选创建失败，断言前后 HostState JSON 完全一致。
- 静态检查确认 AuthoritySession.Create 对六个 Fixture Unit 各创建一个 CharacterDomain，故障工厂在前六次委托真实 V3 后端，第七次在 Reset 候选构建时抛错。
- 当前环境无 .NET SDK，测试未实际运行；未等待 CI。提交前将回读源码和文档并检查 diff。


## 第六十九轮：Kernel 战斗单位数值入口校验

- 起点 HEAD：`d2004e02d7b6f76d8df784ff690b64246b5d4f95`。
- 确认 `TargetDefenseState` 将护甲限制在 0..1,000,000、抗性限制在 1..1,000,000，但 `KernelMatch.Create` 原先允许更大的值进入对局；首次结算伤害时才抛异常，属于实际战斗执行故障。
- 同时确认负攻击属性会在实际 ComposeAttack 才被拒绝；非正/溢出的 BaseTick + WeaponTickModifier 可形成异常行动时机，备用武器也可能在切换后的新回合触发该问题。
- Kernel 创建入口现拒绝超范围护甲/抗性和负攻击属性；BaseTick 必须为正，当前/备用武器的有效 TickTarget 使用 checked 加法并要求为正；初始化 UnitState 使用已验证的 tickTarget。
- 新增 DamageSettlementTests 和 TimingKernelTests，覆盖以上边界，包括备用武器切换后风险。
- 静态检查源码引用：DamagePacketComposer 对负攻击属性抛 ArgumentOutOfRangeException；TargetDefenseState 对护甲/抗性执行同一范围限制；StartRound 使用 BaseTick + WeaponTickModifier，因此预先验证当前和备用武器是必要的。
- 当前环境无 .NET SDK，测试未实际运行；未等待 CI。


## 第七十轮：ATB 高速进度与预计行动时间溢出修正

- 起点 HEAD：`3404391707e88fbf77265bbbb591cc2fed89986e`。
- 在 `TempoTickProgressPolicy.Advance` 中发现 int 中间加法可溢出，导致合法高速单位的 Progress 倒退；`ProjectedReadyTick` 的向上取整表达式也可溢出并返回错误 Horizon。
- 两处中间算术改用 long，保持公开状态和策略接口仍使用 int。
- 新增两个 TimingKernelTests：高速推进跨越 int 上限时正确钳制到 TickTarget；TickTarget 与 ProgressPerTick 同为 int.MaxValue 时 ComputeHorizon 返回 1。
- 当前环境无 .NET SDK，测试未实际运行；未等待 CI。


## 第七十一轮：战斗行动时序复核与基础内容玩法数据盘点

- 起点 HEAD：`c37ff5219c525eb81d8302ac01237d3b3033ec27`。
- 静态复核 Kernel 的 Single、Group、Weapon Random、Skill Random 执行时序：单体锁定并在目标死亡后停止；群攻每段重建合法集合并命中全部合法目标；武器随机每段重建存活候选并允许重复；技能随机每段每个 MaxTargets 槽重新抽选；预览不消费 RNG。未发现与已确认设计语义相冲突的确定性生产缺陷。
- 盘点 `base.v2.json`：7 个武器类别无默认连招值，22 把武器均显式填写 HitCount；没有 S/A/B/C/D/E 映射表，22 把武器均未引用等级；22 个技能定义共 66 个等级（54 伤害、12 治疗），全部没有 AttackKind/AttributeGrade/属性系数/HitCount/段倍率字段，伤害技能仍使用固定 Effects。
- 归纳 4 项基础内容待落地数据：等级平衡映射与引用、技能物理/法术属性来源、技能多段倍率配置、武器类别默认连招配置。前三项涉及玩法数值/行为表达；类别默认值主要改善内容一致性，当前武器仍可按显式 HitCount 正常工作。
- 本轮未修改生产代码：等级系数和技能数值来源属于玩法设计/平衡数据，不能由代码审查者自行猜定；类别默认值同样不应凭空设定。
- 当前环境无 .NET SDK；未实际运行 build/test，也未等待 CI。


## 第七十二轮：建立可运行的临时战斗数值 Demo 模型

- 起点 HEAD：`5c50f46ba8a080d7478f50841995d6b9fef6391f`。
- 用户授权为此前四项数值缺口设计临时表格，并要求 Demo 至少能简单运行、具备初始模型。
- 新增《ATB临时战斗数值Demo表.md》，作为人工可读的调参表；同步写入基础内容包，版本从 2.12.0 升至 2.12.1（内容 schema 版本仍为 2.12.0）。
- 建立 S/A/B/C/D/E 映射：900/800/700/600/500/400 基点。22 把武器全部引用等级，D/C 对应既有 500/600 系数，保留原有武器攻击来源。
- 7 个武器类别均配置默认段数和倍率；16 把武器改为继承类别默认，其余武器保留显式覆盖。
- 54 个伤害技能等级全部明确使用 Physical 属性来源和等级映射；12 个治疗等级仍为固定治疗，不进行攻击属性缩放。当前内容没有法术技能，不凭空新增。
- 为 8 个技能定义设置多段方案（共 24 个等级实例），包括 Single 三段/两段与 Random 两段；Group 技能保留单段，便于分离群体覆盖与连段预算。
- 多通道伤害技能的 value 调整为其效果面板总和，以满足现有属性缩放面板验证契约。
- 新增 ContentToolV2Tests 基础 Demo 数据断言，覆盖等级表、继承、54/12 技能来源分布、多段配置。
- 数值全部是临时 Demo 初值，不宣称已完成平衡。当前环境无 .NET SDK，测试未实际运行；未等待 CI。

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

## 分支收口续：组装根切换、订单液性拒绝码与格位解耦（2026-12-29）

- 前端组装根：`src/AtbDuel.Host/wwwroot/app.js` 从 2696 行单体实现收敛为约 353 行组合根，删除重复的准备编辑器、角色库、战斗命令、时间推进与视角切换实现，全量接入 `application-shell.js`、`battle-commands.js`、`character-collection.js`、`preparation-editor.js`、`session-commands.js`、`session-meta.js` 等模块；用提升函数转发早期注入所需的 `render` / `submitPrep` 等引用，规避 TDZ 与同名声明冲突。CI Windows launcher smoke 断言从旧单体文案改为组合根与模块化编辑器资产。
- 问题一（更改订单液性返回 `InvalidLoadout`）：根因是同一订单内 `(Shape, Liquid)` 组合重复，后端与内容校验均禁止该组合，但拒绝码笼统且前端未拦截冲突选项。`PreparationModels` 新增 `DuplicateOrderRequirement`；`PreparationSkillOrderValidator.Normalize` 返回精确拒绝码，`PreparationSession.ConfigureSkillOrders` 透传；`preparation.js` 新增 `prepOrderLiquid` 归一化数字/枚举名投影；`preparation-editor.js` 在形状与液性下拉框中禁用会与同订单其他需求重复的选项；`session-commands.js` 增加中文提示。补 Authority 与前端模块回归测试。
- 问题二（1v1 一个回合后固定落到格 3/4、移动无效）：战场 `BattlefieldLayout` 与角色身份本就解耦，准备阶段 `SetPosition` 允许己方任意 home 格部署，战斗中 `prep.swap` 允许同侧相邻格移动/交换；强制改变格位的是标准规则集里编译的 `FrontFirstCompactionPolicy`，在每回合结算阶段将存活单位压紧至前排 home（`Linear(3)` 下 P0 首目标是格 3，P1 首目标是格 4），覆盖玩家此前的移动。将概念层 `MovementDefinition.Standard` 改为 `HoldPositions`（`hold-positions`），保留 `MovementDefinition.CompactFrontFirst` 与 Host 目录项 `compact-front-first`（前排压紧）供显式选择；标准规则集描述同步改为「阵位保持」。
- 联动修复：改为阵位保持后，`BaselineAiController` 原先在射程外只会空过，导致 3v3 近战长局无法结束（Scale 测试 `Long_pve_duel_completes_deterministically_within_budget` 暴露）。基础 AI 现在只用公开投影与 Authority 候选，在无攻击/技能时选择能缩短与最近敌人距离的合法 `prep.swap` 相邻空位；补 AI 推进回归与「标准规则集保持任意 1v1 部署与移动」回归。
- 验证：`dotnet build AtbDuel.Next.slnx -c Debug` 0 警告 0 错误；10 个测试项目 1213 项全部通过；Node 模块测试 40/40；两套浏览器 E2E（5188 战斗 / 5189 准备）通过；ContentTool validate 2.12.0 / version 2.12.1；`node --check app.js` 通过。
- 注意：修改 `app.js` 或规则概念后需重启 Host，否则 `/api/build` 资产哈希与静态文件不一致会导致浏览器 E2E 失败。构建前需停止仍占用 `AtbDuel.Authority.dll` 的后台 Host 进程。

## 死亡/占位/清理底层语义裁定与战斗逻辑全面检查（2026-12-29）

- 用户裁定维持「占位但不挡刀、回合末统一清理 die」：`die` 是单调事实（`StateFactKind.Dead` 只写 true，`UnitState.Dead` 为只读兼容镜像，无复活路径）；HP 归零当刻只写 `Dead` 事实、发 `UnitDied`、冻结资源域并取消 pending，不释放格位；死亡到回合末之间占位但目标选择与前排遮挡穿透尸体、`prep.swap` 对 dead 占位报 `TargetDead`；回合末五阶段 `TickStopped → DefeatCleanup → Compaction → VictoryResolution → NextRoundStart` 中无条件 `RemoveUnit` 释放格位。清理边界仅作用于战场实体与占位，事实账本与注册表保留（稀疏真值/单调历史，参与 canonical digest）。
- `StateFactReadout.CanAct` 语义对齐：由 `Exists && !Dead` 改为 `Exists && !Dead && !Frozen && !Lost`，清理 `ActionSourceDeriver` 与 `ActionContext.HasRegisteredSkillInstance` 中重复的 `!Frozen && !Lost` 判断，更新 `StateOntologyTests` 真值表断言。
- 回合中途卡死修复：① `FirstFallOutcomePolicy` 在双方对称阵亡且全灭时原返回 `Ongoing`（无 eligible 单位、无胜负），改为回退 `EliminationOutcomePolicy` 判 `Draw`；② `RoundSettlementPipeline.Execute` 的 VictoryResolution 增加兜底，结果仍为 `Ongoing` 且不存在未冻结存活单位时判 `Draw`，避免全员冻结进入不可推进的死局。新增 `TimingKernelTests` 两条回归。
- 其余链路核对：`AuthorityActionCandidates` 的 `SimulationSnapshot.Dead` 取自权威事实账本而非兼容镜像；连续多段伤害每段重建合法目标并对 dead 短路；`SetFrozen` 冻结 pending 属显式 guard（解冻即恢复）；阶段图构造期保证每个 Combat 节点都有 `OutcomeDecided` 转移。
- 验证：`dotnet build` 0 警告 0 错误；10 个 .NET 测试项目 1216 项全绿；Node 40/40；ContentTool validate 2.12.0 / 2.12.1；两套浏览器 E2E 全绿。准备 E2E 的 `ATBDUEL_CHARACTER_COLLECTION_PATH` 每次须指向全新临时文件，复用旧文件会因角色个体跨次残留导致技能安装断言失败。

## 统一目标选取原型（射程 vs 攻击形式范围）落地与跨侧占位判据（2026-12-29）

- 用户四项裁定：① 中心格锚点；② 自身格 `0` 允许被模式覆盖；③ 射程距离统一用 `BattlefieldLayout.Distance`；④ 用受影响阵营（`Enemy/Ally/Both`）表达友伤与己方增益；另裁定「跨侧后敌方占位格禁止进入」，并要求主系统更新时回放与辅助模块同步。
- 新增原理父类 `src/AtbDuel.Kernel/Actions/TargetingPattern.cs`：`TargetingPattern(Reach, Width, Affected, AllowSelf, Blocker, RequiresOccupant)` 与唯一执行管道 `TargetingResolver`（锚点/覆盖格/占位/合法性/分段结算）。宽度 1/2/3 对应偏移 `[0]`/`[-1,0]`/`[-1,0,1]`；偶数宽度向左偏一格保证确定性。旧形态经 `FromLegacy` 推导，`ResolveLegalOccupants` / `CheckLegality` 严格复用旧 `ActionTargeting` 判定与拒绝码，保证旧内容与旧回放逐字节稳定。
- 贯通链路：`CombatAttackAction` 与 `CombatSkillOrderAction` 收敛到 `TargetingResolver`；内容层新增 `patternWidth / affected / requiresOccupant` 定义、读写与校验（放宽 `Group && HitCount != 1` 以支持群体多段）；`KernelCanonical` 仅对 `HasNonLegacyPattern` 追加 `Width/Affected/Blocker/RequiresOccupant`，`WriteCommand` 已含 `TargetPositionId`；`AuthorityActionCandidates` 新增 `PatternCells` 与 `PatternAnchors`；`ProjectedWeapon`/`ProjectedOrderSkill` 与 Host 概念目录输出模式字段；`ActionRejectCode.PatternOutOfReach = 28`。
- 跨侧 S0 落地：`PrepSwapAction.CheckLegality` 不再以目标格 `Side` 拒绝，而以占位单位阵营裁定（空格可进、同阵营可换、敌占格报 `TargetMustBeAlly`）；`AuthorityActionCandidates` 取消 `position.Side == actor.Side` 过滤，改由内核模拟准入。默认 `BattlefieldLayout.Linear` 仍不连接中线，跨侧移动发生在显式替换的连通布局概念上（环境可替换 L5）。
- 前端中心格：`battle.js` 渲染 `patternButton`、覆盖格高亮与技能形式标签；`battle-composer.js`/`battle-commands.js` 透传 `targetPositionId` 并修 `onBoardClick` 对 `data-combat-position` 的命中与空 `data-combat-target` 归一化；`styles.css` 新增 `.cell.pattern-target` 与 `.position-action.pattern`，全部使用既有暖色 token。
- 回归新增：`TargetingPatternTests`（5 项：自身格与友伤覆盖空格、宽度 2 偏移与不完整放置拒绝、射线首个阻拦、尸体不挡射线、连通布局跨侧空格可进/敌占拒绝）；`BattleCommands.test.mjs` 棋盘中心格按钮点击回归。
- 验证：`dotnet build` 0 警告 0 错误；10 个 .NET 测试项目共 1221 项全绿；Node 41/41；两套浏览器 E2E 全绿；ContentTool validate 2.12.0 / version 2.12.1。
- 已知边界：`KernelCanonical.WriteCommand` 的 `TargetPositionId` 采用「有则追加」以兼容旧 v1 摘要，ASCII action id 下无实际碰撞，但后续若再新增方向等字段应按 v1 追加惯例显式写存在标志。

## 旧判定残留复核与收口（2026-12-29）

- 对内核、内容层、Authority、准备、Host、前端、回放七条链路做全量旧判据检索，确认并修掉 6 处仍在生效的旧判定：
  1. `SkillConcepts.cs:SkillPowerTierResolver.Validate`（由 `AuthoritySession.ValidateSkillInstanceDefinition` 调用）仍按 `TargetSide`/`AllowSelf` 拒绝 `Affected=Both` 友伤与 `Ally` 覆写，与 `ContentValidation.cs:376-380` 双轨冲突；改为 `EffectiveAffected` 判据并补 `PatternWidth`/`Affected` 枚举校验。
  2. `ContentValidation.cs:435` 属性系数技能校验仍用旧 `TargetSide`；改为 `effectiveAffected`，与伤害等级校验统一。
  3. `PreparationSession.WeaponDefinitionsEquivalent` 逐字段比较漏掉 `PatternWidth`/`Affected`/`RequiresOccupant`，补齐三字段。
  4. `HostConceptCatalog` 标准三席线描述仍写「前排优先压紧」，改为「阵位保持（可选前排压紧）」。
  5. `combat-semantics.js` 的 `describeWeaponSemantics`/`describeSkillTier` 仅按 `canSelectTargetsBehindUnits` 输出旧遮挡文案；新增 `describePatternSemantics` 与 `patternAffectedLabel`，统一输出形式宽度、受影响阵营、中心格锚定、可施放空格、射线阻拦。
  6. `domain.js` / `preparation.js` / `preparation-editor.js` 仅显示旧 `targetSide`/`allowSelf`；改为优先 `affected` 并补充新形式字段。
- 保留且核实为合法的旧判定：`ActionTargeting` 仅作 `TargetingResolver` 的 legacy 兼容门（旧内容与旧回放字节稳定）；`IsHomeCell`/`cellsPerSide`/`position.side` 仅用于准备阶段初始布阵公平约定；`AuthorityActionCandidates.IsPatternTargeted` 未纳入 Width=1 的 `FirstEligible` 旧形态属有意保留的全向遮挡兼容路径；`KernelCanonical.WriteCommand` 的 `TargetPositionId` 存在标志为 v1 摘要兼容。
- 回归新增：`SkillEquipmentTests.Skill_level_validation_uses_pattern_affected_side_instead_of_legacy_target_side`、`Format.test.mjs` 模式语义文案测试。
- 验证：build 0/0；10 项目 1222 项全绿；Node 42/42；两套浏览器 E2E 全绿；ContentTool validate 2.12.0 / version 2.12.1。

## 存量实例适配与属性设计复核（2026-12-29）

- 内容包 `content/base.v2.json` 实测：22 把武器、22 个技能（66 个等级）均未填写 `patternWidth`/`affected`/`requiresOccupant`，全部经 `FromLegacy` / `EffectiveAffected` 缺省推导保持旧语义。即模式升级目前是「底层容量 + 兼容等价」，**未把任何现有武器/技能迁移到新形式**，默认对局看不到中心格锚点/友伤/空格施法入口。
- 个体实例层：`CharacterInstance`/`WeaponInstance`/`SkillInstance`/`ArmorInstance` 只存 `DefinitionId` 与可编辑 `Profile`，不复制 pattern；`PlayerCollectionMigrator` 按 `DefinitionId` 从当前内容包重新绑定定义，旧存档（schema 11）无需迁移即可随定义语义更新。`WeaponInstanceProfile.ApplyTo` 保留模板 pattern 三字段，个体可编辑 `Range`/`HitCount`/`TargetMode`，故 `Reach` 跟随个体 `Range` 覆盖。`CharacterInstanceProfile` 无朝向字段，符合「角色只有站位属性」。
- 战场属性：`BattlefieldDefinition` 的 `Side/Slot/Cell/AdjacentPositionIds` + 可注入 `Distance`（默认 `|Cell差|`）支持任意直线扩展与自定义拓扑；但 `HostConceptCatalog` 仅登记 `standard/duel/duo/asymmetric` 四个概念，未开放任意 N 格 / 4v5 概念选择（代码通用、目录不开放）。
- 本轮补两处投影/UI 不对称：`HostCatalogWeaponDto`/`HostCatalogSkillLevelDto` 补 `Blocker` 字段（与 `ProjectedWeapon`/`ProjectedOrderSkill` 对齐）；`battle.js` 技能模式文案不再要求 `patternWidth > 1`，Width=1 的友伤/空格施法/射线阻拦同样展示。
- 验证：build 0/0；10 项目 1222 项全绿；Node 42/42；两套浏览器 E2E 全绿。

## 存量实例语义迁移、中心格锚定显式化与通用战场概念（2026-12-29）

- 设计原则：不新建/删除内容条目、不改已有定义 ID 与数值，仅按语义增补新目标选取字段，使所有存量 `CharacterInstance`/`WeaponInstance`/`SkillInstance` 与既有订单/存档（schema 11）随定义自动获得新效果与描述；`contentVersion` 保持 2.12.0（格式未变），`version` 递增 2.12.1 → 2.13.0。
- 新增显式锚点开关 `centerAnchored`：`TargetingPattern` 增 `PatternAnchorMode(Free/Center)`，内容层 `EffectiveCenterAnchored = CenterAnchored || PatternWidth > 1 || Affected == Both || !RequiresOccupant`；`IsCenterAnchored` 为 legacy 兼容门与新形态候选的唯一判据，`KernelCanonical.WriteNonLegacyPattern` 追加 `Anchor`（旧 v1 摘要字节不变）。`ProjectedWeapon`/`ProjectedOrderSkill`/Host 目录 DTO 增 `CenterAnchored`，`PreparationSession.WeaponDefinitionsEquivalent` 与 `WeaponInstanceProfile.ApplyTo` 同步。
- 内容包四项语义迁移（真实内容驱动，非 fixture）：
  1. `w17 铁胎弓` → 中心格滑块（射程 5、形式宽度 3、Enemy）：弓箭群攻滑块。
  2. `sk_sig_c08 落日` → 陨石撞击（射程 5、宽度 3、Both 友伤、`requiresOccupant=false` 空格施法）。
  3. `sk_sig_c03 裂地` → 大剑射线（射程 4、宽度 1、`centerAnchored=true`、`canSelectTargetsBehindUnits=false`），首个受影响敌人截断。
  4. `sk_role_hidden 金针渡厄` → 己方范围治疗（射程 2、宽度 3、Ally、AllowSelf），自身格 0 可被覆盖。
- 校验收口：`ContentValidation` 拒绝 `Single + RequiresOccupant=false`（空格施法只适用于 Group/Random）；`SkillPowerTierResolver.Validate` 与 `ContentValidation` 均按 `EffectiveAffected` 同口径。
- 拓扑线序与射线：`BattlefieldLayout.Step/Ray` 优先取坐标相邻格（连续 Cell 编号，对应相对偏移轴），坐标不连续时退化为按已声明邻接线序步进；`ResolveCells` 与 `AuthorityActionCandidates.PatternAnchors` 统一走 `Step`；射线从施法者沿方向放射至模式最远覆盖格（含中间未落入 Width 窗口的格，尸体与非受影响单位不挡刀）。`AuthorityActionCandidates` 的中心格模式候选 `TargetUnitId=null`，避免把锚点占位者误当作被选目标而拒绝射线穿空格/友军。
- 通用战场概念：`BattlefieldDefinition.ConnectedLinear(p0, p1)` 支持任意长度/非对称且中线连通的直线；`HostConceptCatalog` 追加 `connected-1v1 / connected-3v3 / connected-4v5 / connected-5v5 / connected-1v5` 五个已注册概念并在能力描述中显示「跨侧连通 是」，保持「按 id 选已注册概念、不开放前端自定义规则」裁定。
- UI 文案与接口：`combat-semantics.js` 的 `describeSkillTier` 对治疗也输出模式语义；`battle.js`/`domain.js`/`preparation-editor.js`/`battle-composer.js` 对 Width=1 的中心格锚定、友伤与射线阻拦同样展示；`WeaponCompiler` 增 `ToProjectedWeapon(WeaponDefinition)` 单点编译入口。
- 回归新增：`ContentPatternMigrationTests`（真实内容包编译）、`TargetingPatternTests` 增 3 项（显式 Center Width=1 射线、Ally 覆盖自身格、非连续 Cell 拓扑步进）、`BattlefieldConceptTests` 连通直线、`ContentToolV2Tests` 模式 JSON 往返、`ConceptSelectionHttpTests` 4v5 概念选择、`Format.test.mjs` 中心格锚定与治疗文案。
- 验证：build 0/0；10 项目 1230 项全绿；Node 42/42；两套浏览器 E2E 全绿；ContentTool validate 2.12.0 / version 2.13.0。
