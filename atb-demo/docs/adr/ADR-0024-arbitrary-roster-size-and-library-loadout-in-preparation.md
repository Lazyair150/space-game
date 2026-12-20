# ADR-0024：任意上场人数与库式整备——内容 2.5.0、按席位可变的动态几何与编成期冻结配置

- 编号：ADR-0024
- 状态：已接受（2026-12-20 用户 m12168 最终裁决；先写红灯测试再实施）
- 日期：2026-12-20
- 决策项：任务 A“任意上场角色数”、任务 B“工作台更换／生产器配置／订单区订单配置”及诊断中提请裁决的三项内容冲突
- 上游/依据：用户 2026-12-19 新任务（两件事同一目的：验证内嵌 v3 是死库还是可操作活系统；先诊断，再实现）；`atb-demo/docs/49`；`docs/40`；`交接文档/24`；已接受 ADR-0001–0023
- 不变量：不修改内嵌 v3（`AtbDuel.ResourceWorld.*`）或旧原型 `atb-demo/src`；不修改 6 技能及 18 武器的数值；不改变接缝③事务、接缝④“仅 Delivered 生效”；不撤已接受的历史结论
- 预期影响面：`next/content/base.v2.json` 升 `2.5.0`（只接受 2.5.0）；Characters 内容/校验/域构造；Kernel 公共入口与几何；Authority 准备、编译、订单桥接相关适配；Contracts/API 预期升 `0.1.0-preview.6`（快照随实现同步）；Host HTTP/UI/投影；各测试程序集。**已落地：内容 2.5.0、API `0.1.0-preview.6`、next Debug/Release 各 852、旧原型 79×2、真实 Host HTTP + headless Edge；实施追记见 §9，落地记录见 `docs/50`。**

## 1. 背景与已确认方向

### 1.1 任务与已确认边界

1. 任务 A：双方仍为两方，**每方各自选择 1..上限 名角色，不要求两边相等**（1v2、3v1、2v2 等）；上限来自内容池与每方格子容量，而不是一个固定三席数组。角色/武器不可在同席重复，格位不可冲突；单位身份与重放在任意数量下稳定。必须检查席位/格位/编成槽/单位编号/开战编译，角色个体（角色+武器+自身资源世界），武器装配是否随个体，V3 每单位资源世界及 world/workbench/jar 身份/tick/重放。
2. 任务 B：把原 Web+v3 三项配套配置的**功能语义**在 ATB 自己的 Authority/角色域/资源世界内重建：更换工作台、配置生产器、配置订单区订单；不是搬运 `JarSystem.V3.Web`。验收是玩家在编成→战斗流程中真的能操作，配置结果影响真实生产、转化、订单交付/技能；UI 对三项配置与人数变化都有可见、可辨读数，细节不低于原型并满足 `交接文档/24`。
3. 用户已裁决三项内容冲突：
   - **技能/订单基数**：保留 6 技能、12 订单；每张订单实例恰绑定一个技能；一个技能可被多张订单引用，不要求双射，不新造技能、不删订单。后续用户 m12168 最终明确：**技能库与工作台库都是独立目录，每个库条目对应一个真实技能/工作台定义；技能↔订单是映射关系，不规定基数**。
   - **强度/难度**：按 `Difficulty = Skill.Value` 重算 12 张订单的初始难度；Skill.Value、需求、技能效果等不改；这属于用户授权的元数据迁移，不违反“不改既有技能/订单数值”。
   - **资源液性**：由当前双液改为角色只接受自己对应的那一种液体；这会改变域/内容/测试/文档，是本次授权的规则迁移。
4. 用户 m12168 已对整份裁决做最终确认，并授权“写入 ADR 后不必再等我确认，可直接进入实施”。本 ADR 以下正文保留提案推导，但 **§8 的最终裁决覆盖正文中较早的收窄表述**：配置只在 Preparing；三项整备完整对等（允许 0/拆卸/清空、生产器可多实例/暂停/恢复、订单可新增/删除/多订单、工作台可增删/换槽/编辑）；技能与订单为灵活映射，交付仍只在 Delivered 后触发。

### 1.2 已核实的事实（诊断，不是待实现功能）

