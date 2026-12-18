# ADR-0001: 提交后只读世界观察作为独立设计

## 状态

已实施。Core 内部观察（`World.ObserveCommits`）已落地；对外的公开观察面由 [ADR-0010](adr-0010-observation-stream-contract.md) 定义并已发布（`GetCommits` / `GetExecutionEvents` / `LastCommitId`）。

> **两轴注记（2026-12-15，按 [ADR-0017](adr-0017-decision-and-implementation-status.md)）**：决策状态：**已批准**（沿用原标签「已实施」）；实现状态：**已完成**。本注记只作口径索引，不改原状态与历史结论。

## 日期

2026-12-04

## 背景

### 问题陈述

V3 当前已经能观察“发生了什么”：

- `Execution.Events` 记录单个执行实例的领域动作与载荷；
- `World.Version` / `Zone.Version` 表示已提交状态的版本；
- `Zone.Changed` 在转移提交后通知，但不携带状态、版本或转移身份；
- Web 的 M23 回放以 Tick 为边界，事件帧的世界快照是 Tick 结束状态，不是事件提交后的状态。

因此存在一个能力缺口：**宿主无法在“某次 Primitive Transition 提交之后”获得一个契约化的、只读的世界状态视图**。现在只能在回调里读取仍然存活的 `World`，或者等 Tick 结束后自行截图；这两种方式都没有明确说明观察点的提交语义，也无法区分“转移已提交”和“通知已发出”。

本 ADR 要判断：这个能力是否值得成为 V3 Core 的独立设计工作。

### 约束

- World State 是唯一权威；观察不能成为第二套状态模型。
- 不是 Event Sourcing；不提供全局事件日志、重放、持久化或跨执行全序。
- 单线程、同步、确定性；不承诺并发快照隔离或崩溃恢复。
- Core 零外部依赖；不得引入 UI、网络、线程或时钟。
- 观察者不能修改领域状态，也不能在回调中重入写命令。
- 没有观察者时，不应对正常转移产生额外分配或版本变化。
- 现有 `Execution.Events` 的局部序号语义不能被改写为全局顺序。

### 需求

- 能在一次转移成功提交后，读取该提交之后的世界状态。
- 观察结果必须是不可变值或深度防御性副本，不能暴露 `World` / `Zone` / `Jar` 的可变引用。
- 能区分转移类型、关联执行（如有）和受影响的区。
- 观察是可选的；未注册观察者时行为与现在完全一致。
- 观察者异常被隔离，不影响已完成的提交。
- 观察点必须明确：是提交后、通知前，还是通知后。

## 决策

**有条件地值得成为独立设计工作；Stage 1 Core 内部原型已实现，仍不批准发布公开 API。**

具体判断：

1. “提交后只读观察”是一个独立能力，但不能扩展为通用事件回放系统。它应围绕 `World.RunTransition` 的提交边界设计，而不是围绕 `Execution.Events` 设计。
2. 先形成一份小范围设计（本 ADR 之后的 design note），明确观察点、快照范围、生命周期、性能预算和测试矩阵。
3. 只有出现一个真实消费者（例如逐事件世界回放的调试工具或 Web 视图），并且原型证明快照成本可接受，才把接口提升为公开 Core API。
4. 如果实现，采用 opt-in 的提交观察者；不改变现有 `Zone.Changed` 的语义，也不新增全局事件流。

### 架构图

```text
World.RunTransition
  ├─ Guard / body (validate + apply)
  ├─ scope.Commit()
  ├─ Publish(changed zones)          // 版本递增；现有 Zone.Changed 内部路径
  ├─ [optional] capture immutable WorldResourceSnapshot
  ├─ [optional] notify IWorldCommitObserver(commit, snapshot)
  └─ return WorldCommandResult
```

关键顺序：**状态已提交 → 版本已发布 → 可选快照 → 可选提交观察**。快照中的 `WorldVersion` / `ZoneVersion` 必须已经是本次提交后的值；观察者不能改变提交结果。

### 关键接口（草案，非最终）

```csharp
public readonly record struct WorldCommitInfo(
    WorldCommitKind Kind,
    int? ExecutionId,
    int WorldVersion,
    IReadOnlyList<ZoneVersion> ChangedZones);

public interface IWorldCommitObserver
{
    bool WantsSnapshot { get; }
    void OnCommitted(WorldCommitInfo commit, WorldResourceSnapshot? snapshot);
}
```

说明：

- `WorldCommitKind` 是未来公开形态的稳定枚举，不直接暴露内部 `TransitionKind`；Stage 1 原型仍使用内部 `TransitionKind`。
- `WorldResourceSnapshot` 是深度不可变值；包含四区、Jar/液体/预留/占用、工作台槽位、WorldVersion 与区版本。它**不包含执行生命周期状态**，因此不叫 `WorldStateSnapshot`，也不宣称是完整世界快照。
- 不提供“按事件序号取快照”的 API；观察是同步的提交后通知。
- 不承诺 `WorldCommitInfo` 与 `Execution.Events.Sequence` 共享编号；如需关联，由执行事件携带可选的提交标识，或由宿主按回调顺序自行编号。

