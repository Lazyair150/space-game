# Space Battle P5：移动路线与段提交骨架

状态：**P5 骨架已实现，不代表 P5 完成，也不代表 Gate 通过。**  
日期：2026-12-04

## 1. 实现范围

代码：`space/src/battle/movement.js`  
测试：`space/tests/battle-movement.test.mjs`（13 个用例）

实现：

- 显式网格尺寸与静态阻挡格；
- 路线 waypoint 校验（至少两格、正交相邻）；
- 每段显式 `segmentBTU` 与 `startBTU`；
- 段到期前拒绝提交且零副作用；
- 到期后提交位置并推进；
- 动态阻挡/目标占用进入 `blocked`，不提交位置；
- 解除阻塞后从当前段继续；
- 已提交段不回滚；
- 移动快照不可变。

没有实现：战斗运行时、跨计划占用仲裁、真实地图、寻路、强制位移、击退、跨回合持续移动、UI 动画。

## 2. 网格

`createGrid({ id, width, height, blocked })`：

- 宽高必须显式正整数；
- `blocked` 坐标必须在网格内；
- 暴露 `isInside(position)`、`isBlocked(position)`；
- 阻挡格以坐标集合保存，不依赖旧地图数据。

## 3. 路线

`createRoute({ id, actorId, waypoints })`：

- 至少两个 waypoint；
- 每一步必须正交相邻（曼哈顿距离 1）；
- 不接受对角线、跳格；
- route 不包含时间，时间由 `MovementPlan` 显式给出。

## 4. 段与提交

`new MovementPlan({ route, grid, segmentBTU, startBTU })`：

- 所有 waypoint 必须在网格内且不是静态阻挡格；
- 第 `i` 段 `startBTU = startBTU + i * segmentBTU`，`endBTU = startBTU + (i + 1) * segmentBTU`；
- `attemptNext({ btu, blocked, occupied })`：
  - `btu < endBTU` → `TOO_EARLY`，位置与已提交段不变；
  - `blocked` → `BLOCKED_CELL`，进入 `blocked`；
  - `occupied` → `OCCUPIED_DESTINATION`，进入 `blocked`；
  - 否则提交目标位置，`committedSegments++`；
  - 最后一段完成后状态为 `completed`；
- 已完成计划再次提交 → `INVALID_STATE`；
- 阻塞后再调用 `attemptNext` 会重新验证当前段，不重复计算已提交段。

## 5. 稳定状态与原因码

状态：

```text
ready
active
blocked
completed
```

原因码：

```text
INVALID_GRID
INVALID_ROUTE
UNKNOWN_CELL
BLOCKED_CELL
OCCUPIED_DESTINATION
TOO_EARLY
INVALID_STATE
```

## 6. 测试覆盖

`node tests/battle-movement.test.mjs`，13 个用例：

- 网格尺寸、界内、阻挡格；
- 路线 waypoint 数量与正交相邻；
- 界外/静态阻挡格；
- 段 BTU 计算；
- 提前提交零副作用；
- 到期提交位置；
- 完成后再提交；
- 目标占用阻塞；
- 解除占用恢复；
- 动态阻挡与占用原因码；
- 快照不可变；
- 非法 btu/状态；
- 缺少路线。

## 7. 明确未覆盖

- 多单位同格/路径交叉/对向冲突；
- 目的位置预留与到达提交的服务化；
- 跨计划占用协调；
- 动态地形、击退、强制位移；
- 寻路与路线规划；
- 跨回合移动、超时/中断策略；
- 真实地图、单位、UI 和动画。

## 8. 接口边界

- 不读取或修改旧原型 `state`；
- 不依赖旧 `terrain.js`、`pathfinding.js` 或 `geometry.js`；
- 不推进 BTU、不调度事件；
- 不实现战斗胜负；
- 不修改 `v3/`。

## 9. 下一步

P5 还需要：

1. 多单位占用服务与冲突仲裁；
2. 目的位置预留（不是整条路径硬预留）；
3. 到达提交与占用释放的原子边界；
4. 跨回合移动的重新准入；
5. 动态阻挡、击退与地形状态。

本文件只记录当前代码与测试证据，不宣称 P5 已完成。
