# V3 Web 语义运行可视化（M23 / M23.1 / M23.2）

> 测试数说明：历史测试数量仅代表各阶段时点；当前以 CI 实际结果为准。

状态：已实现第一版（M23.2 2026-12-06）
范围：`v3/src/JarSystem.V3.Core/Domain/World.cs`、`WorldCommitRecord.cs`、`WorldCommitObservation.cs`、`v3/src/JarSystem.V3.Core/Solving/WorldScheduler.cs`、`v3/src/JarSystem.V3.Web`、相关测试与本文档。
Web 仍是只读投影；Core 公开提交观察契约，不把 Web 变成新的状态权威。

## 1. 目标

Web 检视台不只是“能运行订单的沙盒”，而是能观察 V3 如何运行：

- 权威世界：四区、Jar、液体、容量、预留、世界版本。
- 执行过程：`ExecutionId`、生命周期、阶段、锁定资源、步数/事件数。
- 领域事件：闸门、操作、交付的真实载荷（移动、改写、液体、请求/剩余）。
- 调度协调：本轮 `Events/Waiting/Pumped/Blocked`、每个执行的 Before→After、阻塞原因。
- 时间边界：业务刻度、事件序号、世界版本分开显示，不互相冒充。

## 2. 服务端 DTO

所有字段都从 Core 对象投影，不另建领域模型。

### World / Zone

```text
WorldDto(Version, Zones)
ZoneDto(..., LiquidCount, Version, ReservedLiquidCount, AvailableLiquidCount)
```

- `WorldDto.Version` 来自 `World.Version`。
- `ZoneDto.Version` 来自 `World.ZoneVersion(zone)`。
- `ReservedLiquidCount/AvailableLiquidCount` 直接来自 `Zone`。
- 页面显示 `v{zone.version}` 与“预留 X”徽章。

### Execution / Event

`ExecutionDto` 追加：

```text
int? ExecutionId
int StepCount
int EventCount
IReadOnlyList<JarDto> LockedJars
IReadOnlyList<string> ObserverErrors
```

`ExecutionEventDto` 追加：

```text
JarCount: int
Jars: IReadOnlyList<JarDto>?                  // Locked / Delivered 等事件的 jar 快照
JarMoves: IReadOnlyList<JarMoveDto(Shape, Liquid, SourceIndex, TargetIndex)>
JarChanges: IReadOnlyList<JarChangeDto(Zone, SlotIndex, BeforeShape, BeforeLiquid, AfterShape, AfterLiquid)>
LiquidMove: LiquidMoveDto(Type, Moved, Remaining)
JarTransfer: JarTransferDto(Requested, Moved, Remaining)
```

`Jars` 与 `JarMoves` 不互相替代：前者是事件发生时的 jar 快照（例如锁定集合、交付集合），后者是闸门移动的源/目标槽位。事件行是可展开的 `<details>`；展开后显示上述载荷和 `ExecutionId/StageIndex/Cost/Sequence/SchemaVersion`。

### Scheduler

```text
SchedulerTickDto(Events, Waiting, Pumped, Blocked, BlockReasons, Steps)
SchedulerStepDto(ExecutionId, Before, After, Advanced, EventCount, Description)
```

直接来自 `WorldScheduler.Tick()` 的 `SchedulerTick` 和 `Trace` 的本轮切片。页面显示：

- 事件/等待/泵送尝试/Blocked；`Pumped` 是尝试泵送队首的次数，不显示为成功执行次数；
- 每个执行的 Before→After、是否推进、累计事件数、说明；
- BlockReasons 原文，不由前端推测。

每次 Tick 的 `Scheduler` 和 `Frames` 独立于领域 delta 返回；即使 `delta == null`（世界资源没有变化），前端也必须刷新观察面板。

### 时间与版本

| 概念 | 来源 | 页面位置 |
| --- | --- | --- |
| 业务刻度 | `GameSession.Tick` | 顶栏“刻度” |
| 世界版本 | `World.Version` | 顶栏“世界版本”、Zone `vN` |
| 执行编号 | `Execution.ExecutionId` | `E#id` |
| 事件序号 | `Execution.Sequence` | 事件行 `#n` |
| 调度步序号 | `Execution.StepCount` | 执行明细 |

不用事件序号代替世界版本。

## 3. 页面结构

- 世界流程：资源区 → 主工作台区 → 从工作台区 / A 直达 → 订单区；区头显示版本和液体预留。
- 订单区：订单状态、执行状态、事件列表；事件可按 kind 筛选。
- 调度器：本轮统计和每执行轨迹。
- 执行明细：`E#id`、StepCount/EventCount、锁定 jar 数、观察错误；“查看提交过程”按钮。
- 多执行：多个 `ExecutionId` 时显示“E#id · 订单 #n”选择器，可切换查看各自事件历史；切换时清空 kind 筛选。
- 事件检查器：展开事件看 Jars/JarMoves/JarChanges/LiquidMove/JarTransfer。

