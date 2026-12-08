# V3 公开宿主 API 使用手册

> 契约版本：`1.0.0-preview.12`
> 程序集：`JarSystem.V3.Contracts`、`JarSystem.V3.Runtime`
> 目标：Godot .NET / C# 游戏宿主及其它 .NET 应用

## 1. 引用方式

宿主项目引用 `JarSystem.V3.Runtime`。Runtime 会传递 Contracts 依赖。宿主代码只使用：

- `JarSystem.V3.Contracts`
- `JarSystem.V3.Runtime`

不要在游戏业务层引用 `JarSystem.V3.Core`，不要持有 Core 的 World/Zone/Workbench/Jar/Execution 对象。

当前独立示例位于 `v3/samples/JarSystem.V3.HostSample`。

## 2. 创建世界

`V3WorldSession.Create(V3WorldOptions)` 创建独立 Session，并在构造过程中完成初始装配与 Seal。

`V3WorldOptions` 可指定：
- 初始 MainWorkbench / SecondaryWorkbench；
- 初始 Jar 列表（Resource/Main/Secondary/Order）；
- 初始 Resource 区散装液性和数量。

未提供的 Main/Secondary 保持空槽。初始 Jar 指向空工作台槽位会导致创建失败。初始液体数量大于零时必须指定 Yin 或 Yang。

Workbench 定义包含 Jar/Liquid 容量、主形状、附加形状、接受液性和初始存量液。Core 当前要求 Workbench 的存量液性为 Yin/Yang，即使数量为零也要指定。

## 3. 生命周期

- 一个 Session 对应一个独立 World 和 WorldScheduler。
- 多个 Session 可在同一进程中独立创建。
- 创建线程是 Session 的唯一访问线程。
- Runtime 不启动后台线程；宿主显式推进。
- `Dispose()` 关闭 Session 并释放 Runtime 的映射和事件订阅。
- V1 不支持从 Dispose 后的快照恢复，也不提供存档格式。

## 4. 稳定身份

所有宿主对象通过公开 GUID 句柄识别：

- `V3WorldId`
- `V3WorkbenchId`
- `V3JarId`
- `V3ExecutionHandle`

Workbench ID 对应 Core Workbench 的稳定身份。Jar 的稳定身份由 Core `Jar.Id`（`JarId(Guid)`）权威持有，`V3JarId` 由该身份 1:1 派生（见 `architecture/adr-0005-jar-stable-identity-in-core.md`），Runtime 不再自造 Guid。提交快照 `JarResourceSnapshot` 携带 `JarId`，因此入账、锁定、交付等提交事实能指名到具体某一只 Jar。宿主若要跨会话恢复或重放（同一只 Jar 保持同一身份），须在装配阶段用 `V3InitialJar.Identity` 或在运行时用 `AddJar(..., Guid? identity, out id)` 显式钉入身份；不钉入时身份依然唯一且稳定，但不保证跨进程或重放可复现。

`V3Zone` 是当前固定四位置的语义枚举：Resource、Main、Secondary、Order；不是任意动态区域 ID。

## 5. 资源地址和命令

`V3ResourceAddress.InZone(zone)` 或 `V3ResourceAddress.InWorkbench(workbenchId)` 指定资源地址。必须且只能指定一种地址。

主要命令：

