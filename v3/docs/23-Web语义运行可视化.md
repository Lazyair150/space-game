# V3 Web 语义运行可视化（M23 / M23.1）

> 测试数说明（2026-12-05）：本文的 170 是 M23.1 时点数字；当前全量以 README/docs/00 为准。

状态：已实现（M23 2026-12-04；M23.1 修订 2026-12-04）
范围：`v3/src/JarSystem.V3.Web`、`tests/JarSystem.V3.Tests/WebProjectionTests.cs`、本文档。
不改 Core 领域语义，不重设计 Scheduler，不重实现事件系统，不让 Web 成为新的状态权威。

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
- 执行明细：`E#id`、StepCount/EventCount、锁定 jar 数、观察错误；“回放本刻度”按钮。
- 多执行：多个 `ExecutionId` 时显示“E#id · 订单 #n”选择器，可切换查看各自事件历史；切换时清空 kind 筛选。
- 事件检查器：展开事件看 Jars/JarMoves/JarChanges/LiquidMove/JarTransfer。

## 4. 回放的语义边界

`Tick()` 保存：

- `BeforeWorld`：本 tick 开始时的世界快照；
- 本 tick 新事件（含真实载荷）；
- `AfterWorld`：tick 结束快照。

帧序列为：

```text
TickStart(beforeWorld)
  Event #1(afterWorld + event)
  Event #2(afterWorld + event)
  ...
TickEnd(afterWorld)
```

**事件帧的 `world` 当前是 tick 结束快照，不是逐事件中间世界。** 原因是 Web 层没有在 Execution 的 `Emit` 回调中捕获每个事件后的 WorldSnapshot；这需要 Core 暴露可选观察钩子，超出本阶段“只改 Web”的范围。

因此当前回放表达的是“事件序列 + 每个事件的真实载荷 + 该刻度结束后的世界”，不是逐事件资源动画。事件高亮（源区/目标区 pulse）仍然来自真实 `FromZone/ToZone`。

后续若需要严格逐事件中间世界，最小改动是让 `Execution.Create` 接受一个可选的 `Action<ExecutionEvent>` 观察器，由 Web 在回调中捕获 `WorldSnapshot`；在未做之前，不把 tick 结束快照说成逐事件状态。

## 5. 测试

新增 `tests/JarSystem.V3.Tests/WebProjectionTests.cs`（M23 3 facts + M23.1 2 facts = 5 facts）：

1. `StateExposesWorldAndZoneVersionsWithoutHidingReservations`：World/Zone 版本与可用量。
2. `TickProjectsSchedulerResultAndFramesFromTheRealScheduler`：Scheduler DTO、Frames 首尾、WorldVersion 不回退。
3. `ExecutionProjectionPreservesJarMovesAndTransferSummary`：`JarMoves`、`JarTransfer.Requested/Moved/Remaining`、`LiquidMove` 载荷。
4. `IdleTickStillExposesSchedulerAndFramesWithoutADelta`：无领域 delta 的 Tick 仍投影 Scheduler 与 Frames。
5. `ExecutionProjectionPreservesEventJarSnapshots`：`Locked` 事件的 `Jars` 快照与 `LockedJars` 一致。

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
