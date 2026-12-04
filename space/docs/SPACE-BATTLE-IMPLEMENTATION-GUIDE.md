# Space 战斗系统实施指导书

> 日期：2026-12-04  
> 文档性质：未来开发的主实施指导 / 分阶段工程路线  
> 范围：Space、Space 能力系统、Battle Runtime、V3 Adapter、战场结算与 UI。  
> **硬边界：不修改 V3 的代码、规则、接口、数据模型、World/Order/Tick 语义或 V3 文档。**

## 0. 本指导书解决什么问题

前置设计已经提出 WEGO、BTU、固定系统脉冲、K、能力契约、分阶段行动、资源预留、因果批次、跨回合持续行动、World 承载迁移和存档恢复等概念。仅有概念还不足以指导未来实现。

本指导书将其转成工程执行顺序，回答：
- 为什么要按这个顺序实现；
- 每个阶段应该实现什么；
- 每个模块负责什么，不负责什么；
- 关键数据应该由谁拥有；
- 如何避免 Space 和 V3 双重权威；
- 每一步如何测试、验收和定位故障；
- 哪些未决规则必须先解决，不能靠代码擅自决定。

贯穿案例见 [完整战斗样例](./SPACE-BATTLE-SCENARIO-WALKTHROUGH.md)。测试要求见 [验收与测试计划](./SPACE-BATTLE-ACCEPTANCE-PLAN.md)。

## 1. 实施总原则

### 1.1 先定义边界，再写运行逻辑

不应先写一个巨大的 BattleManager，再逐渐把 World、行动、技能、资源和 UI 都塞进去。先划分权威状态和命令/结果边界，再实现各层。

### 1.2 先确定性，后表现与优化

首版先实现可重复的逻辑时间、稳定事件排序、批次快照、幂等提交和可恢复检查点。动画、粒子、实时插值、复杂 AI 和高并发优化不能反过来决定战斗结果。

### 1.3 阶段是最小协调单位

Action 是玩家可理解的整体意图；ActionPhase 是准入、时间、能力、占用、资源和效果提交的协调单位。不要只在整条 Action 上做一次检查。

### 1.4 权威状态单一

Space 拥有战场和战术行动；V3 拥有自己的 World、Order 和内部执行状态；Battle Runtime 负责逻辑时间与跨系统协调。缓存和日志不能变成第二份权威账本。

### 1.5 规则不藏在程序顺序里

事件先后、同批结算、冲突胜负、目标选择、资源仲裁都必须有明确规则。对象遍历顺序、容器顺序、线程调度和随机数不得隐式成为玩法规则。

### 1.6 不把旧原型结构当成新架构约束

现有 space/src/ 下的 JavaScript 文件是旧原型实现和行为参考，不自动成为新系统的模块边界。未来可复用经过验证的算法或表现逻辑，但应先审查其状态所有权、时间语义、确定性和副作用。

## 2. 目标架构与模块职责

以下是逻辑职责划分，不强制绑定特定引擎、语言或文件名。

| 模块 | 唯一主要职责 | 不应负责 |
|---|---|---|
| Battle Domain | Battle、Ship、Projectile、Terrain、Effect 等 Space 领域状态 | V3 内部订单和资源 |
| Battle Runtime | BTU、回合、事件调度、因果阶段、批次、K 与系统脉冲 | 战术效果细节、V3 内部步骤 |
| Action System | Action Intent/Plan/Instance/Phase 生命周期 | 自行推进全局时间 |
| Capability System | 能力契约、提供者、参数、运行状态、依赖与版本 | 资源库存、V3 Order 状态 |
| Reservation / Resource System | 能力容量、组件占用、Space 资源预留和提交 | 复制 V3 内部资源账本 |
| Movement System | 路径、移动段、位置提交、空间冲突 | 全局时间推进 |
| Weapon / Projectile System | 瞄准、准备、发射提交、弹体生命周期、命中事件 | 战斗终局总控 |
| Reaction / Defense System | 预授权触发窗口、响应准入、防御结算 | 递归触发无限响应 |
| Skill Release System | Ready 后的战术释放准入与 Space 效果 | 产生/篡改 V3 Ready |
| V3 Adapter | 使用既有契约提交请求、关联请求身份、结果 Inbox、恢复对账 | 改写 V3 规则或内部状态 |
| Persistence / Replay | 检查点、事件日志、版本指纹、恢复与回放 | 成为实时玩法规则来源 |
| Presentation / UI | 显示计划、预测、实际阶段、日志和动画 | 直接写入权威战场状态 |

