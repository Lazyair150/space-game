# ATB 独立个体目标领域模型与迁移方案

> 对应任务纲领：`docs/ATB独立个体与组合系统任务指导纲领.md`
> 依据审计：`docs/ATB独立个体模型审计与迁移矩阵.md`
> 设计状态：阶段 1 初版目标模型；按现有代码复用与用户已明确要求制定。
> 范围：ATB；不涉及 V3。

---

## 1. 核心架构决定

不重建已经存在的 WeaponInstance / ArmorInstance / SkillInstance / SkillLibrary / SkillInstallationRegistry / WeaponComposition / ArmorComposition / RoleInstance。应将它们作为领域模型基础，把目前缺失的持久化个体状态、统一库存、宿主装配关系、Authority 验证和 Web 编辑工作流接通。

系统分为六个相互独立的层次：

1. **Definition**：共享原型，只提供创建默认值和类型能力，不承载某个玩家个体的改动。
2. **Instance**：有稳定 ID 的玩家拥有个体，拥有独立可编辑状态和生命周期。
3. **Inventory**：按玩家/席位持有不同类型的实例，不依附角色。
4. **Composition**：以实例 ID 建立装配关系，角色、武器、技能分别作为宿主或成员。
5. **Deployment**：角色个体进入战斗席位和阵位的关系，与个体身份、库存归属分离。
6. **Effective Battle State**：Authority 从角色本体属性、装配实例与规则编译出的有效战斗状态。

关系概览：

```text
PlayerInventory
  ├─ CharacterInstance*
  ├─ WeaponInstance*
  ├─ ArmorInstance*
  └─ SkillInstance*

CharacterInstance
  └─ CharacterProfile (editable intrinsic values)
  └─ CharacterComposition
       ├─ WeaponInstanceId* ──> WeaponInstance
       ├─ ArmorInstanceId*  ──> ArmorInstance
       └─ SkillSlot ─────────> SkillInstanceId

WeaponInstance
  └─ WeaponProfile (editable instance values)
  └─ SkillSlot ─────────────> SkillInstanceId

SkillInstance
  └─ Orders (instance-owned order configurations)

Deployment
  └─ CharacterInstanceId + roster slot + battlefield position

Authority Compile
  └─ Character/Weapon/Armor/Skill instance references
       + base profile
       + equipment modifiers
       + combat context
       -> frozen effective battle snapshot
```

## 2. 实例与模板模型

### 2.1 CharacterInstance

当前 `CharacterInstance` 只有 ID、RoleDefinitionId、Name。目标是在该持久身份上关联一个完整的 `CharacterProfile`（或将该 Profile 纳入 CharacterInstance 的状态值），至少包含：

- 基础生命/耐久值；
- 基础行动读条参数（当前模板字段 `BaseTick`）；
- 基础攻击/战斗通道参数；
- 阴阳属性；
- 五行/JAR 属性；
- 个体资源区容量；
- 允许使用的武器类型集合；
- 角色技能槽容量；
- 其他当前 RoleCoreDefinition 中属于角色本体、且用户可以编辑的字段。

创建个体时，将所选 RoleCoreDefinition 的默认值复制为该个体的初始 Profile。编辑个体只修改自己的 Profile，不回写共享 Definition；同模板创建的两个角色必须可独立修改。

角色 ID、模板来源 ID、实例名称、Profile、装配关系、库存归属分开保存。更改角色名称或 Profile 不改变 CharacterInstanceId。

**属性映射约束：**
- `RoleCoreDefinition.BaseTick` 是现有角色模板基础读条值；实例 Profile 的行动读条值作为其个体化值。
- `WeaponDefinition.TickModifier` 是武器个体来源于模板的读条修正；组合有效目标继续遵循 Authority 当前公式 `TickTarget = BaseTick + WeaponTickModifier`。
- `RoleWorldConstructDefinition.ResourceZoneInitialCapacity` 当前名称表达“初始容量”。阶段 1 必须明确它在游戏语义上是资源区初始容量、总容量还是硬上限；Profile 字段命名和 Authority 计算必须反映准确语义，不能与生产器 BufferCapacity、工作台 JarCapacity 混淆。
- 当前内容中的 `Persona` 是角色介绍文本；`LiquidKind` 明确定义 Empty/Yin/Yang；`ShapeCatalog` 的五个内置形状是木/火/土/金/水，且代码明确规定 Shape 只是语义标签、不能自行附加相生相克等机制；技能订单的 `OrderRequirement` 使用 ShapeId + LiquidKind + Count 表达具体 JAR 需求。
- 因此角色的“阴阳、五行（JAR）”应优先建模为资源域可接受的 Yin/Yang 液性、五种 Shape 对应的 JAR 资源配置/库存与其容量，而不是新增一套未经定义的五行战斗数值。必须把液性、五种 JAR 数量、资源区容量分开保存和编辑；不得把五种形状赋予当前规则尚未定义的相生相克机制。
- 角色 World 当前只提供单个 Shape/Liquid 与 ResourceZoneInitialCapacity；若用户需要五种 JAR 并存，角色实例资源 Profile 必须显式表达允许的 Shape 集合/初始库存，资源运行时仍由 Authority 校验。现有资源运行时区分 JarCapacity 与 LiquidCapacity；角色编辑器应分别呈现其真实语义，不能将生产器 BufferCapacity 或工作台 JarCapacity 混为角色资源区容量。

