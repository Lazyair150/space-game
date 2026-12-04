# Space 战斗系统验收与测试计划

> 日期：2026-12-05  
> 文档性质：未来实现的测试设计、验收门槛与回归矩阵  
> 注意：这是测试计划，不表示测试已经编写或执行通过。

## 0. 测试目标

测试不能只证明“画面能打起来”。必须证明：
- 战斗时间、回合、脉冲和 K 可重复；
- 双方行动对称；
- 行动阶段、能力、占用和资源之间的约束正确；
- 同刻事件按因果批次处理；
- V3 请求和结果交付幂等；
- Ready 不自动释放技能；
- 已提交事实不会因中断、摧毁或恢复而消失；
- 存档恢复和回放不重复执行事件；
- UI 不越权修改权威状态。

## 1. 测试分层

| 层级 | 测试对象 | 主要验证 |
|---|---|---|
| L0 架构与依赖 | 模块依赖、目录边界、静态检查 | Space 不依赖 V3 内部实现；UI 不写权威状态 |
| L1 领域单元 | 时间、行动、能力、资源、移动、弹体、反应 | 单一规则和状态转换正确 |
| L2 Space 集成 | Runtime + Domain Services | 阶段准入、事件调度、批次提交 |
| L3 Adapter 契约 | Space V3 Adapter 与既有公开契约 | 请求身份、结果去重、Inbox 和恢复对账 |
| L4 Battle Runtime | 双方计划、脉冲、K、反应、同刻事件 | 完整战斗时间线正确 |
| L5 确定性与恢复 | 事件日志、存档、重放、故障注入 | 相同输入相同结果，恢复不重复提交 |
| L6 玩家流程 | UI、暂停、恢复、菜单、完整战斗 | 玩家流程和视觉状态一致 |

每个 L 层都应有独立可运行的测试入口。L6 不能替代 L1–L5。

## 2. 核心不变量测试

### 2.1 时间与回合

- BTU 单调递增，不因渲染帧率改变。
- 回合区间遵循统一边界约定。
- 边界到期事件先于新回合 K 计算。
- 新回合计划不能在 K 锁定前执行。
- 墙钟等待 V3 结果不增加 BTU。
- 事件排序不能依赖对象创建顺序或集合遍历顺序。

### 2.2 K 与固定脉冲

- K 在回合开始计算并锁定。
- K 是本回合 Tick 上限，不是战术行动点。
- 无运行资格脉冲跳过，不消耗 K、不补执行。
- 有资格且 KRemaining>0 的脉冲自动请求 Tick。
- K 小于可用脉冲数时，使用前段集中规则。
- K 不跨回合结转。
- 请求接受边界服从 V3 既有契约；Space 不提前假定接受。
- 超时/未知状态通过同一 RequestId 对账，不重复推进。
- 已接受请求完成后，Inbox 只提交一次。

### 2.3 行动阶段

- Planned、Locked、Admitted、Executing、Completed、Interrupted、Failed、Cancelled 转换合法。
- Cancelled 不用于抹除已经提交的事实。
- 每个阶段分别检查能力、目标、占用、资源和条件。
- Blocked、Interrupted、Failed 有不同原因和恢复策略。
- 行动跨回合时，已完成阶段保留，未来阶段重新验证。

### 2.4 能力与占用

- Unknown 不静默等同 Available。
- Provider 选择不依赖容器顺序。
- 相同 CapabilityId 不自动证明提供者可替代。
- 共享容量使用明确仲裁。
- 同一组件多个能力争用物理容量时不会超额。
- 组件损伤后只重新验证受影响行动。
- 已提交阶段不会因为后续配置变化而回滚。

### 2.5 资源

- 预留、提交、释放分别记录。
- 同一 CommitId 重复提交不重复扣费。
- 已提交资源不会因中断自动返还。
- 未使用未来预留按释放条件释放。
- 持续流量按 BTU 区间结算，不重复结算重叠区间。
- 容量下降后重新仲裁，不默默制造负余额。

### 2.6 战场效果

