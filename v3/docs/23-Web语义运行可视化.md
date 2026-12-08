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

## 8. 连续世界运行（2026-12-08）

Web Host 新增 `WorldSimulationRunner`，由 ASP.NET Hosted Service 托管，不由页面定时器模拟世界：

- `POST /api/simulation/runner/start` 接受 `IntervalMilliseconds`（100–10000 ms），启动后台循环；`stop` 暂停循环；`GET /api/simulation/runner` 返回运行状态、周期计数、最近 SchedulerTick / WorldVersion、最近周期时间与错误；三项 Runner 能力也列入 `/api/meta`。
- 每个自动周期严格执行：`ResourceSupplyEngine.AdvanceSupplyCycle(session)` → `V3WorldSession.AdvanceTick()`。生产器仍先进入有限缓冲，再经 Runtime 命令尝试交付 Resource；Scheduler Tick 不负责生产。
- Runner 不持有 Core 对象、不绕过 `V3SessionDispatcher`；所有 Runtime 访问仍排队到 Session owner thread。暂停只阻止后续周期，不回滚已发生的提交。
- 浏览器顶栏提供启动/暂停和周期间隔设置；页面轮询 Runner 状态，在周期计数变化后刷新真实 World Snapshot、供给账本，并让订单监视器重新请求 Runtime Preview。监视刷新期间若又有世界变化，会排队再检查一次，避免丢失最后一次状态。
- 自动运行启动后，绿色订单只代表最近一次 Runtime Preview 对应的库存版本可行；点击执行仍先重新 Preview，不能把旧绿灯当作库存预留或执行保证。
- 重建 World 前，界面会先暂停 Runner，避免配置切换期间继续自动推进旧 Session。
- 运行循环属于 Web Host 进程：关闭 `run.bat` 启动的 Web 服务后，循环自然结束；刷新浏览器不会重置 Runner，但需要页面重新连接才能看到实时投影。
- 自动化验收由 V3 CI Web HTTP Smoke 覆盖 Runner 启停、周期推进、状态投影和非法间隔拒绝。该 Smoke 不替代真实浏览器 GUI 人工验收。

## 9. 操作台一致性与即时投影（2026-12-08，UI-SYNC-001）

- 新增 `GET /api/state`：在同一次 `V3SessionDispatcher.InvokeSupply` owner-thread 队列事务中捕获 World Snapshot、Producer Snapshot 与 Source Ledger。浏览器的统一 `loadWorld()` 使用该端点一次性替换三份投影，避免分开 HTTP 请求期间自动 Runner 插入周期，造成 World 与来源账本来自不同时间点。
- 资源操作、Workbench 创建/安装/卸载、订单启动、Scheduler 推进与 World 重建完成后，前端统一刷新 World + Supply + Source Ledger；生产器配置变更则刷新 Producer 投影。手动刷新按钮保留为恢复/诊断入口，不再是正常操作生效的必要步骤。
- 订单可行性监视器移至「世界总览」，订单可行性、WorldVersion、SessionRevision 与「重新验证并执行」入口和四区资源流动同屏。通过监视器启动 Execution 后留在世界总览，不强制跳转执行页。
- 监视器绿灯仅在 Preview 的 WorldVersion 和 SessionRevision 与当前快照完全相同时显示；版本不一致时显示等待最新快照并禁用启动。若 Preview 期间世界再次变化，先同步最新状态再重做检测。执行前仍向 Runtime 请求新的 Preview，且 StartOrder 自身继续做权威检查。
- Workbench 创建接口把参数异常映射为 400、运行时状态冲突映射为 409；前端显示服务端具体原因并保留表单。表单不再提供非法的 Empty 存量液性，液体容量最小值修正为 1；客户端预检主形状 1–2 种、主/附加不重复、容量、液性集合与存量范围。自定义 ShapeCatalog 默认值会自动生成互斥的主/附加形状集合。
- CI Web HTTP Smoke 新增统一状态读取与自定义 ShapeCatalog 下 Workbench 创建/非法参数拒绝检查。
- 边界：自动 Runner 的周期本身仍是持续世界变化，浏览器按轮询周期观察最新快照；不会保证显示每一个中间帧。监视列表仍是页面会话态，刷新浏览器后需重新登记。
- 验收状态：实现已写入主线；最新 CI 结果以分支最新 Actions 为准。HTTP Smoke 不等于真实浏览器 GUI 手工验收。


## 10. 订单实例仓库、世界初始化与配置文件（2026-12-08，ORDER-WORLD-CONFIG-001）