- 已坚实：每单位有自己的 `CharacterDomain`/资源世界，`V3WorldOptions.WorldId` + `ResourceWorldIdentity.Derive` 为 world/workbench/jar 身份提供派生；Kernel 单位/ATB/HP 与 18 武器定义总体不依赖固定三席；`CharacterDomain` 已支持多个模块实例的 Create/Install/Uninstall/Enable/Disable，Producer 循环、暂停与交付实际生效；`V3DomainBackend` 的工作台安装/移除实际调用 V3 `CreateWorkbench/AttachWorkbench/DetachWorkbench`。
- 真硬编码/缺口：`PreparationSession` 固定 2×3、`UnitId = seatIndex*3+slotIndex+1`；`KernelMatch.Create` 固定 cells 1..6 与半场；`TimingReconciler` 固定每方三目标；Host JS/HTTP 多处写死三人；`ContentRuleset` 同时有 `cellsPerSide` 与 `unitsPerSide`。内容 2.4 的角色仍把唯一 producer/workbench/order 嵌在 `RoleWorldConstructDefinition.World` 中；运行时没有“库/实例配置”这一层，也没有编辑已创建域模块定义的 API。模块装配原语是直接改域、位于公开战斗事务之外，不能当作战中对局操作。
- 域/资源现状：`CharacterDomainSetup.ForRole` 默认资源区接受 `[Yin,Yang]`；角色默认生产器输出液、订单需求液全与角色液一致，但 `wb.main.wood` 的默认 acceptedLiquids 为 `[Yin,Yang]`，是单液迁移必须规整的例外。V3 工作台只有 `Main/Secondary` 两槽，现有三张库模板都是 `slot=Main`。

## 2. 已裁决设计（正文方案；以最终裁决与 §8 为准）

### 2.1 内容 2.5.0：目录库与角色默认引用分离

1. **提升一级为“库 + 角色引用默认”**。`CharacterContentPack` 顶层包含：
   - 既有 `weaponCategories`、`weapons`、`skills`、`shapes` 等目录；
   - 新顶层 `producers[]`、`workbenches[]`、`orders[]`（只读目录模板；分别从 2.4 中按 `definitionId` 去重抽取：10 个生产器模板、3 个工作台模板、12 个订单模板；每类内部定义 ID 唯一）；
   - `roles[]` 只保留角色核心：`Id/Name/MaxHp/BaseTick/WeaponCategories/World/Persona`，其中 `World` **只含个体世界内禀** `(Shape, Liquid, ResourceZoneInitialCapacity)`；另加 `Defaults` 引用 `(ProducerId, WorkbenchId, OrderId)`。角色不再拥有/内嵌库定义；30 个原有角色、10/3/12 个默认引用迁移后默认编成的 ID、核心数值和效果不变（仅下述明确授权的难度与单液规则变化）。
2. **Configured copy（整备实例）是唯一进入运行时的东西**。模板不是运行时对象：玩家在编成里把模板选为某单位的整备配置，产生带固定模板 ID 的命中值 `DefinitionId`（锁定后不再可变）的 configured definition，再编译成真实 `ProducerModuleDefinition` / `WorkbenchModuleDefinition` / `OrderModuleDefinition`。模块实例仍由 `CharacterDomain.Create*/Install` 成为真实对象；内容校验/值域沿用既有规则。模板层不持有运行时状态，不影响其他单位/其他副本。
3. **每个单位对同一模板最多一个实例**，但可同时拥有多个不同模板；这样“多实例”无需客户端 GUID，身份由内容 ID 唯一决定，也无需任意 C# 上限。工作台另有“最多两个已安装、槽位 Main/Secondary 各一个”的物理约束（库模板的 `slot` 移为整备实例的放置字段；默认 Main，可改 Secondary；不改变 V3 的语义与后端接口）。生产器与订单各允许 0..库大小的不同模板。
4. **技能库与订单关系**：顶层 `skills[]` 保持 6 个现有定义，是订单技能绑定的唯一来源。`orders[]` 保留 12 张模板的 `type/requirements/defaultSkillId`；初始 `defaultSkillId` 沿用已接受的 2.4 绑定，不新增/删除技能。整备时玩家可新增任意订单卡模板，并可为该 configured order 从 6 技能中改选绑定；每个订单实例始终恰有一个 `skillId`，多张订单可指向同一技能。`Difficulty` 不作为自由输入：它恒等于该技能 `Value`，由服务端重算/校验；改变所选技能会随之改变难度。这样既保留初始映射，也真正让玩家“从库选技能”。
5. **单液规则落到配置校验**：角色域的资源区接受液变为仅 `[role.Liquid]`；任何 configured producer 的产出液、工作台 `acceptedLiquids` 与 `storedLiquidType`、订单 `requirements[].liquid` 只允许角色该一种液，其他液值以结构化拒绝码 fail closed；工作台模板的宽列表在整备/编译时规整为角色单液（例如木工作台给 Yin 角色只用 `[Yin]`、给 Yang 角色只用 `[Yang]`）。这不是把 `wb.main.wood` 的初始液强行改掉，而是消除“域只接受一液、安装件却声称接受两液”的矛盾。形状仍按各定义/角色能力校验。
6. `ContentPackV2.SupportedContentVersion` 与基础包 `contentVersion/version` 同升 **2.5.0**，旧版明确拒绝；规范哈希、ContentTool validate/balance/enumerate 与 Host 元数据一起更新。`ruleset` 仍提供 `cellsPerSide`、`weaponsPerUnit`（首版仍 2）、`orderSchedulerBudget` 等；**`unitsPerSide` 不再是固定上场数**（从当前规范删除，或若为兼容保留只读则由 `cellsPerSide` 派生一个最大值别名；不得再作为人数限制）。Kernel/Authority/Host 不出现写死的“3”。

