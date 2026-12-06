# V3 与 FPS 语义映射

状态：语义基线 v2.1（2026-12-06）
权威详解：[角色内功世界与持续技能模型](12-角色内功世界与持续技能模型.md)。

## 1. 两个嵌套的世界

**外层 FPS World** 负责空间、移动、瞄准、武器、敌人、伤害、任务和技能效果。

**内层 Character World** 是玩家角色自己拥有的 V3 World，负责资源生产、资源库存、功法工作区、技能订单、Monitor、Scheduler、Execution、Delivered 与 Commit 观察。

角色不是地图上的一座资源站或工作台。地图设施不映射为内层 Resource Zone / Workbench。

## 2. 语义映射表

| 游戏概念 | V3 / Host 对应 | 当前边界 |
|---|---|---|
| 角色内功世界 | GameSession 持有的 V3 World | 当前一名玩家角色一个 World |
| 先天阴阳 | 角色定义 + 唯一激活的 `LiquidMark.Yin` 或 `LiquidMark.Yang` | 角色禀赋决定液体槽可激活的液种；单个角色槽位不能并存两种液体。V3 Core 的多液种库存能力保留在通用层 |
| 元素属性 | Host 角色配置 → V3 `ShapeId` 映射 | 火/电/冰分别映射圆/方/长 ShapeId；元素名称只存在于 Host 映射，不进入 Core JarType |
| 内生资源 | `World.Resource` | 阴液、阳液与元素 Jar 均进入角色内层 V3 Resource 区 |
| 功法 | Workbench 实例 | 提供形状处理、液性、容量与操作能力 |
| 功法槽 | Main / Secondary Zone | 角色内层 World 拓扑，不是地图位置 |
| 学习功法 | 获得可选 Workbench 实例 | 当前 WorkbenchCatalog 提供 7 个配置实例；战前构筑选择其中两个不同实例装配到 Main / Secondary，其余实例保持已拥有、未装配。学习/解锁成本尚未实现 |
| 技能 | OrderDemand | 当前表达 JarType 与数量 |
| 技能执行 | Execution / Scheduler | 锁定、预留、路径推进、工作台操作与交付 |
| 持续技能 | Delivered 后的 ActiveSkillEffect | Host Tick 生命周期；FPS 负责伤害表现 |
| 历史观察 | WorldCommitRecord / Commit Snapshot | 只读观察，不恢复、不回滚、不倒带 |

## 3. 阴阳与元素的边界

- 先天阴阳属于角色固有属性，决定角色能够生产阴液、阳液的种类与生产率；先天属性本身不作为一次性消耗资源。
- Yin / Yang 液体都是 V3 可流动资源，分别生产、计量、转移、预留和消耗。
- V3 普通 Resource Zone 已支持 Yin / Yang 多液种同区库存、按液种独立预留/转移/移除与提交快照；容量按液体总量共享。Workbench 仍是单液种规格。
- 当前 FPS 角色由战前选择确定唯一激活液种与元素 Jar 形状；战前构筑决定唯一激活液种：Ranger 为 Yang，Storm/Frost 为 Yin；液体槽与元素 Jar 均按各自 20 Host Tick 生产。生产经 V3 World 命令入账。
- Host 元素映射表：火 → `ShapeId("圆")`，电 → `ShapeId("方")`，冰 → `ShapeId("长")`。当前角色配置为火，因此 Resource 区实际生产圆形空 Jar；当工作台将其改形为方/长时，Host 根据 Jar 当前 ShapeId 将其显示为电/冰。
- Core `ShapeId` 已使用 `JarShapeKind` 枚举编号作为内建形状身份；`Value` 仅是展示名称。旧 `ShapeId(string)` 构造仅接受四种内建名称并立即转为枚举，未知名称直接拒绝。Workbench 的形状规则通过枚举身份相等与实例配置集合运作。Host 不把元素字符串写入 Jar，也不在 Core 中增加 Element 字段。`OrderLibrary` 的模板分类器也按四个枚举编号校验，不再以形状名称字符串作为白名单键。
- `ModelState` / `ModelPlanner` 已支持逐液种库存；Monitor 可从多液种 Resource 中选择与路线 Workbench 兼容的液体。Core 测试覆盖 Main 配置 Yin 的 A 路线订单选择 Yin、并保留 Yang 库存。
- Workbench 仍单液种；Route B 每个闸门每次只转移一种液体，尚不支持同一订单将 Yin/Yang 分别并行分配给 Main 与 Secondary。
- 元素属性决定 JarType.Shape 的生产类型。技能订单要求特定形状与数量，Jar 数量就是技能消耗的重要组成。

## 4. 功法与技能

Workbench 是角色内功中的功法能力，不是外部机器。Workbench 的形状集合、接受液性、容量和操作决定订单路线是否可行。

学习与装配应区分：
- 学习：角色获得一个可选 Workbench 实例或规格；
- 装配：通过 V3 Attach 将该实例放入 Main / Secondary；
- 卸载：通过 V3 Detach 将实例从槽位卸下，但不销毁实例与库存。

Order 是技能需求；Execution 是实际运行；Delivered 是外层技能效果的唯一创建授权。当前订单尚未原生表达目标坐标、伤害、冷却和持续时间，这些属于 FPS Host 配置。

## 5. 时间语义

角色 Host Tick 向前推进，并调用 V3 Scheduler.Tick 与 Monitor.TickOnce；V3 Web 沙盒中的 state.tick 来自 Monitor Snapshot Tick。历史观察只移动快照游标，不改变 World、资源、Execution 或效果剩余 Tick。

不要混淆：
- FPS Host-owned Character Tick / V3 Monitor Tick；
- WorldVersion；
- CommitId；
- ExecutionId；
- Execution StepCount；
- FPS 浏览器帧时间。

## 6. 语义归属

| 规则 | 归属 |
|---|---|
| Jar / Liquid / Zone / Workbench / Order / Execution | V3 Core |
| 订单可行性、调度和交付 | V3 Core |
| Commit 及提交后快照 | V3 Core |
| 角色先天属性、功法学习进度、技能槽成长 | 当前 FPS Host；未来可设计 Core 扩展 |
| 目标坐标、范围、伤害、持续 Tick 配置 | FPS Host |
| 敌人、碰撞、生命和命中结算 | 当前 FPS Host / 浏览器模拟 |
| UI、预览、动画、音效 | FPS Presentation |

新增概念必须明确唯一权威写入者，不允许 Host 与 Core 各自保存一份可独立修改的 V3 资源账本。