### 2.2 WeaponInstance

保留当前 WeaponInstanceId 和 WeaponInstance，补齐持久化实例状态：

- WeaponInstanceId；
- WeaponDefinitionId；
- 实例名称/自定义标签（如确有需要）；
- 该个体自己的可编辑战斗参数（从 WeaponDefinition 初始化默认值；哪些参数可编辑由 WeaponDefinition 的现有字段和内容规则确认）；
- 该个体自己的技能槽与装配关系。

同一 WeaponDefinition 可以创建多个 WeaponInstance；每个实例有不同 ID、可不同配置、可装配不同技能。切换当前/备用武器只改变角色组合中的引用/指针，不创建或销毁 WeaponInstance。

不能继续在 PreparationSession 编译时只按 seat/slot/template 派生武器 ID 作为其唯一存在形式。若旧档中有这样的 ID，迁移时可将其转为持久 WeaponInstanceId 并保存，后续移动、卸载和重新装备保持 ID 不变。

### 2.3 ArmorInstance

保留现有 ArmorInstanceId / ArmorInstance / ArmorEquipment / ArmorComposition。为防具建立与武器一致的独立库存和编辑生命周期。当前版本若不开放防具属性改造，至少保留稳定实例 ID、模板引用、独立库存和装备关系；若开放个体参数，必须在 Profile 中持久化，不能直接修改共享 ArmorDefinition。

### 2.4 SkillInstance 与 SkillOrderInstance

保留现有 SkillInstanceId、SkillInstance、SkillKind、SkillLibrary、SkillInstallationRegistry、SkillInstallation。

- SkillInstance 是独立库存个体，拥有自己的 Orders。
- SkillInstance 的 DefinitionId/Kind 决定技能类型；SkillKind.Character 只能进入角色技能槽，SkillKind.Weapon 只能进入武器技能槽。这是当前已存在的类型约束，不因库存独立而取消。
- 角色技能槽与武器技能槽只保存 SkillInstanceId 引用；技能实例自身及 Orders 不复制进宿主对象。
- 一个 SkillInstance 同一时间最多安装在一个槽位；拆卸后回到库存，替换后旧实例回到库存，不销毁。
- `SkillOrderInstance` 第一版继续作为 SkillInstance 的拥有配置（具备自己的 order id、requirements、enabled）；不强制建立独立订单仓库。只有当订单需要脱离技能独立库存、转移、复用或拥有独立编辑生命周期时，才升级为 OrderInstance 顶层实体。

技能库存独立于角色个体。现有创建/初始化流程会为每个角色模板生成 starter scroll。迁移时必须保留现有 starter scroll 的实例身份和数量；第一版新角色仍按当前起始规则获得同等 starter scroll 数量，但通过显式的 GrantSkillInstances 策略发放到玩家/席位库存，而不是嵌套进角色库存。后续若游戏经济规则调整，再单独修改发放策略，不把库存归属与发放规则混为一谈。

## 3. Inventory 设计

当前本地双人/Hotseat 架构以 `PlayerSide` 为库存边界，第一版采用玩家/席位级统一库存：

`PlayerInventory = Characters + Weapons + Armors + Skills`

- 每个 PlayerSide 有自己的四类库存；玩家之间不可互相装配、编辑或读取私有实例。
- Inventory 负责个体持有/可用状态；安装到角色/武器是另一份 Composition 关系。
- 个体卸载不等于删除；移库/转移不等于重新创建；所有操作保持实例 ID。
- 角色、武器、防具、技能都可以在没有角色上下文时创建和编辑。
- 仓库按类型分区，但实例详情、属性、当前安装宿主和历史变更可以统一呈现。
- 模板目录仍只用于浏览 Definition 和从 Definition 创建新实例；不再把模板目录误作实例库存。

## 4. Composition 与装配不变量

### 4.1 角色组合

CharacterComposition 由角色本体 Profile 和以下关系构成：
- 武器槽引用 WeaponInstanceId；
- 防具槽引用 ArmorInstanceId；
- 角色技能槽引用 SkillInstanceId。

现有两个武器槽/当前武器指针先保留；是否将槽数量做成 Definition 可配置，需依据内容设计另行决定，不在此次擅自改变。

