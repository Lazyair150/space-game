# ATB 配置自由与领域边界纠偏

> 状态：实施中  
> 适用范围：ATB 核心领域、Authority 准备编排、Host API、玩家集合持久化、资源运行时与 Web 工作台。  
> 明确排除：V3 及其集成/兼容模块；本次不以 V3 作为架构依据，也不扩展 V3 工作。

## 1. 目标

ATB 应当是由多个独立概念对象和领域规则组成的系统，而不是由系统替玩家判断“正确配置”的配置向导。

用户有权建立暂时无法运行、相互不匹配、甚至策略上明显不合理的组合。配置阶段负责保存用户表达的配置；运行阶段负责按真实领域规则尝试执行，并返回可解释的失败、阻塞或结果。运行失败不能反向成为禁止保存配置的理由。

本次改造的目标是让这一原则贯穿数据模型、持久化、命令契约、Authority、运行时与 Web 界面，而不是只移除浏览器端的 disabled 或校验提示。

## 2. 不可破坏的架构原则

### 2.1 概念独立、职责不扩散

- 角色、工作台、生产器、武器、防具、技能定义、技能卷轴实例、订单实例、资源域、装备/安装关系均是不同概念。
- 一个概念可以通过显式关系被另一个概念持有、安装、引用或使用，但不能因此把被引用概念的职责吞并到拥有者中。
- 角色是角色个体；它可以持有/装备/安装其他个体，但不是技能定义、订单、生产器或工作台的全局管理器。
- 工作台和生产器应保留自己的定义、实例身份、参数和生命周期。角色领域可持有它们的组成关系，但不得把角色模板属性当成所有模块实例的强制配置来源。
- 结构完整性校验可以拒绝不存在的引用、重复的实例身份、错误类型、非法序列化结构等；不得用策略偏好或当前运行能力替用户做配置决策。

### 2.2 配置行为与运行行为分离

配置阶段允许保存：
- 当前角色暂时无法使用的武器或武器类别；
- 当前角色暂时无法触发的技能；
- 订单所需液性与当前资源域不匹配的订单；
- 当前生产器/工作台无法生产、接收或处理的资源组合；
- 数量尚未达到技能等级门槛的订单；
- 当前没有资源域、没有生产器或没有工作台，但用户仍希望先保存其对象与配置的状态。

运行阶段才判断：
- 当前个体是否具有执行该操作的能力；
- 资源是否存在、液性/形状是否匹配；
- 工作台槽位、容量、接受类型和处理规则是否满足；
- 生产器输出是否能被当前资源域接纳；
- 订单是否达到触发等级与执行条件；
- 技能是否已安装、是否处于可触发状态。

运行失败应返回运行层原因（例如资源不匹配、能力不可用、资源不足），不应删除或回滚用户已保存的配置。

### 2.3 关系显式，不以 UI 假象代替数据隔离

每一种关系必须有明确的主键和生命周期：
- 持有：角色个体持有技能卷轴实例；
- 安装：技能卷轴实例安装到角色槽或武器实例槽；
- 装配：武器/防具/模块实例进入角色组成；
- 订单归属：订单实例归属于某一份技能卷轴实例；
- 部署：角色个体进入准备席位/阵位。

显示一个看似独立的 ID 不等于隔离成立。必须检查实际存储键、序列化结构、命令目标、投影路径和运行时查找键。

## 3. 技能模型：定义、卷轴实例、订单实例三层

### 3.1 SkillDefinition（技能定义）

- 技能仓库是统一的定义目录，按定义 ID/名称管理技能类型。
- 定义只包含技能本身的基础信息、等级效果、参数、说明和必要的类型元数据。
- 定义不保存玩家的订单配置，不作为订单共享状态的宿主。
- 同一技能定义可以实例化为任意多份独立技能卷轴。

### 3.2 SkillInstance（技能卷轴实例）

