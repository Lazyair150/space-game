# FPS 小游戏实际进化路线

状态：当前开发执行基线 v2.2（2026-12-07）
目标：做成能实际游玩、各模块都有语义与基本乐趣的 FPS 小游戏，同时用真实玩法检验 V3。

## 一、游戏结构

玩家控制外层 FPS 角色：移动、瞄准、射击、躲避敌人、承受伤害、完成任务。

角色自身就是一个独立运行的 V3 内功世界：先天阴阳属性、内生资源、元素 Jar、功法 Workbench、技能 Order、Monitor、Scheduler、Execution 与 Delivered 都围绕角色内部世界组织。外层战斗与内层 V3 同时向前运行。

核心乐趣来自玩家在战斗压力下安排内部资源、选择功法路线、决定启动哪项技能，以及判断何时值得消耗元素 Jar 和内元。新机制优先增加战略维度，不以单纯数值膨胀替代玩法。

## 二、当前已实现

- WASD 移动、鼠标瞄准、基础射击；
- 三种敌人行为原型与接触伤害；
- 每个 GameSession 创建独立 V3 World；
- 战前构筑选择角色；Resource 区独立生产角色元素 Jar 与唯一激活液种，Jar 槽和单液体槽分别按 20 Host Tick 生成；
- I 键/界面按钮打开内功资源面板，资源转移调用 V3 Core；
- Main / Secondary Workbench 作为角色内部功法槽，支持 Attach / Detach；
- Pulse / Beam 两项 OrderDemand；
- Monitor 可行性观察与 Scheduler / Execution 推进；
- Delivered 后创建 ActiveSkillEffect，脉冲持续 30 Tick、光束持续 20 Tick；
- 持续效果剩余 Tick 由 Host Tick 推进，浏览器帧率不决定生命周期；
- 圆形技能预览和光束宽度/长度预览；
- Commit 提交后快照观察，历史游标只读；
- “补给线试炼”任务：击败敌人并完成 Pulse Delivered，解锁 Beam 技能石与第二技能槽。

## 三、当前明确边界

- 角色先天阴阳是 Host 角色属性；当前 Core 尚无正式角色属性模型。
- 当前技能消耗阳性内元；Core 单个 Zone / Workbench 不支持 Yin/Yang 同时并存。
- Jar 形状代表元素类型；订单当前表达目标 JarType 与数量。SkillDefinition 已通过有序 DemandLines 派生等级、极性、主形和总 Jar 数量。
- Workbench 实例代表可用功法；WorkbenchCatalog 提供 7 个配置实例，战前 Snapshot 选择两个不同实例装配到 Main / Secondary；学习/解锁功法的成长系统尚未实现。
- 技能目标、伤害、持续时间和周期效果由 FPS Host 配置，不是 V3 OrderDemand 原生字段。
- 持续效果生命周期由 Host Tick 管理；敌人位置与生命仍在浏览器端模拟，当前不是服务器权威战斗。
- 当前没有存档、多玩家或跨会话恢复。
- CI 通过不等于真实桌面 GUI 全流程验收。

## 四、下一阶段顺序

### 1. 完成内功世界的玩家体验
- 实际桌面浏览器中验证 I 界面、资源转移、功法管理与战斗同时运行；
- 让资源生产、库存、预留、锁定和消耗一眼可辨；
- 让功法能力清楚解释“为什么某项 Order 可行/不可行”；
- 移除剩余地图设施遗留 CSS、文案和无用代码。

### 2. 让功法成为成长选择
- 定义 Workbench 的学习、解锁、持有、装配与修炼进度；
- 让任务奖励解锁新的 Workbench 能力，而不只是技能卡；
- 每种功法必须改变可执行操作或订单路线；
- 不复制 Core 的 Workbench 规则。

### 3. 扩展元素与技能组合
- 新增不同形状 Jar 生产方式；
- 让不同技能需求不同元素 Jar 数量与功法路径；
- 研究 Yin 内元如何正式进入 V3 库存模型；
- 如果需要阴阳同时储存，先扩展 Core 的多液种账本与不变量测试；
- 持续技能增加领域控制、周期防护、召唤等差异，而非只提高伤害。

### 4. 完善战斗与任务
- 增加敌人攻击模式与可反制行为；
- 任务目标、失败、退出、结算和奖励；
- 存档与角色成长；
- 让内层资源压力和外层敌人压力形成真正取舍。

### 5. 再做架构迁移
- 评估 V3 Host API 是否已足以支撑 FPS；
- API 成熟则迁移，不成熟则维持当前直接引用 Core 的实验路径；
- 不为了抽象层数量而阻塞玩法。

## 五、设计验收原则

每个模块必须回答：玩家何时需要作出决策、状态属于哪一层、谁是唯一权威、需要消耗什么、成功/失败如何反馈、影响哪个其他模块、如何测试和实际游玩。

没有决策、状态变化、反馈和模块关联的内容，不算成立的玩法模块。


## 2026-12-07 内容库实施进度

