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


## 7. APP-01：Legacy Scenario DTO（第一版）

新增：
- `src/battle/legacy-scenario.js`
- `tests/legacy-scenario.test.mjs`

实现内容：
- 将原版 `state.map` 转换为有版本号的 `space.legacy-scenario.v1` DTO。
- 保留地图宽高、逐格地形、阻挡移动/视线语义、原版布局/指标/出生点/反应堆来源信息。
- 将玩家和敌方单位转换为稳定 ID、阵营、坐标、船体、维稳、电荷/热量、移动/视野、形态及技能 ID。
- 坐标统一为 Runtime 约定的 `x=column, y=row`，原版状态不被改写。
- DTO 进行深拷贝和递归冻结，不持有原版 Map/Unit/Patrol/Intent 对象引用。
- 输入地图必须是非空矩形，玩家必须存在，坐标必须是整数。
- 将新测试纳入 `npm test`。

重要边界：这只是内容/Scenario 迁移适配器，不代表 Runtime 已能执行原版地图。当前 Runtime 的 Movement Grid 只支持静态阻挡格，尚未承载原版地形效果、视野、技能几何、资源回合回复和敌方 Telegraph。该 DTO 也不应直接作为对玩家可见的 ShipView；迷雾投影仍须由 Intel Projection 单独负责。

### APP-01 验收结果

- 测试覆盖地图/地形/坐标/单位资源映射、深层不可变与无别名、无效地图拒绝。
- GitHub Actions Run：`47335117348` / `47335123442`；运行状态需以 Actions 最终结果为准，不能将测试步骤通过误写为整条 CI 通过。

## 8. 下一步：APP-02 / APP-03

1. 定义 Legacy Scenario 到 Space Domain 的显式能力缺口表，不把 charge/heat 映射成 V3 Liquid。
2. 为 Grid 增加 Terrain Cell DTO/查询端口，让移动阻挡、视线阻挡和地表效果分别表达；不得把所有非 deck 地形都压成 blocked。
3. 设计多单位位置占用与同刻移动仲裁；Runtime 当前移动 API 的单船路径不能直接代表原版单位移动。
4. 设计 Application 的 PreviewMove/PlanMove/CancelMove 命令，ExpectedRevision 与移动计划状态需要明确。
5. 再迁移玩家与敌方移动为同一位置权威；旧 AI 在该切片切换前不得继续与 Runtime 双写。


## 9. APP-02：Terrain Domain 第一批实现

新增 `src/battle/terrain-domain.js` 与 `tests/terrain-domain.test.mjs`，并扩展 `legacy-scenario.js`：

- 以原版 `src/terrain.js` 为语义来源，明确六种地形：deck、grate、coolant、scorched、crate、wall。
- 保留移动阻挡、视线阻挡、每回合 charge/heat 效果，以及 coolant 导电、scorched 与火焰技能、crate 光束阻挡/击退碰撞附加伤害等已在原版内容定义中声明的效果标签。
- 未知地形类型显式拒绝，不再静默映射成 deck。
- 新 TerrainBoard 提供只读格子查询、边界查询、移动/视线阻挡查询；定义与格子均深层冻结。
- charge/heat 仍是 Space 原版资源语义；本实现不创建 V3 Liquid 映射。
- 新测试纳入 `npm test`，覆盖六种地形、资源效果、阻挡、未知类型、矩形约束和不可变性。

边界：TerrainBoard 当前尚未替换 BattleRuntime 的 Movement Grid，也未执行地表回复、导电链、熔痕创建或动态破坏。此批是 Domain 语义建模，不代表原版地图已在正式 Runtime 中可玩。下一步必须让 Movement 使用 TerrainBoard 的阻挡查询，并建立统一 Board Occupancy/多单位移动仲裁，再迁移旧 AI 的位置写入。


### APP-02 / APP-03：TerrainBoard 接入 Movement 与批次占位

后续补充：
- `createGrid` 可接收 Space `TerrainBoard`，移动阻挡、视线阻挡与地形查询分别委托给 TerrainBoard；维持旧 `blocked` 输入兼容。
- `BattleRuntime` 可接收 TerrainBoard，并在开战时拒绝越界、地形阻挡或重复占格的初始飞船位置。
- 同一 Movement 批次先取得统一占用快照；相同目标格的所有竞争者均阻塞，不按事件迭代顺序选赢家。当前保守规则也会阻止移动者进入同批次其他单位原先占据的格子，后续再通过明确的连锁移动/互换规则扩展。
- 阻塞的移动计划结束，不保留一个已无法按原时间段自动恢复的活动计划。
- 测试增加 TerrainBoard → Grid、Runtime 地形阻挡、非法出生位置和同刻争抢目标格。

仍未解决：原版 20×14 Scenario 的玩家/敌方实体尚未全部装入 Runtime；原版 AI 仍直接写旧 state；本阶段尚未迁移视野、任务、技能或正式 Canvas。当前批次仲裁是保守的同刻快照规则，不代表最终 WEGO 全套移动规则。


### APP-01 → APP-02：Legacy Scenario Runtime Adapter（首个装载切片）