- 同一批次共同快照、分别计算、仲裁后统一提交。
- 输入枚举顺序变化不改变同批结果。
- Launch Commit 后弹体独立存在。
- 发射者摧毁不删除弹体。
- 已提交持续效果不因创建者死亡自动清除。
- 飞船 Destroyed 不等于战斗终局立即发生。

## 3. 参考场景测试矩阵

使用 [SPACE-BATTLE-SCENARIO-WALKTHROUGH.md](./SPACE-BATTLE-SCENARIO-WALKTHROUGH.md) 作为黄金场景。下列测试按模块拆分，不需要一次性写成一个巨大的端到端测试。

| ID | 测试 | 输入变化/故障注入 | 必须断言 |
|---|---|---|---|
| T-001 | 双方 WEGO 计划锁定 | 交换双方提交顺序 | 逻辑结果无阵营先后偏置 |
| T-002 | 同舰移动与武器准备 | 共享/独立能力通道 | 并发由阶段声明决定 |
| T-003 | 脉冲无资格 | 运行资格为 false | 跳过、不扣 K、不补 Tick |
| T-004 | K 小于脉冲数 | K 取小值 | 前 K 次有资格脉冲自动 Tick |
| T-005 | Tick 异步等待 | 延迟完成时间 | BTU 不前进，后续依赖事件不越过屏障 |
| T-006 | Tick 请求未知 | 丢失接受/完成确认 | 同 RequestId 对账，无第二次 Tick |
| T-007 | Inbox 重复结果 | 同结果投递多次 | Ready 事实只提交一次 |
| T-008 | Ready 后目标失效 | 目标移出范围 | 不释放技能，Ready 事实不被篡改 |
| T-009 | 能力提供者失效 | 计划锁定后损坏组件 | 只按行动 Failover/Block/Interrupt 策略处理 |
| T-010 | 两行动争用能力 | 容量小于总需求 | 仲裁稳定且有可解释结果 |
| T-011 | 资源重复提交 | 重放同 CommitId | 资源只扣一次 |
| T-012 | 移动同格到达 | 双方目标相同位置 | 由空间规则仲裁，不由列表顺序决定 |
| T-013 | 对向通过狭窄通道 | 两单位相向移动 | 结果符合明确地图规则 |
| T-014 | 移动与攻击同刻 | 改变事件输入顺序 | 因果阶段决定读取哪个位置快照 |
| T-015 | 发射前武器失效 | Prepare 阶段损坏 | 不创建弹体，不提交发射事实 |
| T-016 | 发射后发射者摧毁 | Launch Commit 后摧毁 | 弹体继续存在 |
| T-017 | 目标飞行中移动 | 改变目标路径 | 当前基础直射弹体锁定发射时目标格；目标移动则脱靶。未来制导武器必须显式声明 guidance 类型并独立验收 |
| T-018 | 主动防御窗口未触发 | 没有来袭弹体 | 未提交触发成本不扣除 |
| T-019 | 多弹体同时触发防御 | 同一防御窗口多威胁 | 目标选择和容量仲裁稳定 |
| T-020 | 防御提供者失效 | 触发前损坏 | 不静默换成语义不等价能力 |
| T-021 | 同批双方攻击 | 双方效果同批到期 | 共同快照、统一提交 |
| T-022 | 飞船摧毁 | 同刻存在弹体/持续效果 | 主体终止不级联删除独立实体 |
| T-023 | 已接受 Tick 后摧毁 | Tick 接受后船毁 | 已接受请求对账完成，不安排新 Tick |
| T-024 | 跨回合行动 | 行动未完成 | 已提交事实保留，未来阶段重验 |
| T-025 | 边界事件改变资格 | 边界时刻组件损坏 | 新回合 K 按边界结算后状态计算 |
| T-026 | 阶段中途存档 | 分别在 Prepare/Flight/Ready 等保存 | 恢复后阶段和提交记录一致 |
| T-027 | 恢复重复命令 | 重放 Launch/Release/Tick 命令 | 幂等，不重复提交 |
| T-028 | 确定性重放 | 相同输入运行两次 | 状态、事件轨迹、资源提交一致 |
| T-029 | 批次输入顺序扰动 | 随机打乱同批输入 | 结果不变 |
| T-030 | GuardShip 戒备减伤 | 玩家规划阶段进入戒备后承受 Impact | 护盾/船体各伤害通道按 30% 减伤并向上取整；行动槽消耗；RoundStart 清除戒备 |
| T-031 | UI 暂停/返回菜单 | 多次进入退出战斗 | 无暂停遮罩、事件队列或旧战斗状态残留 |
| T-032 | 弹体穿越阻挡地形 | 在 BTU 飞行段中放置墙壁/货箱 | 弹体在首个阻挡格终止，Impact 不造成伤害 |
| T-033 | 飞行中动态遮挡 | 弹体发射后、下一次推进前新增阻挡格 | 下一 BTU 检测当前 Grid 并终止弹体，不沿用发射时地形快照 |
| T-034 | 对角线擦角碰撞 | 弹体路径恰好触及对角侧邻格 | supercover 遍历将接触格纳入碰撞检查，不穿过角落遮挡 |
| T-035 | 飞行路径敌方单位碰撞 | 敌方单位在弹体发射后进入某 BTU 路径段 | 弹体按该 BTU 的实时单位位置命中路径上首个敌方单位，原定目标不受伤 |
| T-036 | 友军穿透弹体 | 友方单位位于弹体路径中 | 当前基础武器不启用友军伤害，友军不阻挡弹体，锁定敌方目标仍按 Impact 结算 |
| T-037 | 主动防御同刻仲裁 | 同 BTU 多枚来袭弹体，交换发射命令提交顺序 | 按 impactBTU、威胁值和稳定 ID 选取；同输入集合结果一致；每窗口不超过容量/剩余 charge |
| T-038 | 防御提供者优先级与失败隔离 | 多 Provider 覆盖同一弹体，高优先级 Provider 在响应完成前失效 | 按优先级预留；失败不扣 charge，且不把同一已预留威胁静默转交低优先级 Provider |
| T-039 | 主动防御响应期限 | responseBTU 完成时已到达或超过弹体 Impact BTU | 不拦截、不消耗 charge，弹体按正常 Impact 结算 |
| T-040 | 制导弹追踪移动目标 | 目标在发射后移动，但保持在制导范围和 LOS 内 | 弹体每 BTU 更新目标锁定位置并调整方向，Impact 前抵达则命中 |
| T-041 | 制导弹超距失锁 | 目标离开 guidanceRange | 记录一次 lock-lost，保留最后方向继续飞行，不自动重获锁定 |
| T-042 | 制导弹 LOS 失锁 | 飞行途中目标与弹体之间 LOS 被遮断 | 记录 line-of-sight-lost，之后不自动重获锁定，弹体继续按最后方向飞行 |
| T-043 | 制导目标被摧毁 | 目标在弹体飞行期间被摧毁 | 记录 target-destroyed，弹体独立继续飞行，不对已摧毁目标结算 |
| T-044 | 制导弹未抵达截止位置 | 目标移动导致弹体在固定 Impact BTU 时仍未抵达目标位置 | 记录 projectile-shortfall 并脱靶，不延长飞行时间 |
| T-045 | 命中位置的事件时可见性 | 分别让目标在 Impact 时处于可见/不可见状态 | Team Read Model 仅在 Impact 时可见时提供目标位置；始终不提供敌方目标 ID |
| T-046 | 战斗画布结果标记 | 覆盖命中、阻挡、拦截、脱靶、失锁、受击和不可用反应 | 画布只消费 team-safe CombatLog；标记仅保留当前及前一 BTU，过期事件不再绘制 |
| T-047 | 任务归属与奖励隔离 | 分别设置 missionOwnerTeam=A/B，读取双方 Read Model | 只有任务归属队伍得到 Mission Outcome 与奖励 claims；对方为 not-mission-owner 且 claims 为空 |

