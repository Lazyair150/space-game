# ADR-0010：公开观察契约（提交记录流、执行事件流、区域液性与工作台队列投影）

- 状态：已实施；契约版本当前为 `1.0.0-preview.24`（见 [ADR-0015](adr-0015-api-version-governance.md) 版本记录）
- 日期：2026-12-07

> **两轴注记（2026-12-15，按 [ADR-0017](adr-0017-decision-and-implementation-status.md)）**：决策状态：**已批准**（沿用原标签「已实施」）；实现状态：**已完成**（契约版本 `1.0.0-preview.23`）。本注记只作口径索引，不改原状态与历史结论。
- 关联：[ADR-0008](adr-0008-projection-contract.md)（投影契约）、[ADR-0009](adr-0009-design-supersession-policy.md)（设计继承与废止）、[ADR-0015](adr-0015-api-version-governance.md)（版本治理）
- 影响面：`JarSystem.V3.Contracts`（新增 DTO 与快照字段）、`JarSystem.V3.Runtime`（新增观察查询入口）
- 性质：本文只决定**公开面的形状与语义**，不决定宿主内部如何排版窗口。

## 1. 为什么现在必须有这份契约

宿主若要只通过公开 Runtime 接入（不直连 Core），会被三个具体缺口挡住：

1. **提交记录流**：宿主需要读取每次成功提交的 `Transition`、`CommitId`、`Facts` 与提交后资源快照，用来生成资源流动的每一帧。Runtime 没有等价入口。
2. **逐条执行事件**：宿主需要逐条读取 `Locked / GateOpened / OperationApplied / ActionSkipped / Delivered / Aborted / Failed / Faulted`，并据此在 `Delivered` 时取交付产物。Runtime 只给执行快照（计数），不给事件正文。
3. **区域与工作台的细节投影**：宿主需要"按液性分账的区库存""工作台队列项""工作台 Jar 数"，而 `V3ZoneSnapshot` 只有单一液性与总计数，`V3WorkbenchSnapshot` 只有队列长度。

这三项都属"事实的公开视图"，不是新规则。把它们留在 Core 内部，等于要求每个宿主都直连 Core——与 ADR-0008 §3「宿主经公开 Runtime、投影不得持有第二账本」直接冲突。

## 2. 决策

### D1 观察是"已提交事实"的只读视图

提交记录流与执行事件流都是**向前追加**的只读序列，不提供回滚、撤销、时间旅行或存档恢复。它们回答"发生过什么"，不回答"如何回到过去"。

### D2 提交记录流：`GetCommits(afterCommitId)`

Runtime 维护一个有界提交记录缓冲（默认保留最近 256 条，可按 `maxCount` 截取），每条记录包含：

- `CommitId`（同一 World 内单调递增）、`Transition`（提交类型名）、`ExecutionId`、`WorldVersion`；
- `Facts`（本次提交产生的可读事实文本，保持 Core 既有语义）；
- **提交时点的区域资源快照**（`Zones`）：每区的 Jar 列表（含 `JarId` 与占用者）、按液性分账的库存、预留明细、工作台队列项与 Jar 数；
- `SnapshotCaptureFailed`：快照捕获失败时如实为 true，宿主不得据空快照推断"世界为空"。

提交记录**不做二次采样**：快照就是 Core 在提交完成瞬间给出的那份，不能改成"调用 GetCommits 时的当前状态"，否则"提交后状态"这一语义会漂移。

### D3 执行事件流：`GetExecutionEvents(handle)`

按 `Sequence` 递增返回执行的全部事件，逐条映射 Core `ExecutionEvent` 的 Kind/描述/代价/来源与目标区/阶段下标/数量，并在 `Delivered` 事件上携带交付产物的稳定身份与形状液性。当前契约还公开 `ActionIndex`（0-based，事件对应的计划动作位置）、`ActionCount` 与 `ActionDescription`，使宿主能把事件帧关联到执行计划的具体动作；它们不等同于 `Sequence`、`StageIndex` 或成功推进步数。

执行进入终态后事件仍可查询（会话内保留执行对象），宿主不得因为执行结束而丢失"它交付了什么"的证据。

### D4 区域快照必须按液性分账