### 2.2 任务 A：每方 1..CellsPerSide，半场几何参数化

1. 设规则几何 `C = ruleset.CellsPerSide > 0`、`W = ruleset.WeaponsPerUnit`（首版 2）。每方 rosterCount 各自独立选择，`1 <= count <= C`；同时受内容池约束：同席角色唯一、主/副武器不得相同且同席所有已选武器不得重复、角色武器类别许可；因此可实际上限还受角色数及可用武器对限制，但规则格容量是硬上限。双方可镜像同角色/同武器（沿用 ADR-0021 同席唯一、跨席允许）。不允许重复角色/重复武器/格子冲突；每方至少一人。
2. 单方所有格为 `seatIndex*C + localCellIndex + 1`（seatIndex P0=0、P1=1；localCellIndex 0..C-1），双方各有 C 个专属格，互不重叠。上阵名额是自有的密集槽 `slotIndex=0..count-1`；**单位身份固定为 `unitId = seatIndex*C + slotIndex + 1`**。所以 P0 1 人、P1 2 人时 P0 仍为 unitId1，P1 仍为 unitId C+1、C+2；任何一方减员不会重编号对手或自己的保留前缀。减少人数只截掉尾部槽（要求尾部空或同时有清晰规则清掉；不允许借改人数静默重排中层身份），增加人数补空槽并仍从同席位/默认配置开始。`slotIndex` 是 UI 的槽，`cell` 是格位，二者不能混同；格位只要求属于己方且本席不重复。
3. `KernelMatch.Create`/`KernelRuleset`（或等价的公共几何入参）、`AuthoritySetup`、`PreparationSession`、Host 的投影/API/DTO/JS 都从同一 `C` 派生：公开合法格列表、距离、初始位置/行动调度目标、同席/半场校验、准备槽上限。`TimingReconciler` 不再写死 `{3,2,1}`/`{4,5,6}`，改用几何 helper 生成每方全部己方格；无角色/已死/未上阵格不参与。Kernel 仍不引用 Characters 类型；几何是 Kernel 的普通值对象/整数入参，不从 Host/内容 JSON 隐式读取。
4. 编译：`PreparationSession.Compile()` 仅对实际 `count` 个有效槽生成 `AuthorityUnitSetup`（unitId 按上式），仍沿用 P0→P1 锁、全席补齐才可锁、翻开只公开真实上阵槽，不存在的槽不占位、不出现在视图；动态 `Domains` 与投影列表长度随实际单位数变化。回放/导出日志记录几何 C、真实单位初态/编成配置与顺序；同配置+多单位数+种子重放 hash/事件/终局稳定。未上场内容不构造域、不参与 tick/生产/订单/AI。
5. 编译后的 `CharacterDomainSetup` 不再从 role 抓唯一模块，而由角色个体 `(MaxHp, BaseTick, Shape, Liquid, ResourceZoneInitialCapacity)` + 该槽 configured definitions 构成。每单位仍一个独立 CharacterDomain/自己的 V3WorldOptions.Resources/身份；增减人数=增删完整独立个体，共享的只有不可变内容模板；不新增“团队共享世界/库存”。

### 2.3 任务 B：编成阶段的库式整备，写入后开战冻结

**生命周期（用户最终裁决）**：三项配置只在 `PreparingPlayer0/1` 当前席位、未锁时编辑；它们进入 Authority 的同一准备状态机/`expectedRevision`，随准备会话的权威草稿保存并可修改/删除/重填，锁后不可改；`Revealed` 只读，`Compile/Consumed` 后配置成为战斗冻结初态，整局不再变更。没有战中改工作台/停开生产器/改订单的 API/UI；不把事务外的 `CharacterDomain` 管理原语暴露为玩家按钮。用户明确配置时机限定在 Preparing，战中管理属以后事项。