### 4.2 武器组合

每个 WeaponInstance 有自己的 SkillSlotCollection；角色装配武器时不复制武器的技能槽/订单。武器脱离角色后仍保留自身技能安装关系。

### 4.3 技能安装

- 角色/武器只安装允许 Kind 的技能实例。
- SkillInstallationRegistry 继续确保同一玩家库存内一个技能实例最多安装在一个槽位。
- 跨宿主移动技能应作为一个原子操作：从源槽卸载并装入目标槽；失败则恢复原状态。
- 删除技能实例前必须先卸载，或由 Authority 在同一事务内完成卸载+删除。
- 同一 SkillDefinition 可以创建多个 SkillInstance；每个实例的 Orders 独立。

### 4.4 武器类型兼容

- 角色 Profile 中 `AllowedWeaponCategories` 是正式的装备约束。
- 候选查询只返回与角色允许类别匹配的 WeaponInstance；无兼容候选时显示空态。
- SetSlot/装配命令必须在 Authority 校验类别；前端过滤只是辅助，不是安全/规则边界。
- 不兼容武器不得被“保存为合法配置后等到运行时再决定”。
- 需要更新当前测试中明确允许 disallowed category 的断言。

## 5. 有效属性解析

战斗编译统一调用 Composition Resolver，返回有来源可追踪的有效属性视图：

```text
EffectiveCharacter =
    CharacterProfile (intrinsic)
  + EquippedWeapon modifiers
  + EquippedArmor modifiers
  + InstalledSkill modifiers (only where rules define such modifiers)
  + Encounter/Tempo context
```

必须至少暴露：
- Character BaseTick；
- Current Weapon TickModifier；
- Effective TickTarget；
- 各攻击/防御/通道基础值；
- 防具物理/魔法防御与通道抗性来源；
- 资源区容量与各模块容量的区分；
- 每项修正来自哪个 WeaponInstanceId / ArmorInstanceId / SkillInstanceId；
- 装卸前后差值。

当前已知公式：
`TickTarget = Character BaseTick + Current Weapon TickModifier`。
Tempo.ProgressPerTick 是战斗环境节奏参数，不属于角色个体属性。

有效属性只在 Authority 解析；Host 只持久化配置和投影结果；Web 不自行计算最终值。进入战斗时冻结组合快照，战斗期间仓库编辑不改变当前 Session。

## 6. Host 持久化与迁移

当前 `PlayerCharacterCollectionStore` schema version 为 4，持久化 Character Profiles 和按 CharacterInstanceId 分组的 SkillLibraries。目标 schema 至少增加：

- Characters：CharacterInstance + CharacterProfile + CharacterComposition + Owner；
- Weapons：WeaponInstance state + Owner；
- Armors：ArmorInstance state + Owner；
- Skills：SkillInstance + Orders + Owner；
- 关系：Character→Weapon/Armor/Skill、Weapon→Skill（可存于组合表或宿主实例状态，但必须显式、可校验）。

可将现有 Store 扩展为统一 `PlayerInstanceCollectionStore`，也可内部拆成多个 Store；对外由一个原子事务协调。不要因重命名而破坏现有 archive。

### 6.1 Schema 迁移原则

- 从当前 schema 4 迁移到新 schema；只在全部新结构验证通过后原子替换存档。
- 原档损坏、未知模板、重复 ID、无效关系时保留原始文件并进入保护模式；不得静默覆盖。
- 现有 CharacterInstanceId 与 SkillInstanceId 必须保持。
- 将旧角色 Loadout 中的 WeaponInstanceId 转成独立 WeaponInstance 记录；如果 ID 缺失，按 CharacterInstanceId + slot + WeaponDefinitionId 生成确定性 ID 并写入档案。
- 将旧 ArmorIds（模板 ID）迁移成独立 ArmorInstance 记录，生成确定性 ArmorInstanceId 并保存；每个已装备防具引用对应实例 ID。
- 将旧 CharacterSkillLibraries 合并到对应 PlayerSide 的 SkillInventory，保留每个 SkillInstanceId 和 Orders；原角色的技能安装关系迁移为 Character/Weapon SkillSlot 引用。
- 对旧 starter scroll 保持迁移时身份不变；新角色创建不再自动生成整套技能副本。
- 若同一实例被多个角色/武器引用，依据当前唯一安装不变量保留一个合法安装，其余关系报告冲突并保留原档，不得复制技能 ID 伪造新实例。

## 7. Host API 与投影契约

建立统一的类型化实例接口：
- list/create/read/update/archive/delete；
- move/transfer inventory ownership；
- install/uninstall/replace composition relation；
- query compatible candidates；
- preview composition/effective attributes。

