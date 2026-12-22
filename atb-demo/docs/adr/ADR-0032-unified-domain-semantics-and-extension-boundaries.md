# ADR-0032：领域语义统一契约与扩展边界

- 状态：已接受（2026-12-22）
- 范围：对齐游戏规则领域模型的共同语义；不合并各领域执行机制，不引入 ECS、通用基类、全局 Manager 或脚本引擎。
- 基线：skill-domain-rework，基于 zcode+ HEAD 338485a6e33ca0ce37dd0282947e35401bdb61d7。
- 关联：ADR-0002、ADR-0003、ADR-0004、ADR-0006、ADR-0008、ADR-0010、ADR-0022、ADR-0027、ADR-0028、ADR-0031。

## 1. 决策目标

项目中的角色、武器、技能、模块、订单、资源、行动、效果、事实，不要求继承同一父类或进入同一管理器；但它们必须遵守一致的身份、所有权、生命周期、合法性、提交、记录与投影语义。

六层是**领域语义分类**，不是六个程序集、六个 Manager 或六种必须存在的类：

1. Definition：共享内容定义。
2. Instance：有稳定身份和生命周期的运行时个体。
3. Capability：个体因所有权/来源/状态而获得的可用能力。
4. Operation：请求、验证、执行与跨领域协调。
5. Effect & Fact：效果请求、权威状态变化、当前事实与历史事件。
6. Projection：经过权限过滤的只读观察面。

## 2. 六层共同契约

### 2.1 Definition

- 定义只描述内容参数与语义，不持有运行时可变状态，不执行游戏规则。
- 内容加载/解析必须形成独立快照；只读接口不能替代深层隔离。
- 解析快照的所有嵌套集合均使用只读包装并与解析器临时数组脱离；调用者不能通过数组强制转换修改角色、武器、技能、工作台、订单或形状目录。
- 修改内容必须生成新的内容版本/快照，不能改变已经进入 Authority 编译流程的旧快照。

### 2.2 Instance

- 运行时个体具有稳定身份、明确所有者、所属定义和生命周期状态。
- 武器实例、技能实例、模块实例、订单实例不得以内容类别或集合下标代替身份。
- 派生视图（例如当前武器技能集合）不得复制或重新拥有底层实例；切换当前/备用槽改变可用性，不改变实例身份。
- 销毁、卸载、耗尽、冻结等生命周期变化必须由唯一所有者提交，并让能力派生和投影读取同一结果。

### 2.3 Capability

- Capability 不是 SkillDefinition 的别名；它表示某个主体通过具体来源获得的可用权限/能力。
- 来源记录必须能识别所有者、来源实例、能力定义与可用性条件。
- 多个来源可以授予同一能力；一个来源也可以授予多个能力。若玩法需要去重，必须明确按定义、实例还是来源去重。
- 能力候选由登记来源与当前权威状态派生；目标、射程、资源成本、时机等规则仍由对应权威规则入口验证。
- 来源失效后能力结构性缺席；不能只在 UI 隐藏而让执行入口仍可使用。

### 2.4 Operation

- 不同领域保留各自的命令/行动入口：玩家战斗行动走 ActionPipeline；角色域配置/生产/订单操作由 CharacterDomain 拥有；资源世界变更走 World transition/commit 管线。
- 不引入全局 ActionManager，也不把准备期配置、资源世界命令伪装成战斗行动。
- 每种 Operation 至少要明确：请求主体、目标对象、权限/所有者、前置条件、业务拒绝、非预期故障、提交边界、结果类型、因果来源。
- “请求接受”“行动执行”“领域提交”“对外投影更新”是不同阶段，结果类型可以不同，但不得混为一个成功布尔值。
- AI 与玩家共享权威候选和正式执行入口；AI 不能另建一套合法性规则。

### 2.5 Effect & Fact

