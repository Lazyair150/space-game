# Review 0002: C 阶段提交契约验收基线（Phase 1）

- 状态：**已确认冻结**（2026-12-05）；只列验收项与证据要求，不含实现方案，未修改 `src/`，未写入 GitHub；变更须记录于 §5
- 日期：2026-12-05
- 对应设计稿：`docs/architecture/design-note-0002-commit-object-model.md`
- 范围：Phase 1（Lock / Gate / Deliver 三个多 Primitive 入口 + 提交对象模型落地）
- 非范围：Abort 进入 Phase 1、单 Primitive Check/Apply 拆分、Queue Shadow 完整化、崩溃恢复、Cumulative 验收、`FactTypeId` 类型体系、Web 改造

## 1. 验收口径

1. 每个验收项必须有**可执行证据**；不接受“代码看起来正确”。
2. 证据分为三级：
   - **E1 可执行测试**：新增 xUnit 用例，断言可观察事实；Phase 1 项至少一条 E1。
   - **E2 代码审查记录**：静态契约（如“不按 Kind 分派”）在审查记录中逐条签字，并注明检查位置。
   - **E3 文档一致性**：设计稿/验收基线中对应章节被引用且无矛盾。
3. 验收对象是**行为与结构契约**，不是实现细节；不为通过验收引入新公开 API。
4. 任何一项在 Phase 1 无法满足时，必须显式降级为“未验收”，不得以“已满足”记录。

## 2. 验收项

### A. 意图建模与生命周期

| ID | 验收项 | 判定标准 | 证据要求 |
|---|---|---|---|
| C1-01 | 意图冻结 | `Frozen` 之后追加 BusinessIntent 被拒绝，且迁移不提交 | E1：Frozen 后追加 → 抛异常 + 零更改；E2：Intents 只读暴露检查 |
| C1-02 | Ledger 状态机 | 仅允许 Describing→Frozen→Checked→Applying→Applied；Rejected/Faulted 为终态；非法跃迁抛异常 | E1：逐非法边测试；E3：§5.6 |
| C1-03 | PreflightRejected 零写入 | 无 CommitId、无 Envelope、无 Fault Ledger 条目、World/Zone 版本与资源均不变 | E1：拒绝前后 Version/ZoneVersion/资源快照断言 + 无提交观察回调 |
| C1-04 | 展开器纯度 | 同输入同输出；不分配 ID、不写 World、无 I/O；失败丢弃该意图 Shadow 变更 | E1：双跑同输入结果一致；失败用例断言 Shadow 未污染；E2：契约签字 |
| C1-05 | 展开器归属 | 展开器由域提供，World 不按 Kind 分派业务逻辑 | E2：审查记录注明 RunTransition/Check 中无 Kind 分支 |
| C1-06 | Gate 判定顺序 | 候选校验 → Accepted Prefix（仅目标 Jar 容量截断）→ 液体量 → 液体接受/容量 → 冻结 | E1：全放 / 截断 / 归属失败 / 源区缺失 / 液体不接受 / 液体容量不足六类用例 |
| C1-07 | Gate Partial 显式 | Partial 不是 Check 失败；事实含 Accepted Prefix、StoppedAt、Partial 与 StopReason；只有容量不足可触发 | E1：断言 Accepted Prefix / StoppedAt / Partial / StopReason 与冻结的 Gate 结果一致，后续资源状态符合该结果；不验收 Abort 行为或 Abort 与 AttemptFailed 的关系；E3：§5.3 |
| C1-08 | Gate 整体判定 | Jar Prefix 与伴随液体属同一业务意图，任何一部分失败不影响其余部分的零写入 | E1：Prefix 通过而液体条件失败 → 零写入 |
| C1-09 | Lock 意图 | AssignExecutionId / ExecutionStamp / LiquidReserve 均由 Check 展开；Peek 只读且不递增；Lock 失败在 Apply 前排除 | E1：Peek 前后计数器不变；Lock 失败零写入；E2：`ReleaseLocked(scope=null)` 外层补救路径已移除 |
| C1-10 | Deliver 意图 | JarDeliver 一次完成移除与清 ExecutionId，不重复登记 ExecutionUnstamp；数量与需求匹配在 Check 完成 | E1：成功 / 数量不符 / 需求不匹配三类用例 |

### B. Apply 与提交对象