所有写命令都要包含当前 Revision、实例 ID、宿主 ID（若为装配操作）、槽位 ID（若为装配操作）。Authority 验证 Owner、存在性、类型、兼容性、容量和唯一安装约束；Host 保证持久化事务、Revision 与 transcript 一致。

投影分离：
- DefinitionCatalogDto；
- PlayerInventoryDto；
- CharacterInstanceDto / WeaponInstanceDto / ArmorInstanceDto / SkillInstanceDto；
- CompositionDto；
- EffectiveAttributePreviewDto。

不得把“角色技能库”作为唯一技能库存 API；保留兼容旧客户端的时间应由迁移策略决定，不提供旧版 UI 开关。

## 8. Web 工作区

前端导航按工作流程划分：

1. **模板目录**：查找原型并创建实例。
2. **角色库**：编辑角色本体 Profile，查看其武器/防具/技能装配。
3. **武器库**：独立创建、编辑武器个体，给武器装配技能。
4. **防具库**：独立创建、编辑防具个体。
5. **技能库**：独立创建、编辑技能个体和 Orders；显示安装状态/宿主。
6. **装配工作台**：选定宿主，查看合法库存候选、槽位、容量和属性预览；角色/武器作为不同宿主上下文。
7. **战斗准备**：从现有角色个体选择部署；可选择已有组合，也可在战前调整关系；候选遵守角色个体允许武器类型。
8. **战斗与回放**：显示冻结后的实例关系、有效属性和来源。

个体编辑页面不要求先选角色。角色详情可以查看其装配，但不能把武器/技能编辑器重新嵌回角色表单。

## 9. 分阶段编码顺序

1. 先完成统一持久化模型与 schema 迁移（保留现有 ID 和 archive 安全）。
2. 将 PreparationSession 的角色级 SkillLibrary 改为玩家/席位级 SkillLibrary；装配关系显式保存。
3. 将 WeaponInstance / ArmorInstance 从 Preparation 临时组成迁入真实独立库存，并将 CharacterComposition 改为引用实例 ID。
4. 为 CharacterInstance 增加 Profile；为 WeaponInstance 增加必要的个体属性状态；不回写共享 Definition。
5. 在 Authority 实施角色武器类别兼容校验和组合有效属性解析。
6. 扩展 Host DTO/API/Transcript/Replay。
7. 实现仓库和各类型个体编辑器。
8. 实现通用装配工作台、兼容候选和有效属性预览。
9. 完成真实战斗、重启、导出/导入回放端到端验证。

## 10. 阶段 1 验收标准

- 同一角色模板可创建两个角色实例，编辑阴阳/五行-JAR/资源容量/武器类别/基础读条后互不影响；刷新和重启后保持。
- 同一武器模板可创建两个武器实例，实例 ID 独立，个体配置与装配技能互不影响。
- 无角色上下文时可以创建/编辑/删除武器和技能实例。
- SkillLibrary 对一个玩家席位统一；角色和武器都能从同一库存安装合法 SkillInstance；同一技能实例不能同时装到两个槽。
- SkillInstance 的 Orders 归该技能实例，两个同 Definition 技能的订单配置互不影响。
- 角色只看到符合自己 AllowedWeaponCategories 的武器个体候选；直接伪造不兼容装配请求由 Authority 拒绝。
- 角色本体 BaseTick 和武器 TickModifier 分别可见；有效 TickTarget 按 Authority 公式解析。
- 装卸武器/防具后有效值重算；卸载后无旧修正残留。
- 开战快照不受后续仓库编辑影响；转录/回放还原同一实例身份和组合。
- 旧 schema 4 存档升级后角色/技能身份、订单配置、装备组合保留；失败不覆盖原档。


---

## 11. 实施状态校正（2026-12-26）

目标模型保持不变，但实施顺序以当前代码为准：

- 角色实例 Profile 的第一版已经实现并持久化；当前存档版本是 **schema 5**，不是本文件第 6 节旧描述中的 schema 4。schema 4 是当前支持迁移的旧版本。
- `CharacterInstanceProfile` 已覆盖 MaxHp、BaseTick、WeaponCategories、SkillSlotCapacity、PhysicalAttack、MagicAttack，以及单一 Shape/Liquid/ResourceZoneInitialCapacity 资源配置；它尚未覆盖五种 JAR 的独立库存/配比语义。
- 武器类别约束已在 PreparationSession.SetSlot 的 Authority 路径校验；接下来仍需验证 Web 候选过滤和实例库存来源。
- 领域层的 WeaponInstance、ArmorInstance、SkillInstance 与技能安装关系已存在；不再重复创建同名模型。Host 持久化仍只有角色与角色级 SkillLibraries，武器/防具独立库存和席位级技能库存尚未落地。
- 当前武器实例仍在战斗编译时从 WeaponComposition 临时物化；防具关系仍以 ArmorDefinition ID 为主；这两者都不满足独立实例库存要求。
- 当前技能库存按 CharacterInstanceId 分组，技能创建/删除/转移 API 也要求角色 ID；必须迁移为 PlayerSide 级统一 SkillLibrary，再把安装关系作为独立 Composition 保存。

