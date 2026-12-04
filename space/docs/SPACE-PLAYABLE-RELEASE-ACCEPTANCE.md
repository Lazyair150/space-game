# Space × V3 正式可玩版本验收清单

> 这是发布阻断清单，不是测试结果。每项只有附上实际测试/GUI 证据后才能标记 PASS。

### 当前入口状态（不代表发布验收通过）

- 正式 `index.html` 已切换为 BattleApplication 产品入口。
- `legacy.html` 保留旧版 bundle 页面作为回退/对照；`battle-app.html` 保留 Application 原型验证。
- CI Browser Smoke 分别验证正式入口、Legacy 回退和原型页。Smoke 通过不能替代干净 Windows checkout、真实 GUI、完整黄金流程或 V3 World/Tick/Inbox/恢复验收。
- 以下 A–H 复选项仍按证据逐项验收，不因入口切换或单次 CI 通过自动勾选。

## A. 启动与产品入口
- [ ] 从干净 checkout 执行 space/run.bat，默认打开 index.html。
- [ ] npm start 与 run.bat 共用 run.mjs 启动逻辑。
- [ ] 启动器能识别并复用已运行的 Space 服务。
- [ ] 非 Space 进程占用默认端口时，启动器自动选择后续空闲端口，不结束用户进程。
- [ ] 启动器等待 /health 成功后才打开浏览器。
- [ ] 不依赖开发者机器绝对路径。
- [ ] 构建失败明确退出，不打开陈旧 bundle。
- [ ] battle-app.html 只能通过明确 Debug 入口打开（run.bat --debug / --app / npm run start:debug）；battle.html 仅保留为旧 Demo，不作为正式或 Debug 权威。
- [ ] 正式页面保留原版视觉布局与主要信息区。

## B. 原版功能连续性
- [ ] 装载/任务简报与开局。
- [ ] 地图生成、障碍、资源地砖和路线可达。
- [ ] 玩家船与敌方单位信息面板。
- [ ] 母舰/机甲切换。
- [ ] 移动预览、路径、阻挡和位置提交。
- [ ] 视野、迷雾、残影和敌方独立信息。
- [ ] 技能构筑与技能栏。
- [ ] 技能目标预览、费用和禁用原因。
- [ ] 普通武器、技能效果、地形改造。
- [ ] 敌方 AI、Telegraph 和玩家反应窗口。
- [ ] 戒备/防御。
- [ ] 任务进度、战斗日志、地砖扫描、图鉴。
- [ ] 胜利、失败和重开。
- [ ] 暂停、返回菜单、重新进入不残留状态。

## C. Runtime 与确定性
- [ ] 唯一 BattleClock，BTU 不受帧率影响。
- [ ] CausalPhase 不倒退，Batch 失败不丢事件。
- [ ] 同刻攻击/技能/防御共享快照并统一提交。
- [ ] WEGO 双方计划公平锁定与统一结算。
- [ ] Action 阶段、能力、占用、资源准入正确。
- [ ] 移动空间冲突不依赖数组顺序。
- [ ] Projectile 在 Launch Commit 后独立于发射者。
- [ ] Destroyed 不直接等于 Battle Terminal。
- [ ] 跨回合行动保留已提交事实。
- [ ] 终局屏障在因果闭包后执行。

## D. K / V3
- [ ] K 每回合计算并锁定，不结转。
- [ ] 固定脉冲资格快照正确。
- [ ] 无资格跳过、不扣 K、不补执行。
- [ ] K 上限和脉冲参数有已批准的明确配置。
- [ ] Unknown 保持逻辑屏障。
- [ ] 同 RequestId 对账，不盲目发第二个 Tick。
- [ ] V3 Order Accepted、Running、Ready、Failed、Aborted 映射正确。
- [ ] Ready 只进入 Inbox，不自动释放技能。
- [ ] 技能释放重新检查目标、射程、窗口和权限。
- [ ] Inbox 去重和持久化消费确认。
- [ ] 真实 V3 World，而非本地假数据/预解析假结果。
- [ ] 进程崩溃后能证明请求状态并安全恢复；若既有 V3 契约不能做到，必须明确阻断可靠恢复发布。

## E. 装配与权威边界
- [ ] 装配 UI 与 Runtime Capability Profile 同源。
- [ ] Space 不复制 V3 资源余额。
- [ ] V3 不知道 BTU、敌方、地形或技能目标。
- [ ] ShipId / WorldId / OwnerId / HostBinding 不混用。
- [ ] 飞船摧毁后已接受 Tick 可对账，World 生命周期不被静默破坏。
- [ ] 未知/不兼容配置明确拒绝或进入修复流程。

## F. 持久化与恢复
- [ ] 保存 BattleId、BTU、回合、事件、批次、行动、预留、K、Pulse。
- [ ] 保存 RequestId/OrderId/Inbox 关联与消费状态。
- [ ] 恢复先对账后推进。
- [ ] 重复命令/结果不重复执行。
- [ ] 确定性重放状态、日志、资源提交和 Tick 轨迹一致。
- [ ] 版本不兼容时明确提示，不静默降级。

## G. 工程门禁与仓库卫生
- [ ] npm test。
- [ ] npm run arch。
- [ ] npm run content。
- [ ] npm run build:check。
- [ ] 正式入口 browser smoke。
- [ ] Debug 入口 browser smoke。
- [ ] GitHub Actions 对 space/** 变更执行。
- [ ] L6 GUI 完整流程通过。
- [ ] 截图/录屏覆盖关键流程。
- [ ] 本次变更不包含 v3/ 路径。
- [ ] 已从当前分支移除误提交的 space/.edge-profile8/ 与 space/.edge-profile9/（647 个文件），并补充根 .gitignore 忽略 space/.edge-profile*/。
- [ ] 仓库不包含本地绝对路径、用户配置、缓存、临时日志和非必要生成文件。
- [ ] 未解决 P0/P1 缺陷为零，剩余限制已披露。

## H. 玩家端到端黄金流程
- [ ] 启动正式入口。
- [ ] 读取任务简报并进入战斗。
- [ ] 查看飞船、地形、技能与任务。
- [ ] 规划并提交移动。
- [ ] 规划并提交武器行动。
- [ ] 敌方 AI 生成可读意图并响应。
- [ ] V3 World 接收合法订单。
- [ ] 固定脉冲按 K 推进真实 V3 Tick。
- [ ] Ready 结果进入 Inbox。
- [ ] 玩家在合法窗口释放战术技能。
- [ ] 同刻效果、防御、伤害和摧毁正确结算。
- [ ] 跨回合状态正确保留。
- [ ] 战斗胜利/失败，任务与日志完整。
- [ ] 保存、退出、恢复并继续（若恢复列为本版本承诺）。
- [ ] 返回菜单并重新开局，无残留。

发布规则：A–H 中任何与本版本承诺相关的必选项未通过，都不得称为“启动后即可玩到完整 V3 融合版”。