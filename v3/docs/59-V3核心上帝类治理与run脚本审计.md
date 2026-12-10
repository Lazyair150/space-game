# V3 核心上帝类治理与 run.bat 审计

- 工作分支：`v3/architecture-governance`
- 基线分支：`v3/event-model-contract`
- 领域模块蓝图：[60-V3领域模块划分与语义交互蓝图](60-V3领域模块划分与语义交互蓝图.md)（本专项的模块边界、状态所有权与语义协议基准）
- 范围：仅 `v3/` 下的 Core、Contracts、Runtime、Web、Tests、HostSample 与 `v3/run.bat`。
- 明确排除：仓库根目录的 `fps-world/`、FPS Host、FPS UI、FPS workflow 及其上帝类治理。即使仓库工作流因 V3 提交而自动触发 FPS workflow，本计划也不审查、不修改、不以其结果作为 V3 验收依据。
- 本文件是 58 号跨范围方案中 V3 部分的专用实施计划；不改变 58 号文件的其他范围，也不把 FPS 任务带入本轮。

## 1. 治理原则

不以文件长度、字段数量或方法行数单独定义上帝类。需要结合：
- 状态生命周期是否相同、是否必须在同一事务中保持不变量；
- 方法调用图是否形成可独立变化的职责群；
- 调用方是否只使用互不相交的能力子集；
- 是否混合领域决策、状态修改、宿主编排、事件历史和 DTO 投影；
- 是否存在重复状态事实、跨层依赖或多个写入权威。

采用模块化单体与领域聚合，不为追求小类而拆散事务一致性边界。抽取出的协作者优先无状态、显式接收输入并返回结果；不得持有第二份 World、Execution、Jar、Reservation 或 Commit 状态。

## 2. 当前 V3 结构事实

生产依赖方向：

```text
Web -> Runtime -> Core
Web -> Contracts
Runtime -> Contracts
HostSample -> Runtime
Tests -> Core + Contracts + Runtime + Web
```

主要职责：
- Core：唯一领域状态权威、规则求解、执行和世界事务。
- Contracts：稳定外部身份、DTO、错误和命令契约。
- Runtime：宿主会话门面、身份映射、只读投影。
- Web：HTTP、页面、供给模拟、宿主调度与运行生命周期。
- HostSample：独立宿主接入验证。
- Tests：领域不变量、Runtime/API 边界和集成场景。

## 3. 体量与调用职责审计

以下是本轮源码基线的实测规模（字节为 Git tree 文件大小；方法行数由源码大括号范围统计，不把注释或文件大小直接当成拆分结论）。

| 类型 | 文件规模 | 最长方法 | 当前判断 |
|---|---:|---:|---|
| Core Execution | 约 84 KB / 2056 行 | StepOperation 273 行；GateTransfer 266 行；Deliver 173 行 | 首要拆分目标 |
| Core World | 约 61 KB / 1705 行 | RunTransition 226 行 | 保留聚合根，拆提交编排职责 |
| Core Zone | 约 34 KB / 898 行 | 最长约 38 行 | 保留区域实体 |
| Runtime V3WorldSession | 重构前约 37 KB / 893 行；事件投影抽取后 761 行 | GetExecutionEvents 原 142 行，现已委托 | 继续收敛宿主门面 |
| ModelFeasibilityPlanner | 约 25 KB | Solve 165 行；TryResolveLiquidFlow 84 行 | 搜索、液体流、计划构建边界待拆 |
| Web ResourceSupplyEngine | 约 21 KB / 502 行 | Deliver 56 行 | 当前职责内聚，不优先拆类 |
| Web WorldSimulationRunner | 约 3.8 KB / 128 行 | ExecuteAsync 约 56 行 | 生命周期边界清晰，暂不拆 |

### 3.1 Execution

Execution 是单次订单执行聚合。它必须统一维护执行状态、阶段、锁定 Jar、液体预留、工作台队列待处理项、动作游标、交付和终态清理。上述状态存在强事务关系，因此不能拆成多个各自持有生命周期的 Manager。

