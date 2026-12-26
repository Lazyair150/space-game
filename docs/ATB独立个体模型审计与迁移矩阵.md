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