1. **准备视图**：每席可见自己的 `rosterCount`、`maxUnitsPerSide=min(规则可实际容纳数)`、槽位列表/动态上限、以及用于选择的公开目录（6技能/3工作台模板/10生产器模板/12订单模板，含参数与只读绑定说明）。当前席收到自己的完整 configured 草稿（含多模块列表、加入顺序/ID、是否启用）；非当前席无草稿（沿用交接遮罩与 ADR-0021 私有边界），不新增观战/全知读取。公开翻开仍只披露既有公开编成字段，不公开私有生产器缓冲等运行读数。
2. **操作与提交**：Preparation 的权威命令扩展为可设置本席人数、选择/清除槽容（角色/格位/主备武器），以及对一个槽整备的增/改/删：生产器模板添加/移除、各字段与启用状态编辑；工作台添加/移除与字段/槽位编辑；订单卡添加/移除、`type`/`requirements`/`skillId` 编辑（`difficulty` 派生只读）。每次写入带 `expectedRevision`、由 Authority 验证当前席位未锁；任何被拒命令零状态/零修订变化并返回结构化拒绝；接受即修订+1产生新权威草稿。实现可用“整槽替换（完整 configured loadout）”的原子写命令，也可用类型化增删改命令；无论哪种，UI 的增删暂停等操作都必须走正式命令而非只改本地 JSON。初始给每个已选角色带入其 Defaults 对应的一套配置（默认生产器启用）。
3. **锁定/编译**：`Lock` 时除原角色/武器/格位检查外，还重验全部 configured loadout（未知模板/字段越界/重复/hash 不匹配拒绝）；通过后只读。`Revealed` 后双方都不可改，Compile 按“工作台 Main→Secondary、生产器按模板 ID 升序、订单按模板 ID 升序”的固定顺序创建并安装真实模块；暂停的生产器先 Create/Install 再 disable，其余安装启用；生成稳定 ModuleInstanceId 与派生资源世界身份。任一安装/校验失败原子 Dispose 已建域，不留下半编译 AuthoritySession，不启动战斗。配置、角色、格位和最终模块定义/启用状态全部进入编译快照与重放配置身份。
4. **编译后语义**：生产器编辑直接改变 `CharacterDomain.AdvanceProducer` 的周期/金额/缓冲/产出与是否入世界；工作台编辑真实安装到 V3 的 Main/Secondary，容量/形状/初始液影响转化、jar/liquid 库存与身份；订单编辑真实决定订单监视器可行/成本/要求与 `Delivered` 后技能效果（`SkillId` 走既有 Kernel 订单端口，`Difficulty=Skill.Value` 进入 PlannerCost，不新写第二套技能实现）。UI 读“拥有者域模块实例/读数/私有资产/事件流”而不是模板假装生效。新增可观察事件/读数仅用于表现配置变化（如带 configured id、真实生产/转化/交付仍走既有事件/投影；不改规则数值平衡）。
5. **编译后不提供管理操作**：保留已有事务外 `AssemblyChange`/`AdminKill` 等工程原语原状并继续不纳入本片；若用户要求战中管理另立 ADR；本次三项功能以编成配置+开战真实生效验收，不把“直接调用域原语”算作“玩家能用”。

### 2.4 数据/契约/迁移草图（实施时按测试与快照定稿）

- `ContentDefinitions`：`RoleWorldConstructDefinition` 缩为个体内禀世界；新增角色 `Defaults`（三个库 ID，并校验存在且类别匹配）；新顶层目录与代码c优先的 `RoleCoreDefinition.World` 兼容属性随迁移调整；`CharacterContentPack` 列明5类库。JSON 用 camelCase、既有 canonical writer 风格；`orders[].defaultSkillId`/各 configured `skillId` 必须存在同包技能；`difficulty` 写入规范内容时等于所选技能 Value，格式改变即使同值也要 hash/快照更新。
- `ContentValidation`：模板存在/唯一、角色默认引用有效、role/persona/类别规则保留；新增 configured 校验（模板引用、每单位同模板唯一与数量、Main/Secondary 唯一、各数值范围沿用模板现有校验、liquid 规则、订单技能绑定唯一存在且难度等于 Value）；规则 `cellsPerSide>0`、`weaponsPerUnit` 等保留有效；人数/格校验在 Authority 的准备命令中执行（内容校验不把玩家选择写死）。
- `AuthoritySetup`/`CharacterDomainSetup`：从角色内禀构造接受液并注入 `[role.Liquid]`；接受显式 configured 模块列表（可空），`ForRole` 默认便利方法供既有夹具使用并生成模板默认；`CharacterDomain` 无需新增运行时“编辑定义”能力，Create/Install/Enable/Disable 已够。`AuthoritySession` 订单桥接的 SkillId/难度取自动态 configured `OrderModuleDefinition`，不缓存旧的 `role.World.Order`。
- `KernelMatch`：新增几何参数/规则入口，`ReplayLog`/规范编码/验证携带几何；Authority 将内容 ruleset 的 `cellsPerSide/weaponsPerUnit` 等传入；影响旧 `Create` 签名处同步全部测试夹具。Kernel 测试覆盖 C=1..? 多组人数组合而非只原3v3；不把 C 写死为3。
- `Contracts/Host`：扩 `/api/meta`（或只读 catalog 端点）给 WS/UI 公开只读内容库/几何/上限；准备 DTO 增加人数与 configured 槽/模块字段/目录；翻牌/战斗投影带实际人数、私有拥有者模块定义读数。API 版本 0.1.0-preview.5→**preview.6**（契约镜像/快照；若实现证明某 DTO 可兼容则仍必须同步常量/快照）。Host JS 用 CSS/JS 动态槽，不写死3；新增编成卡片：人数±、角色/格位/主备武器、工作台增删/编辑/槽位、生产器增删/编辑/暂停开关、订单卡增删/编辑/skill选择/requirements/difficulty只读；提示所有受限规则/无效选择。真实浏览器验证多于/少于3及1v2/3v1/2v2，以及配置前后读数/事件。
- 迁移默认内容：30角色 = 原30角色个体值 + Defaults指向原10/3/12模板；`orders`默认技能原12映射不变，difficulty全部改为 Value（旧值不再保留；Skill.Value不变）；`wb.main.wood.acceptedLiquids` 在多液迁移中按上述单液规则成为实例化后的角色单液；规范哈希必变。