| API | 作用 |
|---|---|
| `CreateWorkbench(definition)` | 创建未装配 Workbench，返回 ID |
| `AttachWorkbench(slot, id)` | 装配到 Main/Secondary |
| `DetachWorkbench(slot)` | 按 Core 卸载规则卸载 |
| `AddJar(address, type, out id)` | 创建并放入 Jar，返回 JarId |
| `AddJar(address, type, identity, out id)` | 以宿主指定的稳定身份创建 Jar（`identity` 传 `null` 等价于上一行）；身份已被占用时按重复身份拒绝 |
| `RemoveJar(address, jarId)` | 从指定区域移除 Jar |
| `TransferJar(source, target, jarId)` | 转移 Jar |
| `AddLiquid(address, type, count)` | 加入散装液 |
| `RemoveLiquid(address, count)` | 移除未预留散装液 |
| `TransferLiquid(source, target, type)` | 转移一份散装液 |
| `PreviewOrder(request)` | 只读检查当前世界能否启动订单，并返回路线、计划动作和资源摘要；不创建执行、不锁定/预留资源 |
| `StartOrder(request, out handle)` | 创建并登记一个执行实例；启动时重新执行预检 |
| `AbortExecution(handle, reason)` | 终止活动执行，释放锁定资源和预留 |
| `AdvanceTick()` | 推进一次 Scheduler Tick |
| `AdvanceTicks(count)` | 显式推进指定次数 |
| `RunUntilIdle(maxTicks)` | 推进到空闲、阻塞或达到上限 |
| `TryGetExecution(handle, out snapshot)` | 查询执行状态 |
| `CaptureSnapshot()` | 捕获不可变世界快照 |

所有普通命令返回 `V3CommandResult`，通过 `Accepted`、`ErrorCode`、`Message` 和可选 `DetailCode` 判断结果。不能只依赖人类可读 Message 做程序分支。

`PreviewOrder` 返回 `V3OrderPreview`，以 `Feasible` / `ErrorCode` 表示结果，并提供 `Route`、`Actions`、`JarRequirements` 与 `LiquidRequirements`。`PlannerCost` 是模型逻辑成本，不是液体消耗；`LiquidTransferred`、`LiquidConsumed` 和 `LiquidRecovered` 分别表示跨区转移、工作台加工消耗和 Drain 回收。预览不改变 WorldVersion / SessionRevision，不触发 StateChanged；世界状态变化后必须重新预览。`StartOrder` 不接受旧预览作为令牌，而是重新执行同一套启动前预检。

执行进度用 `TryGetExecution` / `V3ExecutionSnapshot.ActualCost` 查询：`ActualCost` 是已发生事件代价的合计（执行事实），与 `PlannerCost`（预测）是两套口径。计划是预测、执行是权威，两条轨迹会因世界变数分叉，宿主展示时必须分别标注「预计 / 实际」，不得互相冒充（ADR-0008 V8）。

`AbortExecution` 只接受尚未进入 Delivered / Aborted 终态的执行。未知句柄返回 `NotFound`，终态重复终止返回 `RuleRejected` / `ExecutionTerminal`。成功终止会复用 Core 的 Abort 清理路径，释放执行锁、液体预留、队列项和工作台依赖，并发出 `StateChanged`。

## 6. 状态查询和通知

`CaptureSnapshot()` 返回世界版本、SessionRevision、四区快照、Workbench 列表和 Execution 列表。集合为只读快照，不暴露 Core 内部集合。

`WorldVersion` 是 Core World 的变化计数器，由区域状态变化递增；它不是 CommitId，也不等于一次命令的提交次数；`SessionRevision` 则在每次 API 可见状态变化时递增，包括尚未装配的 Workbench 注册。宿主应使用 SessionRevision 判断 Runtime 快照新旧，不能只依赖 WorldVersion。

`StateChanged` 在成功的 Runtime 命令、Workbench Runtime 注册和 Scheduler 推进后触发。事件参数包含 WorldId、WorldVersion、SessionRevision、SchedulerTick 和原因标记。SessionRevision 与 CaptureSnapshot().SessionRevision 对齐。观察者异常会被隔离，最近错误可通过 `ObserverErrors` 查询。

通知回调中允许读取快照；禁止重入写命令。观察者异常不会撤销已经完成的命令。

### 6.1 观察流（提交记录与执行事件）

外部宿主画"资源怎么流动"不需要直连 Core，从两个只读序列读取即可（ADR-0010）：

