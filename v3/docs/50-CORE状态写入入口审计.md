# V3 Core 状态写入入口审计（进行中）

> 状态：进行中，不是全量审计完成声明。
> 基线：`v3/event-model-contract` 合并提交 `471e295d992dd173058ab8deb45d4b2daebd624a`，叠加第二轮 `v3/source-cleanup`。
> 关联任务：`CORE-AUDIT-001`（docs/33）。

## 1. 审计目标与边界

本文件记录 Core 的权威状态写入入口、底层内部写入原语、调用责任和现有测试证据。目标是证明：

1. 宿主/调用者不能绕过 World 直接修改 Zone、Workbench、Queue 或 Jar 占用状态。
2. 一次跨对象逻辑动作通过 World 的统一转移边界执行。
3. Check/Apply 分离，Apply 消费已冻结的计划，不在写入阶段重新做业务选择。
4. 队列、液体预留、Jar 占用和工作台装配的写入都纳入对应的世界转移或明确的执行生命周期。

本轮已核对核心类的方法声明和关键实现片段，并核对现有反射边界测试。尚未生成 Roslyn 符号级调用图；本文件中的调用关系是代码路径审查结果，不代表反射、序列化、表达式树、动态代理等所有间接访问均已穷尽。

## 2. 权威入口：World

World 是领域状态的公开写入门面。以下公开写命令均应继续经过 `RunTransition` 或其专用装配/初始化流程：

| 命令组 | World 入口 | 语义 / 约束 | 主要测试证据 |
|---|---|---|---|
| 初始化 | `BootstrapAddJar`、`BootstrapAddLiquid`、`Seal` | 仅构造阶段写入；Seal 后拒绝 Bootstrap 写入 | `WorldAuthorityTests`、`ConstructionEmptySlotTests` |
| 单区资源 | `TryAddJar`、`TryRemoveJar`、`TryAddLiquid`、`TryRemoveLiquid`（含按液种重载） | 单区变更由 World 统一检查、记录版本和结果 | `WorldMutationBoundaryTests`、`ZoneTransferTests`、`ZonePrimitiveTransitionTests` |
| 跨区资源 | `TryTransferJar`、`TryTransferLiquid`（Zone 地址与 ResourceRef 地址重载） | 两端检查与写入处于同一转移；拒绝不得留下半边修改 | `ZoneTransferTests`、`ZonePrimitiveTransitionTests`、`WorkbenchResourceTests` |
| Workbench 身份地址 | `TryAddJarToWorkbench`、`TryRemoveJarFromWorkbench`、`TryAddLiquidToWorkbench`、`TryRemoveLiquidFromWorkbench` | 通过 WorkbenchId 解析当前已装配槽位，再走 World 资源写入路径 | `WorkbenchAddressingTests`、`WorkbenchResourceTests` |
| 装配生命周期 | `TryAttachWorkbench`、`TryDetachWorkbench` | 只允许 Main/Secondary 槽位；身份与资源随实例保留；拒绝时零副作用 | `WorkbenchSlotTests`、`WorldSlotCommandTests`、`WorkbenchIdentityTests` |

World 还提供只读查询：`RouteA/RouteB/RouteFor`、`Version`、`ZoneVersion`、`RouteVersion`、`TryGetWorkbench`、`TryGetWorkbenchZone`、`ZoneOf`。这些不是状态写入口。

### 2.1 API 重叠观察（暂不删除）

- Zone 地址形式的资源命令与 `ResourceRef` 地址形式存在重叠。
- `TryAdd/Remove*ToWorkbench(WorkbenchId)` 与 `ResourceRef.FromWorkbench` 形式也存在重叠。
- 这些入口属于 Core 的公开方法面，现有测试覆盖 Workbench 身份寻址。即使部分调用方可改用通用地址形式，也不能在当前 preview API 上直接删除；应先确定 API 版本治理与弃用策略，再决定是否在下一个破坏性版本收敛。

## 3. 内部写入原语：不得成为宿主 API