`V3ZoneSnapshot` 新增 `LiquidStocks`（每液性的 count / reserved / available）。既有的单一 `StoredLiquidType` 保留为兼容投影，含义是"主液性提示"，**不得用于容量、预留或可行性判断**。这条与 ADR-0006 P4 一致：单液种规则属于工作台/角色层，不属于普通资源区。

### D5 工作台快照要能回答"队列里是什么"

`V3WorkbenchSnapshot` 新增 `JarCount`、`Queue`（队列项：执行 id、操作名、Jar 形状与液性、Jar 占用者）与 `PendingResultCount`。只有 `QueueCount` 时，宿主只能画数字，不能画流动。

### D6 执行快照带 `ExecutionId`

`V3ExecutionSnapshot` 新增 `ExecutionId`（Core 执行编号）。它是"这一次执行在提交事实里的署名"，让宿主把提交记录、执行事件与视觉对象对上；`V3ExecutionHandle` 仍是会话级稳定句柄，两者不互换。

### D7 两套视角并存，不合并、不新增统一入口

`Execution.Events`（过程视角）与 `CommitEnvelope/Facts`（世界提交视角）继续并存，公开面分别暴露为执行事件流与提交记录流。合并成"单一历史"属 BURDEN-04，需要单独决策；本 ADR 只保证两者都能从公开面读到，且**不制造第三份账本**。

### D8 版本

按 [ADR-0015](adr-0015-api-version-governance.md)，初始观察契约由 `1.0.0-preview.6` 推进到 `1.0.0-preview.7`。后续增量继续按新增公开成员 / 事实类型治理；`ApiPublicSurfaceTests` 显式重锁，不删除、不放宽既有断言。当前版本见 `V3ApiVersion.Version`。


### D9 执行事件携带计划动作游标

执行事件增加 `ActionIndex`、`ActionCount` 与 `ActionDescription`：

- `ActionIndex` 为 0-based，指向该事件对应的计划动作；执行完成事件使用 `ActionCount` 作为终点位置。
- `ActionDescription` 来自 Core 当前 `ModelPlan.Actions[index].Describe()`，不由宿主根据自然语言事件描述反推。
- 工作台进入 `WaitingBench` 时不会产生成功动作事件，也不会推进游标；工作台等待期间不推进；结果取回后，不论动作发生还是被记录为跳过，均推进到下一计划动作。局部后置条件是实际轨迹观察，不是订单最终验收。
- 放闸与工作台操作提交后均记录后置条件观察；不满足计划目标时标记 Partial / ObservedMismatch 并继续，保留已提交事实，不回滚已提交操作。
- 事件游标只用于把观察帧关联到计划动作，不承诺恢复、重放或回滚 World。


### D10 执行事件携带结构化步骤检查

每个计划动作的执行观察增加 `StepStatus`、`CanRetry` 与 `StepChecks`；Core 执行事件结构版本同步提升为 schema 3：

- `StepChecks` 是只读检查结果列表，每项包含 `Phase`（Precondition / Readiness / Postcondition / Commit）、稳定机器标识 `Code`、`Passed`、`Expected`、`Actual` 与可选 `FailureReason`。
- 放闸事件记录来源/目标边界、计划 Jar 数量、可用液体、逐项转移许可，以及提交后的 Jar 到达、液体库存差额和执行专属预留账本检查。
- 工作台入队后发出 `OperationWaiting`，状态为 `Waiting`、`CanRetry=true`；队列结果未就绪不是失败，也不推进动作游标。
- 工作台结果取回后，`OperationApplied` 记录执行 ID、Jar 对象身份、操作身份、Before / After 与 Jar 当前类型等后置条件。即使操作已提交但检查失败，也保留实际操作事实并标记步骤失败。
- 中间动作未发生时发出 `ActionSkipped`（`StepStatus=Skipped`），不是终态失败；`CanRetry=false`。最终 `Failed` 只由 Deliver 的订单需求向量/交付条件验收产生；世界提交故障仍走基础设施故障通道。当前执行器不自动重试已跳过动作，不回滚已提交操作。等待工作台是可继续等待的状态，不等于失败重试。
- `Expected` / `Actual` 是便于诊断的显示值；宿主必须按 `Code` 与布尔 `Passed` 消费，不得解析自然语言 `Description` 判断成功。

