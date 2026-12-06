# V3 收尾范围闭口（V3 Scope Closure）

> 状态：**阶段 0–5 全部完成（CI run 47495784344 通过）**（2026-12-05）
> 本文件是本次 V3 收尾工作的唯一边界与任务索引。它不是新的架构设计文档。
> 配套文件：`V3-DESIGN-CODE-AUDIT.md`（差异审计）、`V3-REMAINING-TASKS.md`（修复顺序与任务卡）。

## 1. 基线（阶段 0 冻结）

| 项 | 值 |
|---|---|
| 分支 | `v3/event-model-contract` |
| 本地 HEAD | `9c40a67`（`docs: update V3 architecture design`） |
| 远程 HEAD | `origin/v3/event-model-contract` = `9c40a67`（fetch 后一致） |
| 工作区 | 干净（`git status --porcelain` 为空） |
| 构建 | `dotnet build JarSystem.V3.slnx -c Release`：0 error、0 warning |
| 测试 | `TMP/TEMP/TMPDIR=D:/game/space-game/v3/.tmp-tests ./tests/JarSystem.V3.Tests/bin/Release/net10.0/JarSystem.V3.Tests.exe`：**Total 218 / Failed 0 / Skipped 0** |

说明：本地基线已包含本轮 C 阶段实现（Commit 对象模型、参与者、队列版本、Check/Apply 拆分），与远程一致。审计与修复均以 `9c40a67` 为起点；任何修复另行提交，不在审计阶段修改生产代码。

## 2. 目标

不再扩展 V3，而是把**已经定义的设计**完整兑现：

1. 原定范围内的设计要求全部实现。
2. 原定范围内的验收条款全部有可信证据。
3. 所有不实现的内容都有正式的边界裁定。
4. 不存在未解释的设计与代码冲突。
5. 不存在未关闭的阻断性缺陷。
6. 构建、测试和实际运行可以重复验证。
7. 后续开发人员不需要依靠猜测理解 V3。

## 3. 三类分拣原则

| 类别 | 处理 |
|---|---|
| 已实现但缺证据 | 补验证与文档 |
| 已设计但未实现 | 按原设计完成，或正式裁定不属于本次范围 |
| 已明确不承诺 | 不补做，保留边界说明 |

## 4. 状态定义（审计与任务共用）

- `Verified`：设计、代码、测试一致，有可重复证据。
- `Implemented-Unverified`：代码已实现，但证据不足或只有间接证据。
- `Mismatch`：实现与设计不一致。
- `Missing`：尚未实现。
- `Deferred`：正式裁定不属于本次收尾范围（必须写明理由）。
- `Blocked`：存在尚未解决的前置问题。

## 5. 范围冻结

### 5.1 纳入本次收尾

- 已冻结设计文档（`docs/16`、`design-note-0002`、`review-0002` 验收基线、`docs/22`）中已经定义的运行时权威、提交边界、Check/Apply、参与者、观察者、队列版本、Web 语义可视化的**实现核对与缺口修复**。
- 所有 `Mismatch` / `Missing` 项的修复或正式裁定。
- 跨模块集成测试、工程验证、文档封版。

### 5.2 正式裁定不纳入（Deferred）

| 能力 | 理由 | 依据 |
|---|---|---|
| Event Sourcing / 全局 Mutation Log / 逐事件回放 | 设计从未承诺；引入会改变世界的合同 | `docs/21` §8、`docs/23`、设计稿 §10 |
| 崩溃恢复 / RecoveryRequired 流转 / 回滚框架 | C 阶段契约明确「不承诺崩溃原子性、不回滚」 | 设计稿 §10、`review-0002` C1-17 |
| 多线程写入 / 跨进程提交 | 单线程、进程内契约 | `docs/03`、设计稿 §10 |
| 订单生命周期（OrderInstance/Outcome）进 Core | C 阶段 Phase 1 边界已冻结为「不涉及订单生命周期/BusinessIntent 领域」 | `review-0002` C1-01/02、`c-phase-implementation-log.md` 差异 3 |
| 真实业务域参与者接入 | 同上；C 阶段只验收参与者机制 | `c-phase-implementation-log.md` 非宣称第 5 条 |
| 自动重规划 | 设计与验收均禁止 | `docs/21` §8 |

以上任一项如需纳入，必须先有决策记录并明确批准，才能修改本文件。

## 6. 任务追踪表（SC 编号）

| ID | 工作内容 | 前置 | 状态 |
|---|---|---|---|
| SC-00 | 冻结基线 | 无 | **完成**（§1） |
| SC-01 | 设计与代码差异审计 | SC-00 | **完成**（`V3-DESIGN-CODE-AUDIT.md`：25 Verified / 1 Unverified / 1 Mismatch / 4 Deferred） |
| SC-02 | World 提交边界 | SC-01 | 已审计-通过（A03–A07） |
| SC-03 | 资源与队列一致性 | SC-01 | 已审计-通过（A08–A13） |
| SC-04 | Execution 生命周期 | SC-01 | 已审计-通过（A14–A18） |
| SC-05 | IntentLedger 完整性 | SC-01 | 已审计-通过（A20，R-03 补依赖证据） |
| SC-06 | CommitParticipant | SC-01 | 已审计-通过（A22–A23；真实业务域 Deferred） |
| SC-07 | FaultLedger | SC-01 | 已审计-已修复（A25，R-01 补进度字段） |
| SC-08 | Observer / DTO | SC-01 | 已审计-通过（A26–A28，R-04 补快照语义） |
| SC-09 | 跨模块集成测试 | SC-02–08 | **完成**（`IntegrationScenarioTests` 8 条场景） |
| SC-10 | Web 验收 | SC-09 | **完成**（静态资源 + reset/select/tick/state + preset 往返） |
| SC-11 | 文档同步 | SC-09、10 | **完成**（`V3-Final-Acceptance-Report.md` + 各文档状态/计数同步） |
| SC-12 | 最终 CI 与封版 | SC-11 | **完成**（push `v3/event-model-contract`；run 47495784344 @ `8e97d7b`，job build-and-test success） |

SC-02–08 是审计工作包，不等于都缺陷；审计确认完成的条目直接关闭。

## 7. 开发纪律（本次收尾期间有效）

1. 一个问题一个闭环，不同时改多个模块。
2. 不通过削弱测试让 CI 变绿；设计/实现/测试冲突先定性。
3. 不自行改变已冻结语义（如 Gate Partial 只允许目标 Jar 容量不足）。
4. 不重复建设（优先修复 CommitEnvelope/IntentLedger/WorldTransitionScope）。
5. 不把明确非目标偷偷变成任务。
6. 代码、测试、文档同一闭环完成，缺证据不算完成。
7. 每个阶段结束必须有审计报告。

## 8. 交付物

- 本文件（边界与任务索引）。
- `V3-DESIGN-CODE-AUDIT.md`（差异表与证据）。
- `V3-REMAINING-TASKS.md`（依赖顺序与任务卡）。
- 修复提交（代码 + 测试 + 文档）。
- `docs/V3-Final-Acceptance-Report.md`（最终验收）。


## 当前分支补充（2026-12-06）

M23.2 的 `World.ObserveCommits` 是同步只读观察 API，不提供持久化、重放、Event Sourcing、崩溃恢复或历史状态恢复。因此它不改变本文件对全局 Mutation Log / Event Sourcing 的 Deferred 裁定，也不扩大本次 V3 收尾范围。