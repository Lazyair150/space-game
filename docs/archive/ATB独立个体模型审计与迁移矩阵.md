# ATB 独立个体模型审计与迁移矩阵（阶段 0）

> 审计基线：`zcode+1`，提交 `c434a4ff9e3eaad41d12b65e12bc77f6fcf6b6c4`（任务纲领文档提交后）。
> 关联纲领：[ATB 独立个体与组合系统任务指导纲领](ATB独立个体与组合系统任务指导纲领.md)。
> 状态：第一轮代码证据已确认；本文件区分“已确认事实”与“待继续追踪”，不把未读取的代码猜成事实。
> 范围：只审查 ATB。V3 排除。

---

## 1. 第一轮结论

**当前实现确实存在“角色个体中心化”的结构性偏差。** 这不是纯 UI 问题，至少在 Host 持久化、技能实例所有权、准备组成和武器兼容性验证四处都有直接代码证据：

1. 角色实例的持久化 Profile 只包含实例 ID、Owner、RoleId、Name 和 Loadout；角色本体的阴阳、JAR、资源容量、武器类型限制、行动读条参数没有作为可独立编辑的实例属性存储。
2. 技能实例虽然有独立 `SkillInstanceId`，但被持久化在角色技能库中，创建/删除/转移 API 都要求 `CharacterInstanceId`；技能不能脱离角色个体独立进入技能库和编辑。
3. 武器在准备组成中有 `CurrentWeaponInstanceId` / `ReserveWeaponInstanceId` 字段，但 `PreparationSession.SetSlot` 在没有外部实例 ID 时按“席位 + 槽位 + 当前/备用 + 武器模板 ID”拼出 ID。当前读取到的 Host collection store 只持久化角色与角色技能库，没有武器实例表或武器实例编辑/库存端点。因此目前武器个体的独立生命周期没有落地证据，准备槽内的 ID 不能替代真正的武器库存实例。
4. `PreparationSession.SetSlot` 明确注释：准备阶段不判断武器类别兼容性，运行时规则再决定是否可用。它仅确认武器模板存在。用户要求的“角色已确定允许的武器类型后，装备候选应过滤不兼容类型”目前没有被实现为准备阶段约束；Authority 也没有在该处拒绝不兼容类别。
5. 前端技能编辑器以角色的技能库存为来源，再把技能实例分配到角色/当前武器/备用武器技能槽；界面明确文案“技能实例归角色个体所有”。这与“武器拥有自己的技能个体、技能个体可独立编辑”的目标不一致。
6. 现有实现已有可复用基础：角色实例与模板身份分离；角色库存持久化；技能实例 ID 与订单配置；角色/武器技能槽的装配位置；准备部署和阵位已分离；Revision 与转录机制存在。迁移应扩展这些基础，不应推倒重写全部 Authority。

## 2. 已读取的关键代码证据

### 2.1 Host DTO 与 API

文件：`atb-demo/next/src/AtbDuel.Host/HostDtos.cs`

| 代码位置/类型 | 已确认事实 | 对目标的影响 |
|---|---|---|
| `HostCharacterCreateRequest` | 只接收 `RoleId` 与可选名称 | 角色创建以角色原型为来源，但没有本体属性编辑载荷 |
| `HostSkillInstanceCreateRequest` | 必须传 `Revision`、`CharacterInstanceId`、`DefinitionId` | 技能创建被角色上下文绑定 |
| `HostSkillInstanceDeleteRequest` | 必须传 `CharacterInstanceId` 和 `SkillInstanceId` | 技能删除以角色库存为边界 |
| `HostSkillInstanceTransferRequest` | 在两个角色 ID 之间移动技能实例 | 当前技能库存转移模型是“角色到角色”，没有武器库存作为独立持有者 |
| `HostOwnedCharacterDto` / `HostCharacterCollectionDto` | 只投影角色集合 | Host 当前没有同等形态的武器/技能/防具实例仓库投影 |
| `PreparationSlotSelection` | 角色模板 ID、角色实例 ID、武器模板 ID、武器实例 ID、角色/当前武器/备用武器技能实例 ID、防具 ID 共存于一份准备选择 | 准备选择承担了多个领域关系，必须拆分为实例仓库引用与装配关系 |
| `HostPreparationDto` | 返回 Role/Weapon/Armor/Skill 等定义目录 | 定义目录不等于实例仓库 |

`Program.cs` 已读取的写端点：
- `POST /api/collection/create`：创建角色；
- `POST /api/collection/skill/create`、`delete`、`transfer`：创建/删除/转移角色持有的技能实例；
- `POST /api/collection/transfer`：角色跨席位移交；
- `POST /api/preparation`：修改准备组成；
- 未看到武器个体、技能个体、防具个体独立 CRUD/编辑/库存转移/通用装配端点。

### 2.2 角色与技能持久化

文件：`atb-demo/next/src/AtbDuel.Host/PlayerCharacterCollectionStore.cs`

已确认类型：
- `PlayerOwnedCharacterProfile(CharacterInstanceId, Owner, RoleId, Name, Loadout)`；
- `PersistedDocument(SchemaVersion, Characters, CharacterSkillLibraries)`；
- 当前 `CurrentSchemaVersion = 4`；
- 默认持久化路径：`%LOCALAPPDATA%/ATBDuel/player-characters.v1.json`，也可由 `ATBDUEL_CHARACTER_COLLECTION_PATH` 覆盖；
- 技能库存以 `Dictionary<string, List<SkillInstance>>` 保存，key 是角色个体 ID；
- `SaveCharacterSkillLibrary` 要求角色存在，并验证 SkillDefinition 与实例 ID 唯一；
- `TransferSkillInstance` 只支持角色个体之间转移；
- `Create` 通过 RoleId 创建角色实例，并通过 `CharacterSkillLibrary.BuildFresh` 为该角色初始化技能库；
- `SaveLoadout` 把 `PreparationSlotSelection` 存入角色 Profile；角色模板 ID 不允许通过 Loadout 修改；
- 存档 schema 不匹配或数据损坏时保留原档并进入保护模式，不静默覆盖。

直接结论：角色实例拥有独立 Profile；技能实例有独立 ID，但技能库存的所有权与持久化容器仍绑定角色；武器实例没有在该 Store 中独立持久化。

### 2.3 Preparation 领域模型

文件：`atb-demo/next/src/AtbDuel.Authority/Preparation/PreparationModels.cs`

- `PreparationSlotSelection` 将角色、当前/备用武器、模块、防具与三类技能槽 ID 放在同一选择 DTO 中。
- `PreparationCharacterSkillLibraryView` 以 `CharacterInstanceId` 作为技能库身份。
- `PreparationSkillInstanceView` 返回 SkillInstanceId、DefinitionId、Kind、Definition、Orders。
- `PreparationRejectCode` 包含 `WeaponNotAllowed`，但仅凭枚举存在不能证明当前 SetSlot 实际执行该校验。

文件：`atb-demo/next/src/AtbDuel.Authority/Preparation/PreparationSession.cs`

- `Composition` 以 CharacterInstanceId 为 key，内含角色/当前武器/备用武器技能实例 ID、武器模板 ID、武器实例 ID、防具 ID 与资源模块。
- `_compositions` 以席位字典保存角色个体的组成；`_deployments` 单独保存哪个角色占哪个 roster slot；`_positions` 单独保存阵位。部署与阵位分离是可保留的正确基础。
- `_skillLibraries` 以角色实例 ID 作为 key；注释明确技能库由角色个体持有。
- `SupportedWeaponsPerUnit = 2` 是当前规则/准备模型约束，需在阶段 1 审计其配置来源与是否应保留，不由 UI 擅自改动。
- `SetSlot` 在武器实例 ID 未提供时生成 `weapon:seat{seatIndex}:slot{slotIndex}:current/reserve:{weaponDefinitionId}`；这属于准备上下文派生 ID，而非独立库存创建。
- `SetSlot` 明确写明：空武器合法；非空只要求模板可解析；“category compatibility is not a preparation-time policy decision; runtime rules determine whether it can be used”。这与用户要求冲突，是必须修改的核心缺口。
- `ConfigureSkillOrders` 按 SkillInstanceId 找到其所属角色技能库，再更新实例订单；订单配置已部分归于技能实例，但技能实例的持有和创建仍依附角色。

### 2.4 Host 服务协调

文件：`atb-demo/next/src/AtbDuel.Host/LocalDuelService.cs`

- 服务拥有 `PlayerCharacterCollectionStore`、`PreparationSession` 与会话转录。
- 创建角色：写入角色 Store，再将角色技能库注册进 PreparationSession。
- 创建技能：要求当前准备阶段、当前 Revision、目标角色属于活动席位；从技能 Definition 创建 SkillInstance，加入目标角色的 SkillLibrary，再保存并注册到 PreparationSession。
- 删除技能：先从角色持久化库删除，再从 PreparationSession 删除；若后者拒绝则抛异常。当前写路径跨 Store/Preparation 两份状态，迁移时必须统一原子性。
- 转移技能：要求 source/target 都是活动席位角色，持久化移动技能库归属，再更新 PreparationSession。
- 角色移交保留 CharacterInstanceId，并协调技能库迁移；这一身份不变原则应扩展到所有实例类型。

### 2.5 前端表现

文件：`atb-demo/next/src/AtbDuel.Host/wwwroot/app.js`