## 3. 考虑的替代方案

### A. 在现有 3 人准备器上加“空槽/减人数”开关，保留角色内嵌唯一 kit
- 优点：改动少，能展示1v2。
- 缺点：只处理人数，不解决库/多技能/多工作台/生产器/订单配置与角色解耦；角色仍写死 kit；不验“活库”。未选。

### B. 战中直接对 `CharacterDomain`/V3 调管理 API 换工作台/停生产器/改订单
- 优点：表面更接近原 Web 运行时操作。
- 缺点：V3 定义创建后不可改；现有管理原语越过 Authority 事务、`OnWorldTickEnd`、可回退草稿、重放与已确认历史；会破坏接缝③/④且为本片新增大量未裁决规则。未选；如要战中管理另立 ADR。

### C. 以完整 Shadow AuthoritySession 重新编译来“换配置”，成功后换掉整个会话
- 优点：实现像回放重开。
- 缺点：会更换全部域/模块实例身份，旧引用失效，可能重掷行动与违背历史不可改；成本高、信息/事务边界复杂。未选：编成期配置在创建域之前完成，已足够实际生效。

### D. 保持 12 个订单与 6 技能的固定对象绑定，每个技能唯一订单
- 用户已裁决保留非双射并允许共享；若固定一对一必须造/删技能或复制定义，违反既有内容与授权。未选。

### E. Difficulty 保留旧值，另用 Skill.Value 算实际成本
- 两个真实来源会漂移；用户已明确按 Skill.Value 重算 12 订单难度。未选：单一派生规则 + 明确迁移测试。

### F. 复制整个 V3World/Web 的控制台与配置器进入 ATB
- 原 Web 配置是宿主产物，ATB 已有自己的 Authority/CharacterDomain/Readout/Prep；搬运会违反 ADR-0006/0019 并回流旧耦合。未选：只重建功能语义，用 ATB 公共面/投影实现。

## 4. 后果、风险与取舍

- 内容升级破兼容：2.4 的 `contentHash`、golden、工具/余额/元数据、测试构造与 Host snapshot 都变；按用户授权只升一次内容 schema，不保留旧2.4可加载。Skill/武器等既有数值除难度迁移外不变。
- 大量旧测试硬编码 `AuthoritySetup`/准备固定3/4名称或从 `role.World` 抓唯一模块；实施要迁移夹具到库/显式configured路径并补新测试，不能把它们删掉来过。旧固定3v3 Host测试夹具保留为测试支撑，默认 `play.bat` 仍是双人热座但人数/配置真实动态。
- `KernelMatch.Create` 是公共/内部强签名；为不改变调用者太多，可提供新 overload，但最终 production/Authority 必须走带几何重载，旧 overload 只能测试或删除；契约快照/回放 golden 必须显式接受变化，不暗改旧 replay 含义。
- V3 工作台 Secondary 槽在当前固定默认中未使用过；新增“把任一模板装到Secondary”的真实集成测试是必要风险检查，若两工作台同时改液/改变产线不按预期，则必须如实报告/修实现（不改 v3）。每单位多个生产器/多订单也会放大模块数/tick成本，应纳入Scale budget观察而不声称无限性能。
- 单液规则收敛会降低初始配置自由度并改变若干域测试预期；但这是用户授权，UI/错误提示必须解释“该角色只接受X液”。不改 v3 核心 Liquid 枚举或规则。
- 配置在编成期冻结意味着战中不能临时换工作台/暂停；这是明确取舍，避免越过尚未拍板的事务化设计。未做的战中管理将如实列入报告，不伪装成已实现。
- 订单模板的默认 SkillId 是出厂预填，玩家可在 configured copy 改选同包技能；用户最终裁决要求角色像选武器一样从库选技能/订单，不再由角色内容写死唯一订单；多个订单可共享同一技能。

