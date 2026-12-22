# ADR-0023：订单即技能——内容绑定的战斗效果、角色自带订单的合法性与交付后结算（接缝④）

- 编号：ADR-0023
- 状态：已替代（见 ADR-0031；历史决策保留，不再作为当前技能系统实现规范）
- 日期：2026-12-19
- 决策项：接缝④“订单=技能”的语义与工程边界
- 上游/依据：`交接文档/21` §④（188–201 行）；`docs/07` §6.3；`docs/44` P0-4；`docs/46` §6；`docs/09` 的既有已接受边界；用户 2026-12-19 指示进入④，要求“先 ADR/设计，再失败测试，再实施”
- 影响面：内容包只接受 2.4.0（订单显式引用技能；规范哈希会变化）；Characters 内容校验/工具；Kernel 订单动作；Authority 订单端口与只读投影；Contracts（订单技能说明，API 升 `0.1.0-preview.5`）；Host 表现层与测试；不修改 `v3/`、旧原型、已接受的 ADR-0021/0022 规则
- 替代/被替代：被 ADR-0031 取代；原历史实现仍在 ADR-0022 的事务边界内工作。不是新的时间规则，不授权持久化、并发、联机、⑤信息边界或⑥分支树

## 1. 背景与问题

现行代码把订单的能力、资源和战斗收益分成三截：

1. `content/base.v2.json` 的 12 个订单只有 `type`、`requirements`、`difficulty`；6 个 `SkillDefinition` 只被旧的武器类别技能读取。订单与技能目录没有任何引用关系。
2. `CombatOrderAction` 的合法性先过全局 `KernelCapabilities.CombatOrder`，再问 `IOrderActionPort` 资源是否可执行；`Resolve` 只调用 `ExecuteOrder` 并发出 `OrderActionResolved`，不造成 HP 变化，也不检查订单的 `Delivered` 结果后才做什么。于是“完成订单”占掉交战锁与行动，却没有战斗收益（`docs/44` P0-4）。
3. `CombatSkillAction` 已有一套被 G2 唯一 `Simulate` 验证的伤害/治疗与 Single/Group/Random 目标规则，但它按当前武器类别选技能并消耗当前武器，和订单是两套东西。Authority 构造 `KernelMatch` 时没有传入任何技能表；Host 的订单按钮也就只能是空转资源宏。

接缝④要回答的是：玩家为什么要在战中用一次行动做订单。本文把答案收窄为**订单本身携带一个可结算的战斗技能**：消耗自己角色域里积累/转化的资源完成订单后，把绑定技能的既有目标规则与伤害/治疗效果落到合法目标上。订单不再是单纯把罐转换成资源读数。

### 1.1 约束

- 内容驱动、禁止硬编码订单/角色/技能对应表：绑定属于内容数据，运行规则只解释 `SkillDefinition` 的已有语义。
- 唯一决策/预览/执行仍走 Kernel 的 `Simulate` 与 `CheckLegality`/`Resolve`；不得为订单另起一套目标选择或伤害逻辑，不得绕开 ADR-0008 的 G2。
- 订单合法性必须落到**行动单位自己已安装、启用且可执行的订单模块**上，不得只靠一张与角色无关的全局能力注册表。
- 交付/转换与技能效果仍是同一次公开 `SubmitPlan` 的提交内容，必须共享 ADR-0022 的域级分叉事务；拒绝步/异常零副作用，正常终局结果仍是提交事实而非回滚。
- Authority/Characters 的规则归 Authority；Kernel 不引用 Characters；Contracts 不引用领域类型；不得改 `v3/` 或旧原型。
- 数值平衡是暂缓阶段（DQ5/DG5）；本片只接线既有 6 个技能，不改其数值，也不声称给出最终配平。

## 2. 待确认的设计提案

### 2.1 内容 2.4.0：订单显式引用技能，不新建第二套效果表