| 对象 | 内部写入类别 | 责任边界 |
|---|---|---|
| Zone | Add/Remove Jar；Jar/Liquid 转移；Deliver；液体增减；预留创建、消费、释放；Workbench Attach/Detach | 负责单个 Zone/槽位内部状态，不自行形成跨区提交 |
| Workbench | Add/Remove Jar；执行工作台操作；液体增减；预留创建、消费、释放 | 负责实例内资源和操作规则 |
| WorkbenchOperationQueue | Enqueue；TryExecuteHead；TryTakeResult；CancelExecution | 负责队列项/结果生命周期，变化由 World 观察并纳入队列版本 |
| Jar | `ExecutionId` 的内部 setter | 占用身份只由 Execution/World 提交路径变更 |
| World | `Touch`、`CommitExecutionId`、执行依赖注册/注销、`ExecuteWorkbenchQueueHead` | 为执行层提供受控内部入口；不得作为外部宿主调用面 |

`Zone.Check*`、`Workbench.EnabledOps/CanProduce` 等属于只读预检/查询；`Apply*`、`Add*`、`Remove*` 等内部原语不应被提升为公开 API。

## 4. 执行与调度写入路径

- `Execution.Create` 通过 World 的锁定转移建立 Jar 占用与执行身份。
- `Execution.Step/Run` 推进阶段；Gate 转移、工作台操作、队列执行、交付和 Abort 分别通过 World 转移/受控队列入口执行。
- `WorldScheduler` 只负责编排 Execution 的启动、推进、等待与终止清理，不直接成为 Zone/Workbench 的第二个权威写入者。
- `Monitor` / `WorldMonitor` 是订单可行性和状态读模型；其 Fulfill/Abort 更新的是监视器投影，不应被误认为 World 资源写入。

## 5. 已有边界测试

| 测试 | 锁定的契约 |
|---|---|
| `WorldAuthorityTests.CoreStateWriteSurfacesRemainInternal` | Zone/Workbench/Queue 的指定写方法必须保持 internal；Jar.ExecutionId setter 必须为 internal |
| `WorldAuthorityTests.RemovedWriteSurfacesStayRemoved` | 已移除的旧写入口不得回归 |
| `WorldMutationBoundaryTests.DirectMutationMethodsAreNotPublicApi` | Zone/Workbench/Queue 不得重新暴露直接写入 public 方法 |
| `CommitContractTests` | CommitId、事实、账本阶段、Gate 冻结计划与提交故障边界 |
| `CommitParticipantTests` | Validate/Apply 顺序、拒绝与故障语义 |
| `ZonePrimitiveTransitionTests`、`ZoneTransferTests` | 双区原子性、预留、容量和拒绝零副作用 |
| `WorkbenchQueueTests`、`WorkbenchReservationAtomicityTests` | 队列所有权、结果消费和预留原子性 |
| `WorkbenchSlotTests`、`WorldSlotCommandTests` | 装配/卸载、身份、提交事实和版本 |
| `WorldCommitObservationTests`、`WorldCommitStreamTests` | 观察者只能看到提交后状态，且不能重入写入 |

## 6. 尚未闭合的审计项

- [ ] 为 World 所有 public/internal 写方法建立逐方法调用者清单（当前已完成命令组分类，尚未逐方法标注所有调用点）。
- [ ] 为 Zone、Workbench、WorkbenchOperationQueue 的每个 internal 写原语建立调用者与所属 World 转移的逐项映射。
- [ ] 核对所有构造函数、对象初始化器和 setter 是否存在绕过 World 的状态写路径。
- [ ] 核对 Runtime、Web、Tests、HostSample 的全部 Core 引用；确认生产宿主中是否仍有直接 Core 写入。
- [ ] 检查反射、序列化回调、委托、动态访问和友元程序集边界。
- [ ] 将上述矩阵与现有测试逐项关联，标注缺失测试，而不是仅按测试文件名推断覆盖。

## 7. 本轮结论

当前代码结构有明确的 World 权威写入门面和内部状态写入原语，且反射测试已锁定若干关键可见性边界。尚无证据支持删除 World、Zone、Workbench、Execution、Scheduler 或其测试文件。当前可确认的清理集中在冗余内部状态表示和不必要的成员可见性收敛；更广泛的删除必须等第 6 节逐项审计完成。