- 订单规划由临时的「Preview 当前订单 / 启动已预览订单」改为订单实例仓库。每张订单有独立 ID、名称和需求向量；创建时不调用求解器、不占用资源。
- 订单实例可保持未分配，或装配到 A 区（主工作台路线）/B 区（主+从工作台路线）。订单实例列表保存在浏览器 localStorage；通过 JSON 配置文件可跨浏览器会话导入导出。
- 世界启动按钮现在执行「初始化并启动」：先将所有 A/B 已装配订单一次性提交到 `POST /api/orders/preview-batch`，然后启动 Hosted Runner。未分配订单仍留在仓库，不参加本次求解。
- 批量 Preview 在同一次 Session owner-thread dispatcher 操作中读取同一个 Runtime World 状态，返回每张订单的可行性、WorldVersion 与 SessionRevision，避免逐个 HTTP 请求期间夹入不同状态。
- **批量可行性语义限制**：Preview 是只读的逐订单可行性判断，不预留库存，也不在订单之间扣减/分配同一份库存。因此多张订单同时绿色表示每张订单分别可行，不表示它们全部已获得资源保证。真正 Start 单张订单时仍由 Runtime 重新检查资源；并发订单可能因资源竞争而无法启动。若未来要做“全订单联合求解/资源分配”，需单独设计联合约束求解器，不能把当前批量 Preview 宣称为全局最优排程。
- World Setup 的基础重建不再自动创建默认 Main/Secondary Workbench；它建立空槽位，操作者自行创建任意数量的 Workbench 实例，再决定是否安装到两个槽位。实例身份在配置恢复时通过可选 Identity 保留。
- 配置文件格式：`JarSystem.V3.WorldConfiguration` / schemaVersion 1。保存形状目录、Resource 容量/接收液性、Workbench 实例定义与槽位、Producer 产物/速率/缓冲/暂停状态、订单实例与 A/B 装配关系。读取前做完整前置校验；读取会重建空 World 并重新创建配置实例。**不保存当前库存、Producer 缓冲、Execution、Scheduler 进度、Commit/Event 历史**，不是运行时存档或崩溃恢复。
- Jar 液性视觉：Empty 使用灰色，Yin 使用深蓝灰，Yang 使用蜜黄色；区域 Jar 列表与四区流动图都显示带文字的液性徽标，避免只看形状无法识别是否装液。
- Jar 生产器「创建成功但右下角 Cannot read properties of null」根因：异步 await 后读取 `event.currentTarget`；事件分发结束后该属性为 null。Jar 与散装液生产器均改为 await 前保存 form 引用，成功后重置表单并调用统一状态刷新。
- 批量订单 Preview 增加 HTTP Smoke，验证多个订单在同一批次内返回相同 WorldVersion/SessionRevision。真实浏览器导入/导出、订单仓库交互与 GUI 色彩仍需手工验收。


## 11. 总览页订单工作区与自动可行性刷新（2026-12-08）

- 订单创建表单、未分配仓库、A 区订单、B 区订单已并入「世界总览」，不再要求用户切换到单独的订单规划页面才能创建/装配订单。总览页同时显示四区资源流动、订单监视器与「重新验证并执行」入口。
- 点击「定位订单仓库」只在当前总览页内滚动，不切换视图。
- 浏览器每次读取到新的 WorldVersion 或 SessionRevision 后，若有已装配订单，自动安排一次批量 Preview；若 Preview 期间又发生世界变化，则标记 pending，在当前请求结束后再读取最新快照并重新求解，避免丢失更新或持续使用旧绿灯。
- 统一的 `loadWorld()` 在所有资源/工作台/供给命令成功后的刷新中也会触发订单重新求解；批量 Preview 自己读取校正快照时使用 suppress 参数，避免递归刷新。
- 订单实例仓库在浏览器重新打开后从 localStorage 恢复并立即渲染。World 初始化选项也保存在 localStorage，并绑定 WorldId；Host 重启导致新 WorldId 时会丢弃旧选项，避免把上一个 World 的初始化参数误写进新 World 配置文件。
- Workbench 创建前端校验补齐：主/附加形状都必须来自当前 ShapeCatalog，主形状 1–2 个，形状不重复，接受液性只允许 Yin/Yang，且必须包含存量液性。配置文件导入校验同步执行相同液性约束，减少服务端创建中途失败。
- Execution 历史回放中的 Jar 也显示阴/阳/空液性徽标；避免只在实时资源卡片中有颜色、历史查看又失去辨识。


## 12. 监视并发与快照乱序保护

- 当订单 A/B 装配在一个批量 Preview 正在执行时发生变化，新的刷新请求不再静默丢弃，而是置 `monitorRefreshPending`；旧请求结束后再对最新订单集合求解。
- `loadWorld()` 为每次读取分配递增序号；若较早发出的 HTTP Snapshot 请求晚于较新请求返回，旧响应会被忽略，避免慢响应覆盖新状态。
- WorldVersion / SessionRevision 变化触发订单重新求解；监视刷新内部读取快照时显式关闭二次通知，避免递归。上述逻辑保证前端最终收敛到最新状态，但仍是轮询/HTTP 请求，不是实时推送通道。
