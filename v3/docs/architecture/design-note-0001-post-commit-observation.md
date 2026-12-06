# Design Note 0001: 提交后只读观察

- 状态：设计草案 + Stage 1 Core 内部原型已实现（不公开 API；ADR 保持“提议中”）
- 日期：2026-12-04
- 范围：World 提交边界、观察生命周期、快照完整性、异常/重入、原型与验证
- 非范围：Event Sourcing、全局 Event Store、持久化、崩溃恢复、多线程、历史重放、Web 实现

## 1. 要解决的问题

V3 已经能回答“发生了什么”：

- `Execution.Events` 记录单个执行实例的领域事件与载荷；
- `World.Version` / `Zone.Version` 表示已提交状态的版本；
- `Zone.Changed` 在提交后触发内部版本递增。

但它不能回答：**某次 Primitive Transition 提交完成时，世界资源状态是什么？**

当前只能在回调里读取仍然存活的 `World`，或等 Tick 结束后截图。两者都没有提交点契约，也无法证明快照对应哪一次转移。

本设计只解决“提交后只读观察”，不解决“事件重放”。

## 2. 术语与边界

| 术语 | 含义 | 不是什么 |
|---|---|---|
| Primitive Transition | World 内一次受约束的世界级修改（`RunTransition`） | 不是业务事件，不是 UI 动画帧 |
| Commit | Transition 成功写入并发布版本 | 不是持久化事务 |
| Commit Observation | 提交成功后对宿主的一次只读通知 | 不是提交的一部分，不参与成功判定 |
| WorldResourceSnapshot | 提交后的资源世界只读快照 | 不是完整世界快照，不含执行状态 |
| ExecutionEvent | 单个执行实例的局部事件记录 | 不是世界日志，不是全局顺序 |

关键边界：**观察是提交后的只读副作用，不是事务阶段。**

## 3. 提交与观察的生命周期

### 3.1 顺序

```text
World.RunTransition
  1. Guard（观察者/命令重入检查）
  2. body：Validate + Apply
  3. 若拒绝：返回失败；不提交、不观察
  4. CommitExecutionId（如本次分配）
  5. scope.Commit()
  6. Publish（递增 WorldVersion / ZoneVersion）
  7. 若有观察者且需要快照：Capture WorldResourceSnapshot
  8. 依次通知 IWorldCommitObserver
  9. 返回原 WorldCommandResult
```

版本必须在快照之前发布，否则快照里的 `WorldVersion`/`ZoneVersion` 会落后于实际提交。

### 3.2 失败矩阵

| 情况 | 状态 | 观察 | Transition 结果 |
|---|---|---|---|
| 前置校验拒绝 | 未修改 | 不产生 | 原拒绝结果 |
| 写入阶段异常 | 未提交（防御性清理） | 不产生 | 异常向上抛出 |
| 提交成功 | 已修改、版本已发布 | 产生一次 | 成功 |
| 观察者抛异常 | 已提交，不回滚 | 该观察者失败，继续其他观察者 | 仍成功 |
| 观察者中重入写命令 | 已提交 | 写命令被拒绝 | 仍成功 |

观察机制不得进入事务语义：不参与提交判定，不提供回滚，不改变 `WorldCommandResult`。

## 4. 契约草案

### 4.1 观察者

```csharp
public interface IWorldCommitObserver
{
    bool WantsSnapshot { get; }
    void OnCommitted(WorldCommitInfo commit, WorldResourceSnapshot? snapshot);
}

public interface IWorldCommitObservation : IDisposable
{
    // 注册/注销；具体形状在原型阶段确定
}
```

约束：

- 观察者只实现同步回调；Core 不提供异步通知、队列或重试。
- `WantsSnapshot == false` 时，`snapshot` 为 `null`，Core 不做快照复制。
- 多个观察者共享同一份快照实例；观察者不得修改它。
- 观察者不得持有 `World`、`Zone`、`Jar`、`Workbench`、`Execution` 的可变引用。
- 观察者注册/注销在通知期间采用写时复制语义：本轮通知使用通知开始时的观察者快照；通知期间的注册/注销从下一轮生效。

### 4.2 提交信息