## 5. 确认后的实施顺序与红灯测试

1. **先写红灯测试（严格先失败，不改生产）**：内容 2.5 库/默认引用往返、旧版本拒绝、默认内容+授权难度/单液/hash、技能共享与引用、模板/configured 校验、非法角色/武器/格/数量/槽位；Kernel 几何多组合（1v1、1v2、3v1、2v2、C 可变）与回放稳定；Authority 准备动态人数/身份/交接/锁后不可改/整备增删改/暂停/编译独立域/单液接受/异常清理；事务③与④回归。
2. **内容层**：升 2.5.0 schema/codec/校验/工具/balance/hash 与基础 JSON 迁移；更新 Characters 测试和默认夹具。
3. **Kernel 几何**：参数入接口/回放/规范 hash/TimingReconciler，运行所有既有与新增 Kernel/Scale 重放测试。
4. **Characters/Authority**：configured definitions→CharacterDomainSetup/域构造；准备命令/视图/编译/真实模块安装与运行；单液注入与拒绝；订单桥接动态读取；事务回归。
5. **Contracts/Host/UI**：版本 preview.6、契约快照/API/DTO、目录与整备 UI、动态人数布局/三配置编辑/读数/事件、响应式与原型对齐细节；真实 HTTP/无头浏览器多流程实测（<3、=3、双方不相等、添加多个、暂停/启用、改字段、移除/重加、锁后只读）。
6. **全量验证/文档**：`verify.bat --no-pause` Debug/Release、旧原型79×2、governance；实测计数/哈希/截图；写实现记录/同步 ADR 状态/`docs/09`/README/根说明/交接与记忆；不 commit，不改 v3/旧原型/既有数值及历史结论。报告逐条列真硬编码/坚实抽象/改动/测试结果。

## 6. 验收标准（实施后以实测为准）

- 每方人数可分别设1..上限；1v2/3v1/2v2等均可从真实 Host 编成→热座交接→翻开→确认→战斗中稳定行动；不存在固定3槽/6格/固定目标数组导致的错位；同席角色/武器/格唯一，跨席可镜像；unitId/重放/每单位独立域/身份确定。
- 内容 2.5 的库独立于角色；角色默认引用还原既有默认体验；6技能/12订单基数保持，初始 Difficulty 全等于绑定 Skill.Value，Skill.Value/武器/HP/技能效果不改；单液生效且配置不一致明确拒绝。
- 每个单位可真实添加/删除多个不同模板生产器/订单，可在 Main/Secondary 配最多两个不同工作台；可改定义允许字段、启用/暂停生产器、为订单选技能并改需求/类型；状态在 Authority 权威草稿/修订中、交接私有边界不漏，锁后不可改。
- 配置非摆设：实际 tick 周期/产出量/缓冲/启停影响域/资源世界读数与事件；工作台实际槽/容量/形状/液性影响转化及库存；订单实际 requirements/difficulty/SkillId 影响可行性/成本/交付与技能效果；有观察测试与 UI 读数证据。
- 接缝③事务/④仅 Delivered 生效不回归；全量 Debug/Release/旧原型通过0w0e，契约/版本/内容 hash/快照同步；UI 与原型相当且关键状态清楚；不把未做的战中管理/⑤⑥等说成已做。

## 7. 相关决策/文档

- [ADR-0021](ADR-0021-s1c-content-driven-roster-and-authoritative-preparation.md)：准备/交接/一次编译的原始固定3席设计，本 ADR 提案替代其固定人数/固定角色内嵌 kit 部分，其余隐私/锁/编译原则保留。
- [ADR-0022](ADR-0022-transactional-order-and-tick-event-boundary.md)、[ADR-0023](ADR-0023-order-as-skill-content-bound-effect-and-role-granted-authority.md)：③事务/④订单=技能；本 ADR 不改变它们，只将订单技能来源扩展为整备配置。
- `docs/49` 诊断；`交接文档/24` UI硬要求；`docs/40` 对齐清单；用户 2026-12-19 任务与三项裁决。
- 本文正文保留设计推导；已按用户 m12168 最终裁决落地，实施口径与验证证据回填在 §8/§9 与 `docs/50`。

## 8. 最终裁决与实施口径（用户 m12168，2026-12-20）