新增 `src/battle/legacy-runtime-adapter.js`：
- 校验 DTO schema 与显式 `roundLength/pulseTimes/kMax`，不擅自决定用户尚未冻结的战斗时间参数。
- 将存活的玩家/敌方单位映射为 Runtime Ship Entity，保留稳定 ID、阵营、船体、维稳、电荷/热量、移动/视野、形态和技能 ID。
- 将 DTO 地形映射为 TerrainBoard，保留移动/视线阻挡与 charge/heat 地表数据。
- 不为旧单位虚构新武器；不把 charge/heat 映射为 V3 Liquid。武器/技能效果执行仍是后续迁移工作。
- 适配器要求双方至少各有一名存活单位；死亡实体暂不进入当前 BattleSim 活动实体集合，原始 DTO 仍完整保留。
- 新测试通过实际 BattleRuntime 装载适配结果，验证位置、资源、技能身份和 TerrainBoard 语义。

该切片证明 Scenario DTO 能装载为 Runtime 的基础实体与地形，但不代表原版完整战斗可玩：旧 AI、技能、视野、任务、HUD 和 V3 World 仍未接入。


### Legacy Scenario → BattleApplication 移动垂直切片

- `createLegacyBattleApplication` 以 Legacy Scenario DTO 创建唯一 BattleApplication Session。
- 自动化测试从 DTO 构造真实 Runtime，提交 `MoveShip` 命令，再通过 `AdvanceBattle` 推进移动事件，并只从 `read()` Read Model 断言位置。
- 此测试不通过直接写 Runtime/Ship 状态完成；应用边界负责命令准入和状态投影。
- 当前切片只覆盖基础移动命令。正式 Canvas 尚未接入；旧 `main.js`/AI 仍运行旧 state，尚未切换正式入口。


架构依赖修正：`createLegacyRuntimeOptions` 只属于 Battle Domain/Runtime 适配层；`createLegacyBattleApplication` 组合工厂位于 `battle-application.js` 的 Application 层。禁止 Core/Domain 反向依赖 Application。此调整由架构检查门禁捕获并修正。


### Application 并发写入保护

- `dispatch` 支持可选 `expectedRevision`；与当前 Read Model Revision 不一致时返回 `STALE_REVISION`，不进入 Runtime、不增加 Revision、不发布状态。
- CommandId 幂等重放优先于 Revision 检查：已处理命令的完全相同重试仍返回首次结果；新命令必须针对当前 Revision。
- 自动化测试覆盖成功命令后旧 Revision 命令被拒绝，且 Session Revision 不变化。


### Legacy Scenario 信息保真补充

- DTO 现在保留原版地图生成器的资源站、分支房间、敌方出生配置及布局指标。
- 单位 DTO 保留戒备状态、巡逻路径/索引、敌方角色、锚点、警觉状态、最后已知位置和残影计时；这些字段属于内部迁移/AI 输入，不应直接暴露给玩家 Read Model。
- Runtime Entity 暂存这些战术元数据，Read Model 当前仅作为调试/内部视图；正式玩家视野仍需 Intel Projection。
- 本次补齐的目的是避免 Scenario 转换丢失旧 AI/关卡生成事实，不表示 AI 已由 Runtime 执行。


### Movement Admission 不变量补强

- Runtime 拒绝路线起点与当前权威位置不一致的移动请求（`INVALID_ROUTE_ORIGIN`）。
- 同一单位在已有活动移动计划时不能再次排程（`MOVEMENT_ALREADY_SCHEDULED`），避免一个实体出现多个并行位置写入计划。
- 两项约束均有 Runtime 测试覆盖；不涉及 V3 语义。


### Terrain Line-of-Sight Query

- Terrain Domain 新增 `hasTerrainLineOfSight(board, from, to)`，采用 Bresenham 栅格遍历，路径中间的 crate/wall 阻挡视线，起点/终点自身不作为遮挡物；越界输入返回 false。
- 测试覆盖阻挡、无遮挡、终点阻挡格和越界坐标。
- 该查询目前是 Domain 服务，尚未替换原版 `vision.js`，也未接入正式玩家 Intel Projection。


Movement Grid 现提供 `hasLineOfSight(from, to)`，并在配置 TerrainBoard 时委托 Terrain Domain 的 Bresenham 查询；没有 TerrainBoard 的旧测试网格保持无阻挡视线兼容。该接口为后续武器/技能/Intel 共用几何服务提供基础，尚未接入攻击准入。


### CancelMove 命令与事件撤销

- Timeline 新增 `cancel(eventId)`，仅移除仍在队列中的待处理事件，并释放其 pending stableKey；已消费事件不可撤销，事件 ID 在 Timeline 生命周期内仍保留，不能复用。
- Runtime 为每个移动计划登记未来段事件 ID；`cancelMove` 移除该计划所有尚未提交段事件并保留已提交位置。
- Application 暴露 `CancelMove` 命令；取消事实写入战斗 Trace/Read Model。
- 测试覆盖取消后 pendingCount 恢复、位置不变、重复取消返回 false，以及 Application 命令发布。


### PreviewMove 只读查询

- Movement Domain 新增 `findGridPath`：基于 TerrainBoard 的四向 BFS，支持占用格与最大步数限制，输出确定性最短路径。
- Runtime `previewMove` 使用当前飞船权威位置和其他存活单位的占用快照，不修改计划、Timeline 或位置。
- Application 暴露只读 `previewMove` 查询，返回 available/unreachable；不增加 Revision、不发布状态。
- 测试覆盖绕过 crate、占用阻挡、步数限制、不可达目标和 Application 查询无副作用。
- 路径预览与计划提交仍需在提交时再次校验；预览结果不是位置预留。