推荐依赖方向：

Presentation → Application Commands → Battle Runtime / Domain Services → Domain State

V3 Adapter 只在协调层与既有 V3 契约之间工作。Domain 不应依赖 UI 节点；V3 不应依赖 Space 的战场类型。

## 3. 核心数据模型的实现指导

首版先使用明确类型和不可变记录，不要提前建立任意脚本规则引擎。

### 3.1 战斗时间与事件

**BattleClock**
- BattleId；
- RoundIndex；
- CurrentBTU；
- RoundStartBTU / RoundEndBTU；
- CurrentCausalPhase；
- SchedulerRevision。

**ScheduledEvent**
- EventId；
- BattleId；
- BTU；
- CausalPhase；
- BatchId；
- EventType；
- CauseEventId；
- StableOrderingKey；
- PayloadVersion。

StableOrderingKey 用于可重复遍历和日志稳定性，不能替代游戏规则中的冲突仲裁。

### 3.2 行动

**ActionPlan**
- ActionId；
- ActorId；
- PlanRevision；
- ActionType；
- TargetSpec；
- PhasePlan；
- Dependencies；
- PlanSnapshotFingerprint；
- AdmissionPolicy。

**ActionPhase**
- PhaseId；
- PhaseKind；
- Preconditions；
- Invariants；
- EffectConditions；
- EndConditions；
- CapabilityRequirements；
- ProviderBindingPolicy；
- OccupancyClaims；
- ResourceClaims；
- StartAt / EffectAt / CompleteAt；
- CommitPoints；
- InterruptPolicy；
- FailurePolicy。

**ActionInstance**
- ActionId；
- CurrentPhase；
- PhaseHistory；
- StartedAt；
- CompletedAt；
- CommittedFacts；
- ReservationReferences；
- CurrentDependencies；
- TerminalReason。

行动阶段必须可序列化、可诊断、可重放。不要只保存一个 isExecuting 布尔值。

### 3.3 能力与提供者

**CapabilityContract**
- CapabilityId；
- ContractRevision；
- 参数定义、单位和约束；
- 使用条件；
- 组合/降级语义；
- 内容指纹。

**CapabilityProvision**
- ProvisionId；
- ProviderComponentInstanceId；
- CapabilityId / ContractRevision；
- 当前参数与运行状态；
- 依赖组件和版本；
- 可用容量。

**RuntimeCapabilityProfile**
- ShipId；
- ConfigurationRevision；
- CapabilityRevision；
- ProfileFingerprint；
- 评估上下文版本；
- CapabilityId → 状态、参数、限制与提供者集合。

能力状态至少区分 Available、Degraded、Restricted、Unavailable、Unknown。Unknown 不得静默当作 Available。

### 3.4 预留与资源

**Reservation**
- ReservationId；
- ActionId / PhaseId；
- ResourceOrCapabilityId；
- ReservationKind；
- Amount / Capacity；
- ValidFrom / ValidUntil；
- CommitCondition；
- ReleaseCondition；
- State；
- Revision。

区分：
- 能力容量预留；
- 组件占用；
- Space 库存预留；
- 持续流量区间；
- 瞬时资源提交。

V3 内部资源不进入 Space Reservation 表。Space 只记录请求关联和结果证据。

### 3.5 弹体与持续效果

**Projectile**
- EntityId；
- LaunchActionId；
- OwnerShipId；
- CurrentPosition / Trajectory；
- TargetSpec；
- GuidanceState；
- Speed / Lifetime；
- CreatedAt；
- NextEventAt；
- LifecycleState。