## 4. 提交观察与世界时间边界（M23.2）

Core 提供公开只读入口：

```csharp
IDisposable World.ObserveCommits(Action<WorldCommitRecord> observer)
```

每次成功的 `World.RunTransition` 提交完成后，同步发布一条不可变 `WorldCommitRecord`：

- `WorldId`：World 实例身份；
- `CommitId`：同一 World 内成功提交的单调编号；
- `LogicalActionId`、`Transition`、`ExecutionId`；
- `ChangedZones`、`Facts`；
- `Snapshot`：提交后的资源世界快照；
- `SnapshotCaptureFailed`：快照捕获失败标记。

资源加入、移除、转移以及按 Workbench 身份执行的资源命令也统一经过 `RunTransition`，因此不再出现“工作台执行有提交记录，但玩家补给和资源生成没有提交记录”的观察断层。Scheduler 执行队列项时传递该队首的 ExecutionId，使队列提交能与执行实例关联。

每个 Tick 的帧序列为：

```text
TickStart(beforeWorld)
  Commit #n (snapshot immediately after this commit)
  Commit #n+1 (snapshot immediately after the next commit)
  ...
TickEnd(afterWorld)
```

**每个 Commit 帧的 World 都来自该次提交完成后的快照，不再复用 Tick 结束快照。** ExecutionEvent 载荷仍然独立保留；可关联的 Locked、GateOpened、OperationApplied、Delivered 等事件会附着到对应提交帧。

### 回访不等于世界倒流

- 世界状态只有一份权威当前值；Core 不提供历史状态恢复、回滚或倒带。
- V3 Web 的上一步、下一步、自动播放，只移动观察界面的帧游标，不调用 Scheduler、不提交命令、不改写 World。
- 用户点击“推进刻度”时，世界仍按正常顺序向前推进；即使正在查看旧帧，也不会从旧快照继续运行。
- 历史帧中的 Jar 不可点击移除；“返回当前世界”只是结束历史观察并显示当前状态，不是恢复一个旧状态。
- CommitId、WorldVersion、业务 Tick 是不同概念；不能互相代替。更换 World 实例后以新的 WorldId 区分提交序列。

Core 的观察回调同步执行、异常隔离；观察回调期间禁止重入写命令。观察 API 不持久化历史，也不是 Event Sourcing。Web 在 GameSession 生命周期内保留当前 Tick 的帧，供验证过程准确性。

## 5. 测试

新增 `tests/JarSystem.V3.Tests/WebProjectionTests.cs`（M23 3 facts + M23.1 2 facts = 5 facts）：

1. `StateExposesWorldAndZoneVersionsWithoutHidingReservations`：World/Zone 版本与可用量。
2. `TickProjectsSchedulerResultAndFramesFromTheRealScheduler`：Scheduler DTO、Frames 首尾、WorldVersion 不回退。
3. `ExecutionProjectionPreservesJarMovesAndTransferSummary`：`JarMoves`、`JarTransfer.Requested/Moved/Remaining`、`LiquidMove` 载荷。
4. `IdleTickStillExposesSchedulerAndFramesWithoutADelta`：无领域 delta 的 Tick 仍投影 Scheduler 与 Frames。
5. `ExecutionProjectionPreservesEventJarSnapshots`：`Locked` 事件的 `Jars` 快照与 `LockedJars` 一致。
6. `CommitFramesUseTheExactSnapshotCapturedAfterEachWorldCommit`：同一 Tick 内两次 JarAdd 的提交帧分别保留不同数量的 Jar 的真实中间快照。

测试用 `new PresetStore(临时目录)` 构造独立 `GameSession`，不共享服务端单例。

## 6. 验证

- Release build：0 warning / 0 error。
- 全量测试：170 / 0 failed / 0 skipped。
- `node --check src/JarSystem.V3.Web/wwwroot/app.js`：通过。
- Web 冒烟：`/`、`/api/catalog`、`/api/state` 200；catalog 数量 10/11/6/16/5。
- 浏览器（Edge headless）：顶栏显示“世界版本 11”；调度器显示“泵送尝试 0 / 累计事件 3”；两个活跃执行时可切换 `E#1 · 订单 #0 / E#2 · 订单 #1`；`Locked` 事件 API 返回 2 个 `jars`。
- 无 delta Tick 的刷新路径由 `IdleTickStillExposesSchedulerAndFramesWithoutADelta` 覆盖；前端 `applyResponse` 不再因 `delta == null` 提前返回。

## 7. 非目标

- 不改 Core 的 `World`/`Execution` 语义。
- 不新增前端状态权威；所有数据只读投影。
- 不做多线程、持久化、Event Sourcing、全局事件日志。
- 不把 `Execution.Events` 说成世界重放日志。
- 不提供 World 历史状态恢复、倒带或 Event Sourcing。