1. `OrderModuleDefinition` 增加必填的 `skillId`；它必须指向同一内容包 `skills[]` 中存在的 `SkillDefinition.Id`。缺失、空串、未知引用都是内容校验错误（建议错误码 `order.skill.required` / `order.skill.unknown`）；不得用 `difficulty`、`orderId` 或代码里的 switch 推算效果。现有 30 个角色的 `world.order` 内嵌条目只使用 12 个不同的 `definitionId`（同一 `definitionId` 被多个角色复用表示订单定义相同）；校验还须要求相同 `definitionId` 的所有条目具有相同 `skillId`，否则报 `order.skill.conflict`，不靠列表顺序选一个。
2. `ContentPackV2.SupportedContentVersion` 升为 `2.4.0`；`content/base.v2.json` 的 `contentVersion`/`version` 同升。旧 2.3.0 明确拒绝，不做静默兼容。JSON 往返、规范哈希、内容工具/平衡摘要与 Host 元数据都必须随规范内容更新。
3. **首版映射建议**（仅为让既有技能接上订单的内容绑定；不是平衡终稿，接受后可只改内容数据调表）：

| 订单 | 难度 | 引用技能 | 结算语义（沿用现有数值） |
|---|---:|---|---|
| order.01 / order.07 | 1 / 2 | `sk_axe` 力劈华山 | 伤害 5；敌方单体；射程 1 |
| order.02 / order.08 | 2 / 3 | `sk_sword` 剑气纵横 | 伤害 3；射程 2 内全部合法敌方 |
| order.03 / order.09 | 3 / 4 | `sk_dagger` 点穴疗伤 | 治疗 5；友方单体（允许自己）；射程 1 |
| order.04 / order.10 | 4 / 5 | `sk_spear` 一枪破阵 | 伤害 4；敌方单体；射程 3 |
| order.05 / order.11 | 5 / 1 | `sk_bow` 万箭齐发 | 伤害 2；射程 5 内全部合法敌方 |
| order.06 / order.12 | 1 / 2 | `sk_hidden` 漫天花雨 | 伤害 3；射程 4 内随机至多 2 个合法敌方 |

4. `SkillDefinition.Category` 对**订单动作**只是目录文本，不是装备资格条件：订单资格来自角色自带订单模块，一个角色可持斧锤/长兵但完成订单施放的就是其订单所引用的技能效果。订单不会因为当前武器类别不同而换效果。武器类别技能（`combat.skill`）仍保持现有的类别选取 + 消耗当前武器语义，本片不改它的数值或资格规则，也不把它自动授予 Authority 对局。
5. 当前每个角色套件恰好内嵌一个订单，因此选角色/选编成即选到该角色唯一绑定技能；本片**不新增**“每角色多张可换订单牌”的卡池、角色外技能或免费混搭。准备阶段应展示角色绑定的订单技能名称与摘要作为信息；若将来要让玩家在多个订单中选，应另立内容/编成 ADR，而不是本片暗塞一套构筑系统。
6. **对上游措辞的范围解释（请一并确认）**：`交接文档/21` §④ 写“战前编成住选订单（= 技能表）”与“把技能效果按目标规则落到对手”。本提案把前者落为“当前每个角色唯一内嵌订单，选角色即选该订单技能”，不声称已有多订单选择；把后者按已接受的 `SkillDefinition.TargetSide`/`AllowSelf` 规则实现——伤害订单落到合法敌方，治疗订单落到合法友方（可含自己）。如果用户期望独立订单选择或以“只能打对手、不能治疗”为硬要求，应先改本 ADR 的范围/规则再实施。

### 2.2 订单动作：沿用同一动作 ID 与技能目标规则