下一阶段实际编码前，先完成审计矩阵第 8.5 节剩余追踪（Kernel TickTarget 公式、资源 Profile 的五种 JAR 语义、Web Profile 编辑与候选过滤、转录快照边界），然后设计 schema 6 的原子迁移。schema 6 不得只将 JSON 键从 CharacterSkillLibraries 改名为 Skills；必须同时保存每个技能实例的 PlayerSide 所有权，并确保已安装实例的宿主/槽位关系可恢复，迁移时保留原 SkillInstanceId 与 Orders。


---

## 12. 第一阶段实施结果：席位级技能库存（2026-12-26）

本节覆盖并取代第 11 节中“当前技能库存仍按 CharacterInstanceId 分组、schema 5”的旧状态。

### 已实现

- 存档当前版本为 **schema 6**。持久化技能库存改为 `SeatSkillInventories`，按 `PlayerSide` 唯一拥有。
- schema 4/5 的 `CharacterSkillLibraries` 在加载时按角色 Owner 合并为席位库存，保留原 SkillInstanceId、DefinitionId、Kind 与 Orders；重复 ID/未知定义/非法记录触发 archive preservation，不静默覆盖原档。
- 新角色创建不再生成独立技能库；新存档每个席位初始化一次 starter scroll。显式空库存会跨重启保持为空。
- PreparationSession 以席位库存解析角色和武器技能槽；同一 SkillInstanceId 不能同时安装在多个宿主。清空安装关系后，原实例仍留在席位库存，可再次安装。
- 创建/删除技能 API 改为席位上下文，不要求 CharacterInstanceId；技能 Orders 归 SkillInstance。
- 删除技能时清理所有相关组合安装引用。旧角色间卷轴转移 API 退役。
- 新 transcript 通过现有 Seat 字段记录技能库存 Owner；旧转移操作以兼容方式回放。
- Web 已使用 `view.skillInventory`，不再显示角色间卷轴转移操作。

### 已验证

完整 CI 在提交 `6dd3f879ecc704cda1d0aefab46302541ed6066f` 通过，包括 Debug/Release、两项浏览器 E2E、ATB 全量测试、性能预算和 Windows Launcher Smoke。其后的工厂命名与 UI 辅助函数清理属于同一实现的语义整理，仍需由最新分支 CI 再次确认。

### 当前阶段边界

技能库存所有权已独立于角色，但安装关系尚未从角色 Loadout 抽离为独立持久化 Composition。Web 也尚未建立独立技能库工作区。WeaponInstance / ArmorInstance 仍未持久化为席位级库存；它们的编辑、组合预览和完整快照仍是后续阶段。角色跨席位转移时，当前实现保留源席位库存，并清除被转移角色 Loadout 中的技能安装引用。

### 下一阶段执行顺序

1. 将角色 Loadout 中的武器/防具/技能安装关系迁移到独立 Composition 持久化表，保持角色本体与组合记录分离。
2. 将 WeaponInstance 迁移为 PlayerSide 级库存；当前/备用武器槽引用 WeaponInstanceId，不再临时按 WeaponDefinition 物化。
3. 将 ArmorInstance 迁移为 PlayerSide 级库存；防具组合引用 ArmorInstanceId。
4. 扩展 Host API、Transcript、Replay 与 Web 独立库存工作区。
5. 实现组合属性来源明细和有效值预览，再验证战斗快照冻结实例与关系。

五种 JAR 的库存/配比语义仍需按用户的目标模型明确后再实现；不得从现有单一 ShapeId 推断出不存在的五行数值规则。


---

## 13. 第二阶段实施结果：独立 Composition 持久化（2026-12-27）

本节覆盖第 12 节“安装关系尚未从角色 Loadout 抽离”的旧状态。

### 已落地的代码

- 当前存档版本为 schema 7。
- 角色持久化记录只保存身份、Owner、RoleId、名称和 CharacterInstanceProfile；写盘时不序列化 Loadout。
- 独立 Compositions 集合按 CharacterInstanceId 关联角色，并保存当前装备槽、技能安装引用、武器实例引用和防具引用等组合选择。
- 兼容读取 schema 4/5/6 中内嵌在角色记录里的 Loadout，并迁移到独立 Compositions；schema 7 混合格式进入 archive preservation。
- Store 的 Clone、TryGet、SaveLoadout、ClearLoadout、UpdateProfile、TransferOwner、RemoveSkillInstance 已同步使用独立组合记录，并对写盘失败进行状态回滚。
- 转录中的角色跨席位转移操作保存转移前组合；回放撤销该转移时恢复源席位组合。技能实例和 Orders 仍由席位库存拥有，不随角色转移。
- 加载时验证组合宿主、角色/职业身份、技能实例归属和重复安装。无效引用进入 archive preservation，避免静默断链。