> 本节是本次实施的最终口径；与上文较早的“待确认/收窄提案”冲突时以本节为准。用户已授权写入本 ADR 后直接实施，无须再次等待确认。

1. **角色与世界本体**：角色是一个独立 v3 世界模板，`Shape`（五行，jar 形状约束）与 `Liquid`（阴阳，液性约束）是角色出厂生产器与资源世界的先验配置，选角即固化，不由整备改写。整备只改变角色可更换部件，不把角色降格成战斗属性包。
2. **库与映射**：顶层 `skills[]` 是独立技能库（现有 6 条真实技能定义）；顶层 `workbenches[]`、`producers[]`、`orders[]` 分别是独立可操作库条目，每条对应真实 V3 定义或 ATB 订单/生产器定义。角色默认引用库条目，不再内嵌唯一部件。订单↔技能不规定基数：一个技能可映射多张订单，一张订单恰绑定一个技能；不同订单Delivered各自触发所绑定技能的同一套效果，不新增技能实例/全局冷却/互相取消。角色/武器每方唯一、跨方可镜像。
3. **出厂默认与覆盖**：角色 `Defaults` 预填 默认生产器、默认工作台、默认订单（及其技能）、默认主/副武器。生产器/工作台/订单在旧版是角色内嵌默认，本次迁为库引用；默认主/副武器是新增角色出厂内容，只保存内容定义 ID 并做类别/互异校验，运行时武器实例仍由 `UnitState`持有，维持 ADR-0002。编成预填可覆盖/清空/还原；玩家清空后为 0 个，不强制非空。
4. **整备能力完整对等**：Preparing 当前未锁席可通过正式权威命令新增/移除/更换/编辑各类部件：生产器支持多实例、周期/产量/缓冲/产物/启用状态编辑及暂停/恢复；工作台支持从库选择、安装/拆卸/更换、真实参数（容量/形状/液性/初始存量等）编辑与槽位放置；订单支持多订单、从订单库选择、新增/删除、编辑类型/需求、编辑/选择技能；难度 `Difficulty` 是所绑定技能的派生约束值（必须等于 `Skill.Value`），UI 可显示并可借选择匹配技能来改，不得净写成无约束自由数值。工作台受 V3 真实 `Main/Secondary` 槽约束（最多两个已安装、每槽一个）；下限一律允许 0。每单位同一库模板能否重复须以真实身份/槽位规则和红灯测试决定；若采用唯一副本，须在测试/记录中说明这是稳定身份规则而非擅自缩水，不得删掉“多实例”能力。
5. **配置生命周期**：全部整备只允许在 `PreparingPlayer0/1` 当前合法席、未锁时用准备层 `expectedRevision` 写命令提交，进入权威准备草稿；不存在战中换工作台/停生产器/改订单入口。锁后只读，双方锁后 `Compile/Consumed` 成为战斗冻结初态。战斗 ActionDraft 草稿与 Preparing 整备命令是两套边界，不混用。事务外 `CharacterDomain`/V3 管理原语保留为工程支撑、不包装成玩家按钮。
6. **单液与难度数据迁移**：规则收紧为角色资源区只接受 `[role.Liquid]`；配置中的生产器输出液、订单需求液、工作台接受的液/存量液必须与该角色液一致，双液模板在实例化时按角色单液规整或以结构化错误拒绝（不能静默放宽）。`Shape` 仍按定义能力独立校验。12 条订单的 `Difficulty` 按 `Skill.Value` 迁移；6 技能、18 武器及既有技能效果/武器值不改；内容校验、序列化与契约测试断言映射，不只手改 JSON。
7. **共享技能的“其他在途订单”**：按现有系统实况不存在跨动作同时在途的订单。`V3DomainBackend.ExecuteOrder` 是单个权威订单行动内的同步有界宏：`StartOrder → AdvanceTick… → 达到终局或 AbortExecution`，返回前不会遗留活动执行。配置多个共享技能的订单只是多个空闲模块；每个被玩家选为行动的订单独立完成，每次 `Delivered` 各触发一次相同技能，其他空闲订单不取消/不暂停/无新增冷却；达到行动上限或阻塞的宏按原规则中止且不触发技能。此口径不改变接缝④“仅 Delivered 生效”的既有语义。
8. **任务 A 几何**：每方上场数各自为 `1..CellsPerSide`；满默认 `CellsPerSide=3` 半场槽保留，少上不压缩；`unitId=seatIndex*C+slotIndex+1` 按容量分段，不随对手人数重新编号。准备、编译、内核、Host、UI 全部显式传几何 `C`，`TimingReconciler` 以参数 helper 生成每方全格。不同单位独立 `CharacterDomain`/V3 世界，回放与身份稳定须红灯/回放实测。
9. **验收与记录**：实现分阶段红灯→绿灯；最终 `verify.bat --no-pause` Debug/Release 全绿（含旧原型79×2、governance），真实 Host HTTP/无头浏览器测 1v1/1v2/2v1/2v2/3v3、默认→覆盖/清空→锁后只读、多实例增删暂停、真实生产/交付/技能读数事件；记录 docs 实施结果、契约 API preview.6、内容 2.5.0 hash、测试计数、截图；不 commit、不改 `v3/` 与 `atb-demo/src`、不改既有技能/武器数值。