### Stage 1 实现状态（2026-12-04）

已完成内部原型，全部入口保持 `internal`：

- `World.RegisterCommitObserver` / `UnregisterCommitObserver` /
  `CaptureResourceSnapshot` / `CommitObserverErrors`；
- `IWorldCommitObserver`、`WorldCommitInfo`、`ZoneCommitInfo`、
  `WorldResourceSnapshot`、`ZoneResourceSnapshot`、`JarResourceSnapshot`、
  `LiquidReservationSnapshot`、`WorkbenchResourceSnapshot`、
  `WorkbenchQueueEntrySnapshot`；
- `RunTransition` 成功路径在 `Publish` 之后通知；拒绝/写入异常零观察；
- 观察者异常隔离，重入写命令返回 `ReentrantMutation`；
- 观察路径由 `WorldCommitObservationTests` 覆盖。

原型边界：只覆盖 `RunTransition`；单区 `World.Try*` 仍走 `Execute`，不触发提交观察；不发布公开 API；Jar 仍无稳定身份。

## 评审补充边界（2026-12-04）

### 边界 1：提交成功与观察通知是两个阶段

观察通知不能反过来影响已经完成的状态提交：

- Transition 被拒绝或抛异常：不产生提交观察。
- Transition 提交成功：观察者可以收到提交信息和不可变快照。
- 观察者抛异常：不回滚已经提交的状态，也不改变 Transition 的成功结果。
- 观察机制不得进入事务语义：它不是提交的一部分，不参与提交判定，不提供回滚。

实现上，提交观察必须在 `scope.Commit()` 与版本发布之后发生，确保快照里的 `WorldVersion`/`ZoneVersion` 是本次提交后的值。现有 `Zone.Changed` 仍只负责内部版本递增，不向宿主暴露；观察者异常被隔离，不影响提交结果。

### 边界 2：快照完整性必须说清楚

不能只复制变化的 Zone，然后称其为世界快照。如果提供快照，必须明确：

- 包含全部四个 Zone，而不是仅 changed zones；
- 包含 Jar、液体存量、预留、占用/锁定信息；
- 包含 WorldVersion 与各 ZoneVersion；
- **不包含执行生命周期状态**；
- 所有字段来自同一个提交完成后的状态。

因此本 ADR 采用 **`WorldResourceSnapshot`** 这个名称。若未来需要包含执行状态，必须由协调者提供 Execution 集合并重新定义快照完整性，不能静默扩展当前契约。

### 边界 3：提交身份不是历史顺序

`WorldCommitInfo` 可以携带转移类型、ExecutionId、WorldVersion 和 changed zones，但不能因此暗示它拥有全局历史顺序：

- `WorldVersion` 是状态版本，不是事件序号；
- `ExecutionId` 只标识执行，不是提交顺序；
- 局部转移编号不能扩展成跨执行的全局事件序号。

未来若需要跨执行排序，必须重新定义“全局提交序号/历史”的语义和存储边界，不能在观察接口里偷偷加入。

## 考虑的替代方案

### 替代方案 1: 不扩展 Core，继续用 Tick 快照

- **描述**: Web 只在 Tick 结束时截图；调试靠 `Execution.Events` 和当前 `World`。
- **优点**: 零 Core 改动；不增加性能成本；与现有 M23 边界一致。
- **缺点**: 无法回答“事件提交后的世界是什么”；调试半提交/部分转移只能靠推断；未来逐事件可视化会被迫在 Web 层猜测状态。
- **拒绝原因**: 不能满足“世界语义、调试、运行可视化”三方面的共同需求；但保留为当前实现。

### 替代方案 2: 直接增加全局 Event Store / 世界日志

- **描述**: 记录所有转移和事件，支持按序号重放世界。
- **优点**: 调试和回放能力最强，理论上可重建历史。
- **缺点**: 需要全局序号、持久化、Schema 迁移、重放一致性、存储与生命周期设计；会把 V3 推向 Event Sourcing，超出当前单线程内存模型。
- **拒绝原因**: 与项目明确的非目标冲突；成本和风险远大于当前收益。

### 替代方案 3: 只增加公开的 `WorldSnapshot.Capture()`

- **描述**: 提供只读快照方法，宿主在需要时自行调用。
- **优点**: API 很小；不引入观察者生命周期；实现直接。
- **缺点**: 没有提交边界语义；调用方可能在不同命令之间截图，无法证明快照对应哪次转移；回调中仍可能持有活引用。
- **拒绝原因**: 作为底层构件可以保留，但不足以成为“提交后观察”的完整契约。