**PersistentEffect**
- EffectId；
- SourceActionId；
- CreatorId；
- ApplierId；
- CarrierId；
- MaintainerId；
- StartAt / EndCondition；
- TickOrPulsePolicy（若有）；
- EffectRevision。

创建者、施加者、承载者和维持者可能不同，不能只用一个 Owner 字段代表全部关系。

## 4. 计划、预览、锁定和执行流程

### 4.1 Plan Preview

输入当前权威状态和计划草案，输出预测：
- 预计阶段与 BTU；
- 能力需求与候选提供者；
- 组件/能力占用；
- Space 资源成本；
- 可能冲突和反应窗口；
- 预测结果的状态版本指纹。

Preview 不修改权威状态，不提交资源，不消耗 K，不创建弹体。

### 4.2 Plan Lock

提交计划时：
1. 验证 PlanRevision；
2. 检查 Actor 和战斗阶段；
3. 重新计算能力与提供者；
4. 检查阶段依赖和时间冲突；
5. 进行计划层资源预留；
6. 记录 PlanSnapshotFingerprint；
7. 锁定双方计划；
8. 进入统一结算。

计划锁定不是整条行动的永久执行许可。未来阶段必须重新准入。

### 4.3 Phase Admission

每个阶段开始前：
1. 检查前置条件；
2. 验证行动者和目标；
3. 验证 Capability Contract 与当前 Provision；
4. 验证 Provider Binding / Failover；
5. 取得能力容量与组件占用；
6. 取得必要资源预留；
7. 写入阶段开始事件；
8. 进入阶段执行。

如果失败，明确返回 Blocked / Interrupted / Failed / Cancelled 之一，并带有原因和是否可重试信息。

## 5. Battle Runtime 实施顺序

### 5.1 逻辑时间内核

> 实现状态（2026-12-04）：最小骨架已落地在 `space/src/battle/timeline.js`，覆盖 BTU、回合边界标记、确定性事件队列、CausalPhase、ResolutionBatch 和终局屏障；16 个单元测试通过。它不包含回合边界事件、行动、脉冲、K、V3 Tick 或 UI，且没有默认时间参数。详见 [P1 时间内核骨架](./SPACE-BATTLE-P1-TIME-CORE.md)。这不代表 P1 完成。

先实现：
- 单调递增整数 BTU；
- 固定长度回合；
- 回合边界协议；
- 事件队列；
- CausalPhase；
- ResolutionBatch；
- 稳定事件身份与因果关联。

不要在这一阶段实现复杂战斗行动。

验收：
- 同样事件输入得到相同事件轨迹；
- 相同 BTU 的不同因果阶段按规则执行；
- 同一 Batch 输入顺序变化不影响结果；
- 终局屏障不会在同批效果提交前提前终止。

### 5.2 系统脉冲与 K

实现：
- Round Start 时计算并锁定 K；
- 固定脉冲表；
- Eligibility Snapshot；
- Tick Request Identity；
- K 使用量；
- 无资格跳过规则；
- 结果 Inbox；
- 确定性屏障。

首版确定性策略：Tick 被接受后，若其结果影响后续战斗逻辑，Runtime 停留在该脉冲逻辑屏障，直到结果对账并提交 Inbox；等待不推进 BTU。后续若要让独立战术事件继续运行，必须先证明隔离与回放确定性。

K 的扣减节点、请求接受边界必须服从既有 V3 契约；Space 不得自行假定 V3 已接受请求。

> 实现状态（2026-12-04）：已实现固定脉冲、K 前段集中、资格快照、RequestId、Accepted/Rejected/Unknown 与 Inbox 屏障的同步骨架，见 `SPACE-BATTLE-P2-PULSE-K.md`。这只是 P2 的一部分；真实 V3 Adapter、异步恢复、同刻攻击联合批次和完整 Tick 生命周期尚未实现。

### 5.3 行动内核

