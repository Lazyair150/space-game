# Design Note 0004：V3 当前交付范围保留固定四位置模型

- 状态：Accepted for current V3 delivery scope
- 日期：2026-12-06
- 范围：JarSystem.V3.Core 的 World / Model / Planner / Execution

## 背景

当前 World 拥有固定四个 Zone 位置：Resource、Main、Secondary、Order。Route A 使用 Resource → Main → Order；Route B 使用 Resource → Main → Secondary → Order。Main 与 Secondary 是永久存在的 Workbench 槽位，Workbench 实例可以运行期装配和卸载。

WorkbenchId 标识 Workbench 实例；ZoneIndex 标识固定路线中的位置；Zone.Generation 标识某个槽位的装配轮次。三者语义不同。ModelState 以四个位置建立有限状态空间，ModelBoundary 同时携带 From/To WorkbenchId。Execution 在放闸时核验 WorkbenchId 仍装配于计划期望的位置；活动 Execution 对经过的工作台槽位建立依赖，阻止其在执行期间被卸载或替换。Scheduler 对当前已装配 Workbench 实例遍历队列。

## 决策

当前 V3 交付版本保留固定四位置模型，不把 Workbench 扩展为任意数量、可自由连边的通用节点图。

- ZoneIndex 继续表示 Resource/Main/Secondary/Order 的路线位置，不代表 Workbench 身份。
- WorkbenchId 是实例稳定身份；Workbench 可以在 Main/Secondary 槽位间卸载、重新装配。
- SlotGeneration 用于区分同一槽位的装配轮次。
- ModelState 的四位置索引和 Route A/B 不因 Workbench 实例身份化而改写。
- ModelBoundary 必须携带涉及的 WorkbenchId；执行时不得把旧计划静默应用到新 Workbench。
- Commit Observation 与 Runtime Snapshot 必须暴露足够的 WorkbenchId 信息，让消费者区分槽位与实例。

## 后果

### 正面
- 保留现有 Route A/B、ModelPlanner 和 Execution 的有限状态空间，不引入未经需求证明的任意拓扑复杂度。
- 可以独立替换工作台实例，同时保持资源区、订单区和路线语义稳定。
- ZoneIndex 与 WorkbenchId 分层，避免把实例身份错误地绑定到 Main/Secondary 名称。

### 限制
- 当前只支持两个 Workbench 槽位；不支持任意数量 Workbench 同时参与同一条订单路线。
- 不支持多台 Workbench 同时占据一个 Zone。
- 若未来需要动态增加路线节点、并行工作台或可编辑拓扑，必须另立设计决策并同步迁移 ModelState、ModelBoundary、Planner、Execution、Scheduler、Observation 和 Web/宿主投影。

## 验收依据

- WorkbenchIdentityTests：身份与槽位 Generation 解耦、卸载/重装保持身份。
- WorkbenchRouteIdentityTests：ModelBoundary 携带已装配 WorkbenchId。
- WorldSlotCommandTests：活动 Execution 依赖阻止卸载，Abort 后可卸载。
- WorkbenchSlotTests / WorkbenchResourceTests：卸载保留资源、重新装配恢复资源。
- WB-002：Commit Observation 通过 WorkbenchId 识别当前实例和队列归属。