- 每份卷轴有唯一且稳定的 SkillInstanceId；它是卷轴本身的全局身份，不得编码当前持有者，也不得在删除后复用。
- 每份卷轴引用一个 SkillDefinitionId，但拥有独立身份、生命周期、持有关系和订单集合。
- 同一个角色可以持有同一技能定义的多份卷轴；这些实例不能因定义相同而合并。
- 当前持有关系由角色个体的 SkillLibrary 成员关系明确表达：`CharacterInstanceId -> SkillInstanceId`。不得再用 SkillInstanceId 字符串前缀推断当前持有者。
- 卷轴从角色 A 转移到角色 B 时，只改变两者库存的成员关系；SkillInstanceId、订单 ID、订单字段全部保持原样，不得删除后重建。
- 安装/卸下只改变显式安装关系，不复制卷轴、不改变卷轴 ID。

### 3.3 OrderInstance（订单实例）

- 订单 ID 在所属 SkillInstance 内唯一；订单的完整身份是 `SkillInstanceId + OrderId`，并且必须以 SkillInstanceId 为归属主键。
- 订单的需求形状、液性、数量、启用状态等均为该订单实例自己的配置。
- 同定义技能的两份卷轴可以有完全不同的订单集合；同一卷轴中的不同订单也相互独立。
- 编辑、启用、禁用、删除一份订单，只能影响目标 SkillInstanceId 下的目标订单实例。
- 订单执行时通过 SkillInstanceId + OrderInstanceId 定位；禁止通过 SkillDefinitionId 或技能名称定位共享订单。

## 4. 当前代码审计中已确认的事实

以下是本次开始修改前，从分支 `zcode+1` 实际代码确认的情况：

1. `SkillInstance` 已包含 `Orders`，`SkillOrderInstance` 也有自己的需求列表和 Enabled 状态。这是正确方向，但不代表实例隔离已完整。
2. `PlayerCharacterCollectionStore` 已按 CharacterInstanceId 持久化技能列表，技能实例 ID 目前由 `character:{characterId}/skill:{definitionId}` 派生。
3. `CharacterSkillLibrary.BuildFresh` 当前每个技能定义只创建一个实例；`Reconcile` 以 DefinitionId 为键保留实例，因此同一角色无法拥有同定义的多份卷轴。这与本纲领要求冲突。
4. `PreparationSession.ConfigureSkillOrders` 当前在保存订单时执行技能最低等级门槛校验，并通过已安装角色的 World.Liquid 检查订单液性。它会在配置阶段拒绝保存尚不能运行的订单。
5. `PreparationSession.SetSlot` 当前按角色的 WeaponCategories 拒绝安装不在角色类别列表中的武器。
6. `PreparationSession.TryResolveSkillAssignments` 当前依据 SkillDefinition.ExclusiveRoleIds 拒绝非指定角色安装技能，并再次检查订单液性/等级。
7. `TryResolveLoadout` 原先要求生产器液性匹配角色 World.Liquid，要求工作台形状覆盖角色 World.Shape，并将工作台 AcceptedLiquids/StoredLiquidType 强制改写为角色液性。这把角色模板的领域属性扩散成工作台/生产器实例的配置约束。
8. `AuthoritySession.InstallExistingSkillInstances` 也曾在准备编译/领域装配边界再次检查 `ExclusiveRoleIds`，即使前端和准备阶段允许安装，最终 Authority 仍会拒绝。这证明准入约束不只存在于 Web/PreparationSession。
9. Host 的订单配置命令已使用 SkillInstanceId，并在成功后保存对应角色技能库；这是可保留的基础。但此前没有同定义多实例的创建/删除全生命周期。
10. 原有角色集合转移只支持“角色个体跨席位移动”，不能把一份技能卷轴从角色 A 转给角色 B；当时 SkillInstanceId 还编码了创建者角色 ID。该缺口现已通过全局卷轴身份、显式库存成员关系和独立卷轴转移 API 修正。

## 5. 改造边界

### 配置阶段允许拒绝的情况