```csharp
public readonly record struct WorldCommitInfo(
    WorldCommitKind Kind,
    int? ExecutionId,
    int WorldVersion,
    IReadOnlyList<ZoneVersion> ChangedZones);
```

- `Kind` 是稳定的公开枚举，不直接暴露内部 `TransitionKind`。
- `ExecutionId` 只表示关联执行，不表示全局顺序。
- `WorldVersion` 是状态版本，不是事件序号。
- `ChangedZones` 只包含发生变化的区及其提交后版本；不包含未变化的区。
- 不提供 `Sequence`、`GlobalOrder`、`HistoryIndex` 之类的字段。

### 4.3 快照

```csharp
public sealed class WorldResourceSnapshot
{
    public int WorldVersion { get; }
    public IReadOnlyList<ZoneResourceSnapshot> Zones { get; }
}

public sealed class ZoneResourceSnapshot
{
    public int Index { get; }
    public string Name { get; }
    public int Version { get; }
    public int JarCapacity { get; }
    public int LiquidCapacity { get; }
    public IReadOnlySet<LiquidMark> AcceptedLiquids { get; }
    public LiquidMark StoredLiquidType { get; }
    public int StoredLiquidCount { get; }
    public int ReservedLiquidCount { get; }
    public int AvailableLiquidCount { get; }
    public IReadOnlyList<JarResourceSnapshot> Jars { get; }
    public IReadOnlyList<LiquidReservationSnapshot> Reservations { get; }
    public WorkbenchResourceSnapshot? Workbench { get; }
}

public sealed class JarResourceSnapshot
{
    public int SlotIndex { get; }
    public string Shape { get; }
    public string Liquid { get; }
    public int? ExecutionId { get; }
}

public sealed class WorkbenchResourceSnapshot
{
    public IReadOnlyList<SlotSnapshot> Slots { get; }
    public IReadOnlyList<QueueEntrySnapshot> Queue { get; }
    public int PendingResultCount { get; }
}
```

快照完整性规则：

- 包含**全部四个区**，不只 changed zones。
- 包含 Jar 类型、所在区/槽位、占用执行 ID。
- 包含液体存量、按执行 ID 的预留账本、可用量。
- 包含 WorldVersion 与每个 ZoneVersion。
- 包含工作台槽位、队列项摘要、待取结果数量。
- **不包含执行生命周期状态**（Locked/Ready/WaitingBench/Operating/Gate/Delivered/Aborted）。
- 不包含订单计划、事件历史、观察者错误历史。
- 所有字段来自同一个提交后状态；快照构造完成后不再引用 Core 可变集合。

因此名称是 `WorldResourceSnapshot`，不是 `WorldStateSnapshot`。如果未来需要包含执行状态，必须由协调者提供 Execution 集合并定义新的快照契约；不能静默扩展当前类型。

## 5. 通知顺序与异常

### 5.1 顺序

1. Transition 已提交；
2. 版本已发布；
3. 快照已捕获（如有观察者需要）；
4. 按注册顺序通知提交观察者；
5. 返回原结果。

`Zone.Changed` 是内部版本递增路径，不向宿主暴露；提交观察是独立的宿主观察通道。

### 5.2 异常

- 每个观察者单独 try/catch。
- 一个观察者异常不阻止其他观察者。
- 异常不得改变 `WorldCommandResult`，不得回滚状态。
- v1 不在 Core 内保存观察错误历史；宿主应包装观察者并自行记录。若原型证明需要 Core 侧错误快照，再单独设计，不能把错误历史塞进 `Execution.Events`。

### 5.3 重入

- 提交观察期间，`World` 进入 observer depth；写命令返回 `ReentrantMutation`。
- 观察者只能读取快照；不得读取活 `World` 后修改。
- 观察者不得在回调中注册/注销并期望本轮生效。

## 6. 身份与顺序

### 6.1 不提供全局历史顺序

- `WorldVersion` 是状态版本，不是事件序号。
- `ExecutionId` 是执行身份，不是提交顺序。
- `WorldCommitInfo` 没有 `Sequence` 字段。
- 跨执行排序如需引入，必须重新定义“全局提交序号/历史”的语义、存储与保留策略；不能把局部转移编号扩展成全局事件序号。