已确认的职责群：
1. 生命周期与调度：Create / PrepareForStart / Run / Step / Abort / Finish。
2. 动作执行：GateTransfer、StepOperation、Deliver。
3. 启动资源锁定：Lock、PlanLockInitialJars、PlanLiquidReservations、LinkOperationTargets。
4. 失败与清理：FailAfterFault、RecordCommitFault、ReleaseLocked、CancelQueuedOperations。
5. 事件事实与观察：Emit、EmitGate、ExecutionEventStream 及纯事件字段转换。

真正的问题是动作方法同时承担前置检查、World 命令、Check/Apply、提交结果核对、事件构造和执行状态转移。下一步按动作边界抽取无状态执行协作者；Execution 仍是唯一生命周期所有者，协作者不得自行推进 Execution 状态或维护第二套资源账本。

### 3.2 World

World 是四区域聚合根，必须保留唯一写入入口。Zone 版本、资源所有权、Workbench 装配、Transition Scope、Commit、CommitParticipant、Observer 和故障状态之间存在提交顺序约束。

`RunTransition` 约 226 行，混合：
- 命令与重入前置检查；
- 候选 Commit 身份和 IntentLedger 准备；
- CommitParticipant Check；
- Primitive Apply；
- Commit 身份提交与故障记录；
- 快照、Observer 发布和诊断记录。

目标不是拆出另一个 World，而是把单次转换的局部流程建模为显式 transition context / pipeline stage；所有持久状态仍由 World 持有。只有当状态所有权和异常原子性边界可证明时才抽取内部协作者。

### 3.3 Zone

Zone 的库存、Jar 身份、液体库存、Reservation、容量检查和 Check/Apply 转移共同构成区域不变量。Zone 的方法规模明显小于 Execution/World，且没有单个过长方法。当前判定为保留，不因其拥有多种资源方法而机械拆分。

### 3.4 Runtime Session 与投影

`V3WorldSession` 之前同时承担执行事件 DTO 投影，已抽出 `V3ExecutionEventProjector`。该类只读取一个 Execution 的事件流，将事实转换为 Contracts，不修改 World，不维护执行生命周期。

`V3SnapshotProjector` 负责快照、提交区、工作台和 Preview 的只读投影。投影必须基于已捕获数据，不能在转换中触发 Preview、Scheduler 或 World 写命令。

### 3.5 Planner 与 Supply

Planner 的 `Solve`、液体流分配和计划构建属于不同计算阶段，需检查调用依赖后再拆；搜索状态、剪枝规则和求解指标不能产生重复事实来源。

ResourceSupplyEngine 的 Producer 管理、周期累加、缓冲交付、来源账本都围绕“外部供给”这一职责，暂不判为上帝类。继续保持 Producer 累计账本与活动 Producer 配置分离。

### 3.6 Web Console 单体模块

`wwwroot/app.js` 约 92 KB / 1201 行，约 70 个顶层函数，集中处理 localStorage 持久化、API 客户端、World 渲染、Workbench 配置、Supply、Order、Runner、Execution/Jar Replay、世界配置导入导出和 Commit 观察。它不是 C# 上帝类，但属于前端职责集中模块。

建议在 Core/Runtime 边界稳定后按浏览器原生 ES Module 拆分：
- `api-client.js`：HTTP、错误映射、重试/并发请求策略。
- `state/`：World 只读快照、Order UI、Supply UI、Runner UI、Replay UI 的局部状态。
- `views/`：World、Workbench、Supply、Orders、Execution Replay、Commit History。
- `app.js`：只保留启动、事件绑定和模块装配。

不得在多个 UI 模块复制一份可写 World 状态；World 快照仍是服务端权威，UI 子状态只保存选择、草稿和视图位置。

### 3.7 历史保留风险（不是当前拆类任务）