- `prepSkillEquipmentEditor` 通过 `prepCharacterSkillInventory(prep, editor.characterInstanceId)` 读取角色技能库。
- UI 文案明确说明“技能实例归角色个体所有”，技能定义目录直接在当前角色编辑上下文创建技能卷轴。
- 创建/删除/转移技能的函数都要求当前角色 ID 与准备 Revision。
- 技能槽分为角色技能、当前武器技能、备用武器技能；但武器技能仍从角色技能库存中选择，并非武器独立库存。
- 技能定义中的 `ExclusiveRoleIds` 被明确当作信息标签，不限制安装。
- `buildCharacterProfile` 将角色原型卡、角色资源域、已装备武器、防具、技能槽组合成一个角色档案展示；武器只显示模板属性和准备上下文生成/传入的实例 ID，没有独立武器编辑器。
- 当前角色库卡片有角色名称、模板/个体身份、已保存 Loadout 和角色移交；展开后是“只读原型 + 装备与技能实例 + 资源模块”，不是完整的角色本体属性编辑器。
- 角色创建入口只提供角色模板选择和名称；未看到阴阳/JAR/资源容量/武器类型/行动读条等角色本体字段的个体编辑写入流程。

## 3. 用户目标与当前差距矩阵

| 用户目标 | 当前代码证据 | 当前差距 | 目标修改位置 | 验收 |
|---|---|---|---|---|
| 角色本体属性完整可编辑 | Profile 只有 ID/Owner/RoleId/Name/Loadout；创建请求只有 RoleId/Name | 角色属性仍由模板/Loadout 驱动，缺少个体属性编辑载荷和持久化字段 | Characters 实例模型、Store schema、Host DTO/API、Authority 投影、角色编辑器 | 角色本体属性独立保存；重启后不丢；模板不被修改 |
| 阴阳、五行/JAR、资源区容量属于角色本体 | UI 展示 `role.world.resourceZoneInitialCapacity` 等模板数据，角色档案只读显示 | 目前证据指向模板/配置而非角色实例可编辑值 | 角色实例字段与组合计算器；具体源字段需阶段 1 完整确认 | 修改个体后不影响同模板其他角色；容量变化影响该角色资源区 |
| 可使用武器类型限制装备候选 | `SetSlot` 明确跳过 preparation-time category compatibility；UI 当前列出 `prep.weapons` | 不兼容武器仍可选择/提交；服务端在此处不拒绝 | WeaponCompatibilityPolicy、候选投影、SetSlot/Authority 校验、UI 候选过滤 | 不兼容候选不作为正常选项；伪造请求被 Authority 拒绝 |
| 武器独立创建/编辑/库存 | Store 仅有 Characters 与 CharacterSkillLibraries；武器 ID 在 SetSlot 中可按席位/槽位派生 | 没有武器个体独立持久化、编辑、转移的证据 | WeaponInstance 模型、WeaponCollectionStore、Host API、武器库 UI | 无角色上下文创建/编辑/保存武器；武器 ID 在装卸后不变 |
| 武器可装配自己的技能实例 | 当前武器技能 ID 放在角色 Composition，技能来自角色库 | 武器没有独立技能持有/装配上下文 | 通用装配关系、WeaponInstance、SkillInstance 库、Authority | 在武器库中装配技能；武器转移时关系保持 |
| 技能独立创建/编辑/库存 | 技能创建 API 要求 CharacterInstanceId；SkillLibrary key 为角色 ID | 技能实例无法脱离角色库存独立存在 | SkillInstance/SkillCollection、Host API、技能库 UI | 无角色上下文创建、编辑、配置订单、保存技能 |
| 技能实例装配到角色或武器 | Composition 记录角色/武器槽 ID，但库存属于角色 | “安装宿主”与“库存所有者”混淆 | 装配关系图、技能库存所有权与宿主关系拆分 | 角色/武器可引用独立技能实例，实例 ID 不复制 |
| 技能实例装配订单 | ConfigureSkillOrders 更新 SkillInstance Orders | 已有能力，但入口仍嵌在角色编辑器；需审查订单是否为真正实例 | SkillInstance/OrderInstance 模型、技能编辑器、Host API | 技能库中独立编辑订单并在武器/角色装配后生效 |
| 防具独立个体 | Host 只暴露 ArmorDefinition，PreparationSlotSelection 存 ArmorIds 模板 ID | 暂无防具实例库存证据 | ArmorInstance/Store/Host API/UI | 防具独立创建/编辑/装备，实例 ID 稳定 |
| 本体值/装配修正/有效值分层 | 已读取的 Profile 与 Preparation DTO 未显示三层属性投影 | 需继续定位战斗编译器/属性派生；当前 UI 无可见 breakdown 证据 | Authority composition resolver、战斗编译器、Contracts 投影 | 装卸/替换后有效值确定性更新且可解释 |
| 战斗配置选择已有个体 | 当前从角色 Loadout 读取组成，角色为编排入口 | 武器/技能实例不是同级库存来源 | Preparation 选择关系与库存引用 | 先在仓库装配，再选择角色入战；战前调整可回写关系 |
| 战斗快照冻结组合 | Preparation 编译进入真实 Authority Session；已有锁定/消费生命周期 | 需要确认个体快照是否完整且不受后续仓库编辑影响 | Preparation compile、Authority session、transcript | 开战后编辑仓库不改变当前战斗，回放还原当时组合 |

## 4. 现有基础与必须保留

- Definition 与 Instance 身份已有部分区分（RoleId/CharacterInstanceId、SkillDefinition/SkillInstanceId）。
- 角色实例持久化与跨席位移交已有实现；移交保持角色 ID。
- 技能实例含订单配置，技能 ID 独立且转移角色时保持身份。
- 角色技能槽、当前武器技能槽、备用武器技能槽已经存在。
- PreparationSession 已分离角色组成、roster deployment 与 battlefield position。
- Authority Revision、Host 线程串行化、转录导入/导出与只读投影已有基础。
- 空武器/空防具/无资源域的合法缺席语义已有测试和 UI，不得破坏。
- 暖色低密度设计、概念替换、非对称阵地、信息分级与回放诊断均需保留。

## 5. 阶段 0 尚待完成的代码追踪

以下事项必须在阶段 1 领域模型定稿前补齐证据：

1. **角色原型/实例字段**：定位 `RoleCoreDefinition`、`CharacterInstance`、阴阳/JAR、资源容量、weapon categories、行动读条/节拍字段的真实定义与计算路径；确认哪些属于模板、哪些已在战斗单位中复制/派生。
2. **武器模型**：定位 `WeaponDefinition`、`WeaponInstanceId`、当前战斗 `ProjectedWeapon`/装备编译路径；确认是否有其他独立实例存储器（目前读取的 PlayerCharacterCollectionStore 没有）。
3. **技能模型**：定位 `SkillInstance`、`SkillLibrary`、`CharacterSkillLibrary`、订单 ID/实例类型与技能槽容量/Kind 约束；确认订单究竟是 SkillInstance 内嵌列表还是独立 OrderInstance。
4. **防具模型**：定位 ArmorDefinition、ArmorInstance/ID（若存在）、ArmorComposition/抗性与防御有效值的计算。
5. **内容 pack**：定位角色/武器/技能/防具 JSON 字段和 schema validator；确认编辑个体不应直接写回共享内容 pack。
6. **战斗编译与派生值**：追踪 PreparationSession.Compile → AuthoritySession/Unit setup → 通道/防御/行动读条计算，建立本体/修正/有效值证据。
7. **测试**：列出相关单元、Authority、Host HTTP、浏览器 E2E、存档迁移与 transcript 测试；标记需新增测试，不猜测试数量。

## 6. 下一步明确执行任务

阶段 0 第一轮已证实两个高优先级问题：
- 武器类别兼容被明确留给运行时而不是准备/候选阶段，和用户意图冲突；
- 技能实例和武器技能槽的“安装关系”存在，但技能库存/持有权仍被角色个体锁定，武器没有被证明拥有独立实例仓库。

下一步必须补完第 5 节代码追踪，产出最终差异矩阵；随后按纲领阶段 1 确定领域不变量与迁移方案。暂不在未完成字段/编译链审计前直接增加平行 DTO 或 UI 假模型。

---

## 7. 审计修订补充：已存在的领域个体模型（2026-12-26）

本节补充读取 `AtbDuel.Characters/Concepts` 与 `AuthoritySession` 后的新证据。它修正第一轮“尚未看到武器独立模型”的表述：**领域概念层已经有独立武器/防具/技能实例和装配模型；主要缺口在 Host 持久化与交互工作流未贯通这些模型。**

### 7.1 已存在的独立个体与关系模型

文件：`atb-demo/next/src/AtbDuel.Characters/Concepts/WeaponConcepts.cs`

- `WeaponInstanceId` 是稳定的强类型身份，和 `WeaponDefinition` 区分。
- `WeaponInstance` 持有实例 ID、共享模板定义和自己的 `SkillSlotCollection`。
- `WeaponEquipment` 是角色/组合持有武器个体的关系，成员引用实例 ID，不复制模板。
- `WeaponComposition` 表达两个有序武器槽与当前指针；同一模板可被两个不同武器实例引用；切换只移动当前指针。
- 因此武器的独立概念模型和“武器可有自己的技能槽”已经存在，不能另造重复模型。

文件：`atb-demo/next/src/AtbDuel.Characters/Concepts/ArmorConcepts.cs`

- `ArmorInstanceId`、`ArmorInstance` 已存在。
- `ArmorEquipment` 将防具个体与穿戴者组合关系分离。
- `ArmorComposition.Evaluate` 根据防具组成计算物理甲、魔法甲与通道抗性；空组成返回零防御池与基线抗性。

