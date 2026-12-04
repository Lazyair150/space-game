# Space Application 与 Battle Runtime 集成契约

> 状态：目标契约 / 待实现与逐步验收。  
> 目的：定义原版 Space 正式 UI 如何安全使用新 Battle Runtime，并确保 battle.html 只作为调试视图。  
> 不得修改 v3/ 下任何内容。

## 1. 入口职责

### index.html — 正式产品
- 通过 `battle-product-entry.js` 创建 BattleApplication，并以 team-scoped Read Model 驱动 HUD。
- 所有玩家命令（移动、技能、近战、戒备、形态切换、回合锁定/结算）经 Application Facade。
- 不导入旧版 `actions.js` / `combat.js` / `ai.js` 写路径，不以本地临时变量作为 HP、位置、资源、任务或 Ready 权威。

### battle-app.html — Application 调试/原型视图
- 与正式入口使用相同 BattleApplication / Runtime 命令和 Read Model 契约。
- 用于观察技能预览、移动、Telegraph 与统一结算；不创建第二套战斗规则。
- `run.bat --debug` / `npm run start:debug` 应打开此页面。

### legacy.html / battle.html — 旧版回退与对照
- `legacy.html` 保留旧版 `bundle.js` 入口，仅用于旧玩法回退、行为对照和迁移回归。
- `battle.html` 是旧 Demo 页面，不作为正式入口或当前 Application Debug 入口。
- 不得让 Legacy 与正式 Runtime 同时写入同一战斗状态。

### run.bat / npm start
- 默认打开 `index.html`。
- `--debug` / `--app` 打开 `battle-app.html`。
- 构建失败、端口冲突、服务未就绪必须给出可读错误，不可静默打开陈旧 bundle。
- 启动脚本不写绝对机器路径。


## 2. Application Facade

建议接口概念：

- createBattleApplication(dependencies)
- startScenario(scenarioId, options)
- getBattleView()
- getShipView(shipId)
- getTerrainView()
- getTaskView()
- getSkillBarView(shipId)
- getCombatLogView(cursor)
- dispatch(command)
- subscribe(listener)
- pausePresentation()
- resumePresentation()
- disposeSession()

Facade 是 UI 唯一业务入口。不要让 DOM 事件直接调用 BattleRuntime 的内部方法。

## 3. 命令模型

所有命令均有 CommandId、BattleId、ActorId、ExpectedRevision、PayloadVersion。

初始命令目录：

| 命令 | 作用 | 必须检查 |
|---|---|---|
| StartScenario | 创建 BattleSession | 场景版本、船舶、地图、装配合法 |
| SelectShip | 改变 UI 选择 | 只影响 Presentation Selection，不改变战斗 |
| PreviewMove | 计算移动预览 | 只读，不提交位置/资源 |
| PlanMove | 添加移动计划 | 当前阶段、路径、占用和计划版本 |
| PreviewSkill | 技能目标/范围预览 | 只读，预览与结算共用 Targeting |
| PlanSkill | 添加技能计划 | Ready/订单条件、射程、资源、能力 |
| PlanWeapon | 添加武器行动 | 武器能力、目标、射程、准备时间 |
| CommitPlan | 锁定计划 | 双方计划状态、K 规则、预留 |
| EndPlanning | 结束当前规划 | 计划合法、双方状态 |
| ReleaseReadySkill | 释放已 Ready 技能 | Ready 事实、目标、射程、窗口、幂等 |
| SetGuard | 戒备/防御姿态 | 能力、成本、反应策略 |
| SwitchForm | 母舰/机甲切换 | 次数、能力、行动窗口 |
| PausePresentation | 暂停表现 | 不默认推进/回退逻辑时间 |
| ResumePresentation | 恢复表现 | Session 状态合法 |
| ReturnToHangar | 离开战斗 | 处理活动请求/保存/清理订阅 |
| RestartScenario | 重开 | 新 BattleId，旧 Session 终结/隔离 |

命令返回：
- Accepted：已登记，不表示效果已经发生；
- Pending：等待异步 V3/Runtime 结果；
- Rejected：输入或规则不合法；
- Blocked：暂时不能执行，包含原因；
- Failed：执行过程失败；
- Completed：命令所代表的提交事实已完成。

不得把 Accepted 与 Completed 混为一谈。

## 4. Read Model

Read Model 是从权威状态投影出的不可变展示数据，不可反向写回。

### BattleView
BattleId、RoundIndex、CurrentBTU、Phase、PlanningState、TerminalState、SelectedShipId、Revision。

### ShipView
ShipId、Name、Faction、Position、Hull、Shield、Stability、Form、VisibleCapabilities、DamageStates、OperationalState、IntelConfidence。

### TerrainView
TileId、TerrainKind、Walkable、BlocksMovement、BlocksLineOfSight、Visible、Explored、KnownEffects、PreviewOverlay。

