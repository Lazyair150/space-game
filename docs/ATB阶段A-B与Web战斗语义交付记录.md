# ATB 阶段 A/B 与 Web 战斗语义交付记录

> 基线：`atb/code-review-hardening` @ `ed2de03afe725d58a454503751d7c58b0bf2d06d`。
> 本文记录本次架构与游戏性语义收敛，不把未运行测试写成通过。

## A · 架构边界收敛

### 回放与事件工件矩阵

| 工件 | 输入范围 | 隐藏权威事实 | 状态覆盖 | 版本/身份 | 入口 |
|---|---|---|---|---|---|
| Kernel ReplayLog | Kernel 初始状态、规则/技能与已接受 Kernel 命令 | 是，仅供内部重建 | 单场 KernelMatch | 配置摘要、最终 digest | Authority 内部 |
| Authority ProjectedReplay | 单一 ViewerScope 的初始视图、可见事件、最终视图 | 否，按受众裁剪 | 观察者可见轨迹 | API/投影版本，观察者独立连续序号 | `GET /api/replay` |
| HostTranscript | 已接受准备、库存、概念、交接和意图操作 | 可能含私有 Profile 与实例身份 | Host 会话重建，不是库存审计日志 | format、API/content version、content hash、Kernel digest | `/api/session/export` |
| ExecutionEventStream | 单次 ResourceWorld Execution 的步骤观察 | 受拥有者投影限制 | 单次执行过程 | 单次 Execution sequence/schema | 资源域观察 |
| WorldCommitRecord | 成功 Primitive Transition 的提交事实 | World 内部权威事实 | 有限提交账目，不是无限事件历史 | WorldIncarnationId、CommitId、WorldVersion | World 快照/诊断 |
| WorldCommitFaultRecord | Validate/Apply/Publish 故障进度 | World 内部诊断 | 故障提交与恢复要求 | 与成功提交分离 | World 故障诊断 |

Revision 不能混用：Preparation Revision、Kernel Revision、Authority PublicRevision、WorldVersion、ExecutionEvent.Sequence、CommitId 各有独立所有者。ProjectedReplay 不导出 Kernel ReplayLog/HostTranscript；HostTranscript 不作为观战投影。

### 聚合根的保留边界

- `LocalDuelService` 当前约 721 行。活动会话引用、服务锁和 Host 生命周期协调仍由其独占；Snapshotter、ReadOnlyReplayExporter、TranscriptReplayer、Host 用例模块已拆分。Reset 先构造候选再接管。继续拆分若复制会话字段或锁所有权，反而会制造第二状态所有者。
- `PlayerCharacterCollectionStore` 当前约 655 行。角色/技能/武器/防具子库存、Composition、Migrator、FileAdapter 已分离；Store 保留跨库存引用校验与单档案提交。禁止把子库存改成多个独立持久化写入者。
- `PreparationSession` 当前约 1,126 行。Checkpoints、Views、Snapshot/Projector、Validators、Compiler/CompilePlanBuilder 已分离；剩余写命令与 Revision/锁定/消费状态仍属于同一聚合根。
- Browser 保持原生 ES Modules 与 Host 投影驱动；新增纯格式化模块 `core/combat-semantics.js`，准备和战斗界面共享战斗语义描述。它不拥有规则，不计算伤害。

### A 项状态

- [x] Replay/Transcript/Projection/Execution/World Commit 语义矩阵。
- [x] 聚合状态所有者、写入口、提交点和 Revision 空间。
- [x] Host 回放单一解释器、候选 Reset/回放接管顺序。
- [x] 库存子域/档案适配与单档案提交边界。
- [x] Preparation 纯验证、视图、检查点和编译协作者分离。
- [x] Web 战斗语义格式化边界独立。
- [ ] .NET build/test 与浏览器 E2E：本次环境没有 .NET SDK，未运行。
- [ ] 跨进程档案写锁、进程崩溃恢复、HTTP 幂等：明确留作独立可靠性任务，不伪装成已解决。

## B · 基础战斗玩法数据与呈现

内容包版本为 2.12.1（ContentVersion/schema 仍为 2.12.0）的临时 Demo 初值已经落地：六档属性等级、22 把武器等级引用、54 个伤害技能等级属性来源、12 个固定治疗等级、7 个武器类别默认连招、16/22 武器继承类别默认、8 个多段技能定义。

本轮补足 Host `/api/meta` 的语义字段：
- 武器：AttackKind、AttributeGrade、实际属性系数、段倍率序列、类别默认继承标记、前排遮挡标记。
- 技能等级：AttackKind、AttributeGrade、属性系数、HitCount、段倍率序列、前排遮挡标记。
- 固定治疗仍不显示为攻击属性缩放。

## Web 表现

- 战斗工作区增加默认折叠的四阶段说明：攻击方构包、行动目标/段数组织、目标当前防御快照结算、结构化事实提交。
- 准备页技能档案与战斗页武器投影统一显示攻击来源、等级、基点系数、段倍率和遮挡语义。
- DamageDealt 事件优先显示 ProjectedEvent.DamageOutcomes 的逐通道 RawDamageFixed、ArmorConsumptionFixed、ArmorSpentFixed、OverflowFixed、BypassedArmor、BrokeArmor；旧 Detail 仅作兼容回退。
- 10000bp = 1.00；多段倍率以百分比展示，不在前端重新计算总伤害。

## 验证记录

- Host HTTP 测试断言已同步内容包版本 2.12.1。
- 新增 meta 目录字段完整性断言：22 把武器、54 个伤害等级、12 个固定治疗等级。
- 新增前端模块与样式契约断言。
- 仅完成源码静态修改；当前环境没有 .NET SDK，未执行 dotnet build/test 或浏览器 E2E。未等待 CI/Actions，不将测试标记为通过。
