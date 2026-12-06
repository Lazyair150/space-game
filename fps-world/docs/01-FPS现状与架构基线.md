# FPS 现状与架构基线

状态：源码盘点基线 v2.0（2026-12-06）
分支：`v3/event-model-contract`
本文件描述当前源码已实现的状态；计划、实验与未验收事项单独标注。

## 1. 当前体验

FPS World 是浏览器运行的俯视角实时战斗原型。外层有玩家移动、鼠标瞄准、基础射击、敌人生成追击、接触伤害和生命值。角色内部有独立 V3 World，负责资源、Workbench、Order、Monitor、Scheduler、Execution、Delivered 和 Commit 观察。

玩家按 I 打开内功界面，不需要走到地图某个位置管理资源。地图上已移除资源补给站与工作台设施绘制和距离交互。Main / Secondary 是角色内层 World 的功法槽位。

当前可验证闭环：角色内生 Jar/内元 → 玩家转移到功法 Workbench → Monitor 判定订单可行 → Scheduler 启动 Execution → V3 锁定/预留/操作/Delivered → Host 创建持续技能效果实例。

## 2. 文件职责

| 文件 | 当前职责 | 约束 |
|---|---|---|
| GameSession.cs | 每个会话创建独立 V3 World；生产资源；持有技能订单与 Monitor；推进 Scheduler；创建并推进持续效果实例；投影状态 | 不复制 V3 规则；FPS 效果配置与 Core 领域状态分开 |
| Program.cs | ASP.NET Core 服务、静态文件和 HTTP API | 只作为宿主传输入口 |
| SmokeTest.cs | 对真实 Core 路径和效果生命周期做集成冒烟 | 不替代 GUI 验收 |
| wwwroot/game.js | 输入、地图、敌人、弹丸、预览、效果表现、状态轮询 | 不持有 V3 资源账本；效果剩余 Tick 来自 Host |
| wwwroot/index.html | HUD、内功资源面板、功法面板、技能卡片、提交观察 | 不再提供地图设施交互 |
| wwwroot/style.css | 页面视觉与响应式样式 | 清理已废止地图设施的遗留样式 |

## 3. 当前 HTTP 边界

- GET /api/state：返回 GameSession 投影状态，包括 V3 资源、功法槽、技能状态、事件、Commit 帧和 ActiveSkillEffects。
- POST /api/tick：推进一个 Host Tick。
- POST /api/reset：重置会话。
- POST /api/skills/{id}/start：提交技能订单启动请求和冻结目标上下文。
- POST /api/resources/jars/transfer：通过 V3 World 转移 Jar。
- POST /api/resources/liquid/transfer：通过 V3 World 转移一份液体。
- POST /api/workbenches/{slot}/attach|detach：通过 V3 World 改变功法槽装配。

当前 HTTP API 是 FPS 原型的内部宿主接口，不是稳定发布的 V3 公共 API。

## 4. 内层角色 World

- 每个 GameSession 为当前玩家角色创建一个 V3 World；当前游戏原型只有一个玩家角色。
- 角色资源区在游戏层只有 Jar 槽与单液体槽；当前默认 Ranger 构筑激活阳液（20 Host Tick）与火属性圆形空 Jar（20 Host Tick），Storm 构筑激活阴液。所有库存变更通过 V3 World 命令提交。
- V3 普通 Resource Zone 已支持 Yin / Yang 同区并存、按液种库存/可用量/预留量、按液种转移与移除、提交后快照。Workbench 仍按单液种规格。
- ModelState / ModelPlanner 已支持逐液种 Resource 库存与路线液种选择；测试覆盖 Yin 订单转入 Yin Main Workbench，Yang 保留在 Resource。Route B 的同订单双液流分配仍未实现。
- 角色阴阳/元素属性与生产周期仍由 FPS Host 提供；当前 Core `JarType` 只表达 Shape + Liquid，元素身份尚未成为独立领域字段。
- Workbench 实例代表角色可用的功法能力；Main / Secondary 是内层槽位，不是地图建筑。
- 当前两个 Workbench 实例在启动时预置；“学习/解锁新功法”的成长流程尚未实现，当前只有实例装配/卸载。
- OrderDemand 目前表达目标 JarType 与数量；目标坐标、范围、伤害和持续时间属于 Host 上下文。

## 5. 持续技能效果

- Delivered 是创建效果实例的唯一授权。
- GameSession 在 Delivered 时创建 ActiveSkillEffectDto，含唯一 ID、ReleaseEventId、持续 Tick、目标位置、范围/宽度/长度和伤害配置。
- GameSession.Tick 推进 RemainingTicks；效果在到期时从 ActiveSkillEffects 移除并记录结束事件。
- 脉冲持续 30 Tick，光束持续 20 Tick。
- 浏览器根据 Host 返回的剩余 Tick 执行周期性伤害表现；敌人位置与生命仍在浏览器端模拟，当前并非服务器权威战斗模拟。

## 6. V3 执行链

- Monitor Feasible 是只读可行性预测，不代表资源已锁定。
- 启动最终通过 Scheduler.TryStart 对当前 World 重新求解。
- Scheduler.Tick 推进 Execution。
- Execution 处理 Jar 锁定、液体预留、工作台队列与交付。
- Delivered 创建唯一外层效果；Aborted / Failed / 启动拒绝不创建。
- WorldCommitRecord 与提交后快照仅用于只读观察，不支持恢复、回滚或倒带。

## 7. 当前已验证与未验证

### CI 已验证（当前 `f7ce049`）
- V3 Core CI：Build 与 Test 成功。
- FPS Integration：Build 与 Smoke Test 成功。
- JavaScript `node --check` 成功。
- HTTP Host Smoke Test 成功。
- Smoke Test 覆盖 Delivered 持续效果创建与 30 Tick 到期，以及现有资源/功法装配与执行链。

### 本轮已实现（等待 CI 与 GUI 验收）
- 新会话默认停留在战前构筑阶段，Host Tick 不推进；`POST /api/launch` 接收角色、Main/Secondary 配置和技能快捷栏，并按选择重新初始化 V3 World。
- 已加入三个角色配置，角色选择改变元素 Jar 形状与唯一激活液种。
- 角色液体生产改为单一激活液种；HUD 不再将阴液/阳液显示成两个并行库存。
- V3 成功新增 Jar 后发出 `JarProduced` 事实，浏览器据此绘制弹珠生成表现。

### 尚未验收
- 真实桌面浏览器 GUI 全流程，包括 I 内功界面、资源转移、功法装配、技能预览、持续效果和战斗同时运行。
- 多角色各自拥有 World。
- 阴阳双液种同时储存、分别预留和混合。
- Workbench 学习/解锁/修炼进度。
- 服务器权威敌人模拟、存档、跨会话持续效果。
- 正式 V3 Host API facade；FPS 当前仍直接引用 Core。

## 8. 架构约束

- 不在 FPS 复制 Jar、Liquid、Workbench、Order、Monitor、Scheduler 或 Execution 的规则。
- 外层 FPS 状态与内层 V3 World 状态明确分开。
- 持续效果的生命周期由 Host Tick 维护，浏览器只按 Host 返回的剩余 Tick 表现。
- 不把 Host 的阴阳先天属性、伤害或持续效果冒充成 Core 已实现语义。
- 新增机制先确认语义归属，再增加代码和测试。