兼容性补充：未配置 TerrainBoard 的旧 Movement Grid 也会将 `blocked` 格视为视线遮挡，避免仅迁移到新 Grid API 后丢失旧阻挡语义；测试已覆盖该回退路径。


### APP-03：Legacy Enemy Movement Planner（纯计划阶段）

新增 `src/battle/enemy-planning.js`：
- 纯函数消费敌方实体、玩家位置、Movement Grid 与其他单位占用，不修改任何单位位置。
- 保留原版移动力规则：玩家母舰 4、机甲 3、敌方使用自身 mov；维稳 2 减 1，维稳 ≤1 禁止移动。
- 生成 hunt/search/guard-return/patrol/scan/idle 意图，并将旧 `{r,c}` 巡逻点、锚点、lastKnown 转换为 Runtime `{x,y}` 坐标。
- 使用统一 Grid Pathfinding 和视线查询；路线只表示计划，不直接提交位置。
- 测试覆盖移动力、追击、巡逻、守卫返回、最后已知位置搜索、维稳停机、无状态写入与深层冻结。

边界：敌方攻击选择、技能/Telegraph、反应窗口、计划锁定，以及把 Planner 输出提交为 Runtime MoveShip 仍未实现。旧 `ai.js` 仍服务旧正式入口；此 Planner 尚未接管原版敌方 AI。


### APP-03：敌方移动计划进入 Runtime

- Runtime 新增 `planEnemyMoves({playerId, segmentBTU})`，读取统一单位集合和位置快照，调用纯 Enemy Planner 生成意图，再通过同一 `scheduleMove` 提交移动计划。
- Application 新增 `PlanEnemyMoves` 命令；敌方位置只会在 Timeline 的 Movement 批次中提交，不由 Planner 直接写入。
- 同刻目的格争抢继续由共同占用快照统一仲裁；敌方与玩家共用同一个 Movement Grid。
- 集成测试从 Legacy Scenario DTO 创建 Application，发出敌方巡逻计划，推进 Timeline，再从 Read Model 验证敌方位置变化。
- 当前只接入移动意图。攻击选择、Telegraph、技能、警戒触发/反应和完整敌方回合策略仍未迁移；旧 AI 也尚未从正式入口移除。


Enemy Planning 准入补充：Runtime 在生成敌方移动计划前校验正整数 segmentBTU，并检查敌方单位没有尚未完成的移动计划；避免重复调用造成计划重叠或批次部分提交。集成测试验证同一敌方计划未完成时第二次 PlanEnemyMoves 被拒绝。


### APP-03：敌方攻击/Telegraph 纯规划器（首批）

新增 `enemy-attack-planning.js`：
- 按原版敌方技能表保留 laser/missile/plasma 的费用、形状、范围、伤害与维稳效果。
- 根据敌方视野、Terrain Grid 视线、资源可支付性和技能威力排序选择攻击。
- Beam 使用与原版胶囊体/地砖矩形相交等价的精确几何；射线遇阻挡地形停止。Circle 使用圆与格子矩形相交。
- 生成锁定目标位置、覆盖格、技能身份、伤害预测与维稳损失的不可变计划；不会扣资源、写伤害或移动单位。
- 伤害预测保留敌方维稳惩罚、玩家机甲减伤和戒备减伤。
- 测试覆盖可支付技能、墙体遮挡、视野、锁定格、伤害修正和深层冻结。

边界：此 Planner 尚未被 Runtime 调用；真正的 Telegraph 锁定/跨回合保留、玩家移动后的打空、执行阶段扣费/伤害批次与 HUD 红格投影仍未实现。不能将规划结果误当成已提交攻击。


### APP-03：Telegraph 锁定事实

- Runtime 新增 `lockEnemyTelegraphs({playerId})`，调用纯攻击 Planner，将敌方技能、锁定目标位置、覆盖格和伤害预测保存为该敌方实体的战术状态。
- Application 暴露 `LockEnemyTelegraphs` 命令；玩家后续移动不会重算已锁定目标位置，Read Model 可观察该锁定事实。
- 测试覆盖从 Scenario 创建 Application、锁定敌方激光攻击、提交玩家移动计划后锁定位置仍保持不变。
- 当前仅完成锁定与观察；敌方回合执行时消费 Telegraph、在锁定格寻找命中目标、打空/命中、资源扣除、伤害与维稳损失批次仍未实现。Telegraph 尚未接正式 HUD 红格。


Telegraph 可见性约束补充：Runtime 先按玩家自身视野半径与 LOS 判断敌方单位是否可见，只有玩家可见且敌方自身能够攻击玩家时才生成 Telegraph，避免 Read Model 泄漏迷雾中的敌方攻击计划；已增加隐藏敌方不产生 Telegraph 的集成测试。


### APP-03：Telegraph 结算与反应窗口