1. 动作仍为 `combat.order`、仍占 `Combat` 锁、仍以 `OptionId` 指定自己已安装的订单模块、以不透明 `OptionVersion` 携带当前读数令牌；不新建第二套线协议 action id。行动是否消耗沿用现有动作管线；订单动作**不消耗当前武器**，也不会因释放技能而揭示/替换后备武器。
2. 在订单资源预览为 `Feasible` 后，按绑定技能的 `TargetSide` / `TargetMode` / `Range` / `AllowSelf` 复用 `ActionTargeting` 与 `ActionContext.ApplyDamage/ApplyHeal`：
   - `Single`：必须有 `TargetUnitId`，用现有 `ValidateSingleTarget` 判断不存在、已死、敌我、自己、射程；
   - `Group`：不得带目标；至少有一个合法目标，结算全部当前合法目标；
   - `Random`：不得带目标；至少有一个合法目标；执行时用现有确定性随机源与 `RandomResolved` 事件抽取至多 `MaxTargets` 个合法目标（不重抽、不替换），每种效果逐目标走同一伤害/治疗实现。
3. 资源拒绝码的既定优先级与读数/可行性规则保持（选择缺失、无订单/未授予、不可用、读数缺失/过期、不可行仍按现有映射）；在资源侧通过之后做目标规则校验，非法目标在提交时拒绝且零HP、零资源、零行动状态变化。执行时的重新验证/跳过仍遵守现有 `ActionSkipped` 语义。
4. **只有 `OrderActionOutcome.Delivered` 才产生技能效果**。真实执行先调用订单端口完成/尝试资源交付或转化，再检查其结果：`Delivered` 时先发出既有 `OrderActionResolved`，随后按目标规则产生 `DamageDealt` / `Healed` / `UnitDied` / `RandomResolved`（随机的情况）等既有事件；`Failed` / `Aborted` / `Blocked` / `LimitReached` / `Cancelled` / `Faulted` 仍是正常提交的终局订单事实，保留其既有资源、事件与该步的已执行/已消耗标记，但**不施加技能效果**，更不能把终局结果误当异常回滚。
5. Preview 仍先通过 `IOrderActionPort.PreviewOrder` 做资源只读预检；可行时在 clone 上记录既有 `PreviewEffectKind.OrderAction`，并按同技能规则记录 `Damage`/`Heal`/`RandomChoice` 预览。Preview 不得执行订单宏、写域、取随机数或发真实事件；Random 只显示候选/不确定，不承诺随机中奖对象。实际执行若终局不是 `Delivered`，预览曾展示的理想效果不追溯生效。
6. 订单技能与武器类别技能的共享只限效果/目标计算：前者支付资源、不消耗武器；后者按武器类别取技能、消耗当前武器。不得把订单技能误放进 `ctx.Skills` 按武器类别查找，也不得把源技能目录已有的类别字段当订单可使用的前提。

### 2.3 合法性来自角色自己的订单构造，而不是全局开关

1. `combat.order` 不再以 `KernelCapabilities.CombatOrder` 的全局 `CapabilityRegistry` 注册表作为授予来源（不再声明该 `RequiredCapability` 门槛；公开常量可保留作兼容标识，但不是授权依据）。是否拥有订单技能由行动者**自身角色域实际安装、启用、生命周期允许且读数当前**的订单模块决定；`IOrderActionPort` 的预览/执行已经按行动者自己的 `CharacterDomain` 检查这些条件。
2. 为了把资源预检、技能描述和执行后的效果统一起来，扩展 Kernel 侧的订单端口返回值（中性 `OrderSkillProfile`/`OrderSkillSpec`，仅含效果/目标/数值等原始字段，不引用 Characters 类型）：`Preview` 返回该订单实际绑定的技能读数，真实 `Execute` 结果同时带回同一绑定；由 Authority 的订单桥从行动者域里订单模块的定义和已验证内容包映射，Kernel 不查全局内容表，也不从其他单位的订单借描述。未安装/无绑定的模块表现为 `OrderUnavailable` 类拒绝，不产生效果。
3. 角色编成/套件仍是订单模块的单一来源（ADR-0021）：生产过程、工作台、订单本就由角色自带套件创建。`Baseline`/固定 PvE 夹具若要保留旧 `combat.order` 行为必须给它自己的订单定义也补一个合法技能绑定；不能偷偷回退到全局授权。其他动作的全局能力语义不在本片重写。
4. 本片不引入卡池、冷却、次数、跨回合持久性、难度到威力的公式或其他 Q3/Q5/Q11 新语义。重复执行同一订单仍受 v3 的资源/生命周期规则约束；它作为技能是否每个世界 tick 自动回满等不作新承诺。