- `ExecutionEventStream` 的 `_events` 与 `_observerErrors` 当前为无界列表；长时间运行/长执行会持续增长。
- World Commit Envelope 历史已有 256 条边界；Runtime Session Commit 历史也采用有界保留。
- 不应直接给 Execution 事件流加任意截断，因为 Jar/Execution Replay 可能依赖完整事件。需要先决定完整审计、分页读取、持久化或保留窗口语义，再实现策略。

## 4. 实施任务

| ID | 任务 | 状态 | 验收结果 |
|---|---|---|---|
| V3-GOD-001 | 建立 V3-only 类型/方法体量与调用职责基线 | Done | 已记录字段/方法职责、聚合边界和最长方法 |
| V3-GOD-002 | 从 Session 抽取 Execution Event 投影 | Done | 公开 DTO 不变；投影只读；测试全绿 |
| V3-GOD-003 | Execution 领域模块化 | Done | ResourceBindings/GateAction/WorkbenchAction/DeliveryPolicy/TerminalCleanup 已就位；Execution 保留 Process Manager，无第二库存账本 |
| V3-GOD-004 | World Transition Pipeline | Done | World 唯一写入权威；Participant Validate/Apply、Fact 契约、Observer 分阶段；顺序/故障/隔离语义由现有测试保护 |
| V3-GOD-005 | Planner 模块化 | Done | RuleSpace/枚举/数量求解/PathEvaluator/LiquidScheduler/PlanBuilder 分离；旧 Matcher 保留为差分 Oracle |
| V3-GOD-006 | 加固 V3 run.bat 启动状态机 | Done | 本机 Windows 实机验证通过（纯 ASCII、直连 DLL、去括号）；参数/构建/就绪/打开分离 |
| V3-GOD-007 | V3 架构回归门禁与最终验收 | Done | Release 构建 0 警告 0 错误；554/554 测试；run.bat 就绪探测通过 |
| V3-GOD-008 | 领域模块与语义交互蓝图 | Done | 60 号文档已按实际落地模块改写为 As-Built 现状 |
| V3-GOD-009 | Execution Process 模块实施 | Done | 新增 EventContracts/StageEvaluator/GateEventProjector/TerminalEventProjector 纯职责模块；Execution 聚焦游标与协调 |
| V3-GOD-010 | Planner 纯计算边界实施 | Done | 各阶段职责无重叠；差分 Oracle 保留且测试排除截断结果 |
| V3-GOD-011 | 架构边界自动化测试 | Done | 新增 ExtractedModuleContractTests 覆盖提取模块契约；既有边界/故障/隔离测试全绿 |

## 5. run.bat 审计与修正

脚本位于 `v3/run.bat`，从脚本目录切换到 V3 根目录，构建 `JarSystem.V3.slnx`，启动 Web 项目并探测 `/api/meta`。

已发现并修正：
1. `--no-build` 原先只检查 Web DLL 是否存在；现在同时检查 `runtimeconfig.json` 与 `deps.json`，缺少任一文件都会自动构建。
2. 原 curl 探测没有 `--fail` 和请求超时，HTTP 500 也可能被误判为服务就绪；现在使用失败状态检查和单次请求超时。
3. 增加 PowerShell 探测回退；两种探测都限制等待时长。
4. `--no-open` 原先在启动进程后立即返回，未检查服务是否就绪；现在与浏览器启动路径共享就绪检查。
5. 增加 `--no-pause` 自动化模式；Web 子进程直接通过 `start` 启动 dotnet，不再嵌套交互式 CMD。

剩余限制：
- 端口仍固定为 5080；占用时明确失败，不自动杀进程。
- Windows Runner 已实际运行 `run.bat --no-open --no-pause`，构建 0 警告/0 错误，服务就绪且 /api/meta 能力校验通过（Run `48510889038`）。日志仍有一条非致命 `Input redirection is not supported` 提示，尚未确认其发出进程；启动与健康探测不受影响。
- 无 curl 且无 PowerShell 的极简环境只做短暂等待，无法证明服务就绪；脚本会明确输出“未验证”，不会伪称探测成功。