### 验证状态

- 新增 schema 6 → schema 7 的 Composition 迁移测试，检查角色记录不再包含 Loadout，并验证组合中的技能实例引用保持不变。
- 本次实现已触发 CI；最新运行结果以分支 Actions 页面为准。Debug/Release、Host E2E、完整 .NET 测试及 Windows Launcher Smoke 全部通过前，不标记本阶段验证完成。

### 仍然需要完成的目标

1. Composition 仍复用 PreparationSlotSelection 作为持久化 DTO；下一步应演进为明确的 CharacterComposition / WeaponInstallation / ArmorInstallation 领域关系，而不是长期依赖准备阶段传输模型。
2. WeaponInstance / ArmorInstance 仍未进入席位级库存。当前武器与防具实例在编译阶段由 Definition 临时构造，不能代表可编辑、可转移、可独立保存的个体。
3. Web 需要提供独立武器/防具库存工作区，以及组合编辑与有效属性来源预览。
4. 战斗编译必须从已保存的组合关系解析稳定的实例 ID，并冻结角色 Profile、武器/防具 Profile、技能实例和订单配置。
5. 五种 JAR 的库存与配比语义未定，不得从现有单一 Shape/Liquid/Capacity 字段推导数值规则。

### 下一阶段任务

**阶段 3A：WeaponInstance 席位库存。** 先审计现有 WeaponInstance/WeaponComposition 的字段、构造器与规则约束；确定库存 Owner、稳定 ID、DefinitionId 与个体 Profile 的关系。然后完成 schema 8 迁移、Host CRUD/API、Transcript/Replay、PreparationSession 安装引用、战斗编译和 Web 库存工作区，并覆盖重启、跨角色安装、跨席位转移、删除已安装实例、历史存档迁移测试。

**阶段 3B：ArmorInstance 席位库存。** 复用同一生命周期和所有权规则；防具槽位只保存 ArmorInstanceId，禁止从 ArmorDefinition 临时生成伪个体。

**阶段 3C：组合与战斗快照。** 将 Composition 从准备 DTO 中解耦，输出属性来源明细与有效值预览，冻结可复现的战斗快照。



---

## 14. 第三阶段起步：WeaponInstance 席位库存（schema 8）

本节覆盖第 13 节“WeaponInstance / ArmorInstance 尚未进入席位库存”的旧状态。

### 已落地

- 存档版本升级为 schema 8，SeatWeaponInventories 按 PlayerSide 保存武器个体。
- WeaponLibrary 以 WeaponInstanceId 管理实例；同一 DefinitionId 可创建多个不同个体。
- schema 4–7 迁移会从角色组合中提取当前/备用武器，生成按角色与槽位确定的稳定迁移 ID，避免旧版按 seat/slot/definition 生成的 ID 在不同角色历史组合间碰撞。
- 新装备选择使用拥有的 WeaponInstanceId；首次从模板装备时由 Authority 生成实例 ID，Host 保存该 ID 和 DefinitionId。
- Host 提供创建/删除武器个体接口；删除仍被任意角色组合引用的武器会冲突。清空组合只解除安装，不删除库存。
- 角色移交只移交角色身份，不移交武器库存；其组合中的武器引用会被解除，原席位继续持有武器。
- Web 显示当前席位武器库存，并允许从模板创建个体、在角色组合中选择具体实例、删除未安装实例。
- Transcript 记录武器创建/删除操作，并在回放中重建相同实例 ID。

### 当前边界

- 这是库存身份和生命周期的第一条垂直切片，不是完整 WeaponInstance 模型。
- 武器技能安装列表目前仍在角色 Composition 的旧字段中，未下沉到 WeaponInstance 的技能槽状态。
- WeaponInstance 尚无可编辑 Profile；目前个体数据仅包含 InstanceId 与 DefinitionId。
- 编译战斗时还没有从持久化 WeaponInstance 快照冻结完整武器状态。
- ArmorInstance 仍未独立库存化。

### 下一步实施

**阶段 3A-2：武器技能槽归属迁移。** WeaponInstance 持有自身 SkillSlotCollection；组合只引用 WeaponInstanceId。安装/卸载/删除技能必须在同一席位范围内验证，防止一个技能实例同时安装到角色、武器或多个武器。迁移旧 Composition 的武器技能数组时保留 SkillInstanceId 和槽位顺序。

**阶段 3A-3：武器个体 Profile。** 明确哪些字段是 Definition 默认值、哪些字段是可编辑个体值，建立 WeaponInstanceProfile 与规范化/验证规则；不要复制一份完整 Definition 后形成双重真相。