- `GetCommits(afterCommitId, maxCount)`：读取 `afterCommitId` 之后成功提交的记录。每条记录带 `CommitId`、`Transition`、`ExecutionId`、`WorldVersion`、`Facts`，以及**提交完成瞬间**的四区快照与工作台快照。`Zones[*].LiquidStocks` 按液性分账，`Reservations` 给出预留明细，`Workbenches[*].Queue` 给出队列项。记录是有界缓冲（最近 256 条），`LastCommitId` 可做增量拉取游标。
- `GetExecutionEvents(handle)`：一次执行的全部过程事件，`Sequence` 单调递增。 事件同时提供计划动作游标 `ActionIndex`（0-based）、`ActionCount` 和 `ActionDescription`，将事件帧关联到计划动作。`Delivered` 事件带 `DeliveredJars`（`JarId` + 形状 + 液性），交付后仍可查询。

这两条流只回答"发生过什么"，不支持回滚、重放或存档；宿主可据此重建视觉对象，但不得反写世界，也不得据此推导可行性。可行性用 `PreviewOrder`，实际代价读 `V3ExecutionSnapshot.ActualCost`，两者不得互相冒充。

执行事件的步骤观察字段：
- `StepStatus`：`Waiting` / `Succeeded` / `Failed`；普通身份/生命周期事件可为空。
- `CanRetry`：仅当工作台结果仍未就绪、执行处于正常等待时为 true；它不表示失败动作可自动重放。
- `StepChecks`：只读检查列表。按 `Phase` 分为前置、就绪、后置和提交检查；以稳定 `Code` + `Passed` 作为程序判断依据，`Expected` / `Actual` / `FailureReason` 用于诊断。不得解析 `Description` 判断成功。
- `OperationWaiting` 表示工作台队列已接收动作但结果尚未就绪，动作游标和成功步数不前进。取回结果后由 `OperationApplied` 记录实际操作及后置检查。
- Core Execution Event schema 为 3；公开 DTO 与版本号由 Contracts `V3ApiVersion.Version` 管理。

注意线程约束：观察查询同样必须在 Session 创建线程执行。Web 类宿主（每请求一个线程）需把调用编组到同一归属线程；`fps-world` 用单线程工作队列实现。

## 7. 推进模型

`AdvanceTick` 调用一次现有 `WorldScheduler.Tick()`。它不是“一个游戏帧”，也不是自动等同于游戏回合。宿主必须自行定义游戏帧/回合与 V3 Scheduler Tick 的映射。

V1 不支持并发写入。跨线程命令返回 `WrongThread`；需要从其它线程调用时，宿主应把命令排队并在 Session 创建线程执行。推进、查询和 Dispose 也必须在创建线程进行。

## 8. 错误处理

主要错误码：
- `InvalidArgument`：参数或请求结构非法；
- `NotFound`：稳定句柄不存在；
- `NotInstalled`：Workbench 未装配；
- `NotFeasible`：当前世界无法启动该订单；
- `RuleRejected`：领域规则拒绝；
- `Capacity`：容量/可用资源不足；
- `ReentrantMutation`：观察回调重入写入；
- `WrongThread`：跨线程访问；
- `Disposed`：Session 已关闭；
- `WorldFaulted`：Core 提交故障，世界不能继续普通写入。

配置构造错误（例如非法 WorkbenchDefinition）会在创建阶段抛出参数异常；领域命令拒绝使用结构化结果返回。

## 9. 最小接入示例

完整可运行示例见 `v3/samples/JarSystem.V3.HostSample/Program.cs`。核心模式：

```csharp
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

using var session = V3WorldSession.Create(new V3WorldOptions(
    MainWorkbench: workbenchDefinition));

var add = session.AddJar(
    V3ResourceAddress.InZone(V3Zone.Resource),
    new V3JarType("圆", V3Liquid.Empty),
    out var jarId);

if (!add.Accepted)
    throw new InvalidOperationException(add.Message);

var snapshot = session.CaptureSnapshot();
```

## 10. V1 非目标

- 存档、快照恢复、跨版本存档迁移；
- 多线程并发写入和后台自动推进；
- 网络 RPC、分布式事务、C ABI、非 .NET 语言绑定；
- 任意动态 Zone 拓扑；
- 自动迁移或自动重规划；
- 游戏角色、技能、装备、场景与 UI 领域对象；
- 完整 Event Sourcing 或历史重放。

这些能力需要独立需求、设计决策和验收，不得因 API 已经存在就推断已支持。