## 6. 已完成代码与验证记录

- `6d490f7` 的投影抽取曾出现静态映射调用和类型错误，V3 Core CI 失败；没有把该状态标记为通过。
- 修复 `V3SnapshotProjector` 的静态/实例映射调用，并清理 Session 中真正未使用的投影 helper。
- 事件投影抽取过程中，首次删除了仍被事件 DTO 投影调用的转换 helper，CI 明确指出缺失成员；随后恢复实际使用的 JarType / Liquid / Zone 适配器，仅删除分析器确认未使用的重载。
- `V3ExecutionEventProjector` 已独立承接执行事件投影，Session 只负责读取 Execution 并委托。
- `ExecutionWorkbenchQueueTransitions` 已承接 QueueEnqueue / QueueResultConsume 的 World Transition 和 Commit 身份读取；Pending Operation 仍只由 Execution 持有。
- `ExecutionResourceBindings` 统一拥有本次执行的模型→真实 Jar 映射、Lineage、初始锁定/液体预留计划、资源释放与变更记录；Execution 只通过该上下文访问资源绑定，不复制真实库存或 Reservation 账本。
- `ExecutionWorkbenchEventProjector` 承接工作台结果、JarChange、ReservationChange 的只读投影；`ExecutionDeliveryPolicy.Assess` 返回不可变 `ExecutionDeliveryAssessment`，统一报告数量、完整 JarType/液性需求向量和实际计数。
- `StepOperation` 已拆成短调度入口、`EnqueueWorkbenchOperation` 和 `ConsumeWorkbenchOperationResult` 三个阶段方法；没有把 Pending Operation 状态移出 Execution。
- `ExecutionGateTransferCommitter` 已抽出 Gate 的原子 Check/Apply/Commit 子流程；该协作者无持久字段，所有依赖显式传入，逐次结果返回给 Execution。GateTransfer 从约 266 行降至约 139 行；Execution 文件从约 2056 行降至约 1927 行。
- `v3/run.bat` 已补齐 runtimeconfig/deps 输出检查、curl/PowerShell 有界就绪探测，并使 `--no-open` 也等待服务就绪。
- 验证提交：`9c8c1ed572e14355ebd4b50aa33bf2323b2c4286`（Runtime 投影抽取）；`16849ed8a66b771b2e0ca29d6cb4d8b917c30408`（run.bat 与文档）；`4ff9fb863a400ab309be7265a79843c2b913e387`（液体分配抽取）；`acd41fbce7798e0c87d75b4a59022ca337ee6715`（交付评估测试语义）。
- V3 Core CI Run `48504438085`：Restore、JS Validation、Release Build、Web Smoke、Tests、Standalone Host Sample 全部成功；**551/551 测试通过，0 失败，0 跳过**。
- run.bat 更新后的 V3 Core CI Run `48504802164` 全部通过；Gate Committer 抽取后的 Run `48505057180` 全部通过；Queue/Workbench 阶段抽取后的 Run `48506038323` 全部通过；DeliveryPolicy、WorkbenchEventProjector 和状态机分阶段后的 Run `48506967708` 全部通过；Windows run.bat 与浏览器重试后的 Run `48508827933`：Linux Release Build、Web Smoke、Tests、Standalone Host Sample 全部成功，**548/548 测试通过，0 失败，0 跳过**；Windows Runner 也成功构建并启动 V3 Web、验证 /api/meta。Browser E2E 曾因 Chrome 导航时 Execution Context 被销毁而失败，加入 Runtime/页面导航重试后通过。Windows 日志中的非致命 stdin 提示仍未确定根因。

## 7. 收尾说明（原下一批顺序已全部完成）