- Application 新增 `ResolveEnemyTelegraphs`；Runtime 消费已锁定计划，按技能元素扣除敌方资源，并在下一 BTU 的 Impact 阶段提交不可变 Telegraph 事件。
- BattleSim 在 Impact 批次检查目标单位的当前格是否仍落在锁定覆盖格内：离开即记录 `enemy.telegraph.missed`；仍在覆盖内则生成伤害/维稳效果，统一进入同刻 EffectBatch。
- Telegraph 使用锁定时的覆盖格，不会因玩家移动而重算；移动阶段因果顺序早于同刻 Impact，因此可在命中前离开红格。
- 效果支持 stabilityLoss；维稳归零时记录 stunned 战术状态。
- 集成测试覆盖玩家移动成功打空、未移动时命中、敌方资源扣除与事件事实。
- Runtime Read Model 对嵌套 tacticalState 深层冻结，避免 Telegraph 数组从投影泄漏可变引用。

边界：当前只验证激光 Telegraph 的单目标命中/打空；导弹/等离子范围伤害的多目标、护盾/防御语义、敌方回合完整调度、正式 HUD 红格和动画仍待完成。


Telegraph 资源结算边界：锁定与排程阶段不扣技能资源；进入 Impact 时先验证攻击者仍存活且资源仍可支付，再扣费并判断锁定格是否命中。攻击者在 Impact 前被摧毁或资源不足则取消且不扣费；即使目标已离开覆盖格，攻击仍已发射并支付费用。Trace 记录命中后的资源余额。


### APP-03：玩家技能目标规划（纯查询）

新增 `player-skill-planning.js`：
- 保留原版八项技能 arc/blink/emp/storm/flame/incendiary/core/vent 的资源、范围、形状、威力、特殊效果参数。
- 复用敌方攻击规划所用的同一套圆/胶囊覆盖几何和 Terrain Grid 阻挡查询。
- 预览目标、覆盖格、伤害/维稳效果、熔痕格、击退参数、Blink 落点和 Vent 热量回收；不扣资源、不写伤害、不改变地形/位置。
- 电弧命中 coolant 保留 1.5 倍；Blink 落点不会进入阻挡格或敌方占用格；Vent 以自身为中心。
- 测试覆盖技能负载/资源门槛、八项技能的主要几何/效果和无副作用。

边界：玩家技能 Planner 尚未接入 Runtime/Application 命令，技能消耗/效果/击退/熔痕的批次执行与 UI 预览仍未完成；不能将规划器存在视为玩家技能已可用。


玩家技能预览已通过 Runtime/Application 暴露为只读查询：调用方传入 playerId、skillId 与目标格，返回可用计划或 unavailable；不会扣 charge/heat，不增加 Revision，不发布战斗事件。集成测试验证 coolant 电弧伤害预估与资源不变。


### Presentation Layer 首个 Read Model Canvas

新增 `src/presentation/battle-canvas.js`：
- 只消费 Battle Read Model，不读取 Runtime、BattleSim 或旧 `state`。
- 绘制 TerrainBoard、舰船标记、锁定 Telegraph 覆盖格和只读移动路径预览。
- 表现层不执行路径、攻击、伤害或资源规则；只把 Application 提供的事实投影到 Canvas。
- 测试使用 Canvas Context Stub 验证绘制调用和缺少 Read Model 时的输入拒绝。

边界：此 Canvas Presenter 尚未连接正式 `index.html`，没有鼠标/键盘输入控制器，也未实现 HUD、技能按钮、回合控制、迷雾/Intel Projection 和动画。


### Application Prototype 独立浏览器入口

- 新增 `battle-app.html` 与 `src/presentation/battle-app-entry.js`，从原版 `resetGame(seed)` 生成真实 Legacy Scenario DTO，再创建 BattleApplication Session。
- Canvas 仅消费 Read Model；鼠标点击调用只读 `previewMove`，提交按钮发 `MoveShip`；敌方按钮发 `PlanEnemyMoves`、推进 Timeline 并锁定 Telegraph；结算按钮消费 Telegraph 并推进 Impact。
- `run.bat --app` / `npm run start:app` 打开该验证入口，不更改默认 `index.html`。
- 新增 `battle-app-smoke.mjs`，由真实 Edge/Chrome Headless 验证静态服务器、页面初始化与 Canvas 尺寸；纳入 `npm run check`。

边界：这是迁移验证页面，不是完整游戏入口。当前缺少玩家技能执行、移动/行动回合限制、完整 BTU/K 结算、Intel 迷雾、任务/胜负 HUD 和 V3 World 集成；正式入口切换仍被禁止。


## 10. APP-04：玩家技能从预览进入 Application 命令与 Impact 结算

- 新增 `ReleasePlayerSkill` Application 命令；UI/调用方提交玩家 ID、技能 ID、目标格和未来 BTU，不接触 Runtime 或 BattleSim。
- Runtime 在提交时调用既有 Legacy Skill Planner 重新验证技能拥有权、资源、目标与覆盖范围；不可用技能不会进入 Timeline。
- BattleSim 将技能作为独立的 `legacy.player-skill.release` Impact 事件，与同 BTU 的其他 Impact 进入同一效果批次。
- 资源费用在 Impact 结算时扣除；目标效果使用批次结算，支持多目标伤害与维稳损失；施放者在结算前被摧毁或资源不足时取消。
- CommandId 幂等仍由 Application 统一保证；重复提交同一命令不会重复扣费或重复排程。
- 新增 `player-skill-execution.test.mjs`，覆盖命令提交、幂等、Impact 伤害、资源扣除和资源不足拒绝。
- 当前此切片不代表完整技能集迁移：地形灼烧、闪现位移、击退、技能冷却/回合权限、正式 HUD 与 V3 Ready/Order 联动仍未完成。