## 4. 故障注入矩阵

必须至少模拟：

- V3 请求提交前崩溃；
- 请求已接受但确认丢失；
- Tick 完成但结果投递延迟；
- Inbox 已提交但客户端未收到确认；
- 同一结果重复投递；
- 保存过程中断；
- 存档写入成功但进程立即退出；
- 恢复时找不到旧能力契约版本；
- 恢复时目标组件配置发生变化；
- 事件队列中存在未知/不支持的事件版本；
- 飞船摧毁时仍有行动预留和独立弹体；
- 终局发生时仍有已接受 Tick 请求。

失败恢复必须保留可诊断状态。不得通过静默丢弃未知事件、重置 K 或清空 Inbox 来“恢复成功”。

## 5. 确定性测试的比较内容

至少比较：
- BattleId、RoundIndex、BTU；
- EventId、CausalPhase、BatchId、CauseEventId；
- ActionId、PhaseId、阶段转换；
- Ship 状态、位置、损伤；
- Projectile / PersistentEffect 身份和生命周期；
- CapabilityProfile 与 ProviderBinding；
- Reservation、CommitId、已结算区间；
- KLocked、KUsed、PulseId；
- V3 RequestId、OrderId 关联和 Inbox 提交记录；
- 终局结果和原因。

发现差异时报告第一处差异，不只给出最终状态不一致。