原计划的 Execution Process 模块、Gate/Delivery 边界、Workbench Queue 交互、World Transition 收敛与 Planner 阶段分离均已落地（见上表与文末记录）。拆分边界的最终准则是：Execution 的 Lock/Deliver/Step 状态机因与提交故障时序强耦合、且被提交故障测试逐条约束，保留在过程管理器内，不制造会破坏 `DeliveredJars`/`QueueCancellationChanges` 等故障后状态的转发壳；可独立的是纯评估、纯投影与独立状态账本，均已提取。

全程保持订单独立 Preview、物理资源真实转移、部分转移保留、最终交付边界验收、提交故障保留已发生世界变化等既有语义，未为减少行数改变行为。


## 2026-12-10：领域模块化方向纠偏

- 用户进一步明确：上帝类任务的目标是按照项目真实运转逻辑和思维流程，把系统划分为相互作用的独立功能模块，涉及设计模式与语义；不是持续把 Execution 的方法提取为 Helper。
- 新增 60 号《V3 领域模块划分与语义交互蓝图》，基于 09 求解器与执行器、ADR-0006/0007/0008、World/Zone/Workbench/Queue/Execution/Scheduler/Monitor/Runtime/Web 当前源码，定义真实运行链、状态所有者、Command/Result/Fact、DDD 聚合、Execution Process Manager、CQRS 读侧与模块交互边界。
- 核心纠偏：World/Zone 是物理资源事实权威；WorkbenchOperationQueue 是 FIFO 与待消费结果权威；Execution 是跨多个 World Commit 的单订单 Process Manager；Scheduler 是多过程协调者；Monitor/Projection 是只读读侧。三者不得复制对方可变状态。
- 后续实施以领域能力为拆分单位。Gate、Workbench、Delivery、Terminal Cleanup、Planner 阶段都要先定义输入/输出/状态所有权，再迁移代码；不引入微服务、全局事件总线或无语义 Manager。


## 2026-12-10：Execution 领域模块第一批落地

- 新增 ExecutionResourceBindings：承接单次执行的真实 Jar 候选绑定、ModelJar/Lineage 映射、已操作标记、液体预留计划、锁/预留变化记录。Execution 不再直接暴露可变映射集合；物理库存、锁戳、Reservation 仍由 World/Zone 持有。
- 新增 ExecutionGateActionProcessor：负责路线边界身份解析、Jar 载荷映射、液体预检、调用 ExecutionGateTransferCommitter、提交后 Jar/液体/Reservation 守恒检查。Execution 只处理结果、事件和游标。
- 新增 ExecutionWorkbenchActionProcessor：负责队列入队、结果消费、Execution/Jar/Operation 身份核验、实际结果后置条件和资源映射更新。Pending Operation 仍由 Execution 唯一持有；FIFO 与待消费结果仍由 WorkbenchOperationQueue 持有。
- Delivery Assessment 已从 Execution 中提取为纯领域评估结果，按数量与完整 JarType（TypeId + Liquid）向量判断；Execution 仍负责终态和 World 交付 Commit。
- 关键提交：蓝图 00ede08；Delivery Assessment 2283042 / c6a3f53 / 测试 aea9e66；ResourceBindings 6a7ccb5 / 4e9a0af / 9fa4d1a / c788e9d / 71fa6b1 / 2637803 / b721ce7；Gate Action 46f97ec / 7e73ec6 / ece4f25；Workbench Action 4ec95dd / 391381a。
- V3 Core CI Run 48513267143：Release Build、Web Smoke、Standalone Host Sample 成功，551/551 测试通过，0 失败，0 跳过。该 Run 的 Windows run.bat job 尚在队列中；此前 48512666986 对 Gate 模块版本的 Windows run.bat readiness 验证通过。run.bat 源码本批未改变。
- 下一步不继续把方法搬家，而是继续处理终态清理的职责边界、World Transition 阶段协作，以及 Planner 的规则空间/库存匹配/液体调度边界。


## 2026-12-10：同步远程最新并修复重构遗留回归