实现共同 Action 生命周期和类型化 ActionPhase：
- Planned；
- Locked；
- Admitted；
- Executing；
- Completed / Interrupted / Failed；
- Cancelled（仅适用于未开始或规则允许的计划状态）。

每个阶段可安排一个或多个 ScheduledEvent。Action 不拥有全局时间，只向 Runtime 注册事件。

> 实现状态（2026-12-04）：已实现行动状态机、类型化阶段、阶段完成/推进分离、终态与阶段事件描述骨架，见 `SPACE-BATTLE-P3-ACTION-CORE.md`。具体行动类型、阶段时长、一阶段多事件与 P4 资源占用尚未实现。

### 5.4 Reservation / Resource

> 实现状态（2026-12-04）：已实现资源池、预留生命周期、区间容量仲裁、批量原子性与能力 provision 状态解析，见 `SPACE-BATTLE-P4-RESOURCES.md`。容量下降重算、过期续租、行动准入绑定与真实 V3 适配器仍未实现。

按资源类型实现不同策略：
- 库存型：预留、提交、释放；
- 容量型：区间容量仲裁；
- 独占型：组件租约；
- 持续流量：按 BTU 区间结算；
- 瞬时型：在效果提交节点结算。

先实现明确的首版冲突策略，不要开发全能优化器。冲突规则必须可测试且有稳定原因码。

## 6. 四类行动实施指导

### 6.1 移动

> 实现状态（2026-12-04）：已实现网格、路线 waypoint 校验、段 BTU、到达提交与 blocked 原因，见 `SPACE-BATTLE-P5-MOVEMENT.md`。多单位占用仲裁、寻路、击退、任务化到达提交与跨回合移动仍未实现。

推荐阶段：
1. Route Validation；
2. Segment Admission；
3. Traversal；
4. Arrival Commit；
5. Next Segment / Complete。

实施顺序：
- 先实现静态路径和合法位置；
- 再实现移动段耗时；
- 再实现目的位置占用与到达提交；
- 再实现同格/路径冲突仲裁；
- 最后接入动态阻塞、击退和地形状态。

未来路径不默认全部硬预留。已完成段不可回滚，下一段重新验证。强制位移与普通移动分开。

### 6.2 武器与弹体

> 当前实现状态（2026-12-04）：BattleSim 已有 Weapon → Launch → 独立 Projectile → BTU Flight → Impact 链路。正飞行时间的弹体保存发射点、锁定目标位置、当前位置和飞行进度，每个 BTU 在 Impact 阶段沿直线插值推进；到达锁定位置时，目标仍在原位置且存活才命中，否则记录脱靶。零 BTU 仍为即时命中；发射者摧毁不会删除已发射弹体。BattleRuntime 已接入每回合行动槽、计划移动后的最早发射 BTU、计划位置射程准入，以及 Launch 时真实位置复检。场景 DTO 与 Legacy Runtime adapter 传递显式武器定义；正式产品 HUD 接入可见目标选择、计划移动终点射程覆盖预览、地形 LOS 过滤和发射确认；正式产品场景显式配置 starter Railgun。Runtime 在计划准入与 Launch 阶段复检 LOS。在途弹体已进入 Runtime 快照与阵营安全 Read Model，正式 Canvas 绘制可见弹体及已知起点轨迹。每个 BTU 推进时会沿本段 supercover 网格路径检查当前 Grid 的阻挡格（包括对角线接触的侧邻格）；越界或碰撞墙壁/货箱会记录 projectile.blocked 并终止弹体，且动态地形变化在后续推进中生效。地形通过后，按路径先后检查当下 operational 敌方飞船，首个被路径触及的敌方单位成为碰撞目标，碰撞伤害加入该 BTU 的 EffectBatch 并终止弹体；友军默认透明，当前武器定义不隐式允许友军伤害。若锁定目标仍位于发射时锁定的终点格，则由原有 Impact 事件正常命中。碰撞 CombatLog 只向发射方团队投影坐标，不公开被撞单位身份。直射弹保留固定端点插值；制导弹按每 BTU 的目标实时位置调整方向，初始飞行速度与 Impact BTU 固定。目标被摧毁、超出 guidanceRange 或失去 LOS 时记录一次 lock-lost，之后沿最后方向继续飞行且不自动重获锁定；如果截止时未抵达目标则脱靶。制导锁定丢失事实只向发射方团队投影，不暴露目标身份。命中特效、弹药/恢复阶段仍未实现。

