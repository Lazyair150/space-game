# 43 — ADR：API 版本治理（API-003）

- 状态：已决策
- 日期：2026-12-06
- 关联：docs/32 目标 2、docs/34 §版本、docs/33 API-003、tests/V3ContractBoundaryTests 与 ApiPublicSurfaceTests

## 背景

`JarSystem.V3.Contracts` 已发布契约版本 `1.0.0-preview.3`（`V3ApiContracts.V3ApiVersion`），并有程序集边界测试（Contracts 不引用 Core、公开签名不泄漏 Core 类型）。缺少的是正式的版本治理规则：何时算破坏性变更、如何演进、宿主如何判断兼容。

## 决策

1. **语义化版本**：`Major.Minor.Patch`，以 `V3ApiVersion` 常量为契约事实来源。
   - **Major+1**：删除/重命名公开类型或成员；改变枚举成员含义；改变错误码语义；改变命令的可观察副作用顺序；破坏重放确定性。
   - **Minor+1**：新增成员、新增枚举值、新增可选参数、新增命令（旧宿主不受影响）。
   - Preview 阶段新增预览 DTO 与 `V3WorldSession.PreviewOrder`，契约版本推进到 `1.0.0-preview.3`。
   - **Patch+1**：修复实现 bug 且不改契约语义。
2. **Preview 期承诺**：`1.0.0-preview.N` 内不承诺跨预发布版本兼容；`1.0.0` 正式发布后按语义化版本执行。升级为正式版的条件：docs/33 中 P0/P1 任务全部关闭、游戏宿主接入示例（HostSample）稳定运行、重放恢复策略（docs/41）验证通过。
3. **破坏性变更流程**：先写 ADR 说明动机与迁移路径 → 在 Minor 版本中并行提供新旧成员（旧成员标 `[Obsolete]`）→ Major 版本删除。禁止无 ADR 的静默破坏。
4. **版本测试**：新增契约快照测试，锁定公开类型清单、Runtime 命令签名、关键 DTO 属性和错误码枚举，破坏性变更使测试失败，强制开发者面对 ADR 流程。Core 类型泄漏进 Contracts/Runtime 公开面同样由现有边界测试拦截。
5. **宿主判断兼容**：宿主只依赖 `V3ApiVersion` 常量做 Major 比对；Minor/Patch 差异视为兼容。

## 理由

- Runtime/Core 的内部演进自由（如 P2 节点化）必须与宿主稳定性解耦——Contracts 是唯一的稳定面。
- 语义化版本+快照测试是最小可行治理，不需要引入额外工具链。

## 后果

- 正面：宿主可以安全升级 V3 而不重写逻辑；破坏性变更被流程强制可见。
- 负面：新增公开成员前需要多想一步（这是有意的摩擦）。
- 验收：新增公开面快照测试（ApiPublicSurfaceTests 锁定类型/成员/DTO 属性/错误码；V3ContractBoundaryTests 覆盖行为契约）；docs/35 API-003 行更新为"已实施"。

## 版本记录

- `1.0.0-preview.4`：`V3JarId`/`V3JarSnapshot` 等 Jar 稳定身份（JAR-ID-001）。
- `1.0.0-preview.5`：`V3ExecutionState.Failed` 与 `Aborted` 分离（PROC-02）。
- `1.0.0-preview.6`：`V3ExecutionSnapshot.ActualCost`（PROC-04）。
- `1.0.0-preview.7`：ADR-0010 观察契约——`V3CommitRecord`、`V3ExecutionEvent`、`V3DeliveredJar`、`V3LiquidStock`、`V3Reservation`、`V3WorkbenchQueueEntry`；`GetCommits`/`GetExecutionEvents`/`LastCommitId`；`V3ZoneSnapshot`/`V3WorkbenchSnapshot`/`V3JarSnapshot` 新增可选字段（PROJ-02）。

## 待办（进入 1.0.0 正式版时）

- 发布 `1.0.0` 常量与 CHANGELOG；
- 宿主侧 Major 比对示例写入 docs/34。

- `1.0.0-preview.9`：执行事件补充结构化闸门散装液转移与 Jar 载荷请求/成功/剩余数量，Runtime 保留 Core 原始事件事实（V3 可视化执行回放）。

- `1.0.0-preview.10`：执行事件新增按区域/液性记录的液体预留生命周期事实（预留、消耗、释放、余额），Runtime 投影到 `V3ExecutionLiquidReservationChange`，用于只读 Execution 回放。
- `1.0.0-preview.11`：执行事件增加 `ActionIndex` / `ActionCount` / `ActionDescription`，让宿主将事件帧关联到 Core 计划动作；工作台等待不推进动作游标。
- `1.0.0-preview.12`：执行事件新增 `StepStatus` / `CanRetry` / `StepChecks`，公开每步前置检查、等待状态、提交结果和后置检查；新增 `V3ExecutionStepCheck` DTO 与 Web 同步回放验证记录。


- `1.0.0-preview.13`：执行事件 Kind 增加 `ActionSkipped`，明确记录因当时物理条件不足而未发生的计划动作；阶段条件与动作结果不再在中途裁决订单成败，订单需求向量只在最终交付边界统一验收。该版本只增加既有字符串事件种类，不增加 DTO 字段。
- `1.0.0-preview.14`：执行观察记录新增 Jar 锁变化明细 `V3ExecutionJarLockChange`，覆盖锁定、跨区移动后释放、交付释放与终态清理；不改变命令行为或世界事件日志范围。


- `1.0.0-preview.15`：执行观察事件新增队列取消明细 `V3ExecutionQueueCancellationChange`，分别表达被取消的 FIFO 队列项数量与被清理的待消费结果缓存数量；补充仅清理 PendingResult 时的事实记录。
- `1.0.0-preview.16`：执行观察事件新增队列逐项身份（取消 QueueEntry、丢弃 PendingResult、消费结果），并补充队列入队与消费提交事实中的 JarId / Operation；ExecutionEvent SchemaVersion=6。
- `1.0.0-preview.17`：执行观察事件新增 `QueueResultProduced`，表达 PendingResult 的产生身份、执行成功/拒绝状态、失败原因、操作前后类型与预留液消费量；Faulted 事件可区分结果已产生但未消费、结果已实际取走但消费提交故障。ExecutionEvent SchemaVersion=7。

- 1.0.0-preview.18：OperationWaiting 执行观察事件新增 QueueEntryEnqueued（ExecutionId / JarId / Operation / Position）与对应 QueueEnqueue CommitId；Runtime 可将执行局部事件关联到 WorldId + CommitId 的全局提交顺序。ExecutionEvent SchemaVersion=8。

- 1.0.0-preview.19：QueueResultProduced 与 QueueResultConsumed 分别携带各自实际 QueueExecute / QueueResultConsume 提交的 CommitId；PendingResult 缓存持久保存产生提交身份，不依赖有界提交历史。Runtime 的 V3ExecutionEvent 增加 WorldId，使跨 Execution 的排序键明确为 WorldId + CommitId；Locked、GateOpened、OperationApplied、Delivered、Abort / Failed / Faulted 等提交驱动事件也投影对应提交身份。ExecutionEvent SchemaVersion=9。

- `1.0.0-preview.20`：终态清理的逐项 `V3ExecutionPendingResultDiscard` 新增 `ProducedCommitId`，使 Abort / Failed 丢弃记录仍能回溯原 QueueExecute 产生提交；`ExecutionEvent.SchemaVersion=10`。同步更新公开 DTO 属性快照。