### 6.2 Jar 身份

当前 `Jar` 只有对象身份与 `ExecutionId`，没有稳定业务 ID。`ExecutionId` 明确不是身份，执行结束会清空。

v1 原型只保证快照内定位（区 + 槽位 + 类型 + 占用），不承诺跨快照的 Jar 身份稳定。若消费者需要“同一只 Jar 从 A 移到 B”的稳定动画身份，需要二选一：

1. 新增独立、不可复用的 `JarId` 领域字段（需要单独语义决策）；
2. 由消费者利用 `JarMoves` 的源/目标槽位做局部关联，并接受同型多件的歧义。

不得用 `RuntimeHelpers.GetHashCode`、对象地址或 `ExecutionId` 冒充稳定身份。

## 7. 性能与生命周期

- 无观察者：零快照分配，零额外回调。
- 有观察者但都不需要快照：只做提交信息构造，不复制世界。
- 有观察者需要快照：每次提交一次 O(区数 + Jar 数 + 队列项) 复制；多个观察者共享同一实例。
- 快照是瞬时值，Core 不保留历史；生命周期由宿主控制。
- 不引入后台线程、异步队列或定时器。

## 8. 原型计划

### Stage 0：设计审查（已完成）

- 本文档 + ADR-0001。
- 确认边界：不是事件重放、不是 Event Store、不是完整执行快照。
- 确认观察顺序：提交 → 版本 → 快照 → 观察。

### Stage 1：Core 内部原型（已完成，不公开 API）

- 在 `World` 内部维护观察者集合，使用 `internal` 注册接口。
- 在 `RunTransition` 的成功路径中接入快照与通知。
- 仅通过测试/内部宿主验证，不发布 NuGet、不暴露公共接口。
- 测量 Gate、Operation、Deliver、外部 `Try*` 命令的快照成本。

实现状态（2026-12-04）：

- `src/JarSystem.V3.Core/Domain/WorldCommitObservation.cs` 新增内部契约：
  `IWorldCommitObserver`、`WorldCommitInfo`、`ZoneCommitInfo`、
  `WorldResourceSnapshot`、`ZoneResourceSnapshot`、`JarResourceSnapshot`、
  `LiquidReservationSnapshot`、`WorkbenchResourceSnapshot`、
  `WorkbenchQueueEntrySnapshot`。
- `World` 新增 `RegisterCommitObserver` / `UnregisterCommitObserver` /
  `CaptureResourceSnapshot` / `CommitObserverErrors`，均为 `internal`；
  观察者集合使用写时复制，正在通知的一批观察者不受中途注册/注销影响。
- `RunTransition` 仅在成功路径中，于 `Publish` 之后调用 `NotifyCommitted`；
  拒绝或写入异常不产生观察。
- 快照在版本发布后捕获；无观察者或无人需要快照时不复制世界。
- 观察者回调期间 `EnterObserver` 生效，写命令返回 `ReentrantMutation`；
  观察者异常被隔离到 `CommitObserverErrors`，后续观察者继续执行。
- 当前原型只覆盖 `RunTransition` 路径；单区 `World.Try*` 仍走 `Execute`，
  因此不会触发提交观察。这是原型边界，不是已完成的全部入口覆盖。
- `WorldTransitionScope` 仍不保存旧值、不回滚；写入阶段异常依赖“可失败条件
  在写入前预检”，不要把它当作事务。当前测试覆盖正常提交与拒绝，不覆盖写入
  阶段异常后的部分状态。
- `CommitObserverErrors` 只是内部诊断列表，没有上限；公开前应由宿主包装观察者
  或增加明确的错误保留策略。
- 新增 `tests/JarSystem.V3.Tests/WorldCommitObservationTests.cs` 10 个事实：
  版本/ChangedZones、拒绝不通知、异常隔离、重入与快照只读、opt-out、
  通知中注册下一轮生效、注销、工作台队列/预留账本快照。全量 185 tests。
- 全部类型与注册入口保持 `internal`；Web/宿主不能直接使用，公开 API
  仍由 Stage 2/3 的真实消费者、成本与契约评审决定。

### Stage 2：消费者验证