只保留结构性、身份性和安全性约束，例如：
- 请求缺少必要字段，或 ID 为空；
- 引用的定义/形状等根本不存在；
- 同一集合内实例 ID 冲突；
- 数量、容量、枚举值超出数据类型或安全边界；
- 技能卷轴不属于当前用户/角色，或命令试图修改另一个所有者的实例；
- 同一实例被违反明确的单实例安装关系重复安装；
- 安装槽数量超过该槽位的物理容量（如果该容量本身是明确的结构定义）。

### 不得在配置阶段拒绝的情况

- 液性、形状、资源类型、工作台接受范围不匹配；
- 技能等级门槛尚未达到；
- 专属/推荐角色标签不匹配（除非它表达的是明确的数据安全边界，而非内容设计标签）；
- 角色模板武器类别列表不包含用户选择的武器；
- 资源域缺失或当前运行环境无法执行该配置；
- 任何仅能证明“当前运行会失败/无效果”的组合。

## 6. 分层实施要求

1. **领域模型**：支持同定义多 SkillInstance；订单集合只存在于 SkillInstance；身份和关系稳定。
2. **持久化**：以 SkillInstanceId 保存卷轴实例，以 SkillInstanceId 归属 OrderInstance；旧数据迁移必须保留订单，不得按定义合并。
3. **Authority/命令**：命令目标明确到实例；配置命令只做结构验证；运行命令重新检查实时执行条件。
4. **资源运行时**：液性、形状、容量、资源缺失等校验必须在实际生产/交付/处理时执行，并产生可解释结果。
5. **Host/API**：不允许绕过 Authority 直接写入不一致数据；配置成功后持久化目标实例。
6. **Web**：用户可创建/复制/删除卷轴实例、配置任意订单；只展示运行能力/风险提示，不以提示禁用保存按钮；技能定义目录与卷轴库存明确分区。
7. **测试**：覆盖同定义多卷轴隔离、订单隔离、跨角色/席位转移、保存重载、运行失败不影响配置、任意武器/技能组合可保存、运行时正确报告不匹配。

## 7. 验收标准

- 同一角色可持有两份引用同一 SkillDefinition 的不同 SkillInstanceId。
- 两份卷轴可分别保存不同 OrderInstanceId、需求、液性、数量与 Enabled 状态。
- 修改/删除一份卷轴或订单，不改变其他卷轴/订单。
- 持有角色转移后，SkillInstanceId、OrderInstanceId 和所有订单字段保持不变。
- 配置液性不匹配、等级不足、武器类别不匹配、专属标签不匹配的组合均可保存。
- 尝试运行时，系统按实际资源域/工作台/生产器/技能效果规则判断并返回失败原因。
- 无资源域、无生产器、无工作台、空订单等缺席状态可以保存；只有实际运行能力缺失时才报告不可执行。
- Web、Host、Authority、持久化和运行时对同一原则保持一致。
- 所有修改有回归测试；CI 结果必须基于本次提交的实际运行记录，不以旧提交的绿色结果代替。

## 8. 本轮实施记录

### 已完成的代码修改