## 6. 代码审查和静态架构门槛

- Space 业务代码不直接访问 V3 内部实现类型。
- V3 Adapter 只依赖公开契约。
- UI 和渲染层不写权威状态。
- 不使用墙钟或帧 delta 计算战斗 BTU。
- 不依赖字典/数组遍历顺序决定规则。
- 不存在第二份可写 V3 资源余额。
- 不将 V3 Ready 自动映射为技能效果。
- 不在飞船摧毁时级联删除弹体、效果或 World。
- 不允许未知事件被静默忽略。
- 不将候选设计写成已确认规则。
- 本仓库的实施 PR 不得包含 v3/ 路径变更。

## 7. 验收门槛

### Gate A：时间与回合
通过条件：
- BTU、回合边界、固定脉冲、K、因果阶段和批次语义有首版明确规则；
- 时间与批次单元测试通过；
- 墙钟等待不影响逻辑时间；
- 回合边界测试通过。

### Gate B：行动与能力
通过条件：
- 四类行动使用共同阶段机制；
- 能力契约、提供者绑定、占用与失败策略明确；
- 同舰并发与多提供者仲裁测试通过；
- 能力变化后的增量重验测试通过。

### Gate C：资源
通过条件：
- 资源分类、预留、提交、释放和持续流量规则明确；
- 同刻资源冲突仲裁测试通过；
- 重复提交和中断释放测试通过。

### Gate D：反应
通过条件：
- 反应窗口、前置/修正/后置效果边界明确；
- 反应成本和不递归规则明确；
- 单目标与多威胁触发测试通过。

### Gate E：跨系统可靠性
通过条件：
- 请求身份和结果 Inbox 幂等；
- 异步等待/超时/重复投递测试通过；
- 中途存档恢复和事件回放一致；
- V3 权威边界检查通过。

### L6 玩家验收
通过条件：
- 双舰黄金样例可完整运行；
- 暂停、恢复、返回菜单、重新进入战斗正常；
- 计划预览与实际日志可对照；
- GUI 不残留上一场战斗状态；
- 关键失败有可读原因。

## 8. 测试报告格式

每次阶段验收记录：
- Commit / Branch；
- 实际实现范围；
- 测试命令；
- 测试数量、通过/失败/跳过；
- 首个失败事件；
- 未覆盖场景；
- 与设计文档不一致的地方；
- V3 文件是否有变更（应为无）；
- 阶段结论：Pass / Pass with Restrictions / Blocked。

不要把文档编写、代码编译、单元测试、集成测试和 GUI 验收混为一个“完成”。

## 9. 暂不支持范围的验收方式

若首版未支持某项复杂规则：
- 必须有显式 Unsupported / Restricted 状态；
- 不能静默忽略；
- 必须阻止会依赖该能力的行动；
- 必须在 UI 和日志中说明原因；
- 必须有测试证明系统正确拒绝，而不是错误执行。

本计划的目标是让未来实施可以逐阶段证明正确，而不是提前宣称系统已经完成。