文件：`atb-demo/next/src/AtbDuel.Characters/Concepts/SkillConcepts.cs`

- `SkillInstanceId`、`SkillInstance`、`SkillOrderInstance` 已存在。
- SkillInstance 有自己的 DefinitionId、Kind 和 Orders；订单是技能个体持有的可配置订单实例。
- `SkillInstallation` 表达技能实例安装到角色/武器的具名槽位。
- `SkillLibrary` 是独立 SkillInstance 身份注册表；一个技能实例最多安装在一个槽位，不通过复制来安装。
- `SkillKind` 区分 Character 与 Weapon 技能，Authority 会校验技能实例 Kind 与定义 Kind 一致。

### 7.2 Authority 已把独立实例编译进战斗，但库存来源仍被 Host 限制

文件：`atb-demo/next/src/AtbDuel.Authority/AuthoritySession.cs`

- Authority 持有 `SkillLibrary` 与 `SkillInstanceId -> SkillInstance` 索引。
- 每个单位编译时创建 `RoleInstance`，通过 `WeaponCompiler.Materialize(unit.Weapons, registry)` 将武器组成物化为运行时武器个体。
- `RoleInstance` 自身持有角色技能槽；当前/备用 WeaponInstance 各自持有武器技能槽。
- `InstallExistingSkillInstances` 将 SkillKind.Character 的技能实例安装到角色槽，将 SkillKind.Weapon 的技能实例安装到当前/备用武器槽；同时验证实例存在、Kind 正确、宿主槽容量足够。
- 角色本体战斗种子仍从 RoleCoreDefinition 读取 `BaseTick`、`MaxHp`、`PhysicalAttack`、`MagicAttack`；防御由 `ArmorComposition.Evaluate` 得出；武器由 WeaponCompiler 转为内核 Profile。
- 这证明战斗 Authority 层已经支持“角色有自己的技能槽、武器有自己的技能槽、技能实例按关系安装”的结构。

因此，不能把本任务定义为“从零设计武器/技能个体”。正确任务是：
1. 保留并复用现有 WeaponInstance / ArmorInstance / SkillInstance / Installation / Composition 模型；
2. 将 Host 的实例仓库和持久化接入这些概念；
3. 将准备工作台由角色内嵌技能库存改为从全局实例库存读取、按宿主关系装配；
4. 将武器候选与角色 weaponCategories 约束接入 Authority；
5. 将角色实例可编辑本体属性接入实例模型/持久化，而不是直接修改共享 RoleCoreDefinition。

### 7.3 角色原型当前字段证据

文件：`atb-demo/next/src/AtbDuel.Characters/Content/ContentPackV2.cs`

角色内容读取（`ReadRoles` / `ReadLibraryRoles`）可见字段包括：
- `persona`；
- `maxHp`；
- `baseTick`；
- `physicalAttack`、`magicAttack`；
- `weaponCategories`；
- `skillSlotCapacity`；
- 可选 `world.shape`、`world.liquid`、`world.resourceZoneInitialCapacity`；
- `defaults` 中的默认生产器、工作台、当前/备用武器与防具模板 ID。

武器定义字段包括 `category`、`tickModifier`、伤害面板、攻击类型、系数、技能槽容量等。技能定义包括 `kind`、`powerTiers`、`minimumTotalJars` 与可选 `exclusiveRoleIds`。

当前已读取的角色内容 parser 未看到独立的角色 JAR 基础值字段，也未看到把 `persona` 定义为阴阳数值的证据；`world.liquid` 是资源域液性，技能等级则由订单需求的 TotalJars 决定。必须在后续审计中区分“阴阳/液性/五行/JAR 资源需求”这些术语，不可把它们混为同一字段。

### 7.4 武器类别限制与前端行为的直接冲突证据

文件：`atb-demo/next/src/AtbDuel.Authority/Preparation/PreparationSession.cs`

`SetSlot` 的注释明确表示：准备阶段不做 category compatibility policy，仅解析武器定义；类别可用性留给 runtime rules。该方法中未执行 `WeaponNotAllowed` 拒绝。

文件：`atb-demo/next/src/AtbDuel.Host/wwwroot/app.js`

- 武器选择文案将角色 `weaponCategories` 明确标为“原型信息，不限制武器选择；实际能否使用由运行规则判断”。
- `weaponOptions` 直接由 `selectableWeapons`（完整 `prep.weapons` 定义目录）构成，未按角色 `weaponCategories` 过滤。
- 这与用户已明确要求相冲突，应改为：角色实例的允许武器类型是可编辑本体属性；候选只来自独立武器实例库存，并按该属性过滤；Authority/领域层再次校验，前端不能决定合法性。

### 7.5 修订后的差距定位

| 层 | 已有能力 | 真正缺口 |
|---|---|---|
| Characters 概念层 | WeaponInstance、ArmorInstance、SkillInstance、SkillOrderInstance、SkillInstallation、WeaponComposition | 继续确认 RoleInstance 的个体属性是否可变；补足角色本体自定义属性契约；避免重复实现已有实例类型 |
| Authority 战斗编译层 | RoleInstance 运行时构造；武器实例物化；技能按 Kind/槽位安装；防具有效防御计算 | 角色本体属性目前从 RoleCoreDefinition 取基础值；装配修正 breakdown/来源投影仍需完整追踪 |
| Host 持久化层 | PlayerCharacterCollectionStore 持久化角色 Profile 和按角色 ID 的技能库 | 缺少 WeaponInstance / ArmorInstance / 独立 SkillInstance 的通用库存与编辑存储；实例库存与装配关系没有完整拆开 |
| Preparation 层 | Composition、部署、阵位分离；当前/备用武器槽；角色/武器技能槽引用 | 角色 Loadout 同时携带技能 ID；技能库存仍以角色为所有者；武器 ID 可由准备槽临时派生；需要改为引用库存里的现存实例 |
| Web UI 层 | 角色库、模板目录、技能/订单配置和技能槽安装入口 | 角色是创建技能和编辑技能的必要上下文；没有武器库/技能库/防具库；技能编辑器嵌在角色表单；武器候选不遵守类别限制；角色本体字段只读 |
| 回放/转录 | 角色/技能创建、删除、转移、准备命令和实例 ID 已记录部分操作 | 必须扩展为独立实例创建/编辑/移库/装配操作，保证历史组合不会被当前仓库状态覆盖 |

### 7.6 当前阶段结论与下一步

阶段 0 现阶段已证明：**领域层已有相当部分“个体平等”基础，Host/持久化/前端却仍以角色为中心组织库存和操作。** 这解释了用户试玩时看到的落差。

下一步必须继续追踪：
- `RoleInstance`、`RoleCoreDefinition`、`CharacterInstance` 的具体声明与属性；
- `WeaponCompiler`、角色/武器技能安装 registry 的物化与有效属性计算；
- 角色武器类别验证在 runtime rules 中的实际落点；
- Host Transcript 如何重放现有角色/技能/装备创建和迁移；
- 相关 tests 的覆盖范围。

完成这些证据后，阶段 1 应优先做“已有领域模型与 Host 持久化模型的统一”，而不是新建第二套 WeaponInstance/SkillInstance。

### 7.7 对角色本体属性和战斗编译的补充证据

`ContentPackV2.cs` 中 `ReadRoles` / `ReadLibraryRoles` 读取角色模板字段：
`persona`、`maxHp`、`baseTick`、`physicalAttack`、`magicAttack`、`weaponCategories`、`skillSlotCapacity`、可选 `world.shape` / `world.liquid` / `world.resourceZoneInitialCapacity`，以及默认模块、当前/备用武器和防具模板 ID。

这说明当前模板确实定义了基础节拍、攻击、资源域液性/容量与武器类别，但这些字段仍属于共享 RoleCoreDefinition 内容定义。当前 PlayerOwnedCharacterProfile 不保存可覆盖这些值的角色实例字段；编辑某个角色若直接改模板会影响所有同模板角色，因此必须为角色实例建立覆盖/派生配置并保存到实例，不得编辑共享内容包。

`AuthoritySession` 构造战斗单位时：
- 取 `unit.Domain?.Role ?? unit.Role` 作为 RoleCoreDefinition 单一来源；
- 从该 RoleCoreDefinition 读取 `BaseTick`、`MaxHp`、`PhysicalAttack`、`MagicAttack` 初始化 Kernel UnitSeed；
- 用 `ArmorComposition.Evaluate(unit.EquippedArmors)` 得到防御与通道抗性；
- 用 `WeaponCompiler.Materialize(unit.Weapons, registry)` 生成运行时 WeaponInstance，再用 `WeaponCompiler.ToKernelProfile` 转为内核武器 Profile；
- 构造运行时 `RoleInstance`，其自身有技能槽、当前/备用武器与防具关系，并把 Character/Weapon Kind 的 SkillInstance 安装到相应宿主槽位。

因此，战斗运行时已经将角色、武器、防具、技能装配为运行时个体；但准备输入中的角色基础值仍直接取共享模板，且武器实例可能在准备编译时由上下文派生 ID。需要把持久化个体实例编译成运行时 RoleInstance/WeaponInstance，而不是在每次编译时新造身份。

**术语审计提醒：** 当前角色 parser 中 `persona` 是 Persona 文本，UI 也标注“角色介绍（Persona）”；`world.liquid` 表示资源域液性（Yin/Yang）；技能等级由订单总 Jar 需求计算。这三者并不自动等同于用户提出的“角色阴阳属性、五行（JAR）属性”。阶段 1 必须回到领域语义定义，明确哪些是角色本体字段、资源域属性、资源数量与技能门槛，不能只把现有同名词硬映射。