推荐阶段：
1. Target Acquisition；
2. Prepare；
3. Launch Commit；
4. Projectile Flight；
5. Impact / Resolve；
6. Recovery / Complete。

关键工程点：
- Launch Commit 是发射事实和通常弹药消耗的提交点；
- 发射后立即创建独立 Projectile；
- 弹体生命周期不依赖武器节点持续存在；
- Impact 是另一条独立事件；
- 目标移动、制导、失锁和拦截均按弹体规则处理；
- 不得在发射者死亡时级联删除弹体。

### 6.3 主动防御

推荐阶段：
1. Arm / Prepare；
2. Trigger Evaluation；
3. Defense Admission；
4. Defense Resolve；
5. Window End / Recovery。

实施时区分启动成本、触发成本、容量预留和恢复成本。首版可以限制每个防御窗口的触发次数/目标数量，但必须显式说明限制。多威胁同刻触发时使用明确仲裁规则。

不要在结算中暂停等待玩家输入；使用计划阶段预授权条件反应。

当前首版已实现 provider-owned delayed reaction：通过显式 `interceptionProviders` 配置注册 Provider（providerId、shipId、active、radius、requiresLineOfSight、正整数 responseBTU、charges、capacityPerWindow、priority）；无配置时不会自动生成防御。弹体推进批次结束后，按 Provider 优先级和稳定 ID 收集进入包络的敌方弹体，并排程 `interception.resolve`。响应在 `currentBTU + responseBTU` 完成，只有严格早于 Impact deadline 才能拦截。完成时重新检查 Provider、宿主飞船、弹体存活、敌对关系、范围和 LOS；成功才移除弹体并扣除 charge。多 Provider 按优先级预留威胁，Provider 失败时不将其已预留威胁静默转交低优先级 Provider；每个 Provider 同时只允许一个待处理窗口。威胁排序为最早 Impact、总伤害降序、稳定 ProjectileId。成功/失败事实只向 Provider 所属阵营投影，隐藏敌方弹体身份。当前不收取隐式能量/弹药费用，也不暂停 UI 等待玩家选择。

### 6.4 技能释放

技能释放由 Space 管理：
1. 检查 V3 结果已进入 Inbox；
2. 验证 Ready 事实与结果身份；
3. 验证行动者、目标、权限和当前能力；
4. 预留 Space 侧资源和能力；
5. Release Commit；
6. Effect Resolve；
7. 完成并记录结果。

Ready 不自动释放。Space 不复制 V3 Order 内部状态，不自行修改 V3 资源。技能效果可创建伤害、持续效果、区域实体、投射物或召唤物；它们分别拥有明确生命周期。

## 7. V3 Adapter 实施指导

> 实现状态（2026-12-04）：HTTP transport 与请求/Inbox 状态机已实现，见 `SPACE-BATTLE-P8-V3-ADAPTER.md`。未接入战斗技能释放、V3 Ready 结果转换、恢复对账和 UI。

Adapter 是唯一跨系统协调边界，职责限定为：
- 将 Space 请求映射到 V3 已公开契约；
- 记录 WorldId、RequestId、OrderId 等关联身份；
- 处理请求接受/拒绝结果；
- 接收并去重 V3 结果；
- 将结果写入 Space Inbox；
- 在恢复时对账未完成请求和结果。

Adapter 不得：
- 复制 V3 资源余额作为可写权威；
- 推断或重写 V3 Order 生命周期；
- 修改 V3 Tick 内部步骤或时间；
- 将 Space 的 BTU、组件、目标或行动阶段传入并要求 V3 理解；
- 因网络/墙钟超时就重复提交新请求；
- 把 Ready 自动转成战场效果。