## 9. 实施追记（2026-12-20）

- **状态与门槛**：用户 m12168 最终裁决并授权后直接实施；实际从诊断到红灯测试（先写 `RosterLoadoutTests`、Host HTTP rebind 回归等，确认失败）再到内容/内核/Authority/Contracts/Host/UI 绿灯与全量验证。没有 commit，没有改 `v3/`、冻结旧原型、ResourceWorld 核心或既有技能/武器数值。
- **内容 2.5.0**：`next/content/base.v2.json` 顶层库 10 生产器/3 工作台/12 订单 + 6 技能；`RoleCoreDefinition.World` 仅保留 Shape/Liquid/ResourceZoneInitialCapacity 内禀，`Defaults` 为库引用（含默认主/副武器；运行时武器仍由单位持有）。解析物化 `RoleWorldConstructDefinition` 三件默认模板仅作内部兼容便利视图，**不再作为 authored 第二来源**；编译用 configured definitions。旧版拒绝；规范 hash `beff0cc9ad2dcb82958116ada881e68f67474e862441420254447248bf396d26`。
- **授权元数据迁移与规整**：12 订单初始 `Difficulty` 改等于绑定 `Skill.Value`，校验/字段序列化/测试强制映射；用户为订单改选技能时 Host 自动改派难度，Authority 仍独立拒绝失配。工作台 accepted liquid 在 configured 实例化时规整为角色单液（宽模板不保留第二液），生产器/订单需求液必须等于角色 Liquid；形状按角色/模板能力独立校验。未发明工作台难度档位。
- **整备范围落地口径**：三项均可从库选择、增删/更换/改参数/清空为 0、恢复默认；生产器最多库大小且每个不同模板一个（可多实例不同模板，支持暂停/恢复）、工作台受 V3 真实 Main/Secondary 各一个（最多2）约束、订单可多张且可共享技能；每单位同一模板最多一个作为稳定身份/槽位规则。订单间不加取消/冷却/全局共用扣料；每次 Delivered 各自触发所绑定技能一次，其他已安装订单保持启用，继续沿用④。
- **生命周期/实现位置**：仍只在 Preparing 当前未锁席经 `PreparationSession.SetSlot(seat,expectedRevision,...)` 写；锁后冻结，无战中管理入口。编译按 Workbench Main→Secondary、Producer/Order 定义 ID 稳定顺序安装 configured 模块（暂停者安装后禁用）；失败清理/回滚。`AuthoritySetup` 显式 cellsPerSide；准备容量/编译/Revealed 动态派生身份 `seat*C+slot+1`；持久化域默认接受液收敛为角色 Liquid；每单位独立 CharacterDomain/内嵌资源世界。Kernel/Ruleset/Replay 显式 `cellsPerSide` 并参数化 Timing 目标；`unitsPerSide` 仅验证为 CellsPerSide 的派生兼容别名，准备容量只读 CellsPerSide。
- **额外真实联机缺陷修复**：旧 Host 让 P1 准备会话绑定 `LocalHumanController`，开战后 P1 没有人类输入会卡住；`AuthoritySession.RebindController` 仅 `Setup` 可用，Host 编译后将 P1 重绑 `BaselineAiController`，并加真实 HTTP 回归。不改变战中/历史边界。
- **实际验证**：`atb-demo/verify.bat --no-pause` `[verify] OK` / `VERIFY_EXIT=0`；Debug/Release 各 **852**（Architecture5、Contracts2、Kernel94、Characters32、Integration5、Authority58、Scale10、V3Compatibility18、ResourceWorld617、Host11），旧原型各79；治理通过。真实 Host HTTP + headless Edge（1440 宽）跑通 **1v2**：配置生产器/工作台/多订单选技能与参数 → 交接隐私 → 翻开公开 → 开战 configured 模块 → 实际 tick 生产 → 订单读数可行/不可行 → 私有草稿 HP 预览 → 确认公开造成真实伤害/事件。其余 1v1、2v1、2v2、3v1、3v3 与 C=4 由自动测试覆盖；本轮未逐组合做独立浏览器流程。证据/边界/截图见 `docs/50` 和 `docs/assets/host-s5-*.png`。