### 7.8 新增待核查点

- 追踪 `RoleInstance` 与 `CharacterInstance` 的类声明，确认运行时角色个体和持久化角色个体是否重复表达同一身份，以及属性是否仅持有模板引用。
- 追踪 `WeaponCompiler.Materialize` 的 ID 到运行时 Registry / Kernel Registry 的路径，确认装备切换、消耗、转移时的身份一致性。
- 查明 `RoleCoreDefinition.WeaponCategories` 在运行时哪些规则读取；当前准备 UI 和 `SetSlot` 不校验类别，但不能在未追踪全部运行时规则前断言整个游戏中完全没有该规则。
- 查明 `RoleCoreDefinition.BaseTick` 与 WeaponDefinition.TickModifier 在内核最终行动读条中的组合公式和展示投影。

### 7.9 持久化个体与战斗个体的进一步核对

文件：`atb-demo/next/src/AtbDuel.Characters/Domain/CharacterInstances.cs`

`CharacterInstance` 只有 `CharacterInstanceId`、`RoleDefinitionId`、`Name` 三个字段。它没有阴阳/JAR/资源容量/武器类别/行动读条等个体可编辑属性。

文件：`atb-demo/next/src/AtbDuel.Characters/Domain/SkillEquipment.cs`

`RoleInstance` 是战斗准备完成后的聚合对象，包含：
- RoleInstanceId；
- RoleCoreDefinition（模板引用）；
- CharacterDomain（资源域运行态）；
- 角色技能槽；
- 当前/备用 WeaponInstance；
- ArmorEquipment 关系；
- 当前武器指针。

RoleInstance 没有覆盖角色基础攻击、基础节拍、资源区初始容量、允许武器类型等模板字段的独立编辑值。除当前武器指针外，其主要属性通过构造注入，来源仍是模板和准备组成。它是运行时组合对象，不是用户可长期编辑保存的角色个体 Profile。

文件：`WeaponConcepts.cs` / `ArmorConcepts.cs`

- WeaponInstance 只有 Id、Definition 和自己的 SkillSlotCollection；没有武器属性覆写/可编辑参数容器。
- ArmorInstance 只有 Id 和 Definition；没有防具个体自定义状态。
- 这两种实例身份模型已经存在，但当前个体化主要停留在身份与装配槽层面，不代表每个实例都能编辑自己的属性。

文件：`SkillConcepts.cs` / `CharacterSkillLibrary.cs`

- SkillInstance 有独立 ID、DefinitionId、Kind 和 Orders，订单配置是真正落在技能实例上的可编辑数据。
- 通用 SkillLibrary 可以同时持有 Character 与 Weapon 两种 Kind 的技能实例；测试 `Public_skill_library_holds_character_and_weapon_instances_together` 已验证这一点。
- 但是 PreparationSession 与 Host Store 采用 `characterInstanceId -> SkillLibrary` 的结构；每个角色新建时 `CharacterSkillLibrary.BuildFresh` 会为该角色的每个 SkillDefinition 创建一个独立 starter scroll。也就是说，底层通用库存可以是全局/席位级，实际 Host 工作流却为每个角色生成一套库存副本。
- SkillInstallationRegistry 本身是席位内共享的唯一安装账本，能保证一个 SkillInstanceId 同时最多安装在一个角色或武器槽位；这项正确不变量应保留。

### 7.10 现有测试已明确编码的行为

| 测试文件 / 测试 | 当前明确验证的行为 | 迁移处理 |
|---|---|---|
| `AtbDuel.Characters.Tests/WeaponConceptTests.cs` | 武器实例身份与模板分离；两个武器槽允许同模板不同实例；同一实例不能占两槽 | 保留并扩展到仓库/移库/装备生命周期 |
| `AtbDuel.Characters.Tests/SkillEquipmentTests.cs` | 全局 SkillLibrary 可同时持有两种 Kind；角色/武器槽只接收对应 Kind；同一技能不能重复安装 | 保留；将实际 Host 库存从角色级迁到席位/玩家级 |
| `AtbDuel.Characters.Tests/CharacterSkillLibraryTests.cs` | 新角色获得一组稳定 ID 的 starter scroll；额外 scroll 有新身份；移交不靠 ID 前缀推断所有权 | 需重新定义 starter grant 语义：不得自动给每个角色复制全套技能库存，除非产品规则明确要求 |
| `AtbDuel.Authority.Tests/WeaponCompositionAuthorityTests.cs` | 武器个体在切换和重建 Authority draft 时保持实例 ID；运行时 WeaponInstance 在每个 Session 中重新物化 | 保留稳定实例 ID；进一步区分持久化实例与战斗运行时实例 |
| `AtbDuel.Authority.Tests/WeaponSkillAuthorityTests.cs` | 当前武器技能订单能触发；备用武器技能在切换前不可用 | 保留；增加武器实例在仓库独立装配技能后进入战斗的测试 |
| `AtbDuel.Authority.Tests/PreparationSessionTests.cs` | 当前明确要求技能实例属于某一角色库存；另一角色不能装入该技能 | 需要改写为库存归属与安装关系分离；验证同一玩家库存中的技能可安装到合法角色/武器槽，并保持单槽唯一性 |
| 同上 `Preparation_rejections_are_structured_atomic_and_cover_slot_and_assignment_rules` | 测试显式断言角色不允许的武器类别仍可保存（“metadata must not prevent saving”） | 该断言与新任务直接冲突，必须反向测试：候选过滤 + SetSlot/Authority 拒绝不兼容类别 |
| `AtbDuel.Host.Tests/CharacterCollectionArchiveTests.cs` | schema 不支持、未知模板/技能时保留原档，不能静默覆盖 | 保留存档保护；新增旧角色/技能/武器实例迁移 |
| `AtbDuel.Host.Tests/HostPreparationHttpTests.cs` | 角色/技能实例重启后身份保持；技能按角色移交；当前技能库存写入持久化和转录 | 保留身份和回放保证；扩展独立武器/技能库 CRUD、属性编辑、装配/拆卸和跨类型引用测试 |

### 7.11 更新后的架构差距（最终定位）

1. **持久化角色个体不等于战斗 RoleInstance**：当前 CharacterInstance 只有身份/模板/名称，RoleInstance 是开战编译时由模板和 Loadout 组装的临时聚合。需要持久化的 CharacterProfile/CharacterInstanceState 保存可编辑本体属性，并由 Authority 编译为 RoleInstance。
2. **武器实例概念存在，但 Host 把它当作角色 Loadout 的派生部件**：SetSlot 生成/接收 WeaponInstanceId，Authority 每次编译重新 materialize WeaponInstance；没有独立 WeaponInstance 库存、编辑状态与持久化归属。需要在 Host 端持久化 WeaponInstanceId + DefinitionId + instance state，并让角色装配只引用该 ID。
3. **技能实例概念存在，但 Host/Preparation 将库存按角色切分**：通用 SkillLibrary 和安装账本已经支持席位级统一库存，当前角色级库存与之冲突。需要把 SkillLibrary 变成独立玩家/席位库存，安装关系另存为 RoleInstance/WeaponInstance 的 slot references。
4. **技能订单配置是当前唯一明确的实例级自定义内容**：SkillOrderInstance 属于 SkillInstance 的 Orders 集合。阶段 1 应决定订单继续作为技能个体的可配置子项，还是提升为独立 OrderInstance/库存类型；不能把“订单实例 ID”存在就自动推导成独立仓库实体。
5. **角色本体可编辑字段缺少持久化层**：共享 RoleCoreDefinition 具有模板基础字段，但 CharacterInstance 没有实例覆盖值；用户提出的阴阳/JAR/资源容量/武器类别/行动读条等应成为角色实例自身的编辑状态，并在编译时与模板默认值合并。
6. **武器兼容性旧测试与用户要求相反**：必须将“角色 weaponCategories 仅展示不限制”改为正式规则；新规则在候选查询和 Authority 写操作两侧一致。

### 7.12 阶段 1 设计决策必须明确的两项边界

- **技能库存范围**：采用玩家/席位统一 SkillLibrary（现有通用模型与安装 registry 已支持）还是账户全局库存；需要明确本地双人模式下库存隔离和跨席位移交。当前最小迁移应先采用玩家/席位库存，避免不同玩家互相装配/窥视。
- **订单是否独立库存实体**：当前 `SkillOrderInstance` 是技能实例持有的配置列表。除非用户的概念定义要求订单脱离技能独立存放、转移或复用，否则第一版先保留为 SkillInstance 的有身份子项；在模型图中明确其拥有者，不把订单预设定义误作订单实例库存。

### 7.13 行动读条与资源容量的现有公式/边界

- `RoleCoreDefinition.BaseTick` 是角色模板的基础行动目标值。
- `WeaponDefinition.TickModifier` 是武器模板的读条修正。
- `WeaponCompiler.ToKernelProfile` 将 TickModifier 传入内核 WeaponProfile。
- `Kernel/Timing/TimingContext.cs` 的 `DefaultTickProgressPolicy.OnRoundStarted` 与 `TempoTickProgressPolicy.OnRoundStarted` 均设置 `unit.TickTarget = unit.BaseTick + unit.WeaponTickModifier`。
- TempoDefinition 的 `ProgressPerTick` 决定每世界 tick 增加多少读条进度；它是遭遇环境节奏，不是角色个体属性。
- 因此角色编辑器的“行动读条”应修改角色个体的基础 BaseTick/行动参数；武器个体可以有自己的 TickModifier；组合后的有效 TickTarget 按 Authority 当前公式计算，不能把角色基础值直接覆盖成装备后的结果。

