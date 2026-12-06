# 40 — ADR：固定四位置模型边界（WB-003 / WB-001）

- 状态：已决策（保留固定模型，节点化列为 P2 方向）
- 日期：2026-12-06
- 关联：docs/29（P0）、docs/30（P1 审计）、docs/31（P1 最终审计）、docs/33 WB-001/WB-003、docs/architecture/design-note-0004-fixed-four-zone-model.md（同期独立决策，结论一致：保留四位置拓扑，ZoneIndex=路线位置、WorkbenchId=实例身份、Generation=装配轮次）

## 背景

当前 `ModelState` 使用固定四位置：Resource=0、Main=1、Secondary=2、Order=3；`ModelWorld.From()` 按这四个位置建模；`ModelPlanner` 的阶段化 Dijkstra 基于该模型；`Execution.ZoneByIndex()`（src/JarSystem.V3.Core/Solving/Execution.cs:1443）把模型索引映射回固定四区。

P1 完成的是 Workbench **身份化与地址化**：计划边界携带 WorkbenchId、执行过闸校验身份、注册表/资源地址/Monitor 身份化。模型路线的**完整节点化**（Workbench 作为独立模型节点）未实施。

同时核实确认（WB-001）：Execution 的队列操作仍走 `ZoneByIndex → zone.Workbench → OperationQueue`（Execution.cs:206 TryExecuteOwnHead、:440 CancelQueuedOperations），Scheduler 已按 `InstalledWorkbenches` 身份遍历泵队。

## 决策

1. **保留固定四位置模型作为当前权威模型**。它是"稻谷机"式固定流线的忠实抽象，与 22 篇协作边界文档和现有 348 项测试一致。
2. **ZoneIndex 队列路径不是缺陷**：在固定拓扑下，`ZoneByIndex` 是模型的正确实现。队列身份化的收益必须与模型节点化一起评估，单独改造只会产生两套标准。
3. **节点化列为 P2 方向**，触发条件：出现"任意数量工作台组成动态网络"的真实需求（例如游戏侧需要自由搭建生产线）。届时先写迁移 ADR，定义模型、规划、执行、观察四层的迁移顺序，不允许直接改代码。
4. **P1c 的边界身份校验保留**：`TryResolveBoundaryZone`（工作台不在模型期望位置时闸门拒绝推进）是固定模型下"身份与位置分离"的正确折中，节点化之前一直是安全网。

## 理由

- 领域文档 16 篇协作边界反复确认：World 是固定拓扑规则世界，动态性通过"装卸工作台"表达，而不是任意拓扑。节点化会改变 ModelPlanner 的复杂度模型（阶段数 = Route.Count×2−1 不再成立），需要重新推导全部前置条件。
- 现有 348 项测试全部建立在固定模型上；在没有真实需求前推翻它违反 docs/32 的纪律（不为架构漂亮推翻已成立规则）。

## 后果

- 正面：模型/规划/执行/测试的稳定性；P2 有明确的迁移契约起点。
- 负面：工作台数量暂时固定为最多两台；新增位置需要改模型（列入 P2）。
- 风险记录：若游戏侧提前提出动态拓扑需求，必须走本 ADR 第 3 条流程，不得在 Runtime 或 Web 层私建第二套模型。

## 验收

- 本决策本身以本 ADR 为验收；节点化实施时以迁移 ADR + 全量测试通过 + 新增节点化契约测试为验收。