跨系统状态应有明确的 Pending / Accepted / Completed / InboxCommitted / Reconciled 等协调记录；这些是 Adapter 自己的请求交付状态，不得冒充 V3 内部状态。

## 8. 存档、恢复和回放

### 8.1 保存什么

保存权威 Space 状态、行动阶段、计划修订、已提交效果、独立实体、预留状态、BattleClock、下一事件、K 与脉冲状态、V3 请求关联和 Inbox 对账状态。

引用不可变定义修订和版本指纹。不要把整个能力定义复制到每个行动实例。

### 8.2 恢复顺序

1. 加载存档和版本元数据；
2. 验证身份与版本兼容；
3. 恢复 Space 战场和行动状态；
4. 恢复 BattleClock、队列和批次；
5. 恢复预留与已提交资源记录；
6. 对账 V3 未完成请求、结果和 Inbox；
7. 重建能力运行快照；
8. 对未开始阶段重新验证；
9. 仅在全部一致后恢复逻辑时间推进。

如果 V3 请求状态未知，保持 Pending Reconciliation，不创建重复请求。恢复失败时保持冻结/受限状态，不伪造完整恢复。

### 8.3 回放

事件记录至少包含 BattleId、BTU、CausalPhase、BatchId、EventId、CauseEventId、ActionId、PhaseId、RequestId、状态版本和随机种子。测试应比较第一处事件差异，不只比较最终 HP。

## 9. UI 与调试工具实施指导

UI 只提交命令，不直接修改战场权威状态。

### 9.1 计划 UI

显示：
- 行动顺序和阶段；
- 预计 BTU；
- 当前能力与提供者；
- 占用和资源预留；
- 冲突、阻塞和不确定性；
- 计划锁定状态。

预测必须标注为预测，不能使用“保证命中”“必定 Ready”等确定措辞。

### 9.2 结算 UI

显示：
- 当前 BTU / Round；
- 当前因果阶段；
- 当前 Action / Phase；
- 系统脉冲和 K；
- 等待中的 Tick Request / Inbox；
- Blocked、Interrupted、Failed 的原因；
- 事件日志与批次关系。

### 9.3 调试面板

至少支持：
- 按 BTU / EventId 查看事件；
- 展开 CauseEventId 和 BatchId；
- 查看阶段准入失败原因；
- 查看资源预留生命周期；
- 查看能力 Profile 变化；
- 查看 Tick Request 与 Inbox 对账；
- 导出一次战斗的确定性事件轨迹。

渲染动画可以晚于逻辑事件播放；动画时长不能反向决定 BTU。

## 10. 推荐实施阶段与交付物

| 阶段 | 工作内容 | 必须交付 | 进入下一阶段条件 |
|---|---|---|---|
| P0 规则收口 | 决定首版支持范围和待决事项 | 决策表、明确不支持项 | 关键因果与失败策略有答案 |
| P1 时间内核 | BTU、回合、事件、批次、终局屏障 | 可重复事件调度器 | 时间与批次测试通过 |
| P2 K/脉冲 | 固定脉冲、资格快照、Tick 请求屏障 | 脉冲调度与日志 | K、幂等、等待确定性测试通过 |
| P3 行动内核 | Action/Phase 生命周期与计划锁定 | 行动状态机 | 阶段状态可保存/恢复 |
| P4 能力/资源 | Provision、占用、Reservation、仲裁 | 准入与资源服务 | 冲突与容量下降测试通过 |
| P5 移动 | 路径段、位置提交、空间冲突 | 可运行移动行动 | 对向、同格、阻塞场景通过 |
| P6 武器/弹体 | 准备、发射、弹体、Impact | 独立弹体系统 | 发射者摧毁、目标移动场景通过 |
| P7 防御/反应 | 预授权窗口、触发、成本 | 主动防御系统 | 单/多威胁测试通过 |
| P8 V3 Adapter/技能 | Tick/Order 结果、Inbox、释放准入 | Ready 到战场效果闭环 | 不重复请求/释放，恢复测试通过 |
| P9 终局/存档/回放 | 摧毁、终局屏障、检查点、回放 | 可恢复战斗 | 中途恢复与回放一致 |
| P10 UI/整体验收 | 计划、结算、日志、完整流程 | 玩家可操作的完整样例 | L0–L6 验收通过 |