### Intel Projection 与迷雾隔离

- Runtime 新增 `snapshotForTeam(team)`，Application 新增 `readForTeam(team)`。
- 玩家 Read Model 始终保留己方单位；敌方单位必须同时满足玩家视野距离与 LOS 才会出现。
- 可见敌方投影只包含玩家可观察的身份/阵营/位置/船体/护盾/状态/形态及 Telegraph 覆盖格，不包含技能负载、资源、巡逻、锚点、敌方视野或完整 AI 战术状态。
- 隐藏敌方移动计划不会出现在玩家 Movement Projection；完整 `read()` 仅供开发/调试和内部测试，不得被正式玩家 UI 使用。
- 玩家技能预览只对当前可见敌方展示目标效果，避免通过预览泄漏隐藏单位位置。
- Application Prototype 已切换为 `readForTeam('A')`；新增测试覆盖隐藏敌方剔除与可见敌方敏感字段剥离。


玩家 UI 需要等待隐藏敌方移动完成，但不能读取其路径。Application 因此提供 `hasPendingMovement()` 布尔查询：只报告是否仍有移动计划，不暴露单位 ID、目的地或路线；原型入口据此推进 Timeline。


玩家技能结算锁定语义补充：技能计划在提交时锁定覆盖格；Impact 批次按目标当时的位置再次检查覆盖格，已离开范围的目标记录 missed，不会仅凭旧 targetId 穿墙/追踪命中。技能仍按 Impact 时有效的发射者与资源门槛结算。测试覆盖同 BTU Movement 先于 Impact 导致目标移出覆盖范围。


## 11. APP-04：玩家技能 Impact 与战场效果

- Application 新增 `ReleasePlayerSkill` 命令；预览与提交都经过 Runtime 统一入口，UI 只提交技能 ID/目标格并消费 Read Model。
- 技能在提交时锁定覆盖格；Impact 时根据目标当前坐标重新验证覆盖格。目标在同 BTU Movement 阶段离开覆盖区域时记为 Miss，不会按旧 TargetId 追踪命中。
- 每艘飞船同一 BTU 只能预留一个玩家技能槽；未来技能费用按资源类型累计预留，避免多条未来技能在当前库存快照上重复超额承诺。事件结算/取消后释放预留。
- Impact 批次应用伤害与维稳损失；技能资源在 Impact 时扣除。Arc 冷却液伤害加成仍由 Planner 基于命中目标地形计算。
- Flame/Incendiary 将覆盖范围内可燃地表（deck/grate/coolant）替换为 scorched；替换产生新的不可变 TerrainBoard 快照，历史 Read Model 不被修改。
- Blink 的合法落点由 Runtime 统一检查并提交；Core 击退只移动仍存活目标，且不得进入越界、阻挡或已占用格。
- Vent 热量回落在 Impact 结算；所有资源仍属于 Space 战术资源，不映射为 V3 Liquid。
- 测试覆盖 Arc 伤害与费用、重复 CommandId、资源不足、BTU 技能槽/费用预留、目标移出锁定覆盖、地形熔痕、闪现落点、击退合法格与浏览器技能预览/释放。
- 仍未完成：Core 击退撞障碍的原版额外伤害/维稳损失、每回合地形资源回复与过热、完整 WEGO 行动权限/冷却、技能特效/提示、正式 HUD 接入和真实 V3 Ready→Inbox 闭环。


Blink 因果阶段修正：Blink 位移不再在 Impact 后直接改写位置，而是与普通移动一起作为同 BTU Movement 事件，使用共同位置快照仲裁；同 BTU 的技能伤害随后在 Impact 阶段结算。测试明确验证位移先发生、随后技能 Impact。


## 12. WEGO 首个可执行切片：计划与统一结算

- 正式的 BattleApplication 原型入口不再在玩家提交移动/技能后立即推进 Timeline。
- 玩家移动计划、玩家技能计划先进入同一个 BattleRuntime；敌方移动计划与 Telegraph 锁定随后进入同一 Session。
- Telegraph 在双方位置计划结算前锁定目标位置/覆盖格；Resolve 阶段先处理同 BTU Movement，再处理 Launch/Impact，因此移动离开锁定区域会产生 Miss，而不会追踪目标当前位置。
- “统一结算本轮行动”只在存在待处理移动、玩家技能或 Telegraph 时推进事件；同一 BTU、同一因果阶段仍由 Timeline 批次规则处理。
- 浏览器 Smoke 已改为验证：技能预览→技能计划→敌方计划/Telegraph 锁定→统一结算。此流程不再通过 UI 先结算玩家、再结算敌人。
- 该切片证明一个回合内的计划与结算入口，不等于完整 WEGO 规则：当前没有正式 RoundPlan/PlanLock 状态机、双方计划撤销/修改窗口、完整行动时间/占用仲裁或回合 UI。
- Terminal Resolution Barrier：Impact 检测终局后，允许同 BTU 剩余因果阶段闭包；遇到更晚 BTU 事件前完成终局并关闭 Timeline，不能继续触发下一回合 RoundStart 或地形回复。
- 初始 Scenario 资源是权威起始状态；不在 Runtime 构造时预先回复地形资源。第一次地形回复发生在第一回合结束后的 RoundStart 边界，避免首回合开局重复回复。


