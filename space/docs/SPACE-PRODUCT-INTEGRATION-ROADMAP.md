# Space 产品级 V3 融合交付路线图

> 状态：实施主路线，尚未代表功能完成。  
> 目标：用户从正式启动入口进入后，玩到保留原版 Space 核心玩法与体验、由 Space × V3 新架构驱动的完整游戏。  
> 适用分支：feature/space-battle-integration  
> 硬边界：所有实施限定在 space/；不得修改 v3/ 下任何代码、接口、规则、数据模型、文档或语义。

## 0. 最终交付定义

本项目的交付物不是 battle.html 技术演示，也不是一组彼此独立的内核模块。最终交付必须满足：

1. 用户通过 space/run.bat（以及受支持的 npm start）启动正式游戏，默认打开正式入口 space/index.html。
2. 正式入口保留原版 Space 已有的视觉识别、战场、任务、单位信息、技能栏、操作、战斗记录、图鉴/说明和胜负流程；迁移期间不得静默删除功能。
3. 正式游戏的战斗状态与战斗结果由新 Space Battle Runtime 及其领域服务驱动。旧原型不得继续作为第二套可写战斗权威。
4. V3 继续作为唯一规则 Core，拥有自己的 World、Order、资源与 Tick 内部执行权威。Space 通过既有公开契约和 Adapter 协调，不复制 V3 资源账本，不在 Space 重写 V3 规则。
5. 玩家能从战前配置进入战斗，进行移动、武器/技能行动、敌方响应、系统脉冲与 V3 订单交付，完成胜负结算；必要的功能可以分阶段开放，但未开放项必须明确标识，不能伪装成已完成。
6. 存档/恢复、异常对账、重复请求防护、回放和确定性测试达到发布门槛。
7. UI 只发送命令并展示投影，不直接修改 Runtime 或 V3 权威状态。
8. battle.html 保留为开发调试与 Runtime 可视化工具，不再作为正式产品入口或替代原版游戏的独立玩法版本。

## 1. 当前基线与事实

以本分支当前代码和文档为准，不沿用过时审计结论：

- 正式产品入口 space/index.html 已切换为 src/presentation/battle-product-entry.js，由 BattleApplication 创建唯一战斗会话；旧场景生成器只提供场景 DTO，不再启动旧 bundle 战斗循环。
- space/battle.html 保留为独立诊断/Runtime 验证页面，不是正式产品入口；不得让它或旧 bundle 与 BattleApplication 同时写入战斗状态。
- 当前文档记录第一批确定性缺陷已经修复：同 BTU 因果阶段倒退、批次异常丢失、同刻效果快照、技能射程复检、Ready 重复释放、Unknown 屏障、末脉冲回合边界、区间容量峰值仲裁、Adapter RequestId/响应正文、构建与 Smoke 门禁。
- BattleRuntime 已把 Timeline、Pulse/K、Combat、Action、Resources、ShipAssembly、Movement、Intel 与 V3 adapter port 接到同一 BTU 时钟；BattleApplication 提供命令入口与阵营范围 Read Model。
- 当前仍未完成的关键产品缺口：完整技能内容迁移、敌方计划/攻击的完整事件时点可见性、主动防御的手动响应 UI 与资源成本配置、暂停/返回机库/完整会话生命周期、真实 V3 Ready/Inbox 闭环、奖励实际结算与持久化恢复、正式入口 GUI 验收仍有缺口。弹体飞行/碰撞/制导/主动拦截、事件时点可见性与画布结果标记、Mission Objective sequence、Mission Outcome 和 mission reward manifest 已形成首个确定性切片；分支提交 `141440784cbc4faa4e18b57424f8f3ea79f8cebd` 已通过 Space CI Run #1043（单元/架构/内容/构建检查与 headless Chromium smoke）。
- 真实 V3 跨进程幂等恢复存在外部契约限制：当前 V3 没有可证明请求已接受/已完成的 RequestId 查询端点。不得在 Space 侧假装已经解决，也不得擅自改变 V3。必须制定仅使用既有公开契约的可恢复策略；若契约无法提供证明，则明确将其列为发布阻断条件或要求用户另行批准未来 V3 契约变更，不得自行实施。

最新自动化证据：Space CI Run #1043 对提交 `141440784cbc4faa4e18b57424f8f3ea79f8cebd` 全部通过，覆盖 `npm test`（含 mission reward manifest）、架构检查、内容检查、构建校验，以及正式产品入口、经典入口和 Battle Application 的 headless Chromium smoke。该证据不替代手动桌面/移动 GUI 验收，也不关闭 V3 Gate E。以上状态必须在每次路线更新时以代码、测试和 CI 证据重新核验。文档记录不等于功能通过。

## 2. 产品与架构原则

### 2.1 原版产品连续性

原版 Space 是产品功能和玩家体验基线，不是要求保留旧代码架构。需要保留的是玩家可见能力、游戏内容、交互意图、任务目标、关卡语义和经过验证的玩法规则。内部实现可以重写。

任何功能迁移都必须有：
- 原版行为说明；
- 新领域模型归属；
- 新命令与结果投影；
- 单元/集成测试；
- GUI 验收步骤；
- 迁移状态（未分析 / 已分析 / 已实现 / 已验证 / 暂缓 / 删除且获批准）。

### 2.2 单一权威状态

- Space Battle Domain：Ship 战场状态、位置、地形、视野、Projectile、PersistentEffect、敌方意图、战术技能效果、战斗任务和胜负。
- Battle Runtime：唯一逻辑时钟、事件队列、因果阶段、批次、回合、K/脉冲协调、跨系统屏障。
- V3：World、Order、V3 资源、Tick 内部规则和执行结果。
- Application Layer：命令准入、用例编排、查询投影，不持有第二份业务状态。
- Presentation：输入、动画、HUD 和可视化，只读投影并发出命令。
- Persistence：保存各权威领域的身份、版本、检查点与对账记录；不另造业务规则。

### 2.3 产品与调试入口分离

- index.html 是正式产品入口。
- battle.html 是开发诊断入口，可以显示 BTU、CausalPhase、Batch、Event Queue、K、Pulse、RequestId、Inbox、Action、Reservation、Projectile 等调试信息。
- 两个入口可以共享同一 Runtime 与 Domain，不得各自实现一套战斗规则。
- run.bat 默认打开 index.html；可提供显式参数打开 battle.html 调试页。

### 2.4 先迁移垂直闭环，再迁移所有内容

不一次性把所有旧功能搬完再启动。先让原版 UI 的一条完整核心流程使用新 Runtime，再逐组迁移功能。每个阶段都保持可运行、可回归。

## 3. 目标架构

逻辑依赖方向：

Presentation (原版 HUD / Canvas / 操作)
  -> Space Application Commands & Read Models
  -> BattleRuntime
  -> Space Domain Services
  -> V3 Adapter (仅公开契约边界)
  -> JarSystem V3 (独立权威)

