# V3 架构修正程序台账（Correction Ledger）

- 版本：v0.9（2026-12-15，B3/B7 完成；待评审 ADR 通过）
- 依据：[架构修正落实安排](v3-architecture-correction-plan-2026-12-15.md) §1.3、§4.2；[Phase 0 求证报告](v3-risk-verification-2026-12-15.md)
- 规则：本台账只做索引，不替代 ADR、测试与源码；每批验收后同步更新。

## 0. 基线（2026-12-15）

| 项 | 值 |
|---|---|
| 基线提交 | `b997de56`（工作区另有既有未提交文档改动） |
| 公开 API 版本 | `1.0.0-preview.23` |
| 构建 | Debug / Release 均 0 警告 0 错误 |
| 测试 | Phase 0 基线 636；B2 后 639；B1 后 640；B4 后 641；B6 后 646；**B3/B7 后 Debug/Release 654 全绿** |
| 目标负载包线 | **已确认（2026-12-15）**：世界中动态 Jar 数通常不超过约 200；规则/事件驱动，历史可由事实推导 |

## 1. 修正项

| 编号 | 问题（根因） | 求证结论 | 决策 / 状态 | 替代登记 | 实施批次 | 验收证据 | 文档同步 |
|---|---|---|---|---|---|---|---|
| CP-01 | R1 提交观察每提交捕获全量区值快照 + 固定 256 条；成本随 Jar 数线性放大（8192 Jar 每提交约 3.1–3.6 MB） | 确认（P-01）；包线内原降级；2026-12-15 用户指示推进 B3 | **ADR-0018 已批准并已完成**（结构共享：Core 区分片 + Runtime 区/工作台/Jar 级 DTO 共享）；延迟投影与字节预算淘汰未做（语义/契约原因） | 无 | B3 **已落地** | `CommitSnapshotSharingTests` 4 项先红后绿；256×200 Jar 保留约 1.1 MB（~3.8 KB/条）；golden trace 一致；Debug/Release 654 全绿 | 已同步 adr-0018、architecture/README、docs/02、docs/07 |
| CP-02 | R2 前提变更后 Runtime 仍维护 Jar 双字典镜像 + 用 `ExecutionDelivered` 字符串对账；`FindExecutionHandle` 线性扫描 | 部分确认（结构债；P-04 正常路径无残留） | **ADR-0019 已批准并已完成**（B2，2026-12-15） | 无（ADR-0005 已确立 Core 身份） | B2 **已落地** | 测试先行先红后绿：新增 `JarIdentityOwnershipTests`（3 项）；替换旧 Runtime 索引断言；Debug/Release 639 全绿；公开面不变 | 已同步 adr-0019、architecture/README、docs/02、docs/03 行号 |
| CP-03 | R3 `OnCommitted` 异常被 Core 吞入 internal `CommitObserverErrors`，宿主不可见，提交缓冲可能静默缺失 | 确认并故障注入实证：注入未注册形状 Jar 后修复前 `GetCommits` 为空 | **ADR-0020 已批准并已完成**（方案 A：不新增公开成员，复用 `SnapshotCaptureFailed` + `ObserverErrors`，2026-12-15） | 无 | B4 **已落地** | 测试先行：`CommitProjectionDiagnosticsTests` 先红后绿；Debug/Release 641 全绿；构建 0 警告 0 错误；公开面与版本不变 | 已同步 adr-0020、architecture/README、docs/03、docs/05 |
| CP-04 | R4 Web 单 owner 队列同步阻塞所有请求（P-06 以人工 400 ms 命令测得读请求排队 402 ms） | 包线内重评：200 Jar 真实命令约 0.02–0.8 ms（9 件 PreviewOrder 约 0.2 ms；StartOrder+RunUntilIdle(64) 中位约 0.8 ms、首次 JIT 离群约 52 ms）；真实执行后的读排队中位约 0.4 ms、最大约 4 ms | **不改造**：单 owner 串行是确定性契约；包线内排队可忽略；异步化不消除读排队，只读缓存需新鲜度语义；列为未来项 | 无 | B5 **已评估关闭** | 200 Jar 探针（2026-12-15）：Preview 0.19–0.27 ms；Start+Run 中位 0.78 ms；读排队 max 3.95 ms | 已记录 docs/07 Web 章节、R1 内存说明与本台账；不改 Contracts/Core |
| CP-05 | R5 Core 导出 94 个公开类型，宿主可绕过 Runtime；仅靠 IVT 纪律 | 确认（P-05）；模块边界审计见 `v3-module-boundary-audit-2026-12-15.md` | **ADR-0021 已批准并已完成**（方案 A：Core 全 internal，2026-12-15） | 无 | B1 **已落地** | 测试先行先红后绿：`CoreAssemblyExportsNoPublicTypes`；Core 36 文件 94 声明改 internal；Debug/Release 640 全绿；公开面不变 | 已同步 adr-0021、architecture/README、docs/02 |
| CP-06 | R6 `World.cs` 1578 行 / `Execution.cs` 1244 行，职责过载 | 确认（规模）；拆分方案见 ADR-0023 | **ADR-0023 已批准并已完成**（B6，2026-12-15） | 无 | B6 **已落地** | 测试先行：`GoldenTraceTests`（2 项，重构前后逐字节一致）+ `OrderPlanPreviewTests`（3 项先红后绿）；Debug/Release 646 全绿；构建 0 警告 0 错误；公开面不变 | 已同步 adr-0023、architecture/README、docs/02、docs/03 |
| CP-07 | R7 跨区命令两阶段（先登记、后 tick 处理） | 非问题（正确取舍） | **不修** | 无 | — | 保留现测试 | B0 可补文档说明 |
| CP-08 | R8 OrderDemand 不校验 1–9 件 | 非问题（模板/展示层约束） | **不修** | 无 | — | 保留现测试 | 无 |
| CP-09 | R9 ADR 状态标签混用（待评审/已决策/已实施/已实现待统一评审与四态并存） | 确认（静态扫描） | **ADR-0017 已批准**（2026-12-15 用户批准；实现状态：已完成） | 无（不改旧条目四态） | B0 **已收尾** | 新 ADR 两轴字段齐全；既有 13 份 ADR 头部追加两轴注记 | 本批：ADR-0017 + README 索引/阅读规则 + 本台账 + 13 份既有 ADR 两轴注记（不改原状态与历史结论） |
| CP-10 | P-09 预览直接持有 `Execution.PrepareForStart` 候选对象 | 确认（静态） | **ADR-0023 已批准并已完成**（`OrderPlanPreview` 只读规划结果；Runtime 预览不再持有 `Execution`） | 无 | B6 **已落地** | `OrderPlanPreviewTests` 3 项通过；Runtime 投影参数断言为 `OrderPlanPreview`；公开 DTO 不变 | 已同步 docs/02、adr-0023 与本台账；公开契约未变 |
| CP-11 | P-07 物理前置条件在多处重复编码（Zone / ModelWorld / MovementChannelProcessor / 放闸） | 确认（规则矩阵）；2026-12-15 用户指示推进 B7 | **ADR-0022 已批准并已完成**（`PhysicalRules` 单一来源；各阶段只映射拒绝码/消息） | 无 | B7 **已落地** | `PhysicalRuleSourceTests` 4 项先红后绿；Debug/Release 654 全绿；golden trace 逐字节一致；公开面不变 | 已同步 adr-0022、architecture/README、docs/02、docs/04 |