- [x] 完成初步代码审计并确认配置阶段存在角色武器类别、专属技能、订单液性/等级门槛和模块领域参数越权校验。
- [x] `PreparationSession.SetSlot` 不再用角色模板的 WeaponCategories 拒绝用户选择的武器；武器类别仍作为原型信息保留。
- [x] 同一席位允许部署多个不同角色个体并复用同一角色原型；移除 Host 与 Web 的 DuplicateRole 策略校验，仍保留同一角色个体不得重复部署及同一武器个体不得重复占用的身份约束。
- [x] `PreparationSession.TryResolveSkillAssignments` 不再将 `ExclusiveRoleIds` 当成安装准入规则；槽位类型、实例存在性、安装唯一性和容量等结构约束仍保留。
- [x] `AuthoritySession.InstallExistingSkillInstances` 不再在领域装配时二次拒绝带有其他角色标签的技能；该字段现在只作为定义元数据展示。
- [x] `ConfigureSkillOrders` 不再按当前角色资源液性或技能 Lv.1 门槛拒绝保存订单；非法枚举、未知形状、重复订单 ID、非法数量等结构性错误仍拒绝。
- [x] `TryResolveLoadout` 不再要求生产器液性与角色液性相同，不再要求工作台形状覆盖角色形状，不再把工作台 AcceptedLiquids/StoredLiquidType 改写为角色液性；角色无资源域时也可保存显式配置的生产器/工作台实例。
- [x] 生产器和工作台选择不再仅因同一定义重复出现而被拒绝；工作台主/副物理槽位仍是结构约束，模块实例键改为 GUID，删除后不复用旧键。
- [x] 新增订单实例使用 GUID 生成 SkillInstance 内的 OrderId；删除后重新创建不会复用旧订单身份，完整归属仍由 SkillInstanceId + OrderId 确定。
- [x] `CharacterSkillLibrary.Reconcile` 不再按 DefinitionId 合并实例，也不再把目录自动补成每个角色的库存；已存在的同定义多份实例会分别保留，显式删除的库存成员不会在重载时自动复活。新角色仍由 `BuildFresh` 初始化目录中的起始卷轴。
- [x] 新增 `/api/collection/skill/create`，创建全局唯一且与持有者无关的 SkillInstanceId；删除后不复用旧实例身份。
- [x] 新增按当前持有者和 SkillInstanceId 删除卷轴的 `/api/collection/skill/delete`；若已安装，只卸下并删除目标实例，不触碰同定义的其他实例。
- [x] 新增 `/api/collection/skill/transfer` 与 Web 转移操作；转移只改变角色库存成员关系，保持 SkillInstanceId 和其全部订单不变。
- [x] 持久化加载与准备会话注册都检查跨角色、跨席位的全局 SkillInstanceId 唯一性；角色跨席位转移先解除源席位库存成员关系，再建立目标席位关系，避免短暂双重持有。重复实例身份作为数据完整性错误处理，不按 DefinitionId 或 ID 重复项静默合并。
- [x] 卷轴创建、删除和转移都进入 Host 命令转录，并携带必要的 SkillInstance 快照；回放前逆向恢复库存归属和生命周期状态，回放期间隔离持久化写入，只有验证成功后才接管并写回回放状态。
- [x] Web 技能面板新增“复制此卷轴”和“删除此卷轴”；专属角色标签和角色武器类别改为信息标签，不再禁用选择。
- [x] 新增/调整领域与 Host 测试，覆盖同定义卷轴的订单隔离、单实例删除、持久化成员不被自动重建，以及专属标签不再阻止安装。
- [x] 增加卷轴删除后 ID 不复用的回归测试，避免实例生命周期结束后旧引用误命中新实例。
- [x] 无资源域角色仍可保存生产器/工作台组成；准备编译时不向不存在的资源域安装模块，也不因此中断整场对局编译。
- [x] 增加资源模块与角色资源域液性/形状不匹配时的 Authority 编译回归测试，验证保存的模块定义不被角色默认值覆盖。
- [x] Web 浏览器测试改为验证无资源域角色可从模块库添加并保存生产器/工作台实例，而不是继续要求其隐藏这些配置入口；同时验证删除生产器和订单后重新创建不会复用旧实例键。
- [x] 增加技能订单跨 Host 重启持久化、随角色个体跨席位转移的回归测试；订单仍以卷轴实例为归属。
- [x] 增加卷轴在两个角色库存之间转移的 Host API 回归测试：目标角色获得同一 SkillInstanceId 与原订单，源角色不再持有，目标角色原有同定义卷轴订单保持独立。
- [x] 增加技能卷轴创建、订单配置、删除、角色间转移的完整 Host 转录回放测试；回放保留实例 ID 和订单快照，并在重建准备状态后检查最终库存归属。
- [x] 增加 Web 端卷轴转移浏览器测试，验证同一实例 ID 从源角色库存移动到目标角色库存，空订单列表不会被复制或共享。
- [ ] 等待最新提交的 GitHub Actions 全量构建、浏览器 E2E 和测试结果；旧提交 CI 不能替代本轮验证。

### 尚未完成的工作