| ID | 验收项 | 判定标准 | 证据要求 |
|---|---|---|---|
| C1-11 | Apply 十条 | 不重选 Jar、不重算 Prefix、不重算预留、不重派业务决策、顺序固定、不重复应用、只消费已冻结 ExpansionResult | E2：逐条审查签字；E1：可观察部分（重放/重复应用被拒）测试 |
| C1-12 | Envelope 生命周期 | Reject 无 Envelope；Faulted 有冻结副本但无 CommitInfo；Committed 有 CommitInfo；Status 单向 | E1：三条路径各一条用例 |
| C1-13 | ChangedZones 双语义 | Envelope 中为预发布集合（Publish 前从 Scope 取），CommitInfo 中为发布后确认集合 | E1：多区转移断言两者一致且与 ZoneVersion 对应 |
| C1-14 | Info 不含内部字段 | CommitInfo 不含 PrimitiveOps / ReadDependencies / FactDrafts / Shadow / IntentProgress | E1：类型断言测试；E2：字段审查 |
| C1-15 | 事实三阶段 | FactCandidate → FactDraft → AppliedFact；Draft 未 Apply 不进 Envelope；Fact 带 CommitId 后不可变 | E1：流程断言 + 集合只读性测试 |
| C1-16 | ExecutionId 归属 | Check 只 Peek；Apply 的 AssignExecutionId 才 Commit；编号不一致不得作为普通 Reject 返回，必须进入 CommitFaulted，且不得产生重复 ExecutionId | E1：注入编号冲突 → 断言不返回普通 Reject、进入 Faulted、无重复 ExecutionId、未开始的普通提交不继续；已完成的 Apply 不要求回滚 |
| C1-17 | 契约式原子性 | Apply 阶段无可恢复拒绝分支；契约违反只能 Faulted；不引入旧值/写集/回滚 | E2：审查记录逐条签字 |
| C1-18 | 无自动补偿 | CommitFaulted 不自动 Abort、不自动重试、不自动重规划 | E1：故障后无新提交、执行状态可观察但不变 |

### C. 故障与观察

| ID | 验收项 | 判定标准 | 证据要求 |
|---|---|---|---|
| C1-19 | Fault 记录（收窄） | Faulted 状态留下可识别的故障记录：能关联 WorldIncarnationId、CommitId 与 FaultSite，能证明故障发生在哪个阶段 | E1：故障注入 → 断言记录存在且三要素可关联、阶段可识别；不验收完整五维进度字段及最终结构 |
| C1-20 | Fault 后世界状态 | World 标记不可接受普通写命令；不产生新 CommitId；不自动清理 | E1：故障后 Try* 拒绝 + CommitId 不递增 |
| C1-21 | 观察隔离 | 观察者异常不改变提交结果；Diagnostics 计数正确（含 WantsSnapshot 异常）；RecentErrors 有界 | E1：多观察者异常测试 + 计数断言 + 上限断言 |
| C1-22 | 快照跳过语义 | WantsSnapshot 抛异常的观察者收到 0 次 OnCommitted 并计入 SkippedObserverCount | E1：单测 |
| C1-23 | 观察不可重入 | Notify 期间写命令 = ReentrantMutation，提交结果不受影响 | E1：观察者内 Try* → 拒绝，提交仍 Success |

### D. 回归与非宣称

| ID | 验收项 | 判定标准 | 证据要求 |
|---|---|---|---|
| C1-24 | 既有回归 | 185 tests 全过；0 warning；无新增外部依赖 | E1：测试与构建记录 |
| C1-25 | Public API 不变 | Phase 1 不新增公开命令入口；新对象均 internal（测试经 InternalsVisibleTo） | E1：公开 API 反射快照对比 |
| C1-26 | 非宣称清单 | 文档/PR 不得声称：Abort 同提交、Queue 版本化、完整 L2、崩溃恢复、Cumulative、单 Primitive 拆分 | E2：发布前文档审查签字 |
| C1-27 | 数据一致性（SingleAttempt Deliver） | Phase 1 的 SingleAttempt Deliver 路径必须在同一 CommitId 下产生三种独立事实（ExecutionDelivered / AttemptSucceeded / OrderFulfilled），并分别验证各事实的成立条件，不得由一事实推导另一事实 | E1：交付用例断言三事实同 CommitId 独立出现，且各自成立条件分别被验证 |

## 3. 非验收项（Phase 1 明确不验收）

- Abort 进入 Intent Ledger，及 `ExecutionAborted + AttemptFailed` 同提交。
- Queue Shadow 完整化（EntriesByExecution / ResultsByExecution / CancellationEligibility）。
- Zone 12 个写方法、Workbench 3 个操作、`Queue.TryExecuteHead` 的 Check/Apply 拆分（Phase 2）。
- Cumulative 验收策略与订单交付账本。
- Fault Ledger 完整字段与恢复协议。
- `FactTypeId` / `Fact` 类型体系。
- Web 端改造与逐事件可视化。

## 4. 退出条件

Phase 1 视为完成需同时满足：

1. 第 2 节全部 C1-01…C1-27 有证据且无“降级”项；
2. 构建 0 warning，既有 185 tests 全过，新增测试全过；
3. 设计稿与验收基线无矛盾，非宣称清单经审查；
4. 未修改 GitHub，未引入新公开 API，未越过 Phase 1 范围。

达成后进入 Phase 2 讨论（单 Primitive 拆分），不以 Phase 2 内容提前占用 Phase 1 验收。

## 5. 变更记录

- 2026-12-05：冻结。依据用户确认，完成四处文字对齐——C1-19 收窄为故障记录可识别性、C1-07 移除 Abort 关系验收、C1-16 改为「不得作为普通 Reject、必须 CommitFaulted、已完成的 Apply 不要求回滚」、C1-27 明确 SingleAttempt Deliver 同 CommitId 三事实。分组、范围与证据体系不变。
