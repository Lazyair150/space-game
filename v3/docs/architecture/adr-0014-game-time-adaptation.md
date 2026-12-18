# ADR-0014：游戏时间适配

- 状态：已决策（回合制离散推进；实时帧由宿主节流）
- 日期：2026-12-06

> **两轴注记（2026-12-15，按 [ADR-0017](adr-0017-decision-and-implementation-status.md)）**：决策状态：**已批准**（沿用原标签「已决策」）；实现状态：**已完成**（Core `WorldScheduler.Tick/RunUntilIdle` 与 Runtime `AdvanceTick/AdvanceTicks/RunUntilIdle` 提供离散推进，实时帧由宿主节流）。本注记不改变原状态与历史结论。
- 关联：[ADR-0013](adr-0013-persistence-scope.md)

## 背景

V3 Scheduler 是离散 tick 模型：`AdvanceTick()` 推进一步（先泵每台工作台队首，再逐执行 Step），`AdvanceTicks(n)` 连续 n 步，`RunUntilIdle(maxTicks)` 推进到无进展。宿主可能是回合制、实时帧驱动或混合制，需要明确映射。

## 决策

1. **V3 的时间单位是 tick，不认识墙钟**。Core/Runtime 不引入任何时钟、帧率或异步等待概念。
2. **回合制宿主**：一个游戏回合 = 一次 `AdvanceTick()`（或固定 n 步），宿主自行定义回合语义。
3. **实时帧宿主**：宿主每帧调用固定次数的 `AdvanceTick()`（推荐）或按经过时间换算步数。V3 保证同一 tick 序列结果确定；帧率波动只影响推进密度，不影响规则正确性。
4. **`RunUntilIdle` 仅用于"推完当前确定性过程"**：如宿主想一次跑完一个订单交付。实时宿主不要每帧调用 `RunUntilIdle`，它会把无界的工作量塞进一帧。
5. **确定性承诺**：同一会话（同一种子世界 + 同一命令序 + 同一推进序）产生相同的 tick 结果序列。这是 [ADR-0013](adr-0013-persistence-scope.md) 重放恢复的基础。多线程宿主必须把所有调用收敛到创建线程（`WrongThread` 保护强制执行）。
6. **不做**：暂停/变速 API（宿主自己少调 AdvanceTick 即可）、时间缩放、异步回调式的完成事件（宿主轮询 `TryGetExecution` 或订阅 `StateChanged`）。

## 理由

- V3 的规则价值在于可复算的离散世界；引入实时概念会破坏确定性并迫使 Core 依赖时钟。
- 帧/回合节流是宿主职责——这正是"宿主拥有游戏时间，V3 拥有世界推进"的边界。

## 后果

- 正面：确定性与重放恢复成立；宿主实现简单（一个 AdvanceTick 调用点）。
- 负面：需要实时平滑动画时，宿主自己做插值（V3 快照是离散的）。
- 验收：`tests/JarSystem.V3.Tests/V3ContractBoundaryTests.cs` 的推进与通知用例。