- 新增 Host-owned SkillCatalog，当前两项可玩技能 Pulse / Beam 已改为数据定义；每次释放仍由定义生成新的 OrderDemand，再由 V3 创建独立 Execution。技能 ID、效果参数与持续 Tick 不传入 Core。
- 新增 WorkbenchCatalog，当前提供 6 种配置。每种配置都创建同一个 Core Workbench 类型；配置差异仅为主形状/附加形状、接受液性、存量液性与容量。
- GameSession 现在持有所有功法实例；其中基础主功法和延展功法初始装配，其余实例留在角色功法库，UI 可查看并装配到空槽。实例身份是 WorkbenchId，配置身份是 CatalogId，两者不能混淆。
- 目前所有配置在新会话开始时都已拥有；学习/解锁/修炼成本尚未接入成长任务。
- 技能库当前只有两项实际可运行技能（Pulse / Beam）；九种 V3 OrderLibrary 模板已映射到 SkillBlueprintCatalog 的九项游戏技能蓝图，但效果 archetype 尚未实现，不能显示为可运行技能。
- 验证结果：PR #4 最新 V3 Core CI run 47679279920 的 384/384 测试通过；FPS World V3 Integration run 47679279912 的 Build 与 Smoke Test 通过。SmokeTest 已覆盖功法配置替换后 Yin/Yang 液体接受差异与 Monitor 可行性变化。\n- 下一步：逐项实现九项蓝图的效果 archetype、目标参数、冷却和战斗验收；再接入技能石获得、技能槽装备/替换与成长解锁。

## 2026-12-07 基础战斗可玩性推进

本阶段将开发重点从逐项深挖九种技能效果，调整为先形成可反复游玩的基础战斗闭环。九项技能蓝图作为数据模板保留；不为每项技能单独设计复杂机制，也不把未接入战斗的蓝图伪装成已可用技能。

本轮新增：

- 第四种敌人原型：远程投射单位（Spitter），保持与玩家的中距离并发射可躲避的弹丸。
- 远程弹丸有独立移动、寿命、碰撞与伤害；玩家可通过 WASD 移动规避，不再只有近战接触伤害。
- 玩家拥有 3 次装甲生命。生命归零后消耗一次重启机会、恢复生命并获得短暂无敌；最后一次生命耗尽进入 RUN FAILED，停止战斗与 Host Tick，必须重置世界才能重新开始。
- 战斗 HUD 显示剩余生命；重置世界会同时重置玩家、敌人、弹丸、生命和 V3 GameSession。

当前基础可玩闭环：移动/瞄准/射击 → 应对近战、冲锋与远程敌人 → 维持生命 → 管理角色内部 V3 资源 → 转移 Jar/液体 → 启动技能订单 → Delivered 后释放效果 → 完成补给线试炼并获得 Beam 技能石与第二技能槽。

仍需真实浏览器验收：远程弹丸命中与闪避手感、三次装甲生命的失败/重置流程、战斗中打开内功面板时的压力与操作可用性。CI 的语法与 HTTP Smoke 不替代这些人工实战验收。

后续优先级：先做任务完成后的下一轮任务/波次与奖励反馈，再补基础战斗表现和技能模板批量接入；暂不逐项深挖九种 archetype。

## 2026-12-07 三阶段遭遇设计

本轮参考成熟动作射击游戏的遭遇节奏与公开波次射击项目的 Encounter Director 思路，但不复制其数值或复杂自适应导演。第一版采用可读、可测试的固定遭遇编排：

- **第一波：接敌训练**。4 个基础追击单位，给玩家熟悉瞄准、移动和击杀反馈的空间。
- **第二波：混合压制**。4 个单位，加入 Runner 与 Spitter，让玩家同时处理快速接近和远程弹道威胁。
- **第三波：精英收束**。4 个单位，以 Brute 为耐久压力点，并由 Runner / Spitter 迫使玩家调整位置。
- 每波分批入场，中间有明确的短暂停顿；清场后进入 4.5 秒整备，再进入下一波。
- 任务结算仍由 Host `GameSession` 管理：12 次战斗击杀 + 至少一次真实 Pulse `Delivered`，才解锁 Beam 技能石与第二技能槽。浏览器遭遇导演只负责敌人编排，不伪造 V3 交付事实。

设计原则：波次变化应增加玩家需要处理的威胁维度，而不是简单堆叠敌人生命和伤害；波间整备让玩家有时间观察角色内部 V3 资源、转移 Jar / 液体并决定是否启动技能。CI 验证 Host 的三阶段进度与奖励门槛；敌人入场节奏、闪避压力和实际手感仍需浏览器人工验收。


### 设计参考与取舍

- Valve / Michael Booth，《The AI Systems of Left 4 Dead》：把遭遇导演的目标定义为戏剧性节奏；避免持续高压，也避免长时间无事。当前采用固定波次和整备窗口，先把节奏做得可读、可测试，再考虑自适应压力。
- Kim Swift 关于《Left 4 Dead 2》的访谈：提到小型高潮、关卡节奏，以及安静时刻积累紧张后再释放压力。当前三波之间的整备阶段就是这一原则的简化版本。
- 《DOOM Eternal》遭遇设计访谈：战斗场地与遭遇之间的移动空间都应有趣。当前版本暂时不增加新地图设施，但后续关卡不能只由连续战斗房间组成。
- 开源实现参考：[Stellar Drift（Godot 4.6）](https://github.com/carlomigueldy/stellar-drift) 的波次递进与敌人类型解锁；[BrotatoLike（Godot 4）](https://github.com/SarutobiSasuke8/BrotatoLike) 的波次结束后提供购买/成长窗口。这里只借鉴循环结构，不复制代码、数值或美术资源。

参考资料：
- [Valve：The AI Systems of Left 4 Dead（GDC 演讲 PDF）](https://cdn.cloudflare.steamstatic.com/apps/valve/2009/ai_systems_of_l4d_mike_booth.pdf)
- [GameDeveloper：Q&A with Kim Swift on Left 4 Dead 2](https://www.gamedeveloper.com/game-platforms/q-a-valve-s-swift-on-left-4-dead-2-s-production-ai-boost)
- [GameDeveloper：Evolving the combat design of DOOM Eternal](https://www.gamedeveloper.com/design/q-a-evolving-the-combat-design-of-id-software-s-doom-eternal-i-)