- Effect 描述希望产生的规则结果；Fact 描述权威状态现在是什么；Event 描述过去发生了什么；Registry 描述有哪些主体/来源被登记。四者不可互相替代。
- 每种权威状态只能有一个写入所有者。兼容镜像必须注明为派生/观察数据，并由测试验证一致性。
- StateFactLedger 是当前事实索引，不是历史事件流；覆盖旧值是其设计语义。历史由 Kernel/Domain/World 各自事件或提交记录保存。
- BattleRegistry 只登记实体、行动槽、能力来源与订单执行实例，不存储由事实账本拥有的当前订单阶段。
- 新效果必须明确参数类型、目标语义、合法性、预览行为、正式执行、权威状态写入、产生的事实/事件和投影字段；禁止用无类型 JSON 指令绕过领域不变量。
- 现阶段 Damage/Heal 由 Kernel 的统一效果入口执行。扩展效果时先增加明确类型和对应领域执行器；不为尚不存在的效果提前建设通用脚本引擎。

### 2.6 Projection

- 投影是只读派生信息，不拥有规则状态，不得反向成为合法性判断的真源。
- 每个事实/事件声明可见范围；投影层负责过滤和序列化，不复制规则判定。
- Owner、Public、Spectator 等视图必须有测试证明私有身份、来源、订单进度和资源明细不会越权泄漏。
- UI 与 AI 只消费权威投影/候选，不自行推导射程、目标集合、技能强度或资源可行性。

## 3. 因果与记录

- StateFactLedger 保存当前事实；KernelEvent、DomainEvent、WorldCommitRecord 保留各领域历史，不合并成一个全局事件总线。
- Kernel CauseEventId 表示直接因果边：正式行动步骤产生 Kernel 事件，订单阶段/资源域事件引用其原因事件，事实引用产生它的事件；每个领域继续拥有自己的事件身份和提交序列。
- 多步骤 SubmitPlan 另有根 OperationId：同一已接受 SubmitPlan 下的全部 Kernel LoggedEvent 共享该 ID；该 ID 由 Kernel 修订序号确定，不复用客户端 IntentId；DomainEvent / WorldCommitRecord 继续通过 CauseEventId 指回具体 Kernel 事件，再由该事件关联根 OperationId。根 ID 不替代直接因果边，也不合并各领域事件流。具体实现见 ADR-0033。

## 4. 当前实现对照

| 语义 | 现行实现 | 约束 |
|---|---|---|
| Definition | ContentPackV2 / ContentDefinitions | Codec 解析后深层只读快照 |
| Instance | UnitState / WeaponState / SkillInstance / ModuleInstance | 稳定 ID、显式 owner、生命周期 |
| Capability | BattleRegistry / AbilitySource / ActionSourceDeriver | 来源 push，状态驱动可用性 |
| Operation | ActionPipeline / CharacterDomain / World | 领域入口分离，共同提交语义 |
| Effect | SkillEffectResolver / ActionContext | 当前 Damage/Heal，显式穷尽分派 |
| Fact & Event | StateFactLedger / KernelEvent / DomainEvent / WorldCommitRecord | 当前状态与历史分离 |
| Projection | FactDescription / AuthorityProjector | 事实自带可见性，投影只分发 |

## 5. 本轮具体实施

1. 移除 RegistryRecord.OrderStage 与 BattleRegistry.SetOrderStage；订单阶段当前状态只保存在 StateFactLedger，历史阶段继续由 OrderStageReached 保存。
2. 从 Kernel canonical state 中移除重复的登记簿阶段字段；事实本身仍参与规范摘要与回放。
3. 技能效果执行和投影映射改为显式穷尽分派；未知枚举值抛出明确异常，不再静默落到 Damage/Heal 默认分支。
4. ShapeCatalog.Shapes 不再暴露内部数组；ContentPackV2Codec.Parse 对全部嵌套内容集合生成深层只读快照。
5. 新增测试锁定订单阶段单一所有权、内容快照不可通过数组/集合接口修改、内容 hash 稳定。

## 6. 明确不做

- 不引入 ECS、通用 Entity/Component 基类、全局 ActionManager、服务定位器或事件总线。
- 不合并 Kernel/CharacterDomain/ResourceWorld 的事件、提交账本或结果类型。
- 不在当前只有 Damage/Heal 的情况下建设脚本引擎、无类型效果 JSON 或泛化插件平台。
- 不把 OperationId 扩展成全局事件总线或跨领域状态所有者；首版仅为多步骤 SubmitPlan 提供根关联，其他 IntentKind 若未来确有聚合追踪需求再单独扩展。
- 不改变游戏数值、胜负规则、玩家可见性规则、时间体验、联机、持久化或故障恢复政策。