BattleRuntime 协调：
- BattleClock / Round State；
- Timeline / CausalPhase / ResolutionBatch；
- WEGO Plan Lock；
- Movement / Action / Weapon / Projectile；
- Skill Release Admission；
- Reaction / Defense；
- Resource & Capability Reservation；
- Pulse / K / V3 Tick Request；
- Inbox / Result Reconciliation；
- Terminal Resolution；
- Checkpoint / Replay hooks。

Runtime 不直接实现领域规则；各领域服务不自行推进全局 BTU。V3 不读取 Space 战场类型或 BTU。

## 4. 分阶段实施路线

每一阶段必须形成代码、测试、文档和可运行验收，不得只新增骨架。

### Phase 0 — 基线冻结与产品盘点

目标：确定原版产品到底有哪些行为，避免再次丢失。

任务：
1. 记录当前分支 HEAD、工作树、入口、构建产物和所有测试命令。
2. 盘点 index.html、style.css、src/、docs/WORLD.md、SPACE.md、技能/地形/任务数据。
3. 对原版每个玩家可见功能建立唯一 Feature ID。
4. 为每项功能记录：入口控件、输入命令、状态字段、规则实现、渲染位置、胜负/任务影响、现有测试、依赖。
5. 对旧 bundle 与源码确认生成关系；bundle 只作为构建产物，不手工编辑。
6. 为现有原版建立可重复的截图与流程基线。
7. 标记旧原型中哪些规则可保留、哪些属于实现偶然行为、哪些尚需设计决策。
8. 标记用户明确不允许丢失的内容；任何删除必须单独列出理由和批准状态。

完成门槛：
- 功能清单覆盖正式入口的所有交互和展示区；
- 每个 Feature ID 都有迁移归属；
- 原版可从干净 checkout 构建并启动；
- 现有行为基线可复现。

### Phase 1 — Application Boundary 与双入口共享 Runtime

目标：先建立原版 UI 与新 Runtime 的连接层，不立即重写所有 UI。

任务：
1. 建立 BattleApplication / BattleSession Facade，作为 UI 唯一命令入口。
2. 定义命令：StartBattle、SubmitPlan、MoveShip、PrepareWeapon、LaunchWeapon、RequestSkillOrder、ReleaseReadySkill、EndPlanning、PausePresentation、ResumePresentation、ReturnToHangar 等；具体命令按现有玩法核实。
3. 定义只读 Read Models：BattleView、ShipView、TerrainView、TaskView、SkillView、CombatLogView、TurnView、V3DeliveryView。
4. UI 不得直接 import BattleSim 内部状态对象，不得直接写 ship.hp、position、resources、readySkills 等权威字段。
5. 定义命令结果：Accepted / Rejected / Blocked / Pending / Failed，并携带稳定错误码和可展示信息。
6. 将 battle.html 改为调用相同 BattleApplication/Runtime 的 Debug Presentation，不再自己拥有初始化规则。
7. 保持 index.html 原有布局，先接入只读投影和一个最小命令，再逐步替换旧命令处理器。
8. 建立旧 UI → Application Command 的事件适配表。
9. 定义订阅/刷新机制，防止每帧重复触发命令或重建权威状态。
10. 明确暂停只暂停 Presentation/玩家输入或按战斗规则冻结的部分；不得通过 setInterval 或渲染帧推进 BTU。

完成门槛：
- 两个入口显示同一场 BattleSession 的状态；
- 对同一 BattleSession，任一入口发出命令后另一入口可观察到更新；
- UI 不直接修改权威状态；
- 关闭/重开调试页不重置战斗；
- index.html 仍保留原版视觉布局。

### Phase 2 — 核心战斗垂直切片接回原版

目标：在 index.html 中完成第一条真正由新 Runtime 驱动的可玩流程。

首条垂直切片建议：
1. 从原版关卡/任务数据创建 BattleSession。
2. 初始化玩家船、敌方船、地图、障碍、出生点。
3. 玩家选择一个单位并规划移动。
4. 移动通过 MovementPlan/Runtime 排程，按 BTU 段提交位置。
5. 敌方意图由 Space AI 产生并在 UI 中 Telegraph。
6. 玩家规划一个基础武器攻击。
7. 武器准备、发射提交、弹体独立生命周期、命中结算由 Runtime 驱动。
8. 同刻效果经共同快照批次提交。
9. 敌方响应、伤害、摧毁与终局进入统一时间线。
10. 战斗记录来自权威事件/事实，不由 UI 拼凑。
11. HUD 的位置、HP、护盾、状态、意图、任务进度均来自 Read Model。
12. 完成一局可胜可负的短战斗。

禁止做法：
- 不允许保留旧回合函数和新 Runtime 同时修改同一艘船；
- 不允许用旧 bundle 的隐藏状态修补 Runtime 结果；
- 不允许仅在 UI 层模拟移动/伤害；
- 不允许把 demo 的固定 A/B 数据当作正式关卡数据。

完成门槛：
- 正式 index.html 启动并可玩；
- 至少一个原版真实场景使用新 Runtime；
- 同一规则只有一个写入者；
- 同一场战斗的 Debug 页面与正式 UI 状态一致；
- 关键流程有 L2/L4 自动化测试和 L6 GUI 证据。

### Phase 3 — 原版功能迁移：地图、地形、视野与任务

目标：恢复原版完整战术空间与任务体验。

任务：
1. 地图生成器、地图种子、地图元数据进入 Space Domain；地图生成不依赖 UI。
2. Terrain 定义通行、阻挡、资源回复、地形改造和视觉标签。
3. Movement 使用统一空间规则：可达性、占格、路径、同时到达冲突、对向通过、障碍和地形效果。
4. Geometry 统一射程、视线、圆形/光束覆盖、预览与实际结算。
5. Vision 统一可见、已探索、残影、敌方独立视野和信息隐藏。
6. Enemy Intent 是权威战术事实，UI 只展示 Telegraph；意图锁定时点和失效条件明确。
7. Task/Objective 由领域事件驱动，不能只由 UI 点击或日志文本更新。
8. 地砖扫描/图例/图鉴从统一内容数据读取。
9. 原版蜿蜒主脊、资源站、货箱、舱壁、熔痕、格栅、冷却液等地图语义逐项迁移并测试。
10. 地形变化与回合回复由统一规则事件结算，禁止渲染层或 UI 自己扣加资源。

完成门槛：
- 原版地图结构和任务可复现；
- 预览与真实射程/覆盖一致；
- 视野不会泄漏隐藏敌情；
- 移动/攻击/地形效果均由 Domain + Runtime 提交；
- 任务进度可从事件日志重建。

### Phase 4 — 原版战术技能与玩家操作迁移

目标：保留原版技能卡和操作体验，替换底层释放机制。