### Objective Read Model

- Legacy Scenario DTO 保留 `clear-hostiles` 消灭敌方目标定义。
- Runtime 从权威 Ship Lifecycle 推导 total/destroyed/remaining/status，不复制维护第二份敌方存活计数。
- Application Prototype 从 Read Model 展示目标进度；目标 UI 不读取 BattleSim 或旧 state。
- 当前只迁移“清除敌方”目标；关卡目标链、撤离点、回合限制、奖励结算和任务脚本仍待迁移。


### Terminal Resolution Barrier 与已接受攻击

- 终局判定后不再推进普通 Pulse、移动或新行动事件；Timeline 会清理这些非终局工作。
- 已接受且已发射的 projectile.impact、已锁定 enemy.telegraph.impact、已提交 legacy.player-skill.release 仍会完成因果闭包。
- 因而发射者在发射后被摧毁，不会撤销已发射弹体；已提交攻击不会被终局屏障错误吞掉。
- 回归测试覆盖发射者先被摧毁、其弹体仍在终局屏障后命中目标。


## 13. Team Intel Projection：视野、探索地图与残影

- Runtime 为 A/B 阵营分别维护 Intel 状态；多个 Operational 友方观察者的视野取并集，范围按 Chebyshev 距离并使用 TerrainBoard LOS。
- Read Model 只向观察方暴露当前可见敌方单位；不可见敌方不再以实时 Ship 坐标/生命/Telegraph 出现在敌方列表。
- 地图投影分为当前可见、曾探索、未知三态。未知格在 Read Model 中以 `unknown` 替代地形类型/阻挡信息；已探索格保留最后观察到的地形快照。
- 敌方离开视野后生成最后目击位置 Ghost；Ghost 不携带实时生命、资源或 Telegraph 信息。每个后续 RoundStart 在仍不可见时衰减一次，归零移除；重新可见时刷新为 3 回合。
- Canvas 根据 visible/explored 投影遮罩地图，并以无身份详情的半透明问号显示 Ghost。
- Intel 在 Runtime 构造后初始化，并在每个已提交批次后刷新；RoundStart 在资源回复后刷新并衰减 Ghost。
- 测试覆盖未知地形隐藏、进入视野、离开视野、最后目击位置保持、回合衰减和 Canvas 遮罩/残影绘制。
- 这是原版视野/残影的首个迁移切片；尚未恢复完整敌方意图遮蔽、多个友方/机甲观察规则差异、可见性对目标选择/技能预览/Telegraph UI 的所有旧约束。


Scenario 身份补充：Legacy Runtime Adapter 现在把 scenarioId、seed 与 provenance 作为 `scenarioMetadata` 传入 Runtime；Read Model 可追溯场景来源，避免只保留地图/单位而丢失生成身份。


## 14. Objective Read Model

- Legacy Scenario DTO 中的目标定义随 Adapter 进入 Runtime，不再丢弃。
- Runtime 根据权威 Ship 状态投影目标进度；首个支持目标类型为 `eliminate-faction`。
- `enemy` / `player` faction 分别映射到 Space 战斗阵营 B/A；进度来自已摧毁单位数量，不由 HUD 自行推算。
- Read Model 返回 progress、remaining、active/completed；Presentation 只负责展示。
- Application 原型 HUD 显示任务目标及进度；Browser Smoke 检查目标文本存在。
- 已有测试覆盖初始目标状态和战斗摧毁后完成状态。任务目标种类、阶段式任务、交互目标、撤离/保护/占领等仍待从原版规则逐项迁移。


## 15. RoundStart 环境回复与过热

- Legacy Scenario DTO/Adapter 现在保留原版战斗统计；Runtime Read Model 暴露统计快照。
- RoundStart 按当前 TerrainCell 回复 charge/heat；玩家与敌方都执行地砖回复。
- 玩家热量在地形回复后达到 `MAX_RESOURCE` 时，按原版规则承受 6 点直接船体伤害（绕过护盾/防御），并累计 overheat 统计。
- 环境伤害由 BattleSim 的显式 system-damage 入口提交；若摧毁主体，写入终局事实并由 Terminal Barrier 阻止后续 BTU。
- 初始场景资源/统计已包含原版开局 StartPlayerTurn 的结果，因此 Runtime 构造不再重复执行 RoundStart。
- 测试覆盖首个后续 RoundStart 的资源回复、过热伤害、统计增量与日志。


### Mecha / Guard / Per-round action slots

- Runtime 为每艘飞船维护 `hasMoved`、`hasActed`、`hasModeSwitched`，在 RoundStart 统一重置；普通移动、技能/近战/戒备按每回合额度约束。
- 未提交任何移动段的取消会释放 `hasMoved`；已提交/部分执行的移动不能通过取消重新获得额度。
- `TransformShip` 在母舰/机甲间切换，每回合一次，更新移动额度；机甲不能释放母舰远程技能。
- `MeleeAttack` 只允许机甲对相邻敌方单位发起，Impact 时重验相邻关系，造成伤害与维稳损失；成功近战会对 9 格内敌方单位传播警戒与玩家最后已知位置。
- `GuardShip` 恢复 1 维稳并设置 guarding，当前回合敌方攻击预测应用减伤；Guard 作为本回合行动消耗。
- Application Prototype 提供形态切换、激光刀与戒备控件；对应测试覆盖状态额度、近战命中/警戒、戒备减伤准入和取消移动额度。