T-018 through T-020 are governed by `SPACE-ACTIVE-DEFENSE-INTERCEPTION-ADR.md`. GuardShip mitigation (T-030) is a separate defensive action and does not satisfy active projectile interception acceptance.



## 10. Mission Objective sequence projection

- MO-001: A flat `eliminate-faction` objective preserves the existing progress contract.
- MO-002: A sequence exposes only the first incomplete stage as active; later stages remain locked.
- MO-003: A stage cannot consume destruction facts that occurred before its predecessor completed.
- MO-004: A single anonymous aggregate destruction fact may be partially consumed across adjacent stages of the same faction.
- MO-005: Facts from one faction cannot be reinterpreted as progress for another faction.
- MO-006: Duplicate stage IDs, empty stage lists, unsupported stage kinds/factions, and invalid counts fail closed.
- MO-007: The player-facing objective Read Model and HUD contain no hostile unit identifiers.
- MO-008: Sequence progress is rebuilt from the full event history and is independent of the bounded HUD CombatLog window.
- MO-009: Existing flat objectives remain compatible when no sequence definition is authored.

Current objective conditions support only `eliminate-faction` (including player-loss protection when referenced by a failure policy) and ordered sequences of those conditions. Mission Outcome and Reward projections are evaluated only for the authored mission owner team; non-owner teams receive explicit `not-mission-owner` unsupported projections and no claims. Escort, hold, collect, timed, branching, and other event-driven conditions remain unsupported and must not be silently treated as completed.


## 11. Mission Outcome evaluation

- MO-010: Missing outcome policy returns explicit `unsupported`; it must not infer victory from BattleRuntime's winner.
- MO-011: Success policy supports `all` and `any` objective completion rules.
- MO-012: Failure policy triggers when any configured failure objective completes.
- MO-013: Failure takes precedence if success and failure conditions become true in the same projection.
- MO-014: Unknown objective references and unsupported referenced objectives fail closed.
- MO-015: A previously terminal success/failure outcome remains terminal if supplied as the prior result.
- MO-016: Team Read Model derives outcomes from its team-safe objective projection and does not expose hostile unit identifiers.
- MO-017: Mission outcome is distinct from BattleRuntime's combat winner/result; no implicit coupling is permitted.
- MO-018: No reward grant, mission transition, persistence write, or V3 command is performed by the outcome evaluator.
- MO-019: Mission Outcome is evaluated only for the authored `missionOwnerTeam`; non-owner teams receive explicit `not-mission-owner` and cannot receive reward claims.

Policy contract:
`{ success: { mode: 'all' | 'any', objectiveIds: string[] }, failure?: { objectiveIds: string[] } }`.
Failure uses any-match semantics and wins ties against success. Current objective definitions can express player-loss failure by referencing an authored `eliminate-faction` objective with `faction: 'player'`; richer escort/hold/timeout conditions remain unsupported.


## 12. Mission Reward manifest

- MR-001: Active mission outcome produces `pending`; no reward claims are prepared.
- MR-002: Unsupported mission outcome produces explicit `unsupported`.
- MR-003: Failed mission produces no reward claims, even if reward definitions exist.
- MR-004: Successful mission with no authored rewards produces explicit `none`.
- MR-005: Successful mission with valid authored rewards produces deterministic claim IDs derived from mission ID and reward ID.
- MR-006: Supported reward kinds are `currency`, `unlock`, and `capacity`; unsupported kinds fail closed.
- MR-007: Currency/capacity quantities must be positive integers; unlock claims do not carry a quantity.
- MR-008: Duplicate reward IDs and malformed reward tables fail atomically; no partial claim list is returned.
- MR-009: Claim manifests and nested claims are immutable.
- MR-010: Preparing claims does not grant inventory, persist claims, transition missions, or call V3.
- MR-011: Formal victory UI labels claims as pending settlement, never as granted inventory.
- MR-012: Claim identity uses the authored stable mission ID, not the battle-session ID or scenario-variant ID.
- MR-013: Only `missionOwnerTeam` receives the projected claim manifest; opposing team Read Models contain no claims.