### 2.4 投影、准备与 Host 表现（仅到让玩家可识别、可选择目标）

1. 订单技能公开的是效果/规则元数据，不公开对手私有资源。拥有者视图的 `ReadoutProjection` 增加可选的只读订单技能描述（如名称/效果/目标侧/目标模式/射程/数值/最大目标数/是否允许自己）；没有绑定的旧夹具可为空。Contracts 只加原始枚举/字段，不引用 Characters 类型。
2. 准备阶段选角列表与战斗中的拥有者域显示“角色绑定的订单技能”名称/效果摘要，让选角色时就能看到其订单=技能；**不**新增一个独立的订单选择步骤。准备提交/揭示流程及私有边界沿用 ADR-0021。
3. Host 的订单按钮从拥有者读数取得技能描述：Single 需要让玩家选择合法目标后发送带 `TargetUnitId` 的 `combat.order` 草稿步骤；Group/Random 不发送目标。目标是否合法由 Kernel 重验，UI 只做提示。真实 `Delivered` 后的事件流应显示既有 `OrderActionResolved`、伤害/治疗/死亡/随机事件；非 Delivered 明确显示未产生技能效果。
4. 这是 ⑥ 的最小可用表现，不做分支树、完整动画/教程、多订单牌选择器或联网。

### 2.5 与 ADR-0022 事务和回放的关系

1. `SubmitPlan` 内的真实订单执行及随后对 Kernel 候选 HP 等的技能效果仍发生在同一 `AuthoritySession` 暂存域/候选 Kernel 中；提交时一起采纳，校验拒绝/任一层抛异常一起回退，终局结果（含未交付）按既有规则正常提交。不能把技能效果放到事务外第二次提交。
2. 新的订单技能结果只使用现有确定性 RNG/事件/动作路径；Kernel 回放日志/规范摘要必须包含足以确认技能绑定与随机结果的信息（优先通过既有的不可变订单技能端口/内容身份边界校验；若日志字段需要扩展，则按契约版本门处理，不隐式改变旧日志含义）。同一配置、同命令、同种子重放必须得到相同 HP/事件/终局。
3. 内容 2.4 的规范哈希是运行配置的一部分；回放或草稿确认根重建出现内容/配置不一致时 fail closed，不混用旧哈希。

### 2.6 工程接口草图：不重写订单端口，绑定缺失/不一致时 fail closed

以下是让 §2.2–2.5 可落地的最小形状，属于设计说明，不是已实施接口：