### 替代方案 4: 在 Web 层根据事件载荷重建世界

- **描述**: Web 用 `JarMoves/JarChanges/LiquidMove` 在客户端重放状态。
- **优点**: 不改 Core；动画灵活。
- **缺点**: 等于建立第二套状态模型；必须复制容量、预留、锁、顺序和失败语义；任何 Core 规则变化都会造成漂移。
- **拒绝原因**: 违反“Web 不是状态权威”的边界。

## 后果

### 积极影响

- 给“提交后观察”一个明确契约，而不是依赖调用方自觉。
- 调试时可以把一次转移的前后状态、变更区、版本和执行关联起来。
- 为未来逐事件可视化提供正确的基础，不需要在 Web 层重建世界。
- 与现有 `RunTransition` 的提交边界自然对齐，不需要改变领域语义。

### 消极影响

- 增加 Core API 面积和观察者生命周期管理。
- 快照可能带来分配和复制成本，尤其是在 Gate/Operation 频繁的场景。
- 观察者可能误以为快照是“历史日志”或“可回放状态”，需要文档持续约束。
- 需要额外的并发/重入/异常测试，维护成本上升。

### 风险

- **性能风险**: 每次转移复制四区。缓解：仅在有观察者且 `WantsSnapshot` 为真时捕获；快照复用同一转移内的多个观察者。
- **语义风险**: 观察者把快照当作可回放历史。缓解：命名避免 `History`/`Replay`；文档明确“单次提交观察”，不提供全局序号。
- **生命周期风险**: 观察者持有快照导致内存增长。缓解：快照是不可变值，生命周期由宿主控制；Core 不保留观察历史。
- **顺序风险**: 观察者与 `Zone.Changed` 的顺序不明确。缓解：在设计中固定“提交 → 版本发布 → 快照 → 提交观察”，`Zone.Changed` 仅作内部版本递增，并测试。
- **范围蔓延风险**: 从观察滑向事件存储。缓解：本 ADR 的非目标清单作为设计评审门槛。

## 性能影响

- **CPU**: 无观察者时为零额外成本；有观察者时每次提交一次 O(区数 + Jar 数 + 工作台槽位) 的快照复制。
- **内存**: 快照为瞬时对象；Core 不保留历史；峰值与单次世界规模成正比。
- **加载时间**: 无影响。
- **网络**: 无影响；Web 传输仍由宿主 DTO 决定。

## 迁移计划

1. 写 design note：明确观察点、快照字段、`WorldCommitKind`、异常/重入规则、测试矩阵。**已完成。**
2. 在 Core 内部实现 opt-in observer + snapshot，不公开 API；用测试消费者验证。**Stage 1 已完成（10 个观察测试）。**
3. 测量 Gate/Operation/Deliver 场景的快照成本；若不可接受，退回“只暴露变更摘要 + 按需 Capture”。**待做。**
4. 公开 API 由 [ADR-0010](adr-0010-observation-stream-contract.md) 定义并已发布。
5. 如果消费者不存在或成本不可接受，标记为"已评估，暂不实现"，保留 ADR。**不适用：公开 API 已由 ADR-0010 发布。**

## 验证标准

- 一次成功转移产生且仅产生一次提交观察；拒绝/异常转移不产生观察。
- 观察到的快照与提交后立即读取的 World 一致（版本、区、Jar、液体、预留）。
- 观察者无法通过快照修改世界；重入写命令被拒绝；观察者异常不影响提交。
- 未注册观察者时，版本与通知行为不变。
- 快照不暴露 `World`/`Zone`/`Jar` 的可变引用；嵌套集合不可变。
- 不新增全局事件序号、历史存储或跨执行全序 API。

## 相关决策

- [ADR-0010：观察流契约](adr-0010-observation-stream-contract.md)
- [Design Note 0002：提交对象模型](design-note-0002-commit-object-model.md)
- 现行说明：[03 三层契约](../03-三层契约.md)、[05 对外 API](../05-对外API.md)

> 本 ADR 原引用的一组过程文档（世界状态权威、领域事件与执行生命周期、事件观察与故障边界、
> Primitive Transition 统一契约、Web 语义运行可视化、Design Note 0001）已在 2026-12-10 文档清理中删除，
> 其现行内容并入 `docs/01`–`docs/07`。


## 当前分支实现补充（M23.2，2026-12-06）

本 ADR 最初状态为"提议中，Stage 1 内部原型已实现"。当前 `World.ObserveCommits(Action<WorldCommitRecord>)` 已发布，并由 Web 宿主使用。该实现只发布成功提交后的不可变快照，**不提供持久化、全局事件存储、重放、恢复或倒带**。对外公开面的形状与语义以 [ADR-0010](adr-0010-observation-stream-contract.md) 为准。