资源容量方面：
- RoleWorldConstructDefinition.ResourceZoneInitialCapacity 明确是资源域初始容量参数。
- CharacterDomainSetup/CharacterDomain 创建运行时资源域；生产器、工作台和订单模块实例另有自己的容量/缓冲配置。
- 角色个体编辑应把资源域容量作为角色本体可编辑参数，但需在阶段 1 明确它代表资源区总容量、初始容量还是上限；不能把 Producer BufferCapacity 或 Workbench JarCapacity 混为角色资源区容量。

### 7.14 阶段 0 证据完成状态

第一轮必要证据已覆盖：
- 持久化 CharacterInstance、RoleInstance 运行时聚合、WeaponInstance/ArmorInstance/SkillInstance 定义；
- 角色/武器/技能库存与安装关系；
- PreparationSession 武器类别规则与技能库存规则；
- AuthoritySession/WeaponCompiler/内核读条公式；
- Host DTO/API、持久化 Store、转录操作；
- 相关 Characters、Authority、Host 测试文件及与目标冲突的断言。

仍需在实际实现阶段对内容 pack 中阴阳/JAR 语义作领域确认，但这属于阶段 1 的术语/模型定义，不阻止确认现有架构差距。阶段 0 审计可视为完成，阶段 1 现在可以开始。


---

## 8. 第二轮审计校正与当前实现状态（2026-12-26，基线 `788ac903`）

本节依据当前分支代码重新核对，覆盖第一轮审计之后已经落地的角色 Profile 与武器类别约束。旧章节中的“当前”描述应以本节为准；阶段 0 尚未完成的追踪项仍不得视为已解决。

### 8.1 已经落地的角色本体 Profile

代码证据：

- `AtbDuel.Characters/Domain/CharacterInstanceProfile.cs`：`CharacterInstanceProfile` 已包含 `MaxHp`、`BaseTick`、`WeaponCategories`、`SkillSlotCapacity`、`PhysicalAttack`、`MagicAttack`、可空 `CharacterResourceProfile`；`FromDefinition` 在创建时复制模板默认值；`Validate` 校验武器类别、JAR Shape、Yin/Yang 与资源区初始容量；`ApplyTo` 生成供 Authority 使用的有效角色定义，不回写共享模板。
- `AtbDuel.Characters/Domain/CharacterInstances.cs`：`CharacterInstance` 已引用可选 Profile，并校验实例身份、模板来源、名称和基础数值。
- `AtbDuel.Host/PlayerCharacterCollectionStore.cs`：新建角色时创建独立 Profile；`UpdateProfile` 按 Owner 和角色模板校验后保存，并在保存失败时恢复内存旧值。
- `AtbDuel.Host/HostDtos.cs`：`HostCharacterProfileUpdateRequest` 与 `HostOwnedCharacterDto.Profile` 已暴露编辑请求和只读投影。
- `AtbDuel.Host/Program.cs`：`POST /api/collection/profile` 已提供角色 Profile 更新入口。
- 当前存档版本为 **schema 5**；`PlayerCharacterCollectionStore.Load` 接受 schema 4/5，schema 4 缺少 Profile 时从模板迁移并写回 schema 5。schema 5 缺失/非法 Profile 会触发 archive preservation，不会静默覆盖原档。

结论：角色本体属性编辑已经从“完全缺失”推进到“第一版 Profile 已持久化”。但它还不是用户目标的完整实现：
- 当前 Profile 的资源配置只有一个 `ShapeId + Liquid + ResourceZoneInitialCapacity`，不是五种 JAR 的完整库存/配比模型。
- 现有字段没有独立的阴阳战斗属性；Yin/Yang 当前是资源域液性语义。
- `ResourceZoneInitialCapacity` 是资源区初始容量，不能与运行时 JarCapacity、LiquidCapacity、生产器 BufferCapacity 或工作台容量混为一谈。
- 仍需逐项确认角色模板其余字段是否属于可编辑本体；不可把 Persona/Defaults 等编辑器或展示数据直接复制成战斗属性。

### 8.2 武器类别兼容已经进入准备 Authority

代码证据：

- `AtbDuel.Authority/Preparation/PreparationSession.cs` 的 `SetSlot` 在解析当前与备用武器后，分别检查其 `Category` 是否包含于 `effectiveRole.WeaponCategories`；不满足时返回 `PreparationRejectCode.WeaponNotAllowed`。
- `effectiveRole` 来自注册的角色 Profile（存在时调用 `CharacterInstanceProfile.ApplyTo`），因此个体编辑后的武器类别限制参与服务端校验。
- 对应 HTTP 测试此前曾因使用不兼容测试武器而失败，已在提交 `788ac903` 修正测试选择；该提交的 Debug/Release、Host 浏览器 E2E、全量测试和 Windows Launcher Smoke 均通过。

结论：第一轮审计中“准备阶段不校验类别”的描述已经过时。服务端准备 Authority 已拒绝不兼容武器；Web 候选过滤仍需在浏览器实现和 E2E 中逐项核实，不应仅凭服务端校验推断 UI 已完全满足要求。

### 8.3 独立实例领域模型已存在，但 Host 生命周期仍未贯通

已确认的领域类型：

- `Concepts/WeaponConcepts.cs`：`WeaponInstanceId`、`WeaponInstance`、`WeaponEquipment`、`WeaponComposition`。WeaponInstance 具有独立 ID 和自己的技能槽，但战斗编译时由 WeaponEquipment 临时物化；实例当前只持有共享 WeaponDefinition，尚无独立可编辑 Profile。
- `Concepts/ArmorConcepts.cs`：`ArmorInstanceId`、`ArmorInstance`、`ArmorEquipment`、`ArmorComposition`。防具实例和穿戴关系分离；当前实例仍仅包装共享 ArmorDefinition。
- `Concepts/SkillConcepts.cs`：`SkillInstanceId`、`SkillInstance`、`SkillOrderInstance`、`SkillLibrary`、`SkillInstallation`。技能实例有自己的 Orders；订单目前是技能实例拥有的嵌套配置，不是独立库存实体。
- `Domain/SkillEquipment.cs`：角色和武器有各自的 SkillSlotCollection；同一 SkillInstance 只能安装在一个槽位，安装关系通过 SkillInstallationRegistry 约束。

关键缺口仍在 Host/持久化/准备关系：
- `PlayerCharacterCollectionStore` schema 5 的 `PersistedDocument` 仍只有 Characters 与按 CharacterInstanceId 分组的 CharacterSkillLibraries；没有 Weapons、Armors、seat-level Skills 或通用 Composition 表。
- `GetSkillLibraries`、`SaveCharacterSkillLibrary`、`TransferSkillInstance` 仍以角色 ID 作为库存 key；创建技能仍要求 CharacterInstanceId。技能实例虽有全局形态的 ID，却不能脱离角色持有。
- `PreparationSession` 的 `_skillLibraries[seat]` 仍是 `Dictionary<CharacterInstanceId, SkillLibrary>`；视图类型仍为 `PreparationCharacterSkillLibraryView`。技能创建/删除/转移和订单配置仍围绕角色库存；武器技能槽引用的是同一角色库存中的技能实例。
- `WeaponCompiler.Materialize` 在编译时按 WeaponComposition 临时创建 WeaponInstance；若没有外部 ID，`PreparationSession.SetSlot` 仍会生成 seat/slot/weapon-template 派生 ID。该 ID 不是独立武器库存记录。
- 防具准备关系仍由 `ArmorIds` 模板 ID 表达，Authority 在战斗准备/编译时根据定义物化防具关系；未见持久 ArmorInstance 库。
- Host DTO/API 目前有角色 Profile 更新，但独立 Weapon/Armor/Skill CRUD、库存列表、跨宿主装配/拆卸和组合预览契约仍缺失。

### 8.4 当前战斗编译与属性来源

- `PreparationSession.Compile` 将角色 Profile 通过 `ApplyTo` 应用到角色定义，再使用该有效定义构造战斗单位/资源域。
- `AuthoritySession` 调用 `ArmorComposition.Evaluate` 汇总防具的物理甲、魔法甲和通道抗性；调用 `WeaponCompiler.Materialize` 创建武器个体；随后把角色基础属性、防御总量、武器 Kernel Profile 和技能 ID 传入内核。
- `WeaponCompiler.ToKernelProfile` 从 WeaponDefinition 编译 `TickModifier`、攻击方式、伤害面板、系数等；目前没有读取独立 WeaponInstance Profile 的路径。
- 角色 Profile 的本体值与有效角色定义已有分离入口；但完整的“本体值 + 按实例来源列出的修正 + 有效值”诊断投影尚未被证实存在。防具汇总有计算器，缺少逐件来源投影；武器 TickModifier 进入内核，但没有统一组合属性预览契约。
- 战斗快照是否完整冻结未来的独立库存实例状态，尚无证据，因为 Host 尚未持久化独立武器/防具库存和完整装配关系。

### 8.5 阶段 0 尚未关闭的审计项