依赖关系允许局部并行，但不得跳过前置契约。例如 UI 可以先做原型，但不能把预测直接写入权威状态。

## 11. 每个阶段的标准开发循环

每个 P 阶段都按同一流程执行：

1. 阅读相关设计基线和本指导书。
2. 列出本阶段要改变的权威状态和不变量。
3. 定义最小数据契约和错误原因。
4. 编写单元测试与失败测试。
5. 实现最小领域逻辑，不先做 UI 动画。
6. 编写集成测试，验证与相邻模块的边界。
7. 做确定性测试：改变输入枚举顺序、重复投递、重放相同输入。
8. 更新文档：记录决定、实现范围、未实现项和测试证据。
9. 只有验收通过后才进入下一阶段。

一个阶段的代码完成不等于系统完成；测试失败、未覆盖或暂不支持的能力必须如实记录。

## 12. 代码审查清单

每个 PR 至少检查：

- 是否有第二份 V3 World/Order/资源权威状态？
- 是否让 UI/Node/渲染回调直接写战场状态？
- 是否把墙钟时间用于战斗逻辑？
- 是否让事件队列顺序决定战术胜负？
- 是否有未声明的全局锁或无条件并发？
- 是否将 Action 与 Phase 混为一谈？
- 是否在 Launch/Release/Impact 之前或之后错误扣费？
- 是否重复提交 Tick、Launch、Impact 或技能释放？
- 是否在中断时错误回滚已提交事实？
- 是否在恢复时重建出不同的提供者或能力语义？
- 是否把 V3 内部状态复制到 Space？
- 是否把推荐或候选规则写成已确认/已实现？
- 是否触碰 v3/ 目录或要求修改 V3？

## 13. 首版范围建议与明确暂缓

**首版应优先支持：**
- 一张小型战场；
- 双方各一艘飞船；
- 基础分段移动；
- 一种弹道武器；
- 一种主动拦截；
- 一种 V3 Ready 驱动的即时技能；
- 固定脉冲和 K；
- 同刻批次；
- 飞船摧毁与终局；
- 存档/恢复和事件轨迹。

**首版暂缓或受限：**
- 任意脚本化能力表达式；
- 自动全局行动优化器；
- 复杂多弹头/多段制导；
- 多层反应递归；
- 任意技能编辑器；
- 无边界的持续效果链；
- Tick 等待期间任意并行推进战斗时间；
- 未定义仲裁规则的复杂多目标防御。

暂缓不等于未来不能做；必须显式报告 Unsupported / Restricted，而不是静默忽略。

## 14. 最终实施验收标准

系统达到可交付状态至少满足：

1. 完整双舰样例可从计划走到终局。
2. 双方处于同一 BTU 时间轴，WEGO 锁定和结算对称。
3. K 与固定脉冲正确，Tick 不受墙钟速度影响。
4. Ready 与战术技能释放分离且幂等。
5. 移动、武器、主动防御和技能都使用共同阶段机制。
6. 能力、占用和资源按阶段仲裁。
7. 同批效果共同快照、统一提交。
8. 发射后的弹体独立存在。
9. 飞船摧毁不错误删除持续效果、弹体或 V3 World。
10. 跨回合行动、预留和 K 处理正确。
11. 中途存档恢复不重复执行任何已提交事实。
12. 同输入重放得到相同事件轨迹。
13. GUI 暂停、恢复、返回菜单和重新进入战斗无状态残留。
14. V3 完全保持原有规则、接口、模型和文档不变。

本指导书是未来实施路线，不表示上述功能已经编码或通过测试。