### TaskView
ObjectiveId、Description、Progress、RequiredCount、Status、FailureConditions。

### SkillView
SkillId、Name、TargetMode、Range、CostDisplay、Availability、ReadyState、Cooldown/Uses、DisabledReason、Preview.

### CombatLogView
EventId、BTU、CausalPhase、Actor、Target、EventKind、Outcome、DisplayTextKey、PayloadVersion。

### V3DeliveryView
RequestId、OrderId（若已知）、WorldId、DeliveryState、ReadyFactId、LastReconciledAt、UserFacingStatus。不得展示或缓存一份可写 V3 资源余额。

迷雾规则必须在投影层实施：未观察到的敌方属性不能从 Domain 内部对象直接泄漏到 ShipView。

## 5. 命令执行与事件流

标准流程：

UI Input
 -> Application Command
 -> Validate ExpectedRevision / Actor / Phase
 -> Domain Service / Runtime Schedule
 -> ResolutionBatch
 -> Commit authoritative facts
 -> Publish domain events / revision
 -> Rebuild affected Read Models
 -> UI renders projection

规则：
- UI 点击/键盘事件不能直接修改 Domain。
- Preview 命令必须纯读。
- 命令重复提交用 CommandId 幂等处理。
- 所有实际效果在规定的 Runtime 阶段提交。
- UI 动画只能消费已提交事实；动画失败不回滚游戏。
- 订阅回调不得重入 Runtime 并直接推进时间。
- 同一批次的事件由 Runtime 统一提交，再发布给 UI。

## 6. 迁移期双系统策略

严禁双写。可采用短期 Shadow Compare：
1. 旧逻辑只读地计算预期结果；
2. 新 Runtime 产生唯一权威结果；
3. 对比双方差异并记录；
4. 差异不得通过旧逻辑覆盖 Runtime；
5. 每个 Feature 切换后移除旧写路径；
6. 只有该 Feature 完成回归后才关闭影子比对。

不能让旧 bundle 与 Runtime 同时控制同一位置、HP、资源、技能 Ready、任务进度或敌方意图。

## 7. Debug / Production 隔离

Debug Command 仅开发构建可用：
- StepNextBatch；
- RunUntilTerminal；
- InjectTransportTimeout；
- DuplicateInboxResult；
- DumpRuntimeSnapshot；
- CompareReplay；
- ResetDebugScenario。

正式 UI 不显示或调用这些命令。生产包应在构建时排除危险调试能力或由显式开发模式保护。

## 8. 错误处理与用户提示

错误必须有稳定 Code、Domain、Retryability、CorrelationId 和本地化说明键。不得只在 console.log 写错。

建议分类：
- INVALID_COMMAND
- STALE_REVISION
- INVALID_PHASE
- TARGET_NOT_VISIBLE
- OUT_OF_RANGE
- CAPABILITY_UNAVAILABLE
- RESOURCE_CONFLICT
- MOVEMENT_BLOCKED
- REQUEST_PENDING
- REQUEST_UNKNOWN
- V3_RECONCILIATION_REQUIRED
- SESSION_TERMINAL
- SAVE_INCOMPATIBLE

Unknown 必须显示“正在核对/等待确认”，不能显示为失败或成功。

## 9. 生命周期与清理

- BattleSession 具有明确 Active / PausedPresentation / Resolving / Terminal / Disposed 生命周期。
- ReturnToHangar 取消 UI 订阅、输入监听、动画句柄和旧场景引用。
- 不得因返回菜单而删除 V3 World 或丢弃已接受 Tick。
- Restart 创建新 BattleId，不复用旧 EventId / CommandId。
- 重进战斗不能遗留暂停遮罩、旧日志、旧弹体、旧 Promise 回调或旧 Read Model。
- 所有异步结果必须验证 BattleId/RequestId，过期 Session 的结果不得写入新战斗。

## 10. 必须具备的集成测试

- index.html 与 battle.html 同一 Session 状态一致；
- UI 命令不直接修改领域对象；
- Preview 不改变 Revision/BTU/资源；
- 重复 CommandId 不重复执行；
- 同一事件批次只发布一次；
- 迷雾投影不泄漏敌方隐藏状态；
- 返回菜单清理订阅和输入；
- 旧 Session 的延迟回调不能污染新 Session；
- UI 动画暂停/失败不影响逻辑时间；
- battle.html Debug 操作不绕过 Runtime；
- 正式入口的移动/攻击/技能操作均经 Facade。

## 11. 完成标准

只有当正式 index.html 已通过本契约、原版功能迁移矩阵和正式玩家流程验收后，才能宣称“原版 Space 已接入 Battle Runtime”。battle.html 单独可运行、单元测试通过或 Runtime 模块连通均不足以构成产品集成完成。