- [x] 生产器零产量/零缓冲容量配置可作为显式配置完成领域创建、安装与编译；运行 tick 产生拥有者可见的阻塞诊断（`ProductionAmountZero` / `BufferCapacityZero`），不会静默消失。
- [x] 生产器输出被资源域拒绝时保留缓冲资源，并投影 `ResourceDomainRejectedOutput` 诊断；相同阻塞原因持续期间抑制重复事件，成功交付后清除阻塞状态。
- [x] 工作台零容量/空形状/空接受液性集合可通过结构校验并保留到编译；若资源后端以 `InvalidArgument` 拒绝激活，则仍作为逻辑已安装模块保留，并生成 `WorkbenchRuntimeBlocked` 事件与当前 `RuntimeBlockReason`，不会中止整场对局编译（最新 CI 验证中）。
- [x] 生产器输出受阻、工作台无法激活及订单宏未交付的运行失败路径均有明确诊断；配置保留，缓冲资源不丢弃。订单 Failed/Aborted/Faulted/NotStarted/Blocked/LimitReached/Cancelled 均保留后端 ErrorCode 或终态原因，并经拥有者私有事件字段进入 Web 时间线。
- [x] 核对订单从 SkillInstanceId + OrderId 到运行时模块身份的完整路径，并补充同定义多实例的端到端实战隔离测试。
- [x] 卷轴转移后，目标角色安装同一卷轴实例并在运行时触发原订单的端到端测试；覆盖群体技能候选不携带单体 TargetUnitId 的语义，源角色不再持有该卷轴。
- [x] 审计角色资源域默认值与独立模块实例的边界：null 表示采用角色默认值，显式空数组表示不配置；模块实例配置不会被角色模板在运行时覆盖。
- [x] 检查 API/回放转录/持久化/快照投影中的多卷轴身份与订单归属；创建、删除、转移、重启恢复和转录导入均以 SkillInstanceId 保留独立实例。
- [x] Web 残余 disabled 已复核：保留项均对应忙碌/只读状态、物理槽位容量、重复持有/部署等结构约束，不再用角色策略偏好限制配置。
- [x] Debug/Release、内容包、两组浏览器 E2E、ATB 全量测试及独立性能预算已在 CI 51956882581 全部通过；后续隐私断言提交 fa21bac 的 CI 正在排队。

### 2026-12-26 运行时转移验收补充

- 新增的“卷轴从角色 A 转移到角色 B，目标角色安装后在实战中交付原订单”端到端测试，原断言错误地要求所有行动候选都携带目标单位 ID。
- 被选中的技能定义使用群体目标模式；群体/随机目标技能的正确候选是无目标候选，由运行时自行选择合法目标。单体技能才要求候选携带目标单位 ID。
- 已在提交 `9d7e5ad89025b33c4c2e3064992f8b30a0c19037` 修正测试断言，保留实际运行行为不变。该提交的 Debug/Release、Host 浏览器 E2E、全量测试和独立性能验收仍以对应 GitHub Actions 结果为准。


### 2026-12-26 生产器运行诊断补充

- `ContentValidation.Validate(ProducerModuleDefinition)` 将零产量与零缓冲容量从结构错误调整为可保存配置；负数仍属于非法数据。
- `CharacterDomain.AdvanceProducer` 在运行阶段报告 `ProductionAmountZero`、`BufferCapacityZero` 或 `ResourceDomainRejectedOutput`，不删除模块、不丢弃已缓冲输出。
- 诊断通过拥有者域事件 `ProducerDeliveryBlocked` 的 `Detail` 字段进入 Web 的“状态与因果”时间线。
- `ProducerModuleInstance.RuntimeBlockReason` 随事务 fork/adopt 复制，避免预览分支和已提交分支对运行状态产生不一致。
- 回归测试：`OrderActionTests.Zero_output_producer_configuration_is_kept_but_reports_one_runtime_diagnostic`、`Producer_delivery_rejection_reports_runtime_reason_without_discarding_buffered_output`，以及 Authority 层准备编译后运行诊断验收。
- 代码基线：`070483f2c451e0fe3731feba617ea1ed32cce8d2`；该提交的 CI 正在执行，完成状态以 GitHub Actions 为准。