1. **Kernel 中性技能描述**：新增仅供 Kernel 使用的 `OrderSkillSpec`（值/目标规则，不带类别，不引用 Characters 类型），至少含 `SkillId`、`EffectKind`、`TargetSide`、`TargetMode`、`Range`、`Value`、`MaxTargets`、`AllowSelf`。它与现有按武器类别索引的 `SkillProfile` 分开，避免把订单技能误投进 `ctx.Skills`。效果/目标计算抽成与 `CombatSkillAction` 共用的函数（例如目标合法性、应用伤害/治疗、随机选取）；`CombatSkillAction` 的武器消耗与外观语义不动。
2. **兼容地扩展订单端口结果**：保留 `IOrderActionPort` 的两个方法签名与 `OrderActionRequest` 不变；在 `OrderActionPreview` / `OrderActionExecution` 末尾增加可选的 init-only `OrderSkillSpec? Skill` 属性（默认 `null`，不改变现有位置构造调用）。Authority 的 `OrderBridge` 在 `Preview`/`Execute` 返回值上带入行动者**同一个**已安装启用订单的绑定描述。旧测试/fake 仍可构造无技能的记录，但实际用 `combat.order` 时必须由新测试显式提供合法技能。
3. **读取与校验顺序**：`CombatOrderAction` 去掉全局 `RequiredCapability`；`CheckLegality` 先调 `PreviewOrder`。资源 Readiness 非 `Feasible` 时沿用现有拒绝码优先级；只有 `Feasible` 才读取 `Skill`，为 `null` 映射 `OrderUnavailable`（没有合法绑定），随后才校验目标（Single 必须合法目标、Group/Random 禁止目标且至少一合法目标）。`Resolve` 的预览分支先记录资源预览，再在 `IsPreview` 下记录按技能规则的 `Damage`/`Heal`/`RandomChoice`，不执行宏、不取随机数；真实分支调用 `Execute` 后先发 `OrderActionResolved`，仅在 `Delivered` 时按技能执行。随机事件仍复用现有 `RandomResolved` 家族和来源标签 `SkillTarget`，不添加另一套随机实现。
4. **不变量与 fail closed**：正常 `Delivered` 必须带回与预览规则相同的非空 `Skill`。若端口声称 `Delivered` 却没有技能，或真实执行返回的技能与本次合法性检查/预览得到的绑定不一致，不能静默当作“未生效”提交：抛不变量异常，由 ADR-0022 的事务边界回退候选 Kernel 与域，随后可在草稿/拒绝层按内部错误呈现。`Execute` 不再在异常时继续发技能事件；实际 `Delivered` 后的伤害/治疗逐目标走同一 `ApplyDamage`/`ApplyHeal` 与唯一 RNG，预览不能消耗真实 RNG。
5. **内容/授权来源**：`OrderModuleDefinition`/`RoleKitDefinition` 是绑定唯一数据源；Authority 的 `CharacterDomain` 只从行动者自己（含暂存事务中的活跃域）的已安装、启用且生命周期有效的订单模块取得 `SkillDefinition`，不会按 `OptionId` 扫描别人的域或全局技能表。固定夹具/精确 mock 若走真实 `CombatOrderAction`，需实现这个端口约定；旧的无技能订单空转测试必须迁移而不是保留隐式旧行为。

### 2.7 明确不做（避免把待定语义当成已定）

- 不新增/改写 6 个技能本身的伤害、治疗、射程、目标数与武器类别效果；不改武器数值、角色 HP/ATB 数值或 v3 调度规则。
- 不做每角色多订单牌选择、订单技能商店/升级/冷却、跨回合资源经济扩展、敌方 AI 专门使用订单技能（P0 仍由人类控制器驱动；P1 基线 AI 不因此获得新决策策略）。
- 不改变普通 `combat.skill` 的归属或把其接入 Authority/Host；它保持既有 Kernel 行为与测试。
- 不新增内容/存档格式、网络一致性、崩溃恢复或投影信息边界之外的观战/隐藏披露策略。⑤⑥完整工作仍另立 ADR。

## 3. 考虑的替代方案

### A. 给每个订单新写一份效果（12 个新 OrderSkill）并替代技能目录
- 描述：在订单定义里直接内嵌 12 组伤害/治疗/范围字段。
- 优点：订单名字与效果完全独立，长期可更自由。
- 缺点：复制 `SkillDefinition` 的语义/校验/预览/事件映射，需发明 12 组暂缓期的数值，扩大内容升版与平衡争议。
- 未选：先用显式引用复用已存在的 6 个技能与唯一效果实现；未来若要独立技能表可另立 ADR。

### B. 直接在 Kernel/C# 写死 orderId→技能/效果 switch
- 优点：改动快，无需升内容版本。
- 缺点：硬编码内容关系、绕开内容驱动和内容哈希/校验，违背 ADR-0004/0019 方向。
- 未选。

### C. 继续用全局 `CapabilityRegistry` 或“开放全部订单”授权，只补效果
- 优点：不碰能力门与现有测试。
- 缺点：订单可用性与角色自带构造脱节，任何单位都可选不存在的订单名；没有兑现“合法性来源落在角色自身构造”。
- 未选：合法性必须来自行动者自己的真实订单模块；全局注册表只保留为其他动作的既有设施。