### 交接基线与同步事实
- 交接说明声明远程 HEAD 为 `1af6d886`，已过时。`git fetch` 后远程治理分支前进到 `f18e6c01`，`pull --ff-only` 期间继续前进到 `01f1ece3 refactor(v3): introduce execution terminal cleanup module`；以实际最新 `01f1ece3` 为准。
- 本地原有 FPS 未提交修改（`GameSession.cs` 预览缓存等，属本专项明确排除范围）与远程 FPS 重构冲突。已备份补丁并于 `stash@{0}` 保留，未强行合并、未覆盖。V3 工作区 fast-forward 到 `01f1ece3` 后干净。

### 两处真实回归（以源码与实跑为准，不沿用交接文档的过时结论）
1. **P0 编译断裂的真实原因与交接文档不同**：交接称 `ExecutionTerminalCleanup does not exist`；实测在 `01f1ece3` 该模块已创建、两处调用已解析，此错误不存在。真实断裂是最新 Planner 重构把 `TrySchedule` 从 `ModelFeasibilityPath`（不可变值对象）迁入 `ModelWorkbenchLiquidScheduler`（液体调度模块）后，`ModelFeasibilityValidationTests` 仍调用旧位置，报 CS0117。修复为让两处测试调用跟随职责迁移，`ReferenceCanSchedule` 对照与 ordered 断言保持不变，符合 60 号蓝图把液体调度列为独立计算模块。
2. **终态清理丢失提交事实**：提交 `3ed1ea56` 把 Abort/Deliver 清理抽取到 `ExecutionTerminalCleanup` 时，删除了 `scope.AddFact(new QueueCancelledFact(...))`，新模块只返回事件投影用的 `QueueCancellationChange`，不再登记提交事实。后果：`ExecutionAbort` 提交缺少 `QueueCancelled` 事实→故障参与者不触发→Abort 误判成功。修复为在 `ExecutionTerminalCleanup.Apply` 中对真实取消补登 `QueueCancelledFact`（事实与投影同源、都出自同一次真实取消），职责留在终态清理模块，不退回 Execution 上帝类。

### 验证（本机实际运行）
- `dotnet restore` + `dotnet build -c Release --no-restore`：0 警告、0 错误。
- 测试运行器为 Microsoft.Testing.Platform（`global.json` 指定，xunit.v3 + `OutputType=Exe`）；本地 `dotnet test` 报"零测试/退出码 5"是 MTP 集成差异，直接运行测试程序集得到真实结果。
- 修复前：551 个测试，3 失败（`AbortRecordsPerQueueCancellation`、`AbortCommitFaultRetainsAppliedCleanupButMarksExecutionFaulted`、`AbortCommitFaultIsReportedAsWorldFaultedInsteadOfSuccess`）。
- 修复后：551/551 通过，0 失败，0 跳过。
- 本批未改公开 Contracts/DTO/API 版本，未改变物理转移、部分转移保留、交付向量验收与 CommitFaulted 语义。


## 2026-12-10：run.bat 本机 Windows 实测与修复

### 交接声明与本机体感的差异
- 交接/旧文档称 Windows run.bat 已在 CI 验证通过。CI（windows-latest）默认代码页为 UTF-8(65001)，而本机活动代码页为 GBK(936)。脚本是 UTF-8 无 BOM 且第 2 行 `chcp 65001`：CMD 以系统 ANSI 代码页读取并定位 .bat 字节流，`chcp` 无法改变已按字节定位的解析，导致中文 echo/rem 行被错位执行（"'ld' is not recognized"、乱码、`--help` 误触发 pause）。加 UTF-8 BOM 的隔离实验同样失败（BOM 被并入首行）。这是 CI 环境掩盖、本机真实存在的缺陷。