任务：
1. 建立技能内容定义与版本：SkillId、类别、目标模式、范围、形状、消耗/需求、效果、冷却/次数、V3 订单映射（仅需要 V3 的技能）。
2. 将原版电弧、火焰喷射、电磁脉冲、雷暴、位移、燃烧弹、熔核炮、泄压、激光刀等逐项纳入内容表；逐项核实旧规则和设计意图。
3. 技能预览与结算共享同一几何/目标解析结果，避免视觉命中与实际命中不一致。
4. 区分普通 Space 战术技能与需要 V3 Order/Ready 的技能；不得所有技能强行映射为 V3 订单。
5. V3 相关技能：Space 校验目标和释放权限 → Adapter 提交 V3 Order 请求 → V3 自己推进 → Ready 结果进入 Inbox → Space 再验证目标/射程/状态/窗口 → 玩家/计划明确释放 → EffectBatch 结算。
6. Ready 不是释放；订单 Accepted 不是 Ready；请求超时不是 Rejected。
7. Ready 消费与技能释放幂等，不能重复排程。
8. 保留技能栏、目标预览、费用提示、禁用原因、操作键和战斗日志。
9. 母舰/机甲形态切换、激光刀、戒备等操作映射到明确命令和 Action Phase。
10. 敌方武器与玩家技能使用可共享的效果结算原语，但不同内容规则必须显式定义。

完成门槛：
- 原版技能逐项有内容、映射、测试和 GUI 验收；
- 预览/实际结算同源；
- V3 Ready 与 Space 释放分离；
- 不能通过 UI 本地直接扣除 V3 资源或伪造 Ready。

### Phase 5 — 飞船装配、能力、资源与 V3 World 生命周期

目标：让战前装配和 V3 World 与战斗中的船舶能力保持一致。

任务：
1. 战前装配 UI 读取 ShipAssembly/Capability Profile，不另存一套能力数值。
2. 槽位、组件定义、实例、能力契约、Provision、运行状态和版本指纹分离。
3. 组件组合、提供者选择、降级、失效和未知状态有明确策略。
4. 船体、护盾、武器、推进、侦测、防御等能力从装配推导，不能在 UI 和 Runtime 分别硬编码。
5. V3 World 身份与 ShipId、OwnerId、HostBinding 分离。
6. 初始化/装载时验证 Space 配置与 V3 World 的兼容性；映射只在 Adapter/Mapping 层。
7. World Active/Quiescing/Frozen/Archived 生命周期由 Space 协调，V3 状态仍由 V3 权威决定；Space 不私自清空 World。
8. 飞船摧毁时禁止新 Tick；已接受 Tick 必须完成/对账；World 不因 Ship Destroyed 被静默删除。
9. 修理、换船、World 转移、Fork、Recovery 的身份语义按既有设计文档执行。
10. 不把旧版电荷/热量数值未经归属分析就直接复制成 V3 资源；先判定是 Space 战术资源还是 V3 World 资源。

完成门槛：
- 装配 UI、Runtime 能力 Profile、V3 映射一致；
- 无重复资源权威；
- 船舶损伤可正确改变声明依赖的能力；
- World 与船舶生命周期可测试、可恢复。

### Phase 6 — WEGO、敌方 AI、反应与完整战斗流程

目标：让原版的单方回合体验迁移为已讨论的 WEGO/BTU 运行模型，同时保留可理解的玩家交互。

任务：
1. 玩家与敌方计划采用统一计划模型；阵营差异只来自控制器，不来自调度优先权。
2. 玩家计划预览、锁定和结算状态明确。
3. 敌方 AI 只生成计划，不直接移动或伤害；由 Runtime 统一执行。
4. 原版 Telegraph 规则迁移为计划公开/锁定机制，保留玩家反应窗口。
5. 固定 BTU 回合、K 锁定、系统脉冲、Tick 逻辑屏障按已确认基线实现。
6. 时间参数仍未冻结的内容（回合长度、脉冲间隔/偏移/总数、速度影响）必须先完成设计决策，不得由实现者随意填数字。
7. 行动阶段、组件占用、资源预留、效果节点和中断规则统一。
8. 反应行动有预授权、时间成本、能力占用和非递归边界。
9. 同刻攻击、技能、防御、地形变化和终局按 ResolutionBatch 共同快照/统一提交。
10. 跨回合持续行动保留已提交事实；K 每回合重新计算，不结转。
11. 飞船 Disabled/Destroyed 与 Battle Terminal 分离。
12. 暂停、继续、返回菜单和重新进入战斗不得残留旧 overlay、事件、订阅或 BattleSession。

完成门槛：
- 双方计划统一结算；
- AI 不绕过 Runtime；
- K/Tick/Ready/反应/攻击时间线确定；
- 跨回合与摧毁测试通过；
- 完整战斗可胜可负。

### Phase 7 — V3 真实闭环、Inbox、恢复与持久化

目标：从本地预解析演示升级到可依赖的 V3 交付链路。

任务：
1. 逐项核对 Adapter 使用的 V3 公开契约，禁止依赖内部实现或猜测接口。
2. 固定 RequestId、OrderId、WorldId、ShipId、OwnerId 关联模型。
3. 明确请求提交前、V3 接受后、结果生成后、Inbox 提交后、技能释放后各崩溃窗口。
4. 结果 Inbox 持久化、去重、确认和消费必须具备明确提交边界。
5. 对 Accepted/Rejected/Unknown/Ready/Failed/Aborted 分别定义状态转换。
6. Unknown 保持屏障；只能用同一 RequestId 对账，不能盲目重发第二个 Tick。
7. 当前 V3 若没有 RequestId 查询/幂等接口，评估既有公开读取能力能否安全证明结果；若不能，记录为无法自动恢复的限制并阻断“可靠恢复”发布声明。
8. 不允许用本地 Map、内存队列或返回空数组的 reconcile 冒充跨进程恢复。
9. 保存 Space Runtime 检查点：BTU、回合、事件队列、批次、K、下一脉冲、Action、Reservation、RequestId、Inbox、内容/契约版本。
10. 保存/恢复 V3 World 只能通过 V3 既有公开能力完成；不重写 V3 checkpoint。
11. 恢复后先对账已接受 Tick 与结果 Inbox，再开放 BTU 推进。
12. 回放比较第一处不同事件，不只比较最终 HP。
13. 故障注入覆盖请求超时、重复结果、进程崩溃、恢复、版本不兼容。

完成门槛：
- 真实 V3 World 中可创建/推进订单并获取真实 Ready；
- Ready 不自动释放；
- Tick 不重复、不丢失、不超 K；
- 跨进程恢复有证据；否则不得标记完成；
- 存档恢复和确定性回放通过。

### Phase 8 — 正式 UI、视觉整合与可访问性

目标：让原版产品成为新架构的完整 Presentation，而不是简单显示 Debug Runtime。