### D. 只要调用过订单端口就施加效果，不看终局 Outcome
- 优点：实现简单，预览/执行更一致。
- 缺点：`Failed`/`Cancelled` 等终局仍造成伤害，违背“先完成资源交付/转化，再落效果”，让失败结果与交付无区别。
- 未选：必须 `Delivered` 才触发；终局结果仍正常提交。

### E. 新动作 ID / 新推演引擎处理订单技能
- 优点：可与旧 `combat.order` 隔离。
- 缺点：重写行动、锁、预览、草稿、审批与通信映射，引入第二套规则与双轨契约。
- 未选：仍是同一 `combat.order`，扩展目标的技能规则并共享 `Simulate`。

## 4. 后果、风险与取舍

### 积极

- 订单终于有可观察的战斗收益：行动+资源→订单结算→条件性伤害/治疗；占交战锁成为真实取舍。
- 订单与武器类别技能共享一套目标与效果计算，不新增并行规则引擎；内容作者通过 `skillId` 可调整订单联动，而无需改代码。
- 合法性由行动者实际角色构造决定，0 资源或没装/禁用的订单自然被既有预览拒绝，无法借全局能力空转。

### 代价/风险

- 现有内容 2.3 的所有测试夹具、工具输出、哈希、回放 golden 都要迁移；旧订单测试中原本“只产出事件不改 HP”的断言将改变，需要说明更新。
- 现有固定 Host PvE 夹具的合成订单没有内容技能，必须补绑定；否则旧 `combat.order` 测试会按新语义失败，这反映的是有意移除无技能空转，不是偷偷特判。
- 订单动作现在按技能规则要求 Single 目标，Host 若仍发送无目标步骤会被明确拒绝；需同片适配最小 UI。Group/Random/Heal 的展示必须与 Kernel 目标规则一致。
- 初次绑定只是数据提案，可能不平衡（例如低难度高伤、治疗订单的资源效率）；由内容调表/后续 DG5 处理，本 ADR 不声称数值定型。
- 保留每角色单订单使“选订单牌”的构筑深度有限；这是对现有 2.3 内容的诚实范围，不暗中宣称已实现多牌构筑。

## 5. 实施顺序（用户确认本 ADR 之后）

1. **先写失败测试（红）**：内容 2.4 的引用成功/缺失/未知/旧版本拒绝与序列化；Kernel 订单目标规则、Delivered/未交付分叉、不耗武器、预览、随机确定性/回放；Authority/Host 端到端私有订单技能读数和目标提交；旧事务回归。先观察测试因功能缺失而失败，不先改生产。
2. **内容与领域**：2.4 schema/JSON/codec/校验/工具/平衡摘要/哈希，`SkillProfile` 等共享转换；Authority 订单桥绑定。
3. **Kernel**：`OrderSkillSpec` 中性描述、目标复用、交付后效果、预览；增强回放配置/验证；调整旧的订单动作测试与夹具。
4. **Authority/Contracts/Host**：只读订单技能投影（必要时 API `0.1.0-preview.5`）、准备界面显示绑定技能、订单目标选择与草稿提交、事件流表现。
5. **验证/文档**：Debug/Release 全量 `verify.bat --no-pause`，旧原型 79×2 不变，记录新增 Fact 数与真实浏览器/HTTP 观察；实现完成后写 `docs/48`，同步 `09`/`README`/ADR 状态/根说明/交接记录。未确认前本文保持待评审，不写生产代码。

## 6. 验收标准（实施后以实测为准）

