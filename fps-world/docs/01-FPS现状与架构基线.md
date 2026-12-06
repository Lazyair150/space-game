# FPS 现状与架构基线

状态：源码盘点基线 v1.1（2026-12-06）
核查对象：v3/event-model-contract 分支中的 fps-world 与 V3 文档。后续实施前必须重新核对文件和分支 HEAD。

## 1. 当前体验

FPS World 是浏览器运行的俯视角实时战斗原型。玩家在一个有限平面场景中移动、瞄准和射击；敌人生成、追击并接触伤害。页面侧栏显示任务、资源区/工作台、两项技能订单、调度器和逐提交资源观察。

它现在具备第一条可玩的跨模块循环：战斗击杀与 V3 Delivered 共同推进任务；玩家从资源补给站把 Jar/液体转入不同工作台；Main/Secondary 分别支撑不同订单类型；Monitor 求解、Scheduler 推进 Execution；只有 Delivered 才释放技能；任务完成后解锁第二技能槽和光束技能石。

仍未完成：存档持久化、任务失败/退出条件、远程敌人/掩体、后续任务链、正式 V3 Host API facade、真实桌面 GUI 验收。

## 2. 文件职责

| 文件 | 当前职责 | 后续约束 |
|---|---|---|
| GameSession.cs | 创建 World/Workbench、资源生成、Monitor、订单启动、Scheduler Tick、观察 Execution 并投影 DTO | 迁移到正式宿主 API；不得继续扩张为所有游戏系统的总控制器 |
| Program.cs | ASP.NET Core 服务、静态文件和简单 HTTP API | 仅作为宿主传输入口；命令校验和错误语义应委托应用服务 |
| SmokeTest.cs | 对真实 Core 执行路径做集成冒烟 | 扩充规则边界与宿主 API 测试，不替代 GUI 验收 |
| wwwroot/game.js | 输入、模拟、敌人、弹丸、技能预览/效果、API 轮询、绘制 | 拆分模块；不得持有 V3 领域状态的第二份权威副本 |
| wwwroot/index.html | 页面结构与 HUD 面板 | 结构语义化、支持键盘与窄屏 |
| wwwroot/style.css | 页面视觉样式 | 统一组件状态与响应式规则 |

## 3. 当前 HTTP 边界

当前路由：

- GET /api/state：返回 GameSession 投影状态。
- POST /api/tick：推进一个宿主 Tick。
- POST /api/reset：重置宿主会话。
- POST /api/skills/{id}/start：请求启动技能订单，携带目标坐标。

当前服务绑定本机 127.0.0.1:5090。HTTP API 是 FPS 当前内部接口，不是已稳定发布的 V3 公共 API。

## 4. 当前技能闭环的真实含义

- 订单需求是一个目标 JarType 的计数需求。
- Monitor 的 Feasible 只代表基于当前观察状态可行，不代表资源已锁定。
- StartSkill 最终通过 Scheduler.TryStart 重新求解并创建 Execution。
- Scheduler.Tick 推进实际执行。
- Execution.Delivered 是宿主触发 SkillReleased 的唯一成功条件。
- Execution.Aborted 不释放技能。
- 当前代码在释放技能后替换该技能的 OrderDemand 和 Monitor，继续等待下一轮资源。

当前技能目标坐标由 FPS 存在 SkillRuntime 中；技能半径、宽度、长度、伤害是宿主表现参数。V3 只处理 Jar/液体/工作台/订单执行，不理解伤害和技能语义。

## 5. 已有功能 / 未有功能

### 已在源码中出现

- WASD 移动、鼠标瞄准、Space 基础射击。
- 追猎者/疾行者/重装者三种敌人，具备不同速度、生命、接触伤害和轮廓；玩家生命值与装甲重启。
- 资源周期生成到 V3 Resource 区；玩家在地图补给站按 E，转移 Jar/液体到指定工作台。
- Pulse 使用 OrderType.A / Main 工作台产出方形 Jar；Beam 使用 OrderType.B / Secondary 工作台产出长形 Jar。
- 技能覆盖预览，包含圆半径和光束宽度/长度。
- V3 CommitId/WorldVersion、提交后资源快照、Jar 类型/占用、液体预留、队列和 Delivered 产物观察；历史游标只读，不回退世界时间。
- 第一条任务“补给线试炼”：5 次 FPS 击杀 + 一次 Pulse Delivered，奖励解锁 Beam 技能石和第二技能槽（GameSession 内存态）。
- 只有 Delivered 触发技能效果。

### 当前不能宣称已有

- FPS 经由 Contracts/Runtime 正式 API 接入。
- 持久化存档、任务失败/退出条件和多任务链。
- 正式 V3 Host API facade；当前 FPS 仍直接引用 V3 Core。
- 技能石/技能槽目前是 Host 成长状态，不是 V3 Core Resource，也尚无独立库存物品对象。
- 多玩家、网络同步、持久化存档、断线恢复。
- 真实 GUI 全流程验收。
- 跨会话持久化事件历史；当前只在 GameSession 内保留最近的提交观察帧。
- 任何尚未在当前分支代码和测试中找到证据的功能。

## 6. 目标架构建议

目标依赖方向：

FPS Presentation → FPS Application/Host → V3 Host API → V3 Core

- Core 只保留领域对象和规则。
- Host API 由 V3 仓库内部定义并测试，负责稳定地暴露创建会话、命令、推进、快照和观察。
- FPS Application 负责将玩家意图转换为 V3 命令，管理 UI 会话、选择状态和表现事件。
- Presentation 负责绘制和交互，不直接调用 Core。
- 不在 FPS 里复制 Monitor、Planner、Scheduler 或 Execution 状态机。

在 V3 Host API 尚未存在并通过契约测试前，当前直接引用 Core 的代码可以作为迁移基线，但新增玩法不得继续把 Core 内部类型扩散到浏览器 DTO 和 UI。

## 7. 架构迁移的决策门

在写 API 前，先由 V3 设计回答：

1. API 暴露的是命令、领域快照、提交事实，还是执行过程对象？
2. 命令结果如何区分参数拒绝、领域规则拒绝、世界故障和宿主错误？
3. 如何确保观察回调只读、不可重入写入，且观察者异常不影响提交？
4. 如何保证快照一致、集合不可变、句柄稳定？
5. 线程归属和宿主显式 Tick 的契约是什么？
6. 哪些状态是 Core 的事实，哪些只是 Host 的 UI 投影？
7. API 版本如何演进，如何由测试证明兼容？

这些问题必须与 V3 的 Commit/Transition/Observation 设计一致；不得复制另一套命令或事件模型。