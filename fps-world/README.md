# FPS World · V3 驱动的实时战斗世界

这是一个浏览器运行的俯视角 FPS 实验宿主，直接引用 `v3/src/JarSystem.V3.Core`。它用真实战斗输入验证 V3 的资源、功法工作区、订单、执行和提交观察语义。

## 启动

Windows：双击本目录的 `run.bat`。

命令行：

```powershell
dotnet run --project fps-world/FpsWorld.csproj -c Release
```

浏览器打开 <http://127.0.0.1:5090>。需要 .NET 10 SDK。

## 双层世界

- **外层 FPS 世界**：玩家移动、瞄准、射击、躲避敌人、承受伤害和完成任务。
- **内层角色 V3 World**：角色自己生产、持有和转化资源；玩家管理功法工作区与技能订单；Monitor / Scheduler / Execution 推进内层过程。

玩家角色自身就是一个独立 V3 World。地图不是 V3 资源区和工作台的摆放场景；地图上没有资源补给站或工作台建筑。

## 当前游玩方式

> 注意：当前运行画面仍是旧版 Main / Secondary 固定槽位与弹珠盘实现；它不代表最终资源输送带和玩家主动安置设计。新的设计基线见 [15 · 资源、工作台与技能系统主次设计决策](docs/15-资源工作台技能系统主次设计决策.md)。

启动后先进入战前构筑：选择 Ranger / Storm / Frost 角色，选择 Main 与 Secondary 功法配置，并确认当前已拥有的技能快捷栏。点击“确认构筑 · 进入战斗”后，Host 使用该选择创建本局 V3 World。新会话不会在玩家确认前推进 Host Tick。构筑规范见 [14 · 战前构筑与 V3 初始化](docs/14-战前构筑与V3初始化.md)。



1. WASD 移动，鼠标瞄准，鼠标左键或 Space 发射基础弹丸。
2. 按 **I** 或点击“打开内功世界”管理角色内部资源；界面打开时战斗与 World Tick 不暂停。
3. 角色只有 Jar 槽与单液体槽。角色选择决定 Jar 元素形状和当前激活液种；液体槽不能同时存储 Yin / Yang。当前 Ranger 每 20 Host Tick 生产一份阳液、每 20 Host Tick 生产一个火元素圆形空 Jar。生产通过 V3 World 命令进入唯一库存。Jar 入账后浏览器显示弹珠生成反馈。
4. 在内功资源面板把 Jar / 内元转入 Main 或 Secondary 功法工作区。每次转移都由 V3 World 验证并提交。
5. 点击功法面板中的“管理功法”查看、卸载或装配 Workbench 实例。功法库提供多种形状/液性/容量配置；所有实例使用同一套 Workbench 操作能力，Main / Secondary 槽位决定路线职责。功法实例身份与库存由 V3 保留。
6. 技能卡片显示 Monitor 的订单可行性。点击技能后，Host 调用 Scheduler 对当前 World 重新求解并启动 Execution。
7. Execution 推进资源锁定、预留、路径转移和 Workbench 操作；只有 Delivered 才创建外层技能效果。
8. 脉冲领域持续 30 Tick，定向光束持续 20 Tick；周期效果按 Host Tick 计时，不受浏览器帧率影响。
9. 历史提交观察只移动 UI 游标，不回滚世界、资源或持续效果。

## 当前功法库\n\n当前提供 7 种 Workbench 配置；战前构筑选择两个不同实例装配到 Main / Secondary，其余实例保持拥有但未装配。配置只改变形状集合、液性和容量，不改变 Workbench 的 Fill / Drain / Reshape 基本操作。\n\n## 当前两项技能

- **脉冲爆发**：订单要求方形元素 Jar；火元素圆形空 Jar 经 Main 功法处理，消耗一份阳液；Delivered 后创建持续 30 Tick 的圆形领域。
- **定向光束**：订单要求长形元素 Jar；订单路线经过 Main 与 Secondary 功法，消耗一份阳液；Delivered 后创建持续 20 Tick 的定向覆盖带。

当前原型将火属性映射为圆形空 Jar 产出（元素身份暂由 Host 角色配置标注；V3 `JarType` 目前只表达 Shape + Liquid，尚无独立 Element 字段）。订单需求决定要消耗的 Jar 数量。阴液/阳液按 V3 现有路径和 Workbench 规则参与加工与消耗。伤害、目标坐标、范围和持续效果配置目前属于 FPS Host，不属于 V3 Core 的 OrderDemand。

## 验证

```powershell
dotnet build fps-world/FpsWorld.csproj -c Release
dotnet run --project fps-world/FpsWorld.csproj -c Release -- --self-test
```

CI 还会执行 JavaScript 语法检查和 HTTP Host Smoke Test。构建和 Smoke Test 通过不等于已完成真实桌面 GUI 全流程验收。

## 设计文档

- [01 · FPS 现状与架构基线](docs/01-FPS现状与架构基线.md)
- [02 · V3 与 FPS 语义映射](docs/02-V3与FPS语义映射.md)
- [04 · 角色内功资源、功法与订单交互](docs/04-世界资源工作台与订单交互.md)
- [06 · 战斗、技能与表现系统](docs/06-战斗技能与表现系统.md)
- [10 · FPS 小游戏实际进化路线](docs/10-FPS小游戏实际进化路线.md)
- [11 · 玩法设计范式与模块语义](docs/11-玩法设计范式与模块语义.md)
- [12 · 角色内功世界与持续技能模型](docs/12-角色内功世界与持续技能模型.md)\n- [13 · 内容库模型与实例装配](docs/13-内容库模型与实例装配.md)
- [14 · 战前构筑与 V3 初始化（历史实施规范）](docs/14-战前构筑与V3初始化.md)
- [15 · 资源、工作台与技能系统主次设计决策（当前设计基线）](docs/15-资源工作台技能系统主次设计决策.md)
- [16 · V3 与 FPS 跨项目 AI 接手任务书](docs/16-V3与FPS跨项目AI接手任务书.md)


## 战前构筑

新会话首先进入战前构筑：选择角色、Main/Secondary 功法配置、技能装配顺序后确认出战。角色资源区只有 Jar 槽与单一液体槽；Jar 弹珠表现由真实 JarProduced 事实驱动。技能快捷键按玩家装配位置映射，空槽位置保留。确认出战通过 POST /api/launch 冻结 Loadout Snapshot 并初始化本局 V3 World。

完整规则、验收清单与未完成项见 [docs/14-战前构筑与V3初始化.md](docs/14-战前构筑与V3初始化.md)。自动化集成通过不代表 GUI 人工验收完成。