- 内容：2.3.0 被拒；2.4.0 12 个订单全部有有效同包技能引用；缺失/空/未知/对非技能 id 的引用被结构化拒绝；规范哈希/工具输出/元数据一致更新；既有 6 技能数值未改。
- Kernel：持有合法绑定的行动者可用 `combat.order` 按 Single/Group/Random/Heal/AllowSelf 规则预览与结算；Delivered 伤害/治疗数值、目标集合、事件序列、确定性随机与重新回放一致；所有非 Delivered 终局不改变 HP/不产生 Heal/Damage、不留非法技能事件且该步正常执行/消耗的原有语义保持；不消耗武器/不揭示后备。
- 端口 fail closed：合法订单的资源预览/执行结果携带同一绑定；`Delivered` 缺绑定或前后绑定不一致不能被当作正常未生效终局，需触发可回退的显式错误；预览无真实 RNG/宏执行。
- 角色构造授权：无订单/未启用/禁用/生命周期拒绝/其他单位订单选项不可用；删除对 `CombatOrder` 全局能力的依赖验证仍成立；普通 `combat.skill` 行为不回归。
- 事务与边界：已接受草稿前缀预览/回退/确认通过 G2/Authority 同一路径；异常时域与 Kernel HP 连同订单结果一起回滚；所有拒绝步骤零副作用；确认后公开/私有投影和事件正确；对手/观战无新增私有信息泄漏。
- UI：真实 Host 可从准备界面看到绑定技能，Single 订单可选合法目标并提交；Group/Random 无需目标；`Delivered`/非 Delivered 用户可辨，草稿确认前 HP/公开事件不提前改变；无头浏览器与 HTTP 实测。
- 全量质量门：Debug/Release 所有既有程序集与旧冻结原型通过，0 warning/error；不修改 `v3/`、旧原型、已接受的 ADR-0021/0022 条款；记录实测计数而非预先写入结果。

## 7. 相关决策/文档

- [ADR-0022](ADR-0022-transactional-order-and-tick-event-boundary.md)：动作/域效果的事务边界与历史守卫（本 ADR 在其内追加订单技能效果，不改它）。
- [ADR-0021](ADR-0021-s1c-content-driven-roster-and-authoritative-preparation.md)、[ADR-0020](ADR-0020-next-content-v2.1-role-weapon-skill-catalog.md)：角色自带完整构造、内容 2.3、准备编译。
- [ADR-0008](ADR-0008-unified-action-simulation.md)：唯一动作推演；[ADR-0004](ADR-0004-fact-taxonomy-and-anti-hardcoding.md)：内容与反硬编码。
- `交接文档/21` §④目标；`docs/46` §6 的待定语义警示；实现与实测记录只在确认并实施后追写。

## 8. 实施追记（2026-12-19，已实现并全量验证）

- 上文“待确认的设计提案/未确认前保持待评审”等是提交评审时的历史文字；本 ADR 已由 ADR-0031 替代。当前技能实例、多个订单方案与统一执行模型以 [ADR-0031](ADR-0031-skill-instance-owned-order-plans-and-unified-skill-execution.md) 为准。
- 已落盘范围与本 ADR §2 一致：内容 `2.4.0` 的 12 订单→6 技能显式绑定；Kernel 的 `OrderSkillSpec`、统一目标/伤害/治疗、仅 `Delivered` 生效、预览不耗 RNG、同一订单端口；Authority 从行动者自己的启用订单解析绑定并只读投影；Contracts `0.1.0-preview.5` 的技能描述；Host 的准备技能提示、Single 目标选择、Group/Random 不送目标、事件流仅对自己拥有的域附技能名并对非 Delivered 标明“未产生技能效果”。
- 全量 `verify.bat --no-pause` exit 0：next **840/840 × Debug/Release**（Kernel 94、Characters 32、Authority 47、Host 10；其余不变），旧原型 79×2；内容哈希 `2c96d4de…d192f`，30 角色/18 武器/6 技能/12 订单；真实 Headless Edge 实测走通 P0 三选角→交接→P1→揭示→真实战斗→按待行动单位推进→`combat.order` 草稿追加（含 `sk_axe` 力劈华山目标4）→回退/取消/确认与公开 HP/事件变化。
- 未做且未声称：多订单牌/独立选牌界面、冷却或跨回合经济扩展、敌方基线 AI 专门选择订单技能、武器类别技能的 Authority/Host 接入、⑤信息边界、⑥完整分支树、持久化/并发/联机、数值调优。③未纳入的装配/管理命令仍保持事务外，按用户指示记录待以后，不在本片补。