### 实测发现的三个真实问题与修复
1. 中文内容对代码页敏感：把全部提示与注释改为纯 ASCII，脚本在任何代码页下字节一致，消除错位。
2. 启动依赖 `dotnet run --no-build`：本机 SDK 10.0.302 上该命令静默失败（退出码 5、无输出，绝对路径同样如此），而直接 `dotnet <Web.dll>` 正常。改为 `start ... dotnet "%WEB_DLL%"`，直接运行已构建产物，使 `--no-build` 语义更准确，且规避 `dotnet run` 的不确定性。
3. `for /l` 就绪循环用 `goto` 跳出后，`:web_ready` 的 echo 含 `(--no-open).` 括号，CMD 解析报 `. was unexpected at this time.`（退出码 1）。去掉这些 echo 中的括号消除歧义。

启动状态机语义保持不变：参数解析、构建决策、5080 端口预检、curl/PowerShell 有界就绪探测、HTTP 失败与连接失败区分、`--no-open` 仍需就绪、`--no-pause` 错误退出、浏览器打开、子进程生命周期均未改变。

### 验证（本机 Windows，实际运行）
- `--help`：干净输出，退出码 0；未知参数：退出码 2。
- `--no-open --no-pause --no-build`：从端口空闲启动到就绪全程无错误，退出码 0，输出 `Web is ready --no-open`；5080 正常监听，`/api/meta` 返回完整 capabilities，含 CI 校验项 `simulation.runner.status`（apiVersion `1.0.0-preview.20`）。
- 验证后已清理测试启动的 Web 进程与临时文件，端口恢复空闲。
- 本机 SDK 的 `dotnet test`/`dotnet run` 退出码 5 属环境差异，已在真实测试程序集与真实 HTTP 探测上分别取证，不把这些命令的表面退出码当作业务结论。


## 2026-12-10：核心类按功能语义再细分（本轮）

用户要求不对千行大类做核对式放行，而要按实际功能语义细分职责，并把已完成的设计文档改写为现状描述。本轮据此做了等价重构（行为不变，测试逐批验证）。

提取的模块（各有明确输入/输出与状态所有权，非方法搬家）：
- `ExecutionEventContracts`：执行状态/事件/检查/变化记录的公开 DTO，被 9 个模块共享，从 Execution 文件独立为契约文件。
- `ExecutionStageEvaluator`：阶段资源要求与只读快照的对照评估（输入 stage + Zone 解析 + 执行 id + 资源绑定，输出 StageCheckResult），纯只读。
- `ExecutionGateEventProjector`：放闸结果投影成 GateOpened 事件，与已有 WorkbenchEventProjector 对称。
- `ExecutionTerminalEventProjector`：故障/跳过终态事件投影；Execution 只保留状态赋值。
- `WorldSealValidator`：封存前不变量校验（容量、液体存量/预留、Jar 归属与占用、队列残留），纯只读。
- `WorldCommitLedger`：拥有提交编号序列、最近信封、有界（256）信封历史与故障记录；World 保留转移时序与唯一写入权威。

刻意不提取的部分：Execution 的 Lock/Deliver/Step 状态机。`DeliveryCommitFaultMarksExecutionFaultedWithoutEmittingDelivered`、`DeliveryCommitFaultRetainsReservationReleaseAlreadyApplied` 等测试要求 Apply 阶段故障时，scope 内已发生的 `_delivered`/释放变更仍然保留；把事务整体搬到协作者会破坏该故障后状态语义，属于为减行数伤行为，故保留。期间曾尝试 `ExecutionDeliveryCommitter`，因上述语义风险撤销，未留在代码中。

实测数据：Execution 1317 → 1128 行，World 1283 → 1209 行；新增 3 个提取模块契约测试（`ExtractedModuleContractTests`，封存校验的干净/超容量/未释放预留/队列残留四类）。Release 构建 0 警告 0 错误；测试 554/554（551 既有 + 3 新增）全绿。提交：`ca0579ae`（首批 5 模块 + World/Execution 委托）、`03a16838`（终态事件投影）。

文档：60 号已改写为 As-Built 现状描述并精简过程性章节；本文件任务表与收尾说明同步为完成状态。全程未改公开 Contracts/DTO/API 版本，未改交付验收、部分转移与 CommitFaulted 语义。