## 16. 每回合行动槽与机甲近战

- Runtime 为每艘飞船维护独立 `hasMoved / hasActed / hasModeSwitched` 回合行动状态，并在 RoundStart 原子重置。
- 移动计划提交即预留本回合移动槽；未提交任何移动段前取消可回滚该槽；已提交移动不可撤回。
- 玩家技能、机甲近战、戒备占用行动槽；形态切换占用形态切换槽，且与已行动互斥。
- 同一艘船已有活动移动计划时返回 `MOVEMENT_ALREADY_SCHEDULED`；本回合已使用移动/行动槽返回 `ROUND_ACTION_SPENT`。
- 机甲近战事件在 Impact 阶段重新验证攻击者、目标存活与相邻距离；目标移动离开相邻范围则 Miss。
- BattleApplication 暴露 pending melee 查询；Presentation 不再在玩家点击近战后立即推进，而是加入 WEGO 计划并等待统一结算。
- 机甲变形、近战、戒备已有 Application 命令入口；正式 HUD 仍需把行动槽状态、射程提示、命中预览和冷却/维稳变化完整展示。


## 17. 行动力、维稳崩溃与敌方行动槽

- Runtime 移动准入使用稳定性调整后的行动力：玩家舰船基础 4、机甲基础 3、敌方单位使用其自身 movement；stability=2 时减 1，stability≤1 时为 0。
- Preview 与 Commit 使用同一行动力规则；Runtime 在 scheduleMove 再次校验，防止绕过 UI 提交超长路线。
- 未声明 legacy movement/stability 的通用 Runtime 单位不受原版行动力限制，避免把迁移规则泄漏给通用战斗单元测试/未来非 legacy host。
- RoundStart 对上一回合稳定性归零而 stunned 的单位执行停机回合：stunned 清除、stability 置 1，本回合移动/行动槽标记已用。
- Enemy Movement 计划与 Telegraph 攻击计划占用不同槽：移动后仍可锁定攻击；Telegraph 锁定后标记 enemy hasActed，避免同回合重复攻击。
- 重复 PlanEnemyMoves 在仍有活动路线时返回 MOVEMENT_ALREADY_SCHEDULED；已使用移动槽的敌人不会再次规划。
- 测试覆盖玩家稳定性行动力、通用单位兼容、敌方移动后 Telegraph、停机回合跳过。


## 18. 敌方视野与隐藏 Telegraph 信息边界

- Enemy attack eligibility 由敌方自身 vision + LOS 决定，不再错误地要求敌人同时处于玩家视野。
- Telegraph 计划可在玩家尚未发现敌人的情况下存在；玩家 Read Model 不暴露该敌人的 Ship、Telegraph、位置或技能信息。
- Runtime/Application 提供只返回布尔状态的 `hasLockedEnemyTelegraphs()`，使 UI 能启用统一结算而不读取隐藏计划。
- Application 的 `LockEnemyTelegraphs` / `ResolveEnemyTelegraphs` 命令结果不再携带计划详情、敌人 ID、技能 ID 或事件 ID；Presentation 只收到锁定/排程确认。
- 可见 Telegraph 只从 team Read Model 投影；状态栏只统计当前可见 Telegraph，不能泄漏隐藏计划数量。
- Telegraph 以敌方计划移动终点作为锁定攻击原点；Impact 时若移动被占位仲裁阻止、未到达锁定原点，则取消攻击并释放其未消耗资源。


## 19. 战场状态 HUD 与敌方情报卡

- Team Read Model 为当前可见敌方投影 hull/shield/stability/resources/movement/vision/legacyKind/alerted/stunned/guarding/Telegraph；不可见敌方不进入 live ships 列表。
- Ghost 保存最后目击时的 hull、stability、resources、legacyKind、alerted、位置和 BTU；隐藏期间这些数值保持旧快照，不随真实敌方状态变化。
- Presentation 通过 textContent/DOM 节点构建玩家状态卡、可见敌方卡和残影卡，不把敌方隐藏计划或未观察到的实时数值暴露给 UI。
- 玩家 HUD 显示船体、护盾、维稳、电荷/热量、行动力和本回合行动槽。
- Browser Smoke 检查目标、玩家 HUD、敌方情报 HUD 与 WEGO 计划/结算流程。



## 20. Formal product entry adapter

The formal `index.html` now boots `presentation/battle-product-entry.js`. This module is a Presentation adapter, not a second domain implementation.

- Session composition: legacy map/scenario generator → immutable Legacy Scenario DTO → `createLegacyBattleApplication` → BattleApplication.
- State reads: team-scoped immutable Read Model only.
- State writes: `dispatch(command)` only. Movement and skill previews use the Application's read-only preview methods.
- The legacy `main.js` gameplay loop and bundle must not be loaded in parallel with this entry. The old modules remain migration references until their behavior is reimplemented against Application commands.
- The separate `battle-app.html` remains a developer diagnostic surface; it must not become the formal launch page.
- Current supported player actions are limited to the commands implemented by the existing Runtime. This adapter does not imply that legacy weapons/projectiles or V3 Ready delivery are complete.

The first formal entry is an incremental migration seam. Keep the original visual shell, but replace each old state writer one capability at a time. Do not mirror old mutable state into the new Runtime.