任务：
1. 保留原版视觉语言、布局、信息层级、地图密度和技能卡交互。
2. 统一设计 token、组件、响应式尺寸、层级、焦点、键盘操作和提示。
3. 飞船面板展示真实 Ship Read Model；未知信息按迷雾规则显示未知，不暴露内部状态。
4. 地图展示真实 Terrain/Movement/Range/Intent/Projectile/Effect 投影。
5. 技能栏展示真实可用状态、Ready、冷却/资源限制、目标模式和禁用原因。
6. 任务、图鉴、地砖扫描、战斗日志从领域内容/事件读取。
7. 动画只表现已提交事件；动画时长不影响 BTU。
8. 提供暂停、继续、返回菜单、重新开始、胜负结算和错误恢复。
9. Debug UI 与玩家 UI 分层，玩家界面不暴露开发字段。
10. 对比原版截图，逐项检查原版功能区域和信息密度，不以“页面能打开”验收。

完成门槛：
- 正式入口的功能覆盖率达到发布清单要求；
- 无明显信息退化或功能静默消失；
- 所有 UI 操作走 Application Commands；
- 视觉状态与权威状态一致；
- GUI 全流程通过。

### Phase 9 — 发布工程、启动入口与交付

任务：
1. run.bat 默认执行依赖/构建检查，启动服务器，等待健康检查通过，打开 index.html。
2. 增加 --debug 或等效参数打开 battle.html。
3. npm start 与 run.bat 使用相同启动配置。
4. 不依赖用户机器的绝对路径；所有测试路径相对仓库根目录。
5. CI 对 space/** 变更触发：安装、构建、单测、架构检查、内容检查、build check、正式入口 Smoke、Debug Smoke。
6. 浏览器 GUI 验收覆盖开始、移动、技能、敌方行动、结束、胜负、暂停、返回菜单、重新进入。
7. 生成发布报告：提交 SHA、测试报告、未完成项、已知限制、截图/录屏、V3 契约状态。
8. 正式发布前检查本次 PR 不含 v3/ 变更。

完成门槛：
- 用户按既定启动方式直接进入正式 Space；
- 不是 battle.html 的独立模拟；
- 一局游戏可从开始玩到胜负；
- V3 真实链路可证明；
- CI 与 GUI 验收通过；
- 无未披露的 P0/P1 缺陷。

## 5. 关键交付顺序与依赖

严格顺序不是按 P 编号机械推进，而是按依赖：

1. Phase 0 产品盘点与基线；
2. Phase 1 Application Boundary / Read Model / Command；
3. Phase 2 原版入口首条真实 Runtime 垂直切片；
4. Phase 3 地图/地形/视野/任务；
5. Phase 4 技能/武器/玩家操作；
6. Phase 5 装配/能力/World；
7. Phase 6 WEGO/AI/反应/跨回合；
8. Phase 7 V3 真实闭环与持久化（Adapter 契约核验应提前并行，真实发布门槛不能后置）；
9. Phase 8 正式 UI 整合；
10. Phase 9 发布验收。

Phase 7 的 V3 契约可行性必须在 Phase 1 期间做早期 Spike，避免 UI 全部完成后才发现无法安全恢复。若现有 V3 契约无法提供请求对账能力，必须尽早暴露为阻断项。

## 6. 质量门禁

### 每个 Phase 的最低要求
- 代码实现；
- 单元测试；
- 跨模块集成测试；
- 文档记录（实际完成与未完成分开）；
- 构建/静态检查；
- 对玩家可见的阶段必须有 GUI 验收；
- 更新功能迁移矩阵。

### 全局禁止项
- 修改 v3/；
- 旧逻辑和新 Runtime 同时写入同一状态；
- UI 直接改权威状态；
- battle.html 取代 index.html 作为正式入口；
- 用本地假 Ready、假 V3 Tick 或空 reconcile 冒充真实集成；
- 未确认时间参数时擅自冻结数字；
- 删除原版功能而不在迁移矩阵中记录并取得明确批准；
- 将测试计划、代码存在或单元测试数量写成完整产品验收通过；
- 使用 git push --force、重置或覆盖用户分支历史。

## 7. 当前状态标签定义

- NOT_STARTED：没有实现。
- DISCOVERY：正在盘点/验证。
- DESIGNED：契约已定义，但没有可执行实现。
- IMPLEMENTED：代码存在。
- UNIT_VERIFIED：相关单元测试通过。
- INTEGRATION_VERIFIED：跨模块集成测试通过。
- GUI_VERIFIED：正式入口 GUI 流程通过。
- RELEASED：全部发布门槛通过。
- BLOCKED：存在外部契约或依赖阻断。

一个阶段只能使用其证据实际支持的最高状态。不可把 IMPLEMENTED 写成 VERIFIED。

## 8. 下一步立即执行的工作

按当前仓库现状，下一轮首先执行：

1. 完成原版 index.html 功能盘点并生成 Feature Migration Matrix。
2. 核对 run.bat 当前默认打开的入口，改造目标记录为 index.html；变更前先确认现有参数兼容。
3. 设计并实现 BattleApplication Facade、命令总线和只读 Read Model。
4. 将 battle.html 改为 Debug Presentation，共享 BattleApplication/Runtime。
5. 在 index.html 保留原版布局的前提下接入一个完整移动 + 武器发射 + 命中 + 战斗日志闭环。
6. 建立旧状态字段与新 Domain 状态的双写禁止检查；迁移期若需要影子比对，只允许旧侧只读。
7. 真实 V3 Adapter 恢复能力做早期契约 Spike，并明确外部限制。
8. 以上完成后才扩展技能、敌方 AI、装配和完整流程。

## 9. 交付报告模板

每轮报告必须包含：
- 基准分支与 HEAD；
- 本轮改动文件；
- 完成的 Feature ID / Phase；
- 实际测试命令与结果；
- GUI 验收结果；
- 尚未完成和阻断项；
- v3/ 路径变更检查；
- 下一阶段唯一优先事项。

本路线图定义的是“把 Space 做成可启动、可玩的 V3 融合产品”所需的完整工程工作，不代表当前已完成。



## 10. 2026-12-04 — Formal index entry cutover

### Implemented (CI unit/content checks; browser smoke covers the current slice)

- `index.html` now loads `src/presentation/battle-product-entry.js` as its sole gameplay bootstrap instead of `src/bundle.js`.
- The new product Presentation composes the original deterministic scenario generator through `createLegacyScenarioDto`, then creates one `BattleApplication` session.
- Existing product canvas, topbar, left/right HUD, skillbar, loadout modal, Codex modal, and victory modal are reused. Read-only battle state comes from `readForTeam('A')`; player actions are dispatched through Application commands.
- Initial supported command paths: movement preview/submission, skill preview/release, form transform, melee, guard, enemy planning, Telegraph lock, round commit, and BTU resolution.
- Added a static boundary regression test to ensure the formal page does not return to the legacy bundle bootstrap or import legacy gameplay mutation modules.

### Explicitly not complete

- This cutover intentionally removes the old `main.js` / bundle gameplay loop from the formal page. Do not re-enable it alongside BattleApplication: that would create two writers.
- The direct BattleSim/Runtime weapon→projectile→Impact path exists, including event-time launch visibility and damage-source attribution. The versioned scenario DTO and Legacy Runtime adapter preserve explicitly authored weapon definitions without inventing defaults. Weapon scheduling consumes the ship's action slot and is ordered after its planned movement. The formal product HUD now has visible-target selection, projected-position range overlay, and explicit fire confirmation. The formal product scenario explicitly equips a starter railgun; generic Legacy Scenario DTOs and the adapter still do not invent weapons. Full weapon/projectile parity is not complete.
- The team-scoped CombatLog Read Model now projects round events, friendly actions/movement, resource deltas, sanitized damage, and enemy Telegraphs only when event-time visibility evidence permits. Full legacy log parity remains incomplete.
- Pause/resume and return-to-loadout are implemented and browser-smoked. A full hangar scene/ship selection, robust crash recovery, responsive/manual GUI acceptance, complete original feature parity, and true V3 World/Order/Ready/Inbox integration remain open.
- CI now runs headless Chromium smoke against the formal product entry, preserved classic legacy entry, and battle-app diagnostic entry. This is a deterministic smoke suite, not full manual desktop/mobile or accessibility acceptance.

### Next implementation order

1. Finish weapon impact/miss/lock-loss/interception presentation, deterministic browser interaction coverage, and manual desktop GUI acceptance. Target selection, range/LOS preview, LaunchWeapon, starter Railgun, Runtime LOS revalidation, BTU projectile flight, terrain-path collision, live hostile-ship collision, provider-owned active interception, and first homing/lock-loss lifecycle are implemented in source with authored regression tests; the latest homing slice has not been executed.
2. Add projectile recovery/ammunition semantics, guided reacquisition or alternate guidance profiles only if supported by explicit design requirements, remaining enemy AI, terrain/vision/task/codex parity, and validate each Feature ID against the migration matrix.
3. Evolve return-to-loadout into the intended full hangar/ship-selection experience; keep pause as Presentation-only and never advance BTU from wall-clock time.
4. Implement the V3 RequestId/idempotency/reconciliation/durable-session contract only after the V3 API owner approves it. Gate E is currently BLOCKED; do not modify v3/ in this Space branch.
5. Complete manual responsive/accessibility GUI acceptance and release packaging.


### Presentation refinements after the cutover

- Restored structured skill cards, saved 4-of-8 loadout selection, Codex content, terrain legend, tile scan, mission progress, and Intel ghost cards in the formal Application-driven HUD.
- The player Presentation deliberately does not call the unscoped `BattleApplication.read()`: Runtime trace includes hidden enemy planning facts. The combat-log panel consumes only `readForTeam('A').combatLog`, an allowlist projection with event-time visibility evidence for spotted enemy Telegraphs.
- The formal product entry, classic legacy entry, and BattleApplication diagnostic page pass the headless Chromium smoke suite. Manual Windows GUI, mobile responsiveness, accessibility, and long-session acceptance remain open.


### 2026-12-04 follow-up — CombatLog correctness

- Keep the player-facing log as an allowlist projection; never forward raw Runtime trace objects.
- Damage received is attributed to the friendly target; an opposing source is named only when that source was visible at impact time. Damage dealt is attributed to the friendly source only and never exposes the opposing target ID.
- Friendly terrain regeneration entries carry the actual per-resource before/delta/after facts, not guessed top-level fields.
- Regression coverage now includes a real enemy projectile impact and verifies both team perspectives redact the opposing identity.
- Remaining design boundary: each hostile event type needs its own event-time visibility evidence. Never infer historical visibility from the current Intel snapshot.


### 2026-12-04 — Committed movement facts in CombatLog

- Runtime emits `ship.moved` only after a movement segment has actually committed; blocked or merely planned movement is not narrated as completed.
- The team projection includes this fact only when the moving ship belongs to the reader's team, and the formal HUD renders the destination.
- Regression coverage includes simultaneous friendly/enemy movement and asserts the friendly log contains no opposing ship identity.
- This does not solve event-time visibility for hostile actions generally. Telegraphs and committed hostile movement now have narrow projections; plans, weapon launches, and impacts remain excluded until their own event-time evidence exists.


### 2026-12-04 follow-up — Pause, return-to-loadout, and session re-entry

- Added a pause control and modal to the formal product entry. Pause is a Presentation policy: it disables action controls and ignores gameplay hotkeys; it does not mutate BTU, the Runtime timeline, or battle state.
- Resume closes the pause modal and restores input.
- Return-to-loadout closes the active BattleApplication, clears targeting/preview and pause/victory overlays, and opens the existing loadout modal. Confirming the loadout creates a fresh BattleApplication session.
- Product browser smoke now covers initial loadout confirmation, movement, Vent preview/release, enemy response and round resolution, pause with no BTU advancement, resume, return-to-loadout, and clean re-entry at Round 1 / BTU 0 with no stale overlays.
- This is a verified return-to-loadout lifecycle, not yet a separate hangar scene or ship-selection screen.

### 2026-12-04 follow-up — Multi-entry build and smoke boundary

- Formal `index.html` is the ES Module product entry and must be served over HTTP.
- `legacy.html` preserves the classic bundle entry for file-based compatibility; `battle-app.html` remains the diagnostic prototype.
- CI separately smoke-tests the product entry, legacy entry, and diagnostic entry. The bundle builder now transforms exported classes as well as functions/variables so the classic fallback remains buildable.
- The generated legacy bundle is synchronized by CI on branch pushes. It is not loaded by the formal product entry.

### 2026-12-04 follow-up — V3 integration gate

- Space-side V3Adapter blocks a new Tick RequestId while a previous Tick is unresolved or not committed to Inbox.
- The current V3 HTTP surface still lacks RequestId idempotency/lookup and durable active-session recovery. The transport cannot reconcile an Unknown response.
- Gate E is BLOCKED for production integration; see `SPACE-V3-GATE-REVIEW.md`. The `v3/` tree remains unchanged.

### 2026-12-04 — Event-time visibility evidence for enemy Telegraphs

- Implemented the first narrow event-time visibility slice: when an enemy Telegraph is locked, Runtime computes which opposing team currently sees the enemy's actual position from live observer positions, vision radii, and line of sight.
- Team Read Models may narrate `enemy.telegraph.spotted` only from that immutable historical visibility evidence; they do not consult the current Intel snapshot to decide whether a past event should become visible.
- Hidden-at-lock Telegraphs remain absent even if the enemy is discovered later. Visible-at-lock Telegraphs can be safely narrated using an allowlisted subset of the locked facts.
- The formal combat log now renders the spotted Telegraph.
- Tests cover visible, hidden, and later-discovered cases; they passed in the current CI unit/content stage.
- Scope deliberately excludes enemy plan paths, weapon launches, and impacts. Each needs its own event-time evidence and redaction rules before entering a team log.

### 2026-12-04 — Event-time visibility for hostile movement

- Runtime evaluates hostile movement visibility after all same-BTU movement and dash transitions have committed, using one post-batch observer-position snapshot.
- Team Read Models distinguish fully observed movement, leaving vision, and entering vision. Hidden endpoints are omitted; movement outside both visible endpoints is not narrated.
- The formal HUD renders each safe form. Enemy AI plans and paths remain excluded.
- Regression tests cover visible, entering, leaving, and fully hidden movement; they passed in CI run `47358750409`.

### 2026-12-04 — Event-time visibility for hostile launches and impact attribution

- Projectile launches now capture which opposing teams could see the launcher at launch time; only those teams receive a hostile launch narration.
- Damage facts capture source visibility at impact time. A team sees an attacker identity only if the attacker is visible at that moment; otherwise incoming damage remains anonymous.
- The projection omits projectile IDs, weapon IDs, raw source IDs, and internal visibility metadata unless a source is explicitly visible in the event-time evidence.
- Visible/hidden launch and damage attribution tests passed in Space CI run #617 at head `99bbe16f6240c2870b9a8fb41d8e1d32f08efb9e`; Browser smoke passed. Full manual GUI acceptance remains open.

### 2026-12-04 — World-scoped V3 Tick barriers

- The unresolved Tick barrier is now scoped to the request's `worldId`, allowing distinct World sessions to progress independently.
- Same-World progression remains serialized until Inbox commit; unbound requests retain a conservative shared barrier.
- Regression coverage validates both cross-World independence and same-World serialization.
- This does not lift Gate E: the current V3 HTTP demo still lacks the required durable host capabilities.

### 2026-12-04 — Single-flight V3 reconciliation

- Concurrent resolution calls for one RequestId are now coalesced both in the V3 World Pulse Port and at BattleRuntime's `resolveUnknownTick` API.
- This closes a race where concurrent callers could both reconcile/ingest the same result or one caller could consume the resolved decision before another.
- Tests assert one submission and one Inbox commit for concurrent calls.

### 2026-12-04 — RequestId payload binding

- RequestId replay now requires the same request kind and canonical payload. Object key order is ignored; array order and values remain significant.
- Cross-World or altered-payload reuse is rejected before transport, protecting the durable idempotency contract from accidental identity collisions.

### 2026-12-04 — Enforce multi-World capability

- Independent per-World Tick barriers are enabled only for transports explicitly declaring `multiWorld: true`; otherwise the adapter retains a global barrier.
- This prevents a singleton or unverified host from gaining concurrent World behavior merely because callers attach different World IDs.

### 2026-12-04 — Validate World checkpoint identity and version

- World Pulse Port accepts a Tick result only when its `worldId` matches the requested World and its `worldVersion` is a non-negative integer.
- Mismatched or malformed checkpoint metadata remains Unknown and is not committed to Inbox.
- This protects the Space boundary against cross-World result attribution; it does not itself provide durable checkpoint storage.

### 2026-12-04 — BattleRuntime multi-World vertical slice

- Two eligible ships bound to distinct Worlds now have an integration regression proving that one shared pulse can issue and reconcile both Tick requests independently.
- Each response must match its own World identity and checkpoint version before Inbox commit; each K budget is consumed once.
- This is a contract-fake integration test, not evidence that the current V3 HTTP demo is a compatible production Host.

### 2026-12-04 — Immutable ship-to-World binding

- The Port pins a ship to its first valid World ID for the Battle session and rejects later remapping before transport.
- This prevents accidental cross-World state substitution during a live Battle.

### 2026-12-04 follow-up — Authored weapon data reaches Battle Runtime

- Legacy Scenario DTO now preserves an optional, validated weapon definition (ID, damage, shield damage, range, projectile BTU); absent weapons remain `null`.
- Legacy Runtime Adapter maps only that explicit data into Ship Domain. It does not synthesize starter weapons or infer V3 capabilities.
- Added contract tests for DTO validation, immutable copying, Runtime propagation, and Application `LaunchWeapon` → projectile launch → Impact damage.
- At this checkpoint, the formal product entry still lacked weapon target-selection/range preview/fire control; the later Formal HUD entry below records that UI integration.



### 2026-12-04 — Weapon action admission and movement ordering

- `BattleRuntime.scheduleWeapon` now uses the same post-movement BTU rule as other post-movement actions. An explicitly earlier Launch is rejected with `ACTION_BEFORE_MOVEMENT`.
- Weapon range admission uses the actor's and target's planned positions; the Launch phase still rechecks range against committed live positions in BattleSim.
- A weapon schedule consumes the actor's per-round action slot. A second weapon/skill/guard/melee action for that ship is rejected with `ROUND_ACTION_SPENT`.
- The change closes a bypass where weapons could be queued repeatedly or launched before the actor's planned movement completed.
- Regression tests cover action-slot exclusivity and weapon launch timing after planned movement. Space CI Run #802 passed the complete unit/content suite and Browser smoke.
- At this checkpoint, formal Legacy Runtime weapon mapping, spatial projectile flight/guidance, target-loss policy, ammunition, recovery phases, and projectile interception were still open; later entries below record the adapter and basic BTU flight slices.


### 2026-12-04 — Formal HUD primary-weapon targeting slice

- Added a primary-weapon control to the formal product HUD. It enters target-selection mode, renders Manhattan range cells from the player's planned post-movement position only where the terrain LOS ray is clear, and marks the selected visible enemy.
- The player can select only an operational hostile ship present in the team-scoped Read Model, at its currently observed position. Intel ghosts, hidden enemies, and hidden future movement endpoints cannot be used as weapon targets.
- A second explicit confirmation submits the existing `LaunchWeapon` Application command. The HUD does not write Runtime state or call BattleSim directly.
- Range preview accounts for the actor's final planned movement segment; Runtime remains authoritative and repeats projected-position admission plus Launch-time live range validation.
- Added a source-level product-entry contract test. The formal product scenario now equips an explicit starter Railgun; generic Legacy DTOs still do not invent weapons. Space CI Run #802 passed product-entry tests and the headless Chromium weapon aim-control smoke.
- At this checkpoint, guidance/dynamic target tracking, en-route collision and dynamic obstruction, ammo/recovery, and interception remained open; the later terrain-collision entry below closes the basic terrain-blocking slice.


### 2026-12-04 — Weapon terrain line-of-sight closure and product scenario correction

- Reconciled the branch after the previous recorded HEAD: a later commit explicitly equipped the formal product player's ship with a Railgun (damage 12, shield damage 8, range 6, projectile BTU 2), while keeping the generic Legacy adapter free of invented defaults. A subsequent commit exposed the equipped weapon range as presentation metadata.
- Corrected the roadmap's stale statements: the formal product scenario now authors a starter weapon; weapon target selection and fire confirmation are already present.
- Runtime admission now rejects a weapon target when the current planned firing origin has no terrain line of sight, using the shared TerrainBoard/grid Bresenham LOS rule.
- BattleSim rechecks line of sight at Launch through a Runtime-provided callback. If the ray becomes obstructed after planning, no projectile is created and `weapon.obstructed` is recorded.
- The HUD range overlay now excludes cells blocked by terrain LOS; selecting an obstructed target is rejected with an explicit message. Range remains Manhattan distance, matching the authoritative combat rule.
- Added regression tests for Runtime obstruction rejection, Launch-time LOS revalidation, and the product presentation LOS boundary. Space CI Run #802 passed the complete unit/content suite, generated-bundle verification, and Browser smoke; manual GUI/accessibility acceptance remains open.
- At this checkpoint, guidance/dynamic target tracking, en-route collision and dynamic obstruction, ammunition/recovery semantics, and active defense/interception remained open; the later terrain-collision entry below closes the basic terrain-blocking slice.


### 2026-12-04 — Deterministic BTU projectile flight

- Replaced the previous launch-to-impact wait with a spatial projectile lifecycle. A projectile now stores launch origin, locked target position, current position, flight duration, and progress.
- Positive `projectileBTU` is an integer duration. Each BTU schedules a deterministic `projectile.advance` event in the Impact phase and linearly interpolates the projectile position toward its launch-time target position. The existing Impact event remains the sole damage-resolution event.
- Impact now checks that the target is still operational and remains at the locked launch-time position. A destroyed or displaced target produces `projectile.missed` and no damage. This is a deliberately simple unguided, fixed-aim policy; it does not silently track the target.
- Zero-BTU weapons preserve their existing immediate-impact behavior. A launched projectile remains independent of its owner and continues after the firing ship is destroyed; terminal draining now also preserves projectile-advance events.
- Added tests for intermediate positions, fixed-aim target evasion, and projectile continuation after owner destruction. Space CI Run #802 passed the complete unit/content suite and Browser smoke.
- At this checkpoint, impact/miss effect feedback, guided/retargeting behavior, en-route collision and dynamic obstruction, ammo/recovery, and active defense/interception remained open; later entries record the terrain-collision implementation.


### 2026-12-04 — Team-safe in-flight projectile projection and Canvas rendering

- Runtime snapshots now include the in-flight projectile facts needed by presentation: current position, launch/impact BTU, flight progress/duration, and launch/target visibility evidence.
- Team Read Models expose a projectile when the viewer's team was authorized by launch-time source/target visibility evidence or the projectile is incoming to a friendly ship. Owner identity and origin are omitted when the launcher was not visible; target identity/aim position are omitted unless target visibility is established.
- The formal Canvas renders the current projectile position and draws an origin trail only when the origin is disclosed by the team Read Model.
- Added Runtime team Read Model coverage for hidden shooter/target identity redaction and Canvas coverage for projectile trail/marker rendering. Space CI Run #802 passed the complete unit/content suite and Browser smoke.
- At this checkpoint, guidance/dynamic target tracking, en-route collision and dynamic obstruction, ammunition/recovery, and active defense/interception remained open; see the subsequent terrain-collision entry.


### Follow-up — Projectile miss facts and team-safe combat narration

- Projectile miss events now carry the firing ship identity internally so the team CombatLog can narrate friendly misses without forwarding projectile IDs or hidden target IDs.
- Hostile launch narration now includes a target identity only when launch-time target visibility evidence authorizes disclosure to the observing team.
- The formal combat log distinguishes a target that moved from a target that was destroyed/invalidated. This remains a factual combat event, not a hit-confirmation effect.

### 2026-12-04 — GuardShip mitigation is now effective

- GuardShip's existing `guarding` tactical state now reduces each incoming shield/hull damage channel by 30%, rounding damage upward so mitigation never exceeds the stated ratio.
- Charged passive defense is applied after GuardShip mitigation; GuardShip still consumes the ship's action and is cleared at RoundStart.
- Impact facts carry `guardUsed`; the friendly damage projection exposes only the guarded boolean, and the product CombatLog labels the reduction.
- Regression tests cover combat math and Runtime activation. Active projectile interception windows, multiple-threat arbitration, and provider failure remain open.


### 2026-12-04 — Projectile terrain-path collision and dynamic obstruction

- BattleSim now uses supercover grid traversal for every BTU projectile segment. The segment begins at the projectile's previous position and ends at its proposed next position; every crossed or corner-touched cell is checked in deterministic order.
- A projectile entering an out-of-bounds or movement-blocking cell is removed immediately and emits an internal `projectile.blocked` fact with the collision cell, BTU, and source attribution. Its already-scheduled Impact event becomes a no-op, so no damage is applied through terrain.
- BattleRuntime supplies the collision predicate from the current Grid, not a launch-time terrain snapshot. A wall/crate introduced while a projectile is in flight therefore blocks it at the next BTU advance.
- Added BattleSim tests for a projectile crossing a static blocker and for a dynamic blocker introduced between BTU advances. Tests were authored but not executed in this work session; no CI was started or awaited.
- Remaining: moving-unit interception/collision, guided/retargeting behavior, impact/miss effects, ammunition/recovery, and active defense/interception.

### 2026-12-04 — Supercover projectile collision verified

- Projectile collision checks the full supercover cell set for each BTU movement segment, including both side cells at diagonal corner crossings.
- A blocked projectile is removed immediately and produces a team-safe blocked-shot narration with the blocked cell but no opposing target identity.
- Space CI Run #837 passed unit/content tests, bundle verification, and Browser smoke. Manual GUI and visual polish remain open.

### 2026-12-04 — Active interception contract drafted

- Added `SPACE-ACTIVE-DEFENSE-INTERCEPTION-ADR.md` to separate GuardShip mitigation from true projectile interception.
- The proposed model uses provider-owned interception windows, explicit positive responseBTU cost, no cost without an eligible threat, same-window deterministic multi-threat arbitration, fail-closed provider behavior, and non-recursive reaction chains.
- No interception code is claimed yet; this ADR defines the next implementation slice without changing `v3/`.

### 2026-12-04 — GuardShip lifecycle verification

- Runtime tests now cover action-slot consumption, Impact mitigation, and automatic expiry at RoundStart.
- Space CI Run #848 passed the complete unit/content suite, generated browser bundle verification, and Browser smoke.



### 2026-12-05 — Live hostile-ship collision during projectile flight

- BattleSim now checks the live ship positions intersected by each BTU projectile segment after terrain supercover validation. The first operational hostile ship along the segment receives the projectile's normal damage channels; the projectile is removed and its already-scheduled original Impact becomes a no-op.
- Same-team ships are transparent. The current Weapon definition has no friendly-fire capability, so no friendly damage is inferred or enabled.
- The intended target at its locked endpoint remains handled by the ordinary Impact event. Collision damage joins the current BTU EffectBatch, preserving simultaneous-effect resolution.
- Added BattleSim regressions for a hostile ship moving into the next live segment and a friendly ship transparent to the projectile; added formal HUD narration source coverage and acceptance cases T-035/T-036.
- Application CombatLog projects the collision only to the firing team and exposes the collision position, not the struck ship ID.
- Tests were authored but not executed in this work session. No CI was started or awaited. The next implementation priority is the ADR-defined active interception provider/window; no files under v3/ are changed.


### 2026-12-05 — Provider-owned active projectile interception

- Added explicit InterceptionProvider validation and Runtime forwarding. Providers are opt-in; no ship or GuardShip receives an implicit interception capability.
- BattleSim collects hostile projectiles after same-BTU advances and schedules a delayed Impact-phase response at currentBTU + responseBTU. The response must complete strictly before the projectile Impact deadline.
- Completion revalidates provider activation, provider ship operational state, projectile existence, hostile ownership, remaining time, radius and optional LOS. Charges are consumed only after successful interception; no threat means no window or charge use.
- Multi-provider allocation follows priority descending/providerId ascending and reserves threats without silent fallback when a selected provider fails. Within a provider, threat order is earliest Impact, highest damage+shieldDamage, then stable projectile ID. A provider has at most one pending window.
- Added team-safe interception facts and formal HUD narration. Regression tests now cover no-threat/no-cost, multi-threat capacity, same-BTU insertion-order invariance, provider failure/no substitution, late response, and team-log identity redaction.
- Test sources were authored but not executed; no CI was started or awaited. No files under v3/ were changed.


## 2026-12-05 — Parallel module: team-safe mission objective projection

- Selected the Mission Objective projection as a low-coupling parallel workstream. It depends on immutable battle objective definitions and team-safe event facts, not on projectile timing, interception providers, resource reservations, or V3 execution.
- Added a pure objective projection module for the existing `eliminate-faction` contract. It rebuilds progress from combat-log facts, clamps progress to the requirement, and reports active/completed/unsupported states.
- BattleApplication now emits an aggregate `enemy.destroyed` fact for the viewing team. It exposes only a count, never hostile IDs; the internal roster is used only to classify the destroyed IDs.
- Formal HUD progress now consumes `view.objectives`, not the Runtime's live destroyed-ship recount. This creates a team-scoped event projection boundary while leaving Runtime authority and V3 untouched.
- The slice is covered by a real Application weapon-impact test plus pure reducer tests. It is not yet a full mission graph, objective sequencing, reward system, or persistent objective checkpoint.


### 2026-12-05 — Homing projectile and terminal lock-loss slice

- Weapon definitions now accept `guidanceMode: direct|homing` and optional nonnegative `guidanceRange`; direct remains the default and preserves the fixed endpoint flight model.
- Homing projectiles derive a fixed per-BTU speed and fixed Impact deadline at launch. Each Impact advance reads the target's committed position from the current simulation state and steers toward it while target remains operational, within guidance range, and visible by LOS.
- Destroyed, out-of-range, or LOS-obscured targets cause one terminal `projectile.lock-lost` fact. The projectile keeps its last heading/speed and continues without automatic reacquisition; if it does not reach the last locked position by its fixed Impact deadline, it misses.
- Team combat log projection exposes only the firing ship and lock-loss reason to the firing team; it omits target identity. Formal HUD narration and acceptance cases T-040 through T-044 were added.
- Domain, application privacy, and HUD tests were authored but not executed. No CI was started or awaited.


### Parallel implementation note — Mission Objective projection

Mission Objective projection has an initial low-coupling vertical slice implemented. Its progress is rebuilt from the full internal destruction-event history after converting it to team-safe aggregate facts; it must not depend on the HUD CombatLog's bounded display window. The formal UI receives only the resulting immutable objective Read Model.


### 2026-12-05 — Ordered Mission Objective sequences

- Extended the pure objective projection with a `sequence` contract containing ordered `eliminate-faction` stages.
- Stage progress is consumed in event order: facts that occurred before a stage unlocks cannot satisfy that later stage. A batched anonymous destruction fact can be partially consumed across adjacent stages without exposing hostile identities.
- Sequence output reports aggregate progress, remaining count, completed/active/locked stage states, and the active stage. Invalid, duplicate, or unsupported stages fail closed.
- The formal HUD now displays the active stage title alongside overall mission progress. Existing flat `eliminate-faction` objectives retain their prior output contract.
- Added pure tests for stage unlocking, historical-fact isolation, batch allocation, and invalid definitions. Tests are authored but not executed in this work session.


### 2026-12-05 — Mission Outcome evaluator

- Added a pure Mission Outcome evaluator, independent of BattleRuntime's combat winner. It evaluates authored success/failure objective references against the team-safe objective Read Model.
- Success supports all/any semantics; failure uses any-match semantics and takes precedence on a simultaneous success/failure projection. Missing policy, missing references, invalid policy, and unsupported referenced objectives return explicit unsupported states.
- Terminal success/failure is sticky when passed back as the previous outcome. The evaluator does not grant rewards, transition missions, persist state, or issue V3 commands.
- Runtime transports optional policy as authored scenario data; Legacy Scenario DTO and adapter preserve it; BattleApplication computes the team-scoped result; HUD distinguishes mission success/failure from combat termination.
- Added evaluator, DTO, Application, and Presentation coverage. Tests are authored but not executed in this work session.



### 2026-12-05 — Mission Outcome CI verification boundary

- Space CI Run #47378566743 completed successfully on commit `879589e3f65ef64eb35548fa8476f7de5bb5bac3`. That tree includes the Mission Outcome evaluator, Runtime policy transport, Legacy DTO/adapter preservation, team-scoped Application projection, formal HUD status, and pure/Application/DTO/Presentation regression tests.
- The player-loss Application regression added in commit `90167d9ee17cfe2990a8111f0eaae2035d9c77bb` subsequently passed Space CI Run #47378754634.
- The formal product scenario now explicitly succeeds when `clear-hostiles` completes and fails when `protect-player` completes. The generic Legacy DTO does not invent this policy.


### 2026-12-05 — Mission Reward manifest projection

- Added a pure reward-manifest projector for successful Mission Outcomes. It supports explicit `currency`, `unlock`, and `capacity` claim definitions; unsupported kinds or malformed tables fail atomically.
- Claim IDs are deterministic (`missionId:rewardId`) so a future persistent grant service can enforce exactly-once settlement. Failure yields no claims; active/unsupported outcomes cannot prepare rewards.
- Runtime, Legacy Scenario DTO/adapter, and BattleApplication transport and project authored reward definitions without exposing raw definitions in the team Battle snapshot.
- Formal victory UI labels projected claims as “奖励待结算”; it does not claim to have granted inventory.
- No inventory, profile, persistence, or V3 side effect is implemented. This slice defines a safe settlement boundary only.
- Pure reward reducer, DTO, adapter, Application, and Presentation tests, stable mission identity, and owner-team scoping passed Space CI Run #47380139384 on commit `14144078`. The run includes the non-default Team B owner regression; the reward claim projection is withheld from the opposing team.


### Mission Reward verification update

Space CI Run #47380139384 completed successfully on commit `141440784cbc4faa4e18b57424f8f3ea79f8cebd`. This validates the reward manifest tests, authored mission identity transport, owner-team-only outcome/claim projection, and the non-default Team B owner integration case. Inventory granting and persistent exactly-once claim storage remain intentionally unimplemented.