## 3. 宿主纪律（写进验收）

1. 宿主可从提交记录流与执行事件流重建视觉对象，但**不得反写** Core，也不得把它们当第二账本参与规则判断。
2. 宿主判断"资源是否存在"以快照为准；事件只回答"怎么动、怎么变"（ADR-0008 V3–V7）。
3. 宿主展示代价必须区分「预计」（预览 `PlannerCost`）与「实际」（执行 `ActualCost`），不得互相冒充（ADR-0008 V8）。
4. 交付产物必须来自 `Delivered` 事件正文，不得根据"资源区少了一只 Jar"反推。
5. 宿主可用 `ActionIndex` / `ActionCount` / `ActionDescription` 呈现计划动作位置；不得把它们与事件序号、阶段下标或已完成步数混为一谈。
6. 宿主必须按 `StepChecks[].Code` 与 `Passed` 呈现结构化观察，不得从 `Description` 推断检查结果；`Waiting`、`Partial`、`ObservedMismatch`、`ActionSkipped` 均不得误报为订单 `Failed`。

## 4. 理由

- 观察面形状由**宿主真实需要**决定，而不是"Core 有什么就漏什么"。
- 保持提交流与事件流分离，避免把"世界提交"和"执行过程"混成一条时间线；两者本来就可能不是一一对应（一次放闸可能产生多个过程事件）。
- 有界缓冲 + 单调 CommitId 让宿主可以增量拉取，不需要 Runtime 起后台线程，也不要求 Core 支持历史检索。

## 5. 后果

- 正面：宿主只引用 Contracts + Runtime 即可拿到完整观察面，不必各自发明投影。
- 负面：Runtime 需要维护提交缓冲（内存与淘汰策略）；新增 5 个公开类型与若干字段，快照测试需重锁。
- 非目标：不提供执行回放 API、不提供存档格式、不合并两套历史、不把宿主业务目录搬进 V3。

## 6. 验收

1. 连续两次成功提交后，`GetCommits` 返回的 `CommitId` 单调递增，`Transition` 与服务端执行动作一致。
2. 锁定提交的区快照能证明"Main 中 Jar 被当前执行占用"，交付提交的区快照能证明"全执行锁释放、预留清零"。
3. `GetExecutionEvents` 返回的 `Sequence` 递增，`Delivered` 事件携带交付产物的 `JarId`、形状与液性。
4. 资源区同时持有阴/阳液时，区快照给出两种液性各自的 count/reserved/available。
5. 工作台快照的 `Queue` 能给出队列项的操作名与 Jar 形状液性。
7. `GetExecutionEvents` 的所有事件具有一致的 `ActionCount`；锁定事件指向起始动作，交付事件指向终点；工作台等待不推进动作游标。
8. 成功放闸/工作台动作必须提供通过的前置与后置检查；等待事件必须标记 `CanRetry=true`；失败事件必须携带失败原因或失败检查。

## 7. 未决与边界

- 提交缓冲容量与淘汰策略的具体数值属实现参数，不写进契约；宿主可用 `afterCommitId` 判断是否发生淘汰。
- 本 ADR 不决定具体宿主何时迁移；它只保证迁移所需的事实都能从公开面读到。
- 本 ADR 不改变任何既有命令语义，也不改变 `Failed` 与取消的区分。

### D11 执行结果统一在交付边界判定（2026-12-08 用户确认）

- 执行事件流记录事实，不对订单作中途裁决。Gate 的部分接收/拒绝、Workbench 动作未发生、实际操作偏离计划，分别通过 `Partial`、`ActionSkipped`、`ObservedMismatch` 记录。
- `ActionSkipped` 是新增的 Core Event Kind，Runtime 通过现有字符串 Kind 字段原样投影；不增加 DTO 字段，契约版本推进到 `1.0.0-preview.13`。
- `StepChecks.Passed=false` 只代表局部预测条件或观察不成立，不自动代表执行终止。
- 只有所有计划动作结束后的 Deliver，按订单完整 JarType 数量向量和订单区接受条件判定 `Delivered` / 业务 `Failed`。宿主主动取消仍单独为 `Aborted`；世界提交故障以 `Faulted` 终态单独暴露。