### 2026-12-26 工作台运行激活边界补充

- 工作台零容量、空主/额外形状能力集合、空接受液集合，以及未被接受的初始储液类型，不再被误判为结构损坏；负容量、空引用集合、未知形状、重复形状/液性等结构错误仍然拒绝。
- 当资源后端返回 `InvalidArgument` 时，ATB 领域将工作台作为逻辑已安装配置保留，`Handle` 为空并记录 `RuntimeBlockReason`；其他真实安装错误（例如物理槽位冲突）仍返回拒绝。
- 新增拥有者私有 `WorkbenchRuntimeBlockedEvent`，投影到“状态与因果”时间线；`ModuleProjection.RuntimeBlockReason` 同步暴露生产器/工作台当前受阻原因，Web 模块详情即时显示。
- 回归测试扩展 `Compile_preserves_module_configuration_that_does_not_match_the_role_resource_domain`，覆盖零容量/空能力工作台的保存、编译、逻辑安装、运行阻塞事件和当前状态投影。
- 代码基线：`5d220ce3ba311501abda294007cbf9b73872b705`。CI `51955951907` 已通过 Debug/Release、内容包验证、两组浏览器 E2E、ATB 全量测试及 Windows Launcher Smoke。后续新增的同定义多卷轴运行隔离测试在最新提交中，等待本轮 CI。


### 2026-12-26 同定义卷轴隔离与默认值语义复核

- Same_definition_and_local_order_id_remain_isolated_by_skill_instance_at_runtime 为同一技能定义、相同本地订单 ID、不同 SkillInstanceId 的两份卷轴建立并行安装实战场景；分别生成候选并执行其中一份，断言拥有者事件记录执行卷轴身份，原卷轴仍可独立生成候选。
- 技能身份字段属于拥有者私有投影。拥有者事件包含 SkillInstanceId 与 SkillOrderInstanceId；公开观战事件只保留公开行动结果，不暴露库存实例身份。最新回归断言同步覆盖该边界。
- Explicitly_empty_module_lists_do_not_reapply_role_defaults 使用内容角色 c01 验证：Producers: [] 与 Workbenches: [] 会明确保持空配置；字段为 null 时才采用角色默认生产器/工作台。配置由 TryResolveLoadout 一次性解析并保存，运行期不回填角色默认值。
- Host HTTP 测试 Skill_scroll_transfer_moves_the_same_instance_and_its_orders_between_characters 已覆盖同定义卷轴创建、订单独立编辑、卷轴转移、源/目标库存隔离、会话转录导入、重新启动后的身份与订单恢复；Character_and_skill_instance_identities_survive_a_host_process_restart 覆盖角色持有关系与卷轴订单持久化。
- 最新完整通过的 CI：51956882581（提交 9b786b262acd99452dc938798f2d94f81707b141）。观战身份不泄漏断言的提交 fa21bac975bf546d8cd1bf9f6d09e74272fc7de8 已由 CI 51957148187 全部通过。
- 订单执行失败原因现已沿 AuthorityOrderPort → OrderActionExecution → OrderActionResolved 传递：后端 ErrorCode 或未启动 readiness 写入拥有者私有事件 Detail；公开事件仍只包含公开 outcome。Kernel 回归测试验证 NotStarted 的 NotFeasible 原因保留在 OwnerExtra.Detail。Authority/Kernel 代码提交 b45b63f5405d3f5cb325cf4f3df964afe3c12b48 的全量 CI 51957490783 正在执行；随后 Web 提交 8b404b9d70b4707e7e81f86e6e552190bcd7e4e 将上述失败原因翻译为“执行原因”并展示在战斗事件时间线，对应 CI 51957651751 已全部通过（Debug/Release、内容包、两组浏览器 E2E、ATB 全量测试、独立性能预算、Windows Launcher Smoke）。