## 21. Team-scoped CombatLog Read Model

- `BattleApplication.readForTeam(team)` now returns both the team-scoped Battle Read Model and a separate immutable `combatLog` projection.
- The projection is allowlist-based. It includes round lifecycle facts, friendly-origin actions, friendly damage dealt, sanitized damage received, and `enemy.telegraph.spotted` only when the Runtime recorded that the reader's team saw the enemy at lock time.
- The spotted-Telegraph record carries the locked target/coverage facts only for teams present in the immutable `visibleToTeams` snapshot. The projection never consults current Intel to retroactively reveal a historical event.
- Incoming damage entries deliberately omit attacker ID and enemy skill ID. Hidden-at-lock Telegraphs remain absent even if the enemy is discovered later; visible-at-lock Telegraphs remain valid historical facts even if the enemy later leaves vision.
- The formal product HUD renders only `view.combatLog`; it does not call unscoped `BattleApplication.read()` or inspect Runtime trace.
- Regression tests cover friendly Guard/movement, both-team spotted visibility, hidden-then-discovered redaction, and incoming damage without attacker identity.
- This remains a safe subset, not complete legacy log parity. Committed hostile movement is now projected through separate event-time observations (fully spotted, leaving vision, entering vision); enemy plans/paths, weapon launches/impacts, richer effect text, localization, and event grouping still require their own evidence and allowlist projection.

## 22. Planned movement origin and skill Impact validation

- Player movement is planned before a later skill action; preview uses the planned movement endpoint rather than the current pre-movement position.
- `_resolvePostMovementBTU` schedules the skill no earlier than the final movement segment. An explicitly earlier BTU is rejected with `ACTION_BEFORE_MOVEMENT`.
- The skill plan locks its expected origin. Blink locks the committed dash landing cell; ordinary skills lock the planned movement endpoint. BattleSim revalidates that locked origin at Impact.
- Tactical skill target admission uses grid Chebyshev distance against the skill's declared range; the same plan is used for preview and scheduled execution.
- Regression coverage includes out-of-range preview before movement, a valid target from the planned endpoint, resource settlement at Impact, and Blink Movement-before-Impact ordering.


## 23. 正式入口切换与旧版回退隔离

- `index.html` 已由正式 `battle-product-entry.js` 创建 BattleApplication，所有战斗输入走 Facade，HUD 使用 team-scoped Read Model。
- `legacy.html` 保留旧版 `bundle.js` 入口，仅作为回退/对照；正式页面不再加载旧 bundle。
- `battle-app.html` 是 Application 调试/原型视图；`run.bat --debug` 与 `--app` 均打开该页面，避免旧 `battle.html` Demo 成为调试权威。
- CI 分别运行 product、legacy、Application prototype 三种 Browser Smoke。它们不替代 Windows GUI/L6 或 V3 真实闭环验收。
- 正式 HUD 显示玩家行动槽、可见敌方状态和最后目击残影；Ghost 数值只来自最后目击快照，不跟随隐藏敌方实时变化。

## 24. WEGO 回合锁定与完整回合推进

- Runtime 增加 `Planning / Locked / Resolving / Terminal` 回合阶段。
- 玩家/敌方移动、技能、近战、戒备、形态切换与 Telegraph 锁定只允许在 Planning 阶段提交。
- `CommitRound` 锁定双方计划；锁定后不接受新的计划或取消。
- Application 公开 `hasPendingRoundResolution()`；正式 UI 只有锁定后才启用统一结算。
- Resolve 阶段处理移动、Launch、Impact、固定 Pulse；最后一个 Pulse 后排程 RoundStart。
- RoundStart 完成旧回合事件后重置行动槽、处理 stunned 停机回合、地形资源回复和过热，再开放下一回合 Planning。
- 没有玩家行动或敌方 Telegraph 的回合仍可完整推进到 RoundStart；不能再依赖“存在 pending action”判断是否可以结束回合。
- Application 的 Resolve/Advance 兼容旧测试调用：若尚未显式 CommitRound，会先锁定计划；正式 UI 始终显式 CommitRound。


## 25. 禁止本地伪造 V3 Tick / Ready

- 移除 Runtime 无 V3 端口时的本地 `_requestTick` fallback；无端口时不申请 V3 Tick，也不根据本地 `readySkills` 伪造 V3 运行资格。
- 删除 Pulse Accepted → 自动 `scheduleSkill` 的映射。Accepted 只扣 K 并提交 V3 Tick 结果到 Space Inbox；Ready 事实只作为数据记录，不自动释放战术技能。
- Runtime 的 V3 Tick eligibility 必须由显式 port 的 `isEligible(shipId)` 决定；未配置端口时所有 V3 脉冲均跳过。
- `resolveUnknownTick(requestId)` 使用原 RequestId 对账；只有 Accepted/Rejected 明确结果才能解除 Unknown 屏障，Accepted 进入 Inbox 后才允许继续逻辑时间。
- 正式 HUD 明确显示 `V3 World 未连接 · 战术离线演练`；不把当前 Space-only 战术演练伪装成 V3 已连接。
- 现有 V3 Web Demo 单例 API 不满足每船独立 World、RequestId 持久幂等、Inbox/恢复和 HostBinding 契约，因此禁止把它接入正式战斗作为替代品。