**阶段 3A-4：战斗编译与快照。** 编译必须按 WeaponInstanceId 解析库存中的真实实例，冻结个体 Profile、技能槽和订单；Transcript/Replay 必须重建同样的实例身份与状态。

**阶段 3B：ArmorInstance。** 创建席位级防具库存，防具组合仅引用 ArmorInstanceId，迁移旧 ArmorIds 并保持合法零防具状态。

**阶段 3C：组合预览。** 输出属性来源明细、有效值预览和可复现战斗快照。五种 JAR 的具体库存/配比语义未定之前，不扩展其数值机制。

---

## 15. 第三阶段继续：武器技能槽归属迁移（schema 9，已验证）

### 目标模型落地

- `WeaponInstance` 是玩家席位拥有的武器个体；它持有自己的 `SkillSlotCollection`。多个武器个体可以引用同一个 `WeaponDefinition`，但各自拥有独立的实例 ID 和技能安装状态。
- `SkillInstance` 仍由 PlayerSide 席位库存拥有，SkillInstanceId 与 Orders 不因安装、卸载、武器切换或角色移交而改变。
- 角色 Composition 保存当前/备用 WeaponInstanceId，不再持久化武器技能实例数组作为第二份事实。准备层为兼容现有工作流投影技能引用；写盘时技能槽状态回到武器个体。
- 同一席位的角色技能槽和所有武器技能槽必须共享“一个技能实例最多安装一次”的约束。Host 保存组合时再次验证席位归属、SkillKind、武器槽容量与跨宿主重复安装，不能只依赖浏览器校验。

### schema 9 迁移与生命周期

- schema 4–7：先按既有规则把角色 Loadout 迁移为 Composition、生成稳定 WeaponInstance，再把 Composition 中的当前/备用武器技能引用迁入对应武器个体。
- schema 8：保留已经存在的 WeaponInstanceId，只将 Composition 内嵌的武器技能引用下沉到相应 WeaponInstance。
- 迁移保留 SkillInstanceId、技能实例本体与 Orders。无法解析的武器引用、技能引用、SkillKind 或槽容量冲突进入 archive preservation，不得静默丢弃或重新生成技能实例 ID。
- 创建武器个体时创建空技能槽；安装技能时只改变 WeaponInstance 的槽引用。卸下武器只解除角色组合引用，不销毁武器或其技能。
- 删除技能时，从席位技能库存删除实例，并清理该实例在角色及武器上的全部安装引用。删除仍被组合引用的武器被拒绝；删除未安装武器不会连带删除席位技能库存中的技能实例。
- Transcript 对准备组合记录归一化后的武器实例和技能引用；武器删除记录携带删除前的技能槽快照，确保回放可恢复同一实例状态。

### 验证结果

