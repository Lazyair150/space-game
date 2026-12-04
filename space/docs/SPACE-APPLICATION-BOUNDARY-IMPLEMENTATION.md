# BattleApplication 命令边界实施记录

更新时间：2026-12-04  
状态：第一阶段完成（Application/Runtime 边界）；正式产品入口尚未接入。  
适用范围：仅 `space/`；`v3/` 保持只读。

## 1. 本阶段目标

在连接原版正式 UI 之前，先建立一个不会把 Runtime 内部可变对象暴露给 Presentation 的 Application 边界。此阶段不把 Battle Demo 当成正式游戏，也不宣称 V3 已完成真实闭环。

## 2. 已实现

### 2.1 BattleApplication

文件：`src/battle-application.js`

- UI 通过 `dispatch(command)` 提交命令。
- 当前已支持 `MoveShip`、`LaunchWeapon`、`AdvanceBattle` 三类 Runtime 基础命令。
- 命令结果区分 `accepted` 与 `rejected`。
- 支持可选 `commandId` 幂等：相同 ID + 相同完整嵌套 Payload 返回首次结果；相同 ID + 不同 Payload 返回 `COMMAND_ID_REUSED`。
- 命令成功后递增 Revision 并发布 Read Model。
- `subscribe(listener)` 返回取消订阅函数。
- 通知期间拒绝同步重入命令，防止 Presentation 回调递归推进 Runtime。
- 订阅者异常不会回滚已经提交的领域事实。
- `close()` 幂等关闭会话、关闭 Pulse Driver 并清空订阅。

### 2.2 Read Model

- `read()` 返回 SessionId、Revision、Closed、Battle Snapshot 和事件记录。
- Read Model 经过递归复制与冻结；数组、对象和嵌套位置不可被 UI 写入。
- Presentation 不获得 Runtime 或 BattleSim 引用。
- 事件仅作为已产生事实展示，不允许 UI 修改事件对象。

### 2.3 Runtime 边界

文件：`src/battle/runtime.js`

- 新增 `scheduleWeapon()` 作为武器排程入口。
- 在 Runtime 边界校验攻击方、目标、武器存在性及 BTU 必须晚于当前逻辑时间。
- Application 不再直接调用 `runtime.sim.scheduleWeapon()` 或读取 `runtime.sim.getShip()`。
- Runtime 内部仍由 BattleSim 执行发射/弹体/命中结算。

### 2.4 自动化测试

文件：`tests/battle-application.test.mjs`

覆盖：
1. Read Model 深层不可变。
2. 移动通过 Runtime 排程并在对应事件批次提交位置。
3. CommandId 重复提交不会重复排程。
4. CommandId 与不同 Payload 复用会被拒绝。
5. Revision 发布与同步重入保护。
6. 武器排程通过 Runtime 边界并生成事件事实。
7. 未知命令、关闭后命令与关闭后订阅的拒绝行为。

## 3. CI 结果

提交：`25e591b8278efcda37aeffe6780b366b68939743`

GitHub Actions：
- Run：`47334451356`
- 结果：success
- 包含 npm 测试、架构/内容/build 检查及浏览器 Smoke。

首次测试发现嵌套 Payload 指纹计算错误（不同目的地被误判为相同命令）；已改为递归稳定序列化完整命令对象，并由后续成功 CI 验证。

## 4. 尚未完成，不能误报

- `index.html` 仍加载原版 `src/bundle.js`。
- `src/main.js` 仍通过旧 `state`、`battle.js`、`actions.js`、`combat.js` 和 `ai.js` 驱动原版玩法。
- `battle.html` 仍由 `src/battle/demo-ui.js` 创建独立 Demo 模拟器。
- 正式入口没有创建或订阅 BattleApplication。
- 当前 Application 尚无原版 Scenario/Map/Terrain/Loadout 的正式装载器。
- 当前 Runtime 的船体/护盾/武器模型还不能表达原版电荷/热量、维稳、机甲形态、地形改造、视野/残影、Telegraph、技能几何、任务进度和图鉴。
- 当前 V3 Adapter 尚未证明真实 World/Order/Tick/Ready/Inbox 的持久化对账闭环。

因此，现阶段只是安全的 Application 边界基础，不是正式 UI 集成，也不是可玩的 V3 融合版。

## 5. 下一阶段实施顺序

### APP-01：建立原版 Scenario 的只读盘点与稳定标识

- 从原版 `resetGame(seed)` 产物提取 Scenario DTO：地图尺寸、种子、地形、出生点、敌方配置、任务定义、玩家装载。
- DTO 不持有原版 state 对象引用。
- 单测验证同种子产生相同 Scenario DTO。
- 不把旧规则执行函数搬进 DTO。

### APP-02：定义正式战斗 Domain 对原版内容的映射

逐项明确：
- 船体/护盾/维稳 → Space Ship 状态；
- 电荷/热量 → Space 资源状态（不得直接等同 V3 液体）；
- 地形 → Terrain Domain；
- 技能 → Action/Targeting/Effect；
- 视野/残影 → Intel Projection；
- Telegraph → 敌方计划/反应窗口；
- 任务进度 → Objective Projection。

缺少 Runtime 表达能力的功能不能伪造为普通武器或跳过。

### APP-03：先迁移一条完整移动垂直切片

- Runtime/Domain 负责路径合法性、占格、计划与位置提交。
- Application 暴露 PreviewMove / PlanMove / CancelMove / AdvanceBattle。
- 原版 Canvas 只读取 Read Model。
- 玩家和敌方单位必须使用同一位置权威；禁止只迁移玩家移动而让旧 AI 继续改写敌方位置。
- 视野、敌方 Telegraph、地形阻挡必须以同一已提交位置事实更新。
- 完成后再移除旧 `movePlayerTo` 和敌方直接位置写路径。

### APP-04：正式 UI 与 Debug UI 共享同一 Session

- `index.html` 和 `battle.html` 通过同一个 Application Factory 创建各自 Session；Debug 页面只观察/控制同一类 Application API，不复制模拟规则。
- 在同一 Session 中切换 Presentation 时不重置战斗。
- 集成测试验证两个 Presentation 的 BattleId、Revision、BTU 和单位状态一致。

### APP-05：技能/武器/敌方计划与 V3 接入

在移动闭环稳定后，逐步迁移攻击、弹体、同刻批次、技能 Ready、Inbox、敌方 AI、终局和存档恢复。V3 只通过明确 Adapter 合约连接，不修改 `v3/`。

## 6. 完成门槛

只有同时满足以下条件，才可将本阶段标记为“正式入口接入”：
- `index.html` 的玩家输入只发 Application Command；
- Canvas/HUD 只读 Application Read Model；
- 玩家和敌方位置、HP、行动状态不存在双写；
- 原版地图与任务内容不丢失；
- 正式入口移动流程通过单测、集成测试和 GUI 验收；
- Debug 页面观察同一 Application Session；
- V3 相关状态严格按 V3 契约对账。