1. 追踪 Kernel 的 BaseTick、Weapon TickModifier、TickTarget 最终计算公式与投影位置；确认战斗内切换武器是否重新计算目标读条。
2. 追踪资源运行时的 JarCapacity、LiquidCapacity、角色资源区初始容量、模块 BufferCapacity 的创建与扣减路径；明确五种 JAR 的当前存储语义，避免将 Shape 标签误认为现有数量库存。
3. 追踪角色 Profile 中当前未覆盖的所有模板字段，明确 Persona、Defaults、World/模块默认值的编辑边界。
4. 追踪 Web 端角色 Profile 编辑表单和武器候选过滤；补充浏览器测试证明 UI 与服务端一致。
5. 追踪 ArmorIds 与 WeaponInstanceId 从准备选择到 AuthoritySetup/Transcript 的序列化链；确认转录目前保存的是模板/派生 ID 还是完整实例快照。
6. 基于上述证据补全最终差异矩阵，再开始统一库存 schema 设计与迁移实现。



### 8.6 资源域容量与 Yin/Yang/JAR 语义的进一步证据

- `RoleWorldConstructDefinition` 当前字段为 `Shape`、`Liquid`、`ResourceZoneInitialCapacity`，并带 Producer/Workbench 默认模板。
- `CharacterResourceProfile` 当前仅持久化一个 `ShapeId`、一个 `Liquid` 和 `ResourceZoneInitialCapacity`。这三个值属于角色实例化的资源域基础配置，不等同于运行时资源库存。
- `CharacterDomainSetup` 的实际运行时字段分别为 `ResourceAcceptedLiquids`、`ResourceJarCapacity`、`ResourceLiquidCapacity`、`InitialResourceLiquid`、`InitialResourceLiquidCount`。默认允许 Yin 与 Yang 两种液性；JAR 容量和液体容量目前都默认取角色 World 的 ResourceZoneInitialCapacity；初始液体默认为 Empty、初始数量默认为 0。
- `CharacterDomain.ValidateSetup` 校验 JarCapacity 与 LiquidCapacity 必须为正数；AcceptedLiquids 必须非空、唯一且只能是 Yin/Yang；初始液体数量不能超过 LiquidCapacity；初始液体必须是合法液性并且被接受。
- 因此当前“阴阳”在资源域中首先是液性（LiquidKind）语义，而不是角色拥有的两个可编辑战斗属性；当前“JAR”是 ShapeCatalog 中的形状/资源类型标签，不能据此声称角色已有五种 JAR 的独立数量库存。五种形状与数量库存/允许种类/初始库存之间的完整关系尚未被角色 Profile 持久化。
- 需要在下一轮模型设计中明确：用户所说的“五行（JAR）”究竟要求角色 Profile 编辑五种 Shape 的可用范围、初始库存，还是只定义角色资源域接受的资源类别。代码当前不足以替用户作出这个语义决定；在确认前不能将 ShapeId 单字段扩展成虚构的相生相克或五行数值机制。

### 8.7 TickTarget 计算追踪状态

- 已确认 `WeaponCompiler.ToKernelProfile` 将 WeaponDefinition.TickModifier 编入 Kernel WeaponProfile；Authority 的 UnitSeed 同时接收角色 BaseTick 与武器 Profile。
- `AuthoritySession` 的初始编译会从角色 Profile 派生 effective RoleCoreDefinition，再将其 BaseTick 传入 Kernel 单位。
- 尚未从当前已读取文件中定位 Kernel 内 TickTarget 的最终公式和武器切换后的重算路径。该项仍列为阶段 0 未完成，不在此文档猜测公式。



### 8.8 Web 端角色编辑与武器候选过滤已存在第一版

文件：`AtbDuel.Host/wwwroot/app.js`

- `buildCharacterInstanceProfileEditor` 已显示角色 Profile 编辑器，包含 MaxHp、BaseTick、PhysicalAttack、MagicAttack、SkillSlotCapacity、WeaponCategories，以及资源域 Shape、Liquid、ResourceZoneInitialCapacity。
- 保存通过 `/api/collection/profile`，提交当前准备 Revision 与 CharacterInstanceId；正在本场部署的角色禁用编辑，要求先撤下，避免编译中的战斗配置被直接改写。
- 武器选择使用角色原型的 `weaponCategories` 构造兼容候选；不兼容类型不进入正常候选列表。若旧配置中已有不兼容武器，保留为 disabled 项并提示替换/清空，避免 UI 静默丢弃旧值。
- Web 中角色 Profile 编辑器的资源区标题写作“阴阳与五行 JAR”，但实际控件只有一个 Shape 选择、一个 Yin/Yang Liquid 选择和一个 ResourceZoneInitialCapacity 数字框。因此它还不是五种 JAR 的多类型库存编辑器；文案目前容易让用户误以为五种 JAR 都能分别配置，后续应在模型明确后调整字段与呈现。
- 武器候选过滤仍基于 WeaponDefinition 列表（`prep.weapons`），而不是独立 WeaponInstance 库存。UI 的类型过滤已存在，但独立武器库存未实现。

### 8.9 TickTarget 的确定公式与换武器时序

代码证据：

- `KernelMatch` 创建单位时，取当前武器 Profile 的 TickModifier（无当前武器时使用 UnitSeed.WeaponTickModifier），并设置：
  `TickTarget = BaseTick + WeaponTickModifier`。
- `TimingContext` 的默认节奏策略在新一轮开始时重置 Progress，并重新计算 `TickTarget = BaseTick + WeaponTickModifier`。
- `BaselineActions.PrepSwitchAction` 切换当前/备用武器后更新 `UnitState.WeaponTickModifier` 为新当前武器的 TickModifier；但默认 TimingPolicy 明确不在回合中隐式重排（`TryReschedule` 返回 false），所以切换后的新 TickModifier 不会立即改写当前轮已经锁定的 TickTarget，而在下一轮重置时生效。
- `WeaponCompiler.ToKernelProfile` 当前从共享 WeaponDefinition 读取 TickModifier；没有实例 Profile，因此两个同模板武器暂时不能各自拥有不同读条修正。

这给出了当前战斗公式及时序，但并不代表已经存在统一的组合属性来源明细投影。将来 WeaponInstance Profile 落地后，公式仍应使用实例有效值，并记录具体 WeaponInstanceId 来源。

### 8.10 阶段 0 完成情况更新

已补齐：
- 角色 Profile 当前字段与持久化 schema 5；
- 服务端武器类别兼容校验与 Web 候选过滤；
- 角色 Profile Web 编辑器字段；
- Weapon/Armor/Skill 已有领域实例模型与 Host 缺口；
- 当前战斗 BaseTick + Weapon TickModifier 的计算公式与换武器生效时序；
- 资源域配置与运行时 Jar/Liquid 容量字段的区别。

仍未关闭：
- 五种 JAR 在角色资源域中的目标语义（可编辑允许集合、初始库存、容量分配或其他）；
- 是否需要将角色 Yin/Yang 作为独立本体属性，还是只保留资源液性配置；
- 完整 transcript 是否冻结武器/防具实例及装配关系（当前独立实例库存不存在，无法满足最终目标）；
- 对当前角色模板所有字段做最后一次“本体属性 vs 原型说明/默认装配”的逐字段判定。

因此，阶段 0 已足以确认统一库存迁移的技术缺口与主要接入点，但以上未决领域语义必须作为 schema 6 设计约束显式保留，不能由实现者臆断。


---

## 8.11 第一阶段代码落地：席位级技能库存（2026-12-26）

本节覆盖此前“Host 仍按 CharacterInstanceId 保存技能库”的状态描述；以当前分支实现为准。

### 持久化与迁移

- 当前存档版本升级为 **schema 6**。
- `PersistedDocument.SeatSkillInventories` 保存 `PlayerSide -> SkillInstance[]`，每个席位恰有一份库存记录；技能实例 ID 与 Orders 仍保存在 SkillInstance 内。
- schema 4/5 的 `CharacterSkillLibraries` 会按所属角色的 Owner 合并到对应席位库存。合并保留原 SkillInstanceId 和 Orders，不按 Definition 去重，不把多个同定义实例合并成一个。
- 迁移时对跨席位/重复实例 ID、未知定义、非法库存记录进入 archive preservation；原档不会被静默覆盖。旧档缺少席位库存记录时才为该席位生成 starter inventory；schema 6 中显式保存的空库存会保持为空。
- 新建角色不再自动复制整套技能实例。新存档初始化时每个席位各获得一套 starter scroll；之后新角色与现有角色共享同一席位库存。

### Authority / Host 行为

- `PreparationSession` 的库存状态已改为按 PlayerSide 持有 SkillLibrary；旧 `GetSkillInventory(seat, characterId)` 等入口仅作为兼容适配器，实际返回同一席位库存。
- 新 `PreparationView.SkillInventory` 向当前准备席位提供库存；旧 `CharacterSkillLibraries` 投影保留空集合兼容，不再表达真实所有权。
- 创建与删除技能卷轴的 API 不再要求 CharacterInstanceId；所有权由当前准备席位决定。技能订单配置直接修改席位库存中的实例。
- 角色技能槽与武器技能槽都从同一席位库存解析实例；Authority 阻止同一 SkillInstanceId 同时安装到同一席位的多个角色/武器宿主。
- 删除技能实例会从席位库存移除，并清理该席位所有角色/武器组合中的对应安装引用，以及持久化 Loadout 中的引用。
- 旧的角色间技能卷轴转移操作已退役。旧转录中的 `collection.skill.transfer` 在 schema 6 合并库存语义下作为历史所有权键变更回放，不会复制或移动实例。
- 新的技能创建/删除转录操作用现有 `Seat` 字段记录库存 Owner，回放按席位库存重建，不再伪装成角色所有权。
- 角色跨席位转移不会把源席位的整份技能库存转给目标席位；当前 Store 会清除被转移角色 Loadout 中的技能安装引用，技能实例与 Orders 留在原席位库存。