CI run [51981309652](https://github.com/Lazyair150/space-game/actions/runs/51981309652) 已通过 Debug/Release 构建、内容包校验、两项浏览器 E2E、全量 ATB .NET 测试、隔离性能预算及 Windows Launcher Smoke。Host 测试覆盖安装、卸下、重启和删除技能后的引用清理；迁移测试验证旧组合技能 ID 迁入 WeaponInstance。

### 下一步：阶段 3A-3，武器个体 Profile

先审计 WeaponDefinition 与 WeaponCompiler 的属性来源，再明确：
1. 模板默认属性：所有引用同一 WeaponDefinition 的武器共享。
2. 武器个体可编辑属性：必须以 WeaponInstanceProfile 独立保存，并定义合法范围/归一化。
3. 安装派生属性：由技能槽、技能实例和订单计算，不复制回模板或基础 Profile。
4. 战斗有效属性：由模板默认值、个体 Profile、安装效果按明确优先级合成，并在战斗开始时冻结可复现快照。

在完成逐字段来源矩阵前，不先造一个复制 WeaponDefinition 全字段的 WeaponInstanceProfile，也不改变当前 TickModifier 公式。ArmorInstance 库存化仍在其后；五种 JAR 的正式语义未明确前不扩展相关数值机制。

## 16. WeaponDefinition 字段来源审计：WeaponInstance Profile 的边界

本节基于 `ContentDefinitions.cs`、`ContentValidation.cs`、`WeaponCompiler.cs`、Kernel `WeaponProfile` 与当前 base 2.12.0 内容包核对。当前 WeaponInstance 只持有 Definition 和 SkillSlotCollection；编译器仍直接把 Definition 转为 Kernel WeaponProfile。

| 字段 | 当前来源/用途 | 个体模型建议 | 原因与约束 |
|---|---|---|---|
| `Id` | WeaponDefinition 模板身份 | 不可编辑；WeaponInstance 只引用 DefinitionId | 个体身份另由 WeaponInstanceId 表示，不能修改模板身份 |
| `Name` | 模板显示名称 | 个体可覆盖，默认继承模板名称 | 只影响个体显示，不参与战斗公式 |
| `Category` | 武器分类；参与角色 WeaponCategories 兼容过滤 | 第一版保持模板固定 | 改分类会改变角色能否装备，必须处理已装备角色的兼容性与移除策略 |
| `HitCount` | 单体多段攻击段数 | 个体可编辑 | 影响伤害段数；继续使用现有 ContentValidation 约束 |
| `Range` | 攻击距离 | 个体可编辑 | 直接改变目标合法性；必须通过正数校验 |
| `TargetMode` | Single / Group / Random | 个体可编辑 | Group/Random 当前要求 HitCount=1，继续复用现有约束 |
| `TickModifier` | 参与读条目标计算 | 个体可编辑 | 当前 Kernel 初始目标为 BaseTick + WeaponTickModifier；不把有效 TickTarget 写回武器 Profile |
| `DamagePanel` | 各伤害通道的基础分量 | 个体可编辑 | 通道必须唯一、金额为正，面板最多三个通道，物理/魔法通道约束不变 |
| `AttackKind` | Physical / Magic | 个体可编辑 | 决定伤害系数和通道约束，必须与 DamagePanel 一致 |
| `PhysicalCoefficientBasisPoints` / `MagicCoefficientBasisPoints` | 对应攻击属性的伤害系数 | 个体可编辑 | 非负；对应攻击类型必须有正系数 |
| `SegmentMultipliersBasisPoints` | 每段伤害倍率；缺省时每段 10000 | 个体可编辑 | 数量必须等于 HitCount；保留总倍率预算和单段占比限制 |
| `SkillSlotCapacity` | 构造 WeaponInstance.SkillSlotCollection 的结构容量 | 第一版保持模板固定 | 改小会使已安装技能无槽可落；改大属于扩容规则，不应与战斗数值 Profile 混为一谈 |
| `Note` | 内容包说明文字 | 继续继承模板，不复制进战斗 Profile | 仅描述性元数据，不进入 Kernel WeaponProfile |
| `BaseDamage` / `DamagePerHit` | DamagePanel.Amount 求和的派生值 | 不独立保存、不单独编辑 | 防止与 DamagePanel 形成两份真相 |
| `SegmentMultipliers` | 缺省倍率归一化为每段 10000 | 由 HitCount 与可选倍率派生 | 不需要另存一份归一化结果 |
| 当前/备用槽位、当前指针 | WeaponComposition 的安装关系 | 留在 CharacterComposition | 不是武器自身属性；切换只改变指针，不改变武器个体 |
| 已安装技能、技能订单 | WeaponInstance.SkillSlotCollection 引用席位 SkillInstanceId；Orders 属于 SkillInstance | 不复制到 WeaponInstanceProfile | 安装关系和实例库存分离，技能实例及订单始终由席位库存拥有 |

### Profile 第一版实施边界

- `WeaponInstanceProfile` 作为个体可编辑战斗参数快照，在创建 WeaponInstance 时从 WeaponDefinition 复制可编辑字段；之后修改个体 Profile 不回写共享模板。
- `WeaponInstance` 同时保留不可变 DefinitionId 和 Profile。Definition 负责模板来源与不可编辑元数据；Profile 是该武器个体战斗参数的唯一有效来源。不要再让编译器绕过 Profile 直接读取 Definition 的可编辑字段。
- Profile 的校验必须调用同一套武器约束，避免内容包校验与个体编辑器出现两套规则。另需验证修改后的 Category 仍能被所有已装备角色使用；第一版直接固定 Category，避免隐式卸装。
- `SkillSlotCapacity` 暂时固定在 Definition，武器技能槽仍由容量构造；后续若允许扩容/缩容，必须单独定义容量变化时安装关系的迁移规则。
- Kernel WeaponProfile 是战斗编译产物，不是持久化对象。编译时从 WeaponInstance 的有效 Profile 生成 Kernel Profile，再附加由 SkillSlotCollection 解析出的 SkillIds。
- 有效 TickTarget 仍由角色 BaseTick 与当前武器 TickModifier 计算；不把回合调度结果写入 WeaponInstanceProfile，也不改变当前 TimingPolicy 的重排语义。

### 当前内容包观察

base 2.12.0 有 22 个 WeaponDefinition；当前 22 个模板的 SkillSlotCapacity 均为 2。物理武器主要使用 Strike/Slash 通道；法杖模板使用 Wood/Fire/Water 等元素通道。当前内容只提供模板值，没有 WeaponInstance 个体数值实例或词缀/随机词条数据，因此第一版 Profile 应从模板值复制，不得凭空引入强化等级、随机词条、耐久或五行相生机制。