## 2. 阶段状态

| 阶段 | 状态 | 说明 |
|---|---|---|
| Phase 0 基线与求证 | **已完成** | 本批；报告见 `v3-risk-verification-2026-12-15.md` |
| Gate 0 评审 | **已完成** | 已确认：负载包线≈200 Jar、ADR-0017 批准、台账留 `reviews/`、先做 B2；R1 在包线内降级 |
| Phase 1 目标 ADR（0018+） | **已完成** | ADR-0018/0019/0020/0021/0022/0023 均已批准并落地；既有 ADR-0006–0009、0016 已由用户评审通过（决策状态：已批准） |
| Phase 2 批次 B0–B7 | **已完成（含追加 B3/B7）** | B0 ADR-0017；B1 ADR-0021；B2 ADR-0019；B3 ADR-0018（追加）；B4 ADR-0020；B5 评估关闭；B6 ADR-0023；B7 ADR-0022（追加） |

## 3. 后续可选任务（既定范围与追加 B3/B7 均已收尾）

1. **已完成**：B0 ADR-0017；B1 ADR-0021；B2 ADR-0019；B3 ADR-0018（结构共享）；B4 ADR-0020；B6 ADR-0023；B7 ADR-0022（规则单一来源）；B5 评估关闭（不改造）。
2. **仍未封存的决策事项**：`supersession-register.md` 的 12 条候选封存条目状态仍为「待重验」（旧设计结论的最终封存判定未做；ADR-0006–0009、0016 已批准）。
3. **可选后续（未承诺）**：
   - B3 的延迟投影、字节预算淘汰 —— 会改变 `GetCommits` 故障报告时点或可观察契约，需先走 ADR-0015；
   - 深层协调者对象化、`MovementChannelProcessor` 执行/事实构造拆分 —— 收益有限，待具体需求；
   - 结构化提交诊断（ADR-0020 方案 B）、`ModelFeasibilityMatcher`/`OrderLibrary` 迁出 Core、Web 异步/只读缓存 —— 按需另案。
4. 台账基线：Debug/Release 654 用例全绿；公开 API `1.0.0-preview.23` 不变。
