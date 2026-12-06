# FPS World · V3 驱动的实时战斗世界

这是仓库根目录下的独立体验项目。它引用 `v3/src/JarSystem.V3.Core`，不复制、不改写 V3 求解器或执行器。

## 启动

Windows：双击本目录的 `run.bat`。

命令行：

```powershell
dotnet run --project fps-world/FpsWorld.csproj -c Release
```

浏览器打开 <http://127.0.0.1:5090>。需要 .NET 10 SDK。启动脚本会在当前目录运行宿主服务；关闭命令窗口即可停止。

## 体验流程

1. WASD 移动，鼠标瞄准，鼠标左键发射基础弹丸。
2. 外部世界时钟以 10 Hz 向前推进；每 2 秒由 V3 World Commit 生成一个圆形空 Jar 和一份阳液进入资源区。
3. 玩家靠近地图中央资源补给站按 E，选择 Jar/液体并转入 Main 或 Secondary 工作台；每次转移都是独立 V3 Commit。
4. 页面技能状态来自 V3 `Monitor` 的订单可行读出。资源不足时不可运行；可行时显示“可运行”。
5. 点击技能卡片会请求启动对应订单。宿主调用 `WorldScheduler.TryStart`，它会针对当前世界重新求解并锁定资源。
6. 外部世界每个时钟步调用一次 `WorldScheduler.Tick()`。敌人、玩家和世界时间不会因订单执行而暂停。
7. 只有 V3 执行进入 `Delivered` 终态，宿主才会把交付映射为技能释放事件。中止或失败不会释放技能。
8. 当前任务“补给线试炼”要求击败 5 个敌人并完成一次脉冲订单交付；完成后获得定向光束技能石并解锁第二技能槽。
9. 资源流动面板逐条查看真实 World Commit 的提交后快照，包括 Jar 类型/占用、液体存量/预留、工作台队列与 Delivered 产物。历史查看只移动 UI 游标，不回退世界时间。

## 两项技能的世界语义

- **脉冲爆发**：订单需求为一个“方/空”Jar。资源区生成的“圆/空”Jar 经主工作台改形，消耗一份阳液；订单交付后，在指定位置释放圆形范围伤害。
- **定向光束**：订单需求为一个“三角/空”Jar。相同来源 Jar 经主工作台改形，消耗一份阳液；订单交付后，从玩家当前位置向锁定目标释放有宽度的光束。

圆形覆盖半径、光束覆盖宽度与长度是战斗世界的效果参数，不是 V3 的 Cost 或 StepCount。V3 不理解“伤害”或“技能”；它只完成资源与订单过程。

## 验证

```powershell
dotnet build fps-world/FpsWorld.csproj -c Release
dotnet run --project fps-world/FpsWorld.csproj -c Release -- --self-test
```

自检会真实调用 V3 求解器、执行器与调度器，验证资源生成、玩家转移、资源锁定、放闸、工作台操作、交付产物、资源消耗、技能释放，以及任务完成后解锁光束技能石。