- 用一个真实调试消费者或 Web 只读视图验证价值。
- 验证跨执行事件与提交观察的关联方式，不引入全局序号。
- 如果成本或语义不可接受，停止在原型，不公开 API。

### Stage 3：公开决策

只有同时满足：

1. 存在真实消费者；
2. 快照成本可接受；
3. 契约边界通过评审；
4. 不引入全局日志/重放语义；

才考虑公开 `IWorldCommitObserver` / `WorldResourceSnapshot`。

## 9. 验证矩阵

| ID | 场景 | 期望 |
|---|---|---|
| OBS-01 | 成功 Transition | 恰好一次提交观察 |
| OBS-02 | 拒绝 Transition | 零观察、零快照 |
| OBS-03 | 写入异常 | 零观察、状态未提交 |
| OBS-04 | 观察者异常 | 提交成功、其他观察者继续、结果不变 |
| OBS-05 | 观察者重入写命令 | 返回 ReentrantMutation，外层成功 |
| OBS-06 | 无观察者 | 现有版本/通知/性能行为不变 |
| OBS-07 | 多观察者需要快照 | 只捕获一次，共享不可变实例 |
| OBS-08 | 快照完整性 | 四区、Jar、液体、预留、锁、版本齐全 |
| OBS-09 | 快照与版本 | `WorldVersion`/`ZoneVersion` 为提交后值 |
| OBS-10 | 快照不可变 | 修改集合/元素不影响 Core，也不影响其他观察者 |
| OBS-11 | 作用域拒绝 | 被拒绝的转移不产生观察 |
| OBS-12 | 执行状态 | 快照明确不含执行状态，不冒充完整世界快照 |
| OBS-13 | 顺序声明 | API/文档不提供全局序号或历史重放 |
| OBS-14 | Gate/Operation/Deliver | 每个提交一次观察，成本在预算内 |

## 10. 非目标

- 不修改 `Execution.Events` 来承载世界快照。
- 不让 Web 自行重建世界状态。
- 不增加全局 Event Store。
- 不引入 Event Sourcing。
- 不提供历史快照查询、按序号回放、持久化或崩溃恢复。
- 不为了未来可能出现的消费者提前扩大 Core 公共 API。

## 11. 待决问题

1. `Jar` 是否需要稳定 `JarId`；如果需要，它属于领域身份设计，不属于观察设计。
2. 工作台队列是否应完整进入资源快照，还是只保留摘要与待取结果数量。
3. 观察者错误是否需要在 Core 侧保留有界快照，还是完全由宿主包装记录。
4. 注册/注销是否允许在通知期间发生；本文采用“下一轮生效”，原型需验证。
5. `WorldCommitKind` 的公开枚举范围是否覆盖所有内部 `TransitionKind`，还是只公开稳定的子集。

## 12. 结论

提交后只读观察值得独立设计，因为它补的是“提交点状态”这一语义缺口，而不是“历史重放”能力。

Stage 1 内部原型已经验证了提交后观察、快照完整性、异常隔离与重入边界；但它仍是设计储备，不是 V3 必须修复的缺陷。现有提交通知、事件载荷和 Tick 结束快照继续有效。公开 API 仍必须等待真实消费者、原型性能和契约评审三个门槛。

## 相关文档

- [ADR-0001](adr-0001-post-commit-readonly-observation.md)
- [16-世界状态权威与修改事务设计](../16-世界状态权威与修改事务设计.md)
- [17-领域事件与执行生命周期设计](../17-领域事件与执行生命周期设计.md)
- [19-事件观察与故障边界设计](../19-事件观察与故障边界设计.md)
- [22-Primitive Transition 统一契约设计与源码差异审计](../22-Primitive-Transition统一契约设计与源码差异审计.md)
- [23-Web 语义运行可视化](../23-Web语义运行可视化.md)


## 当前分支实现补充（M23.2，2026-12-06）

本文 Stage 1 的“未公开 API”状态属于 2026-12-04 历史记录。当前分支已进入消费者验证并发布 `World.ObserveCommits` 只读入口；World 资源命令也统一产生提交记录。观察帧只用于核对提交后状态，不提供世界历史恢复或时间倒带。