### Web 与验证

- Web 技能面板读取 `view.skillInventory`，创建/删除请求不发送角色 ID；已移除角色间“转移卷轴”按钮。
- Authority 测试覆盖同一实例不能重复安装、清除原安装后可在另一宿主重新安装、同定义实例订单互不覆盖。
- Host 测试覆盖席位库存创建/删除、持久化、重启、跨角色安装关系、角色转移不转移席位库存。
- Archive 测试覆盖 schema 5 角色技能库合并迁移到 schema 6 并保留实例 ID。
- 完整 CI：`6dd3f879ecc704cda1d0aefab46302541ed6066f` 已通过（Debug/Release、Host 浏览器 E2E、准备工作台 E2E、全量 ATB 测试、独立性能预算、Windows Launcher Smoke）。

### 仍未完成（不得误报为完整独立个体体系）

1. 技能安装关系目前仍通过角色 Loadout 和 PreparationSession 的 Composition 保存；尚未迁移为独立持久化 Composition 表。
2. Web 库存操作仍出现在准备阶段的技能面板中；尚未建立不依赖角色编辑上下文的独立技能库工作区。
3. WeaponInstance 与 ArmorInstance 仍未进入席位级独立库存；武器候选仍来自 WeaponDefinition，防具仍以 ArmorDefinition ID 为主。
4. 武器/防具个体 Profile、组合来源明细、有效属性预览和完整战斗快照仍待实现。
5. 五种 JAR 的库存/配比目标语义仍未确定；当前单一 Shape/Liquid/Capacity 字段不得扩展成未经定义的五行数值机制。

下一步：将 Character Loadout 中的安装关系抽离为独立 Composition 持久化记录，再把 WeaponInstance / ArmorInstance 迁移为席位级独立库存，组合只引用实例 ID。


---

## 8.12 第二阶段代码落地：独立 Composition 持久化（2026-12-27）

本节覆盖 8.11 中“安装关系仍通过角色 Loadout 保存”的状态描述。当前分支已将角色身份/Profile 与装备、技能安装关系拆开；本节描述代码已实现的边界，CI 状态以本次提交对应的 Actions run 为准。

### 数据与迁移

- 存档版本升级为 **schema 7**。
- PersistedDocument.Compositions 是独立持久化集合，以 CharacterInstanceId 作为当前组合宿主键，记录完整 PreparationSlotSelection；角色记录写盘时 Loadout 固定为 null。
- Store 内部以 _compositions 单独管理组合；TryGet、角色创建、Profile 更新等对外兼容投影仍可返回 PlayerOwnedCharacterProfile.Loadout，但该字段不再是角色本体的持久化来源。
- schema 4/5/6 的旧内嵌 Loadout 在加载时迁移至独立 Composition 集合；schema 7 的内嵌 Loadout 被视为不合法混合格式并触发 archive preservation。
- schema 7 读取时检查组合宿主是否存在、角色 ID/RoleId 是否匹配、组合键是否重复；技能安装引用必须属于宿主当前席位库存，并且同一个技能实例不能被多个组合重复安装。异常档案进入 archive preservation，不静默覆盖。
- 角色跨席位转移时组合仍作为独立记录处理；原席位技能实例与 Orders 留在源席位，转移后的组合清空技能安装引用。转录记录转移前组合，回放反向应用转移时可恢复源席位原组合。
- 删除席位技能实例会从所有该席位组合中清理安装引用；写盘失败时恢复库存和组合内存状态。

### 验证边界

- Archive 测试新增 schema 6 内嵌 Loadout → schema 7 Composition 迁移验证，并检查写盘后的角色记录不再含 Loadout。
- Host 测试继续覆盖角色/技能实例身份重启保持、席位技能库存创建/删除/重启、跨席位转移及 transcript import/export。
- 本次代码阶段的 CI 尚在运行；在 Actions 完成前，不将 schema 7 Composition 阶段标记为 CI 通过。

### 尚未完成

1. 当前 Composition 是独立持久化表，但内部结构仍复用 PreparationSlotSelection；武器/防具安装字段仍引用 Definition ID，武器/防具个体库存尚未落地。
2. PreparationSession 运行时仍持有自身 Composition 快照；Host Store 在准备流程边界保存/恢复独立 Composition。下一阶段需让组合引用独立 WeaponInstanceId / ArmorInstanceId，并保证准备、编译、重启和回放使用同一实例。
3. Web 尚未有独立的武器/防具库存工作区。
4. 组合属性来源明细、有效属性预览、战斗快照完整冻结，以及五种 JAR 的正式语义仍未完成。

下一步：先以独立 WeaponInstance 库存贯通创建、编辑、删除、安装、持久化、转录与战斗编译，再按相同所有权原则实现 ArmorInstance。不得继续用 weapon:seat:slot:definition 或 character:.../armor:definition 这种编译时生成的伪实例身份代替库存个体。


---

## 8.13 第三阶段起步：席位级 WeaponInstance 库存（schema 8）

本节更新 8.12 之后的代码状态。它是武器个体库存的第一条端到端垂直切片，不代表武器领域模型全部完成。

### 已实现

- 存档升级为 **schema 8**，新增 SeatWeaponInventories，按 PlayerSide 保存 WeaponInstanceId 与 DefinitionId。
- 新增 WeaponLibrary 领域集合：以 WeaponInstanceId 区分个体，同一 WeaponDefinition 可以拥有多个不同 WeaponInstance。
- schema 4–7 的旧组合在迁移时会为每个角色组合生成稳定且互不冲突的武器个体 ID，并把组合槽位改为引用迁移后的 ID；旧的按 seat/slot/definition 拼接 ID 不再作为新个体身份。
- 新的 SetSlot 在首次装备模板时生成随机稳定 ID；Host 将归一化后的 Selection 写入 transcript，确保重建准备状态与回放不会重新生成另一个 ID。
- Host 新增武器个体创建/删除 API，集合 DTO 返回当前席位武器库存；删除仍被任一组合引用的武器会被拒绝。
- Web 增加独立武器个体库存区：从武器模板创建个体、查看实例 ID、卸下后删除；角色武器选择器现在选择拥有的 WeaponInstance，而不是直接选择共享 Definition。
- 清空角色组合不会销毁武器库存个体；角色跨席位转移会清空其武器安装引用，武器个体仍留在原席位。
- Transcript 新增 weapon.create / weapon.delete 操作，支持库存创建、删除的回放与删除操作的起始状态恢复。

### 当前验证

- 新增 WeaponLibrary 领域测试，验证相同模板可有多个独立个体。
- 新增 Host 测试覆盖同模板双实例、安装时阻止删除、卸下后删除、重启持久化。
- 浏览器 E2E 已改为先创建武器个体，再用不同 WeaponInstanceId 装入当前/备用槽，并验证不兼容类别过滤。
- 当前 schema 8 代码对应 CI 尚在运行；完整 CI 完成前不标记此切片通过。

### 明确未完成

1. WeaponInstance 的技能槽安装关系仍由角色 Composition 的 CurrentWeaponSkillInstanceIds / ReserveWeaponSkillInstanceIds 投影保存，尚未成为 WeaponInstance 自身的持久化状态。
2. 当前持久化武器记录只保存 InstanceId 与 DefinitionId；尚无独立可编辑 WeaponInstanceProfile、名称覆写、个体数值或来源明细。
3. 当前战斗编译路径仍由组合和 Definition 物化战斗武器；需要改为从已保存 WeaponInstance 记录解析完整个体快照。
4. Web 已有库存创建/删除与实例装备选择，但尚未有武器个体属性编辑器、独立技能槽编辑器和组合有效值预览。
5. ArmorInstance 尚未建立席位级库存；防具仍由 Definition ID 表示。
6. 五种 JAR 的正式库存/配比语义仍未定义，不得擅自补出五行属性规则。

下一步先完成 WeaponInstance 的完整个体状态：把技能安装槽从角色组合迁移到武器实例，贯通订单/安装/删除约束、Transcript/Replay、准备投影和战斗编译；再做可编辑 WeaponInstanceProfile。完成后按相同所有权边界迁移 ArmorInstance。

## 8.14 第三阶段继续：WeaponInstance 拥有技能槽（schema 9）

本节更新 8.13 的武器库存切片：武器技能安装状态已从角色 Composition 下沉到 WeaponInstance。它完成的是“武器拥有自己的技能槽”，不是武器个体属性编辑和战斗快照的全部工作。

### 已实现

- 存档升级为 **schema 9**。每条持久化武器个体记录增加 `SkillSlotInstanceIds`，技能槽状态随 WeaponInstance 保存，不再以内嵌字段作为 Composition 的持久化事实。
- `WeaponInstance` 持有自己的 `SkillSlotCollection`；同一个席位的武器个体共享安装注册表，技能实例 ID 不能同时安装到多个角色/武器宿主。
- `SaveLoadout` 将准备选择中的当前/备用武器技能引用写入对应 WeaponInstance；角色组合持久化只保留 WeaponInstanceId。读取角色组合时，再从武器库存投影技能引用供现有准备视图使用。
- schema 4–8 迁移保留 SkillInstanceId 与技能实例/订单数据：旧 Composition 的当前/备用武器技能引用被迁入对应武器个体；schema 8 已有的 WeaponInstanceId 不重新生成。旧数据若引用不存在的武器、超出技能槽容量或存在非法安装，进入 archive preservation，不静默丢弃。
- 删除技能实例会同时清理角色安装引用与所有同席位武器技能槽引用；删除仍被角色组合引用的武器仍会被拒绝。卸下武器或清空角色组合不会删除武器及其技能库存实例。
- WeaponLibrary 的克隆、重建、删除和写盘回滚保留武器技能槽状态；Transcript 的准备操作记录归一化组合，武器删除记录也保存被删除武器的技能槽快照，以便回放恢复。
- Web 选择武器个体时读取其已安装技能引用；角色编辑器不再把武器技能当作角色持有的数据。

### 验证

- schema 6 旧组合迁移测试验证武器技能实例 ID 被迁入生成的武器个体，Composition 内嵌技能数组被清空。
- Host 测试覆盖武器技能安装、卸下后仍保留在武器上、重启后保持，以及删除技能时同步解除武器安装。
- 浏览器 E2E 验证武器实例 ID 在技能安装和独立阵位编辑后保持不变；此前把模板 ID 与实例 ID 混用的断言已修正。
- CI run [51981309652](https://github.com/Lazyair150/space-game/actions/runs/51981309652) 已通过：Debug/Release 构建、内容包校验、两项浏览器 E2E、全量 ATB .NET 测试、隔离性能预算和 Windows Launcher Smoke。

### 仍未完成

1. WeaponInstance 仍只有 InstanceId、Definition 和技能槽，没有独立可编辑 Profile；名称覆写、个体数值与来源明细尚未建模。
2. 当前武器定义仍提供模板属性；战斗编译尚需明确从库存个体冻结哪些状态，以及如何将个体 Profile 合并到 Definition 默认值。
3. Web 尚无独立武器技能槽管理工作区；目前通过角色组合编辑器选择技能并写回武器个体。
4. ArmorInstance 仍未建立席位级库存。
5. 五种 JAR 的库存/配比语义仍未定义，不得从当前 Shape/Liquid/Capacity 字段推导新规则。

### 下一步

**阶段 3A-3：WeaponInstance Profile。** 先逐字段审计 WeaponDefinition、战斗编译器和当前运行时 WeaponInstance，划分模板默认值、个体可编辑值、由技能/组合派生的有效值；再建立 WeaponInstanceProfile、持久化迁移、Host 编辑 API、Web 编辑器和来源预览。不要复制完整 WeaponDefinition 形成双重真相。


---

## 8. 实施进度补充（2026-12-27）

此前矩阵中“武器没有个体 Profile/编辑入口”的差距，现已部分关闭：

- 领域：`WeaponInstanceProfile` 由 `WeaponInstance` 持有；共享 `WeaponDefinition` 不被修改。
- 持久化：schema 10 保存 Profile，schema 4–9 从模板迁移；损坏的当前 schema 数据触发归档保护。
- Authority：`WeaponCompiler` 消费实例 Profile；`PreparationSession` 按席位和实例 ID 注册 Profile。
- Host：独立武器 Profile 更新端点使用当前活动席位与 Revision。
- Transcript：新增更新操作的记录、重放和回退。
- Web：武器个体库存卡片提供 Profile 编辑器。

该差距仍未完全验收：伤害通道集合的结构编辑、完整浏览器 E2E、冻结快照回归仍需补齐。防具独立库存/Profile、角色本体 Profile、组合修正来源/有效值仍是未完成差距。具体代码状态与 CI 运行以纲领第 10 节为准。

## 9. CI 验收补记（2026-12-27）

- CI 51985022204 与 51985056789 已通过；其中包含 schema 10 武器 Profile 迁移、Host 编辑与重启持久化、Authority 编译、转录重放及 Web/Windows Host 回归。
- 新增的库存重建 Profile 保留测试提交 `ff146a623ef1812f288c1c51f9a941206818e958` 待 CI 验收。

## 10. 防具个体 Profile 进度补充（2026-12-27）

- 部分关闭：ArmorInstance 领域已拥有 Profile，ArmorComposition 已使用 Profile 计算防御；PreparationSession 已支持 ArmorInstanceIds 与按席位注册 Profile。
- CI 51986086639、51986190121 已通过，覆盖防具 Profile 领域/Authority 编译测试。
- 未关闭：Host 席位防具库存、schema 11 持久化与迁移、Host CRUD、Transcript、Web 编辑器及完整库存 E2E。
- 旧 `ArmorIds` 仍保留兼容，后续必须通过每个角色独立的 ArmorInstanceId 迁移，不得把同一个防具实例分配给多个角色。

## 11. 防具独立库存与组合实例化（2026-12-27）

**状态：Host/Web 主流程已实现并通过 CI；席位转移专门回归测试待验收。**

| 领域 | 当前实现 | 约束/验收 |
|---|---|---|
| 个体模型 | `ArmorInstanceProfile`：名称、物理防御、法术防御、通道抗性；`ArmorInstance` 持有 Profile | Profile 校验走 `ContentValidation`；模板不被个体编辑污染 |
| 库存 | 每席位独立 `ArmorLibrary`，`CreateIsolatedCopy` 复制库存 | 角色转移不转移库存 |
| 持久化 | schema 11 `SeatArmorInventories` | schema 10 迁移按角色/槽位生成稳定唯一实例 ID；禁止角色间共享实例 |
| 组合引用 | `ArmorInstanceIds` 成为新组合引用；旧 `ArmorIds` 保留迁移/兼容入口 | 实例必须属于当前席位、定义匹配；一个实例不能被多个角色同时装备 |
| Host | 创建、Profile 更新、删除 API；库存 DTO 返回 `Armors` | 删除已装备实例返回 Conflict |
| Authority | Host 在 SetSlot 前归一化实例引用并注册 Profile | `ArmorComposition.Evaluate` 消费个体 Profile |
| Transcript | create/profile.update/delete 记录、重放、回退 | 删除记录包含 Profile 快照 |
| Web | 防具库存 CRUD/Profile 编辑；角色组成选择实例 ID | 不能再把 ArmorDefinition ID 当作防具个体 ID |

### 验证记录

- CI `51988677041`：schema 10 双角色迁移、Host CRUD、Web 构建/浏览器 E2E、全量测试与性能预算通过。
- CI `51989119056`：防具创建、Profile 更新、删除的 Transcript 导入重放通过。
- CI `51989523414`：已装备防具个体删除保护通过。
- CI `51989983584`：浏览器防具库存 create/edit/delete 工作流通过；Debug/Release、内容校验、完整测试、性能预算与 Windows 启动检查全部通过。
- CI `51990414178`：新增角色跨席位转移时防具库存仍归原席位的回归测试，待验收。

### 后续差距

1. 完成 `51990414178` 的跨席位库存归属回归验收；通过后关闭防具阶段。
2. 转向角色本体 Profile 和角色/装备/技能组合有效属性来源投影。

## 12. 角色 Profile 与有效属性投影收尾状态（2026-12-27）

**角色本体 Profile 第一版已贯通；统一有效属性投影刚加入，待 CI 验收。**

| 项目 | 当前事实 | 收尾状态 |
|---|---|---|
| 角色本体 | `CharacterInstanceProfile` 持有 MaxHp、BaseTick、武器类别、技能槽容量、物理/法术攻击和资源域配置 | 已有领域、持久化、Host、Transcript、Web、Authority 编译链路 |
| 角色编译 | `PreparationSession` 使用 `ApplyTo` 生成有效 RoleCoreDefinition，再进入 Authority 战斗编译 | 已接通 |
| 武器个体 | `WeaponInstanceProfile` 独立属性，WeaponCompiler 使用实例 Profile | 已接通 |
| 防具个体 | `ArmorInstanceProfile` 独立防御与抗性，ArmorComposition 计算汇总 | 已接通 |
| 技能个体 | 技能实例/订单配置及安装宿主关系独立；当前技能没有统一常驻数值修正模型 | 已接通现有主动效果语义；不新增未定义的被动属性 |
| 有效属性来源 | Authority 新增 `PreparationEffectiveAttributesView`，输出角色基础值、当前武器读条修正、防具来源和七通道最终抗性 | 本轮新增，CI 待验收 |
| 五种 JAR | 角色资源 Profile 当前只有一个 Shape、一个 Liquid 和初始容量 | 尚未表达五种 JAR 并存库存/配比，需按明确的资源语义补齐 |
| 冻结快照 | Kernel 的 `TickTarget` 实际按 `BaseTick + WeaponTickModifier` 计算 | 需补充预览与编译后快照一致性的端到端断言 |

### 本轮代码提交与验证

- `a571d43946df4280aa9c7d536a0794b2861c09fe`：增加 Authority 有效属性视图和 Web 来源明细展示。
- `d739542a07f04abb1c94d11db707b32ded1115f9`：增加浏览器断言，验证 Host 投影的有效读条目标与实例来源。
- `fb29201ac8ac8872001a851e52de4098ef2bcca0`：修正 Authority 测试中内容包防具库属性名。
- CI `51991425923`：对应 `fb29201`，完整流程待验收。之前两次失败运行分别来自测试 fixture 使用了不存在的 `ContentPackV2.Armors` 属性；代码源文件已通过 Debug 构建，fixture 已改为 `ArmorLibrary` 后由当前运行重新验证。

### 后续执行顺序

1. 完成 CI `51991425923`。
2. 补齐五种 JAR 的资源 Profile 表达及持久化/编辑/运行时边界。
3. 对齐 Authority 编译结果、战斗初始快照和 Transcript replay。
4. 更新最终差异矩阵并进行完整验收。
