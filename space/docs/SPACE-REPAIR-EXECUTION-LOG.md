# Space 产品修复执行记录

最后更新：2026-12-04  
工作分支：`feature/space-battle-integration`

> 本记录只登记已提交代码和可核验结果。GitHub 写入成功不等于本地执行测试通过；没有 CI/运行证据的项目保持“待验证”。

## 1. 当前已确认的产品问题

| ID | 问题 | 当前事实 | 状态 |
|---|---|---|---|
| FIX-BOOT-01 | Windows 启动脚本编码/批处理解析不稳定 | 用户报告中文乱码，且 `[SPACE]` 被 CMD 当成命令 | 已替换为 ASCII BAT + Node 启动器，待 Windows 实机验收 |
| FIX-BOOT-02 | 默认启动错误入口 | 旧 `run.bat` 默认打开 `battle.html` | 已改为默认 `index.html`；`--debug` 打开 `battle.html` |
| FIX-BOOT-03 | 固定端口冲突导致启动失败 | 旧脚本检测 5180 后直接退出 | 新启动器从指定端口开始寻找空闲端口；若已占用端口是 Space 服务则复用 |
| FIX-BOOT-04 | 无服务健康检查 | 旧脚本只用 curl 检测页面 | 新增 `/health` JSON 健康端点，启动器等待健康检查 |
| FIX-BOOT-05 | npm 与 BAT 启动行为不一致 | npm start 直接执行 build + server | `npm start` / `npm run dev` 改为共用 `run.mjs` |
| FIX-REPO-01 | 浏览器用户配置误入版本库 | 曾跟踪 `space/.edge-profile8/` 与 `space/.edge-profile9/` 共 647 个文件，含 Cookies、History、扩展和缓存 | 已从当前分支 Git Tree 移除，并加入根 `.gitignore` |
| FIX-APP-01 | 正式 UI 未接入新 Runtime | `index.html` 仍加载旧 `src/bundle.js` / `src/main.js`；Runtime 仅在独立模块/演示页中 | 未修复，最高优先级产品集成工作 |
| FIX-V3-01 | V3 Adapter 不是完整真实交付闭环 | 当前 Runtime 的 port 可以接入 adapter，但默认 Runtime 仍使用本地演示决策；恢复对账能力受 V3 公开契约限制 | 未修复，不得宣称真实 V3 可玩闭环 |
| FIX-UI-01 | 调试页与正式游戏体验断裂 | `battle.html` 是独立 BattleSim 演示 UI；与原版 HUD/关卡不是同一 Application Session | 未修复，随 Application Facade 一并整改 |

## 2. 本轮已提交代码

### 2.1 启动链

- 新增 `space/run.mjs`：统一启动流程、构建、端口探测、Space 服务复用、健康等待、正式/调试入口选择。
- 重写 `space/run.bat`：只保留 ASCII 命令，避免 CMD 代码页与批处理解析问题。
- `space/server.mjs` 新增 `GET /health`，返回应用标识与健康状态。
- `space/package.json` 的 `start`、`dev` 共用启动器，新增 `start:debug`。
- 新增 `space/tests/server.test.mjs`：验证健康端点、根路径正式入口和调试入口。
- `npm test` 纳入服务器入口测试和 BattleApplication 命令边界测试。首次 CI 运行确实捕获到健康端点实现缺失（测试失败），已修复 `server.mjs` 路由插入；后续 CI 的 `npm test`、架构/内容/build 检查及两条浏览器 Smoke 均通过。
- 新增 `space/src/battle-application.js`：建立 Application 命令边界，支持移动/武器排程/推进、CommandId 幂等、Revision、订阅、重入保护和深层不可变 Read Model；Runtime 新增受控武器排程 API。测试覆盖后 GitHub CI 通过。
- 新增 `space/src/battle/legacy-scenario.js`：把原版地图、地形、玩家/敌方单位与资源转换为版本化、深层不可变的 Legacy Scenario DTO；补充测试并纳入 `npm test`。该 DTO 是内容迁移边界，不是 Runtime 已支持原版玩法的证明。

启动用法：

```powershell
cd space
.\run.bat
.\run.bat --debug
.\run.bat --no-open
.\run.bat --port 5200
npm start
npm run start:debug
```

端口策略：默认从 5180 开始；若端口已由本 Space 服务占用则复用；若是其他程序占用则继续尝试后续端口。不会擅自结束用户进程。

### 2.2 仓库隐私与卫生

- 根 `.gitignore` 忽略 `space/.edge-profile*/`。
- 当前分支 Git Tree 已移除两个 Edge Profile 目录下 647 个跟踪文件。
- 这项清理只移除浏览器配置/缓存，不删除游戏源码、关卡、文档或 V3 文件。

## 3. 尚未完成的真正项目修复

### P0 — 正式入口接入 BattleApplication

当前事实：正式入口加载旧版 `src/bundle.js`，旧 `src/main.js` 仍直接驱动旧 `state`、旧回合、旧 AI；新 `BattleRuntime` 在 `src/battle/runtime.js`，`battle.html` 由独立 `demo-ui.js` 驱动 `createFleetDemoSim`。这三条路径没有形成单一战斗会话。

必须按顺序完成：

1. 建立 `BattleApplication` / `BattleSession`，拥有唯一 Runtime 实例和明确的 session 生命周期。
2. 定义命令结果与只读 View Model；UI 不得写 Runtime/Domain 内部状态。
3. 将原版关卡地图、单位、任务内容转换为正式 Space Domain 初始化数据；不把 demo 固定 A/B 编队作为正式关卡。
4. 把原版地图 Canvas、HUD、技能栏接到 Read Model。
5. 先完成一条可验证移动闭环，再接武器准备/发射/弹体/命中/摧毁/终局。
6. 让敌方 AI 只生成计划/意图，由 Runtime 排程与结算；不得旧 AI 和新 Runtime 双写。
7. 把 `battle.html` 改成同一 BattleApplication 的 Debug Presentation，而非独立模拟器。
8. 以自动化测试证明正式 UI 与 Debug UI 观察的是同一 Session。

完成标准：正式 `index.html` 中至少一条原版真实关卡流程由新 Runtime 单一驱动；旧逻辑不再写入已迁移实体。

### P1 — 原版功能迁移

按迁移矩阵逐项处理地图/地形/视野/任务、技能、机甲形态、近战、戒备、图鉴、战报、胜负与重开。每项都要有内容定义、命令映射、Read Model、测试和 GUI 验收。不得以删除旧功能来降低接入难度。

### P1 — 真实 V3 交付闭环

1. 核对 V3 Web 当前公开 HTTP 契约与实际响应。
2. 完成 World 初始化/读取、Order 创建/选择/推进、Ready 结果读取与 Inbox 提交。
3. Ready 只进入 Inbox，不自动释放技能。
4. Unknown 必须阻塞逻辑时间；同 RequestId 对账。
5. 若 V3 当前公开接口不能证明某个已接受请求的最终状态，则把它作为明确发布阻断，不伪造恢复成功，也不修改 `v3/`。

### P2 — 发布级可靠性

存档、恢复、重放、WEGO/BTU 参数冻结、同刻批次、反应、跨回合行动、摧毁生命周期、GUI 黄金流程和 CI 发布证据。

## 4. 当前验收状态

| 验收项 | 状态 |
|---|---|
| ASCII BAT 启动入口已提交 | 已提交；GitHub Linux CI 全部通过，仍待用户 Windows 实机验证 |
| 自动端口选择/复用 | 已提交；GitHub CI 中 server.test 通过，Windows 端口复用仍待实机验证 |
| 服务健康端点 | 已提交；首次 CI 暴露 handler 未实际插入，修正后 server.test 与后续 CI 通过 |
| 正式入口默认 index.html | 已提交，待 GUI 验证 |
| Debug 参数入口 | 已提交，待 GUI 验证 |
| Edge Profile 清理 | 已提交；GitHub 分支对比确认不再跟踪 Profile 文件 |
| BattleApplication 命令边界与单元测试 | 已提交；GitHub CI 通过 |
| Legacy Scenario DTO 与映射测试 | 已提交；单元测试步骤通过，整条最新 CI 待完成 |
| 正式 UI 接入 Runtime | 未完成 |
| 原版功能完整迁移 | 未完成 |
| 真实 V3 World/Order/Ready 闭环 | 未完成 |
| 崩溃恢复与存档 | 未完成 |
| 完整可玩融合版 | 未完成 |

## 5. 不可违反的工程约束

- 所有本轮及后续 Space 修改仅限 `space/`、必要的仓库级 `.gitignore` 与 Space CI 文件。
- `v3/` 下任何文件、接口、规则、数据模型和文档均不修改。
- 不删除原版玩法或内容来伪造迁移完成。
- 不以独立 Demo、假 Ready、本地内存 Map 或空对账实现冒充正式融合。
- 每个修复提交都应带自动化测试；涉及玩家流程的修复必须有 GUI 验收。
- 没有测试证据的状态不得标记为通过。


## 2.3 APP-02：Terrain Domain 第一批

- 新增 `space/src/battle/terrain-domain.js`：Space 六类地形定义、TerrainBoard、移动/视线阻挡和资源/效果语义查询。
- 扩展 `space/src/battle/legacy-scenario.js`：DTO 保留原版地形名称、每回合 charge/heat 变化和已声明效果标签；未知地形拒绝。
- 新增 `space/tests/terrain-domain.test.mjs`，并纳入 `npm test`；扩展 Legacy DTO 测试。
- 语义依据为原版 `space/src/terrain.js`；不将 charge/heat 转换为 V3 Liquid。
- 目前仅完成 Domain 与 DTO 层，尚未接入 Runtime Movement Grid 或正式 Canvas；不标记为 Runtime/GUI 验证通过。


## 2.4 APP-02 / APP-03：地形接入移动与同刻占位

- `createGrid` 接入 TerrainBoard，分别提供移动阻挡、视线阻挡和地形单元查询。
- `BattleRuntime` 支持 TerrainBoard 尺寸，并验证初始飞船位置不越界、不落在阻挡格、不重复占格。
- 同一 Movement 批次按共同占用快照仲裁；争抢同一目的格的移动全部失败，不使用数组顺序决定赢家。
- 新增/扩展移动与 Runtime 测试覆盖地形格、阻挡出生点和同刻争抢。
- 该实现尚未让原版 AI 生成 Runtime 移动计划，旧 AI 仍是独立写状态路径；不能据此宣称多单位原版移动迁移完成。


## 2.5 APP-01 / APP-02：Legacy Scenario 装载切片

- 新增 `legacy-runtime-adapter.js` 与 `legacy-runtime-adapter.test.mjs`，从版本化 DTO 创建 Runtime 基础舰船实体和 TerrainBoard。
- 适配器要求显式时间配置，不生成虚构武器，不映射 V3 Liquid；保留旧单位的 Space 战术属性。
- 测试实际创建 BattleRuntime 并检查双方单位、资源属性、技能 ID 与地形语义。
- 当前仍是基础装载切片，不代表旧 AI/技能/视野/任务/UI/V3 闭环已迁移。


## 2.6 Application Revision 并发保护

- Application 命令增加可选 `expectedRevision` 乐观并发检查；旧 Revision 命令返回 `STALE_REVISION`，不修改 Runtime 状态。
- 幂等 CommandId 重放仍优先返回首次结果，避免重试被后续 Revision 变化误拒绝。
- 对应测试已纳入 `npm test`。


## 2.7 Legacy Scenario 信息保真补齐

- Scenario DTO 扩充保存资源站、分支房间、敌方生成配置及巡逻/守卫 AI 元数据。
- Runtime Entity 适配保留敌方角色、巡逻、锚点、警觉/残影等字段，供后续 AI Planning 迁移使用。
- 测试覆盖 DTO 与 Runtime 适配的信息保真；AI 仍未迁移为 Runtime 计划，玩家视野投影仍未完成。


## 2.8 V3 Web Host 契约审计

- 只读核验 `v3/src/JarSystem.V3.Web/Program.cs` 与 `GameSession.cs` 的公开 HTTP 路由、Singleton 会话、Tick/Select/Reset 行为。
- 新增 `SPACE-V3-WEB-CONTRACT-AUDIT.md`，记录当前缺少稳定 WorldId/OrderId/RequestId、幂等 Tick 提交和 RequestId 结果对账接口的事实。
- 结论：当前 Web Host 可供演示和状态观察，但不足以证明可靠 V3 Tick 屏障与崩溃恢复。Space 侧不得自动重试 Unknown Tick，也不得伪造 Ready。
- 本审计没有修改 `v3/`；真实 V3 生产闭环保持发布阻断。


## 2.9 Enemy Telegraph 攻击结算切片

- 新增纯敌方技能选招/覆盖格 Planner，接入 Runtime Telegraph 锁定与 Application 命令。
- Telegraph 在后续 Impact 批次按锁定覆盖格命中/打空；同刻移动先于 Impact 结算。
- 技能资源在 Impact 时由仍存活的攻击者支付；目标已离开仍支付，攻击者提前摧毁则取消且不扣费。
- 战斗效果模型支持稳定值损失，归零时设置 stunned 战术状态。
- 集成测试覆盖激光命中、玩家移动打空、迷雾可见性门槛、资源扣除；Combat 测试覆盖同批维稳损失。
- 仍未迁移正式 HUD、完整敌方回合、范围技能多目标和玩家技能全套结算。


## 2.10 Application/Runtime 浏览器验证页

- 新增 `battle-app.html` 与 `battle-app-entry.js`，以原版随机 Scenario 构造 Application Session。
- Canvas 消费 Read Model；验证玩家移动预览/提交、敌方移动规划、Telegraph 锁定与结算的交互入口。
- 新增 `run.bat --app` / `npm run start:app`，不改变默认正式入口。
- 新增 `battle-app-smoke.mjs` 并纳入 `npm run check`；CI 已验证真实 Headless 浏览器加载与初始化。
- 该页面仍是迁移验证原型，不代表正式 UI 切换或完整玩法完成。


## 2026-12-04 — APP-04 玩家技能执行切片

- 将 Legacy Player Skill 从只读预览推进到 Application 命令与 Timeline Impact 结算。
- 新增 `ReleasePlayerSkill`，并在 Runtime/BattleSim 中实现计划校验、未来事件排程、资源费用结算、批次伤害/维稳效果与失败取消。
- 新增执行测试，验证 Arc 命中、资源扣除、CommandId 重放幂等和资源不足拒绝。
- 尚未接入正式或迁移验证页面 HUD；Scorch/Dash/Knockback 与 V3 Ready 联动仍是独立后续任务。


## 2026-12-04 — APP-04 玩家技能执行与浏览器操作切片

- 增加 `ReleasePlayerSkill` 命令，并在 Impact 批次执行原版技能伤害、维稳损失、资源费用和 Vent 热量回落。
- 增加技能提交时覆盖格锁定、Impact 时位置复核；同刻 Movement 先于 Impact，目标离开覆盖格则记为 Miss。
- 增加技能 BTU 槽和未来资源预留，阻止同一艘船同一 BTU 重复提交技能，以及未来技能资源超额预留。
- 增加 Flame/Incendiary 动态地形熔痕、Blink 位移、Core 击退的 Runtime 效果；TerrainBoard 采用不可变快照替换。
- Application 原型页增加技能选择、瞄准预览和释放操作；渲染覆盖格。浏览器 Smoke 实际点击技能瞄准并释放 Vent，验证页面与 Application/Runtime 命令闭环。
- 最新验证提交 `6e730f29a6eba7a39f82965fdb4489b63537f256` 的 Space CI 完整成功。
- Core 击退撞障碍的额外伤害/维稳损失、地形回合回复/过热、完整玩家行动权限与真实 V3 闭环继续保持未完成，不以当前切片宣称可玩融合版。


## 2026-12-04 — WEGO 计划/统一结算与终局屏障

- Application 原型改为玩家移动/技能与敌方移动/Telegraph 先计划，再统一推进 Movement→Launch→Impact。
- Smoke 改为浏览器真实点击技能计划、敌方行动锁定与统一结算；覆盖了 UI→Application→Runtime→Canvas 的命令路径。
- Terminal Resolution Barrier 阻止终局后继续推进更晚 BTU 的 RoundStart/资源回复，并关闭 Timeline 的新事件入口。
- 场景初始资源保持 DTO 原值；地形资源回复仅在后续 RoundStart 边界发生。
- 上述实现仍是 WEGO 的首个切片，尚未构成完整计划状态机、完整行动权限、V3 Tick/Ready/Inbox 可靠闭环或完整原版玩法。


## 2026-12-04 — Team Intel Projection

- Runtime 新增 A/B 双阵营可见格、探索格和最后观察地形快照。
- Team Read Model 隐藏当前不可见敌方的实时状态；未知格不泄漏真实 TerrainKind/阻挡信息。
- 新增 3 个 RoundStart 的敌方 Ghost 生命周期；重新进入视野刷新最后目击状态。
- Canvas 增加未知/探索遮罩与 Ghost 标记。
- 新增 Runtime 与 Canvas 测试；CI 结果以最新 GitHub Actions Run 为准。


## 2.11 Legacy Skill / Objective / Intel 纵向集成

- 玩家八项旧技能已接入 Application 预览与 Release 命令，按 Runtime 资源预留、Timeline Movement/Impact、EffectBatch、TerrainBoard 替换和击退规则结算。
- Blink 在 Movement 阶段提交位移，先于同 BTU Impact；玩家技能锁定覆盖格，目标移动离开后打空。
- Runtime 新增 RoundStart：等待前一回合事件闭包后推进 PulseDriver、重锁 K，并结算地表 charge/heat 回复。
- Intel 现在区分 visible/explored/remembered terrain 与 last-known enemy contacts；ghostTurns 按 RoundStart 递减，玩家 Read Model 不暴露隐藏单位/AI 内部状态。
- Legacy Scenario 保留场景 ID、seed、provenance 和 clear-hostiles 目标；Runtime 根据 Ship Lifecycle 推导目标进度，Prototype 显示目标状态。
- Terminal Barrier 在终局后清理普通未来事件，但继续排空已接受 projectile/Telegraph/Player Skill Impact；确保发射者被摧毁不撤销已发射弹体。
- CI Run `47348853890`：Unit and content tests、Chrome browser smoke 均成功。


## 2026-12-04 — Objective Read Model

- Legacy objective definitions and scenario provenance now flow through the Runtime adapter.
- Runtime derives `eliminate-faction` progress from authoritative destroyed Ship states.
- Battle Application prototype HUD displays objective progress; browser smoke checks the objective text.
- Added tests for initial and completed objective state.
- Other objective types remain in migration backlog.


## 2026-12-04 — RoundStart 回复与过热

- Scenario DTO/Adapter 保留原版统计字段；Runtime Read Model 输出统计快照。
- RoundStart 执行地砖 charge/heat 回复；玩家热量回复后达到上限时承受 6 点绕过护盾/防御的船体伤害。
- BattleSim 新增显式 system damage 入口；系统伤害可触发 Destroyed/Terminal Barrier。
- 增加测试覆盖地砖回复后的过热伤害与统计增量。


## 2026-12-04 — Per-round action slots and mecha melee

- Runtime 为每艘船维护移动/行动/形态切换槽，并在 RoundStart 重置。
- 移动取消可在未提交移动段时回滚槽位；MovementPlan ID 使用稳定唯一生成器。
- 机甲近战、形态切换和戒备均经 BattleApplication 命令提交。
- 近战改为统一 WEGO Impact 结算，不再由 UI 点击后立即推进。
- Application 暴露 pending melee 状态；统一结算按钮覆盖移动、技能、近战与敌方 Telegraph。


## 2026-12-04 — 行动力、维稳停机与敌方计划槽

- Runtime 准入/Read Model 增加稳定性调整后的 movementAllowance；玩家、机甲、敌方基础行动力分别按原版规则计算。
- 未声明 legacy movement/stability 的通用 Runtime 单位保留无上限移动能力，不被 legacy 规则误伤。
- RoundStart 执行 stunned 停机回合，清除 stunned 并锁定该回合行动槽。
- Enemy 已提交移动仍可锁定 Telegraph；敌方移动与攻击分别占用槽位，避免重复规划。
- 增加行动力、停机与敌方 Telegraph 测试。


## 2026-12-04 — Enemy vision / hidden Telegraph boundary

- 敌方攻击计划使用敌方自身 vision/LOS，不再错误地依赖玩家 vision。
- Application Lock/Resolve Telegraph 命令不再返回隐藏计划详情；Runtime 提供仅布尔的锁定状态供 UI 决定是否启用统一结算。
- 玩家 Read Model 只暴露可见敌方及其 Telegraph；状态栏只计可见 Telegraph。
- Telegraph 锁定敌方计划移动终点；移动未达到该终点时 Impact 取消。
- 增加隐藏敌方攻击、可见投影、移动后攻击和移动失败取消测试。


## 2026-12-04 — 玩家状态与敌方情报 HUD

- Team Read Model 投影可见敌方战斗数据；Ghost 保留最后目击的旧数值快照。
- Battle Application 页面增加玩家 HUD、可见敌方情报卡和敌方残影卡。
- HUD 只用当前 Team Read Model 与 Intel Ghost，不读取 Runtime 私有状态。
- Browser Smoke 增加玩家/敌方 HUD 文本存在性检查。

## 2026-12-04 — Team-scoped enemy Read Model contract

- Explicitly redact enemy `skillIds` from team-scoped ship projections; tactical capability internals must not leak through the player-facing Read Model.
- Preserve the distinction between an absent Telegraph (property omitted) and an actual Telegraph payload; the team Read Model keeps the property absent until a real Telegraph exists.
- Regression coverage: `team Read Model hides enemies outside vision and strips enemy AI internals`.
- GitHub Actions Run `47353060539` on commit `60058e4f8a662ac1220994fa9ac313a2d91972da`: Unit/content tests, architecture/content/build checks, and browser smoke all passed.
- This validates the current Application prototype projection only. The formal `index.html` still uses the legacy bundle and remains the next product-level integration blocker.


## 2026-12-04 — Round lock return contract and Telegraph regression

- Latest Space CI run `47353786950` exposed three Runtime tests that failed at Telegraph scheduling with `ROUND_NOT_LOCKED`, despite calling `commitRound()`.
- Make the round-lock operation return a minimal immutable lock receipt rather than building a full Runtime snapshot at the state-transition boundary.
- Strengthen the movement-plus-Telegraph regression test to assert the returned `Locked` phase and pending-resolution state before scheduling impacts.
- This is a diagnostic/correctness patch; it does not weaken the explicit round lock requirement or alter V3.
- Re-run the complete Space CI before treating the change as verified.


## 2026-12-04 — Round lock and generated browser bundle

- Fixed the Telegraph scheduling regression without weakening the explicit WEGO round lock. `commitRound()` now returns a minimal immutable lock receipt; the movement-plus-Telegraph regression asserts both the returned `Locked` phase and pending resolution state.
- The latest unit-test run now passes the complete test suite; architecture and content checks also pass.
- The next blocker was stale `space/src/bundle.js` (24 generated modules versus the current source graph). Space CI now regenerates the bundle before validation and, on pushes to `feature/space-battle-integration`, commits the generated bundle when it differs.
- CI must verify the generated bundle is committed and that the browser smoke stages execute. At the time of this record, the formal `index.html` still used the legacy runtime; the formal entry was subsequently cut over in the section below.

## 2026-12-04 — Formal index Application cutover

- Replaced the formal `index.html` legacy bundle boot with `src/presentation/battle-product-entry.js`; the debug `battle-app.html` remains a separate diagnostic page.
- Added a product Presentation that creates a Legacy Scenario DTO and one BattleApplication session, renders the existing Space canvas/HUD shell from team Read Models, and sends movement, skill, transform, melee, guard, and round-resolution commands through the Application boundary.
- Restored the existing 8-skill / 4-slot loadout interaction and Codex display within the formal page. Skill preview and release use Application preview/command APIs; movement uses Application preview/command APIs.
- Added `tests/product-entry.test.mjs` and included it in `npm test` to guard the formal entry path and prevent imports of legacy gameplay mutation handlers.
- Deterministic scenario seed is available through `?seed=<integer>`; absent a seed, a session seed is generated and recorded in the Scenario DTO.
- This is an initial product-entry vertical integration, not a completed migration: original weapon/projectile behavior, full event-log semantics, advanced enemy presentation, pause/session lifecycle, and real V3 World/Ready/Inbox delivery remain incomplete. The Legacy adapter preserves explicitly authored weapon definitions and leaves absent weapons null; it never invents defaults. The formal product scenario separately equips an explicit starter railgun as scenario content.
- No CI result was awaited as a condition for this implementation. Automated checks remain available for later verification; GUI behavior still requires a browser acceptance pass.


### Follow-up security correction — team-scoped event visibility

- The first product entry draft read `app.read().events` to populate the combat log. That snapshot is unscoped and can contain hidden enemy planning facts; using it in the player HUD would violate the established Intel boundary.
- Removed the unscoped trace read. Until a team-scoped `CombatLogView` is implemented, the log panel displays an explicit migration placeholder rather than leaking global events.
- Extended the product-entry boundary test to forbid `app.read()` in the player Presentation.


## 2026-12-04 — Team-scoped CombatLog and post-movement action validation

- Added an immutable team-scoped `combatLog` projection to `BattleApplication.readForTeam`; the player HUD now consumes this projection instead of the unscoped Runtime trace.
- The projection is allowlist-based and sanitizes incoming damage so hidden enemy identity, skill selection, and plan details are not exposed. Tests cover friendly Guard, hidden Telegraph redaction, and incoming damage.
- Player skill preview now validates target range using grid Chebyshev distance. Planned movement determines the action origin; skill Impact is scheduled after the final movement segment and revalidates the locked origin.
- Blink's locked origin is its committed dash landing cell, preserving the intended Movement-before-Impact order.
- GitHub Actions Run `47355818091` on `884947be04c3a775ba377c48eac8eddc1e972c51`: Unit/content tests, architecture/content/build checks, and formal + battle browser smoke completed successfully.
- CombatLog remains a safe subset, not full original combat-log parity. The real V3 Ready/Inbox loop and persistence are still not complete.


## 2026-12-04 — V3 Tick fail-closed guard and HTTP contract audit

- Space V3Adapter now blocks a new `BATTLE_TICK` RequestId while a previous Tick is Pending, Unknown, Accepted, or Completed without Inbox commit.
- Replaying the same RequestId returns its existing record; no second transport call is made. A new Tick is permitted only after ResultId ingestion and Inbox commit.
- Tests cover lost response → Unknown → blocked new Tick, same-ID replay, and next-Tick admission after Inbox commit.
- Read-only audit of `v3/src/JarSystem.V3.Web/Program.cs`, `GameSession.cs`, and `WorldCommitObservation.cs` confirms the current API has no RequestId lookup/idempotency, no durable request ledger, and no durable active-session recovery. The Space transport's `X-Request-Id` header is not consumed by current endpoint handlers.
- `WorldCommitInfo` is an internal post-commit observation, explicitly not a historical event stream; WorldVersion cannot reconcile a particular HTTP request.
- Gate E is therefore BLOCKED for production Tick integration. The Adapter guard is process-local safety, not crash-safe exactly-once delivery. The `v3/` tree remains unmodified.


## 2026-12-04 — CombatLog redaction regression and resource facts

- Extended the team-scoped combat-log regression to exercise a real enemy projectile impact: the receiving team sees damage and its own target, but not the hidden attacker's identity or weapon ID.
- The attacking team's damage entry exposes its own source ship but omits the opposing target identity. Projectile launch entries remain reduced to friendly ship + impact BTU.
- Corrected terrain resource regeneration projection to preserve only the declared `charge`/`heat` before/delta/after values from the Runtime event's `changes` payload; the previous projection read nonexistent top-level fields and silently discarded the actual resource facts.
- This is a focused read-model correctness/security slice. It does not implement event-time visibility for enemy actions, complete combat-log parity, or V3 integration.
- CI was not used as a gate for continuing implementation; the added regression is committed for the next local/automated test pass.


- Follow-up UI slice: the formal product combat log now renders the projected charge/heat deltas (including negative changes) instead of a generic regeneration line. A source-level product-entry regression guards the projection-to-text mapping.


## 2026-12-04 — Team-scoped movement narration

- Runtime now records a `ship.moved` fact for each committed movement segment, with only that ship's before/after coordinates and committed segment number.
- The team CombatLog projection allowlists this fact only for a ship belonging to the reading team. Enemy movement remains absent from the opposing team's log; no raw movement plan/path is forwarded.
- Added a regression with both teams moving in the same BTU: team A sees A-1's committed segment and cannot discover B-1's identity or movement through its log.
- This records actual committed movement, not planned movement. Blocked/cancelled plans do not fabricate movement facts.



## 2026-12-04 — Event-time visibility for hostile movement

### Implemented (tests added; execution not yet verified)

- Movement resolution now collects all committed normal-movement and dash transitions, applies the entire same-BTU movement batch, then evaluates sight from the post-movement observer positions. This avoids logging a partial, iteration-order-dependent view of simultaneous movement.
- Runtime keeps the normal authoritative `ship.moved` / `ship.dashed` facts. It additionally records an internal `enemy.movement.observed` fact with separate teams that saw the origin and destination.
- Team projection derives only safe forms:
  - saw origin and destination: `enemy.moved.spotted` with both positions;
  - saw origin only: `enemy.moved.lost` with the last visible position, never the hidden destination;
  - saw destination only: `enemy.entered.vision` with the newly visible position, never the hidden origin;
  - saw neither: no hostile movement narration.
- The formal HUD renders each safe form. Friendly movement projection remains unchanged.
- Regression coverage includes entering vision, leaving vision, remaining visible throughout, and moving entirely outside vision. These tests passed in Space CI run #599 (head `bbe28e9ad30f30d871a885b7a472c0ea86418ef7`); the formal-entry browser smoke passed, but full manual GUI acceptance remains open.

### Boundaries

- These facts describe committed movement only; planned paths remain private.
- The movement event-time visibility uses current post-batch observer positions and the same vision-radius/line-of-sight rule as Intel.
- Enemy AI plans, paths, weapon launches, and impacts still require separate event-time visibility and redaction rules.
- Tests passed in CI run `47358750409`.

## 2026-12-04 — Event-time visibility for enemy Telegraphs

### Implemented (tests added; execution not yet verified)

- At the moment `enemy.telegraph.locked` is emitted, Runtime snapshots which opposing team(s) currently see the enemy's actual position using the same observer radius and line-of-sight rules as team Intel, evaluated directly at the event point.
- The raw internal event retains `visibleToTeams`, the enemy team/planned origin, and a copy of the locked Telegraph facts. This is historical evidence; later Intel refreshes do not rewrite it.
- `BattleApplication.readForTeam(team)` now projects `enemy.telegraph.spotted` only when that team appears in the event-time visibility snapshot. The public projection uses an explicit field allowlist and does not expose the visibility metadata.
- The formal combat log renders a spotted Telegraph as an enemy preparing an attack.
- Regression coverage checks visible-at-lock disclosure, hidden-at-lock suppression, and that revealing the enemy later does not retroactively add the historical Telegraph to the player's log.

### Boundaries

- The current slice covers enemy Telegraph lock events and committed hostile movement. It does not yet make `enemy.plan`, hidden movement paths, enemy launches, or other hostile actions narratable.
- Visibility is evaluated at the Telegraph lock event and planned attack origin, not inferred from current Intel at read time.
- The event stores no generic full Intel snapshot; it stores the minimum team visibility decision and a bounded set of Telegraph facts.
- Unit/content tests and all three headless Chromium browser smoke entries passed in CI run `47358750409`. This is CI verification, not manual Windows GUI/L6 or real V3 integration acceptance.



## 2026-12-04 — Formal product entry / WEGO round lifecycle

- `index.html` 切换到 BattleApplication 产品入口；`legacy.html` 保留旧 bundle 回退；`battle-app.html` 作为同一 Application 的调试视图。
- `run.bat --debug` / `--app` 统一打开 `battle-app.html`，不再把旧 `battle.html` Demo 当作 Debug 权威。
- Runtime 增加 Planning/Locked/Resolving/Terminal 回合阶段、CommitRound 和完整推进至 RoundStart 的语义。
- 回合锁定后拒绝新行动；Resolve 按 Movement/Launch/Impact/Pulse 推进，RoundStart 后重置行动槽、处理停机、回复与过热。
- 正式 Browser Smoke 增加真实 Canvas 移动计划后释放 Vent 技能，再结束回合推进到下一 RoundStart。
- Legacy Smoke 与 Application Prototype Smoke 分开执行；CI 生成 bundle 并对并发推送进行重试。
- 尚未通过完整 Windows GUI/L6 和真实 V3 World/Tick/Ready/Inbox/持久化恢复验收。


## 2026-12-04 — Integrated green verification checkpoint

- Branch `feature/space-battle-integration` code tree at `bbe28e9ad30f30d871a885b7a472c0ea86418ef7` passed GitHub Actions Run `47358750409`; current branch head `466c1d469a73efc5df740f8aaf62be1dc28c65c2` is an empty follow-up commit with no file changes.
- Bundle regeneration, unit/content tests, formal product browser smoke, classic legacy browser smoke, and BattleApplication prototype smoke all completed successfully.
- Product smoke covers loadout start, movement, Vent preview/release, enemy response, round advancement, pause without BTU advancement, resume, return-to-loadout, and clean new-session re-entry.
- Legacy smoke covers the classic entry and deterministic coolant tile scan. The formal product entry remains separate from the generated legacy bundle.
- CombatLog now includes event-time filtered enemy Telegraphs and committed hostile movement observations; hidden enemy plans/paths remain excluded.
- V3Adapter's unresolved-Tick guard and related state-machine tests are included in the passing unit/content suite. Production V3 integration remains BLOCKED by the missing V3 RequestId/idempotency/lookup and durable session contract documented in `SPACE-V3-GATE-REVIEW.md`.
- This checkpoint verifies the current vertical slice only; weapon/projectile parity, active defense/interception, full hangar/ship selection, manual GUI/L6 acceptance, and real V3 integration remain open.

## 2026-12-04 — Event-time visibility for hostile launches and impact attribution

### Implemented and verified

- BattleSim accepts an optional Runtime-supplied visibility callback; standalone BattleSim users remain compatible when no callback is provided.
- A projectile launch records the launcher's position and the opposing teams that could see that position at launch time.
- Team CombatLog projection emits `enemy.weapon.launched` only to teams that saw the hostile launcher at launch. It omits projectile IDs, weapon IDs, and the internal visibility array.
- Damage resolution records source visibility at Impact time. A friendly `damage.received` entry includes only the opposing sources visible to that team at impact, with their positions. Hidden sources remain anonymous; the raw source list is not forwarded.
- Regression tests cover visible hostile launch, visible attacker attribution at impact, and the hidden-attacker case.
- Space CI run #617 passed the full Unit and content tests and Browser smoke at head `99bbe16f6240c2870b9a8fb41d8e1d32f08efb9e`. This is a browser smoke, not full manual GUI acceptance.

## 2026-12-04 — Event-time visibility for hostile launches and impact attribution

- Projectile launch facts now capture which opposing teams could see the launcher at launch time; only those teams receive hostile launch narration.
- Damage facts capture source visibility at impact time. A team sees an attacker identity only when that attacker is visible at the moment damage is applied; otherwise incoming damage remains anonymous.
- The team CombatLog projection allowlists visible source position/identity and omits projectile IDs, weapon IDs, raw source IDs, and internal visibility metadata for hidden attackers.
- The formal HUD presents visible source positions rather than internal ship identifiers.
- Regression coverage includes visible/hidden hostile launches and visible/hidden incoming damage attribution. GitHub Actions Run #617 (47359897404, head 99bbe16f6240c2870b9a8fb41d8e1d32f08efb9e) passed unit/content tests, generated-bundle verification, formal product browser smoke, legacy browser smoke, and BattleApplication prototype smoke.
- Manual Windows GUI/L6 acceptance, active defense/interception, full weapon/projectile parity, and real V3 Ready/Inbox integration remain open.


## 2026-12-04 — Remove local fake V3 pulse behavior

- Runtime 不再在无 V3 port 时通过 `readySkills` 伪造 Tick 资格。
- 删除 Pulse Accepted 自动排程战术技能的错误耦合；Accepted 只提交 V3 Inbox，Ready 不自动释放技能。
- 增加原 RequestId 的 Unknown reconciliation 入口，明确区分 Accepted、Rejected、Unknown。
- 正式 HUD 显示 V3 World 连接状态；当前无合格多 World Host 时明确标记战术离线演练。
- V3 Web Demo 仍不满足正式 Host 契约，不将其伪装成每船独立 World；`v3/` 目录保持未修改。

## 2026-12-04 — V3 Tick barrier is World-scoped

- Changed the V3Adapter unresolved-Tick guard from a battle-global lock to a World-scoped lock keyed by `payload.worldId`.
- Distinct Worlds may now have independent Pending / Unknown / Accepted-but-uncommitted Tick requests when the Host declares multi-World capability.
- A second Tick for the same World is still rejected until its prior Result is committed to Inbox. Missing World IDs conservatively share one lock.
- Added regression coverage for concurrent independent World progression, same-World blocking, and release after Inbox commit.
- The existing singleton demo host remains explicitly incompatible; no files under `v3/` were changed.

## 2026-12-04 — Single-flight Unknown Tick reconciliation

- V3 World Pulse Port now coalesces concurrent `resolve(request)` calls for the same RequestId into one in-flight operation. This prevents duplicate reconciliation, duplicate ResultId ingestion, and competing Inbox commits.
- BattleRuntime applies the same single-flight rule at its public `resolveUnknownTick(requestId)` boundary. Concurrent callers share one result and cannot race to consume the port's resolved decision twice.
- Regression tests exercise both the Port and Runtime boundaries with concurrent calls and assert one transport submission / one Inbox commit.
- This does not change the Unknown policy: no new Tick is admitted for that World until the original request is reconciled and its result is committed.

## 2026-12-04 — Immutable RequestId payload binding

- V3Adapter now treats RequestId as an immutable idempotency key: a replay must preserve both request kind and canonical payload.
- Canonical comparison sorts object keys while preserving array order, so equivalent JSON objects are accepted even if their key insertion order differs.
- Reusing a Tick RequestId for another World or different BTU/payload is rejected with `DUPLICATE_REQUEST`; transport is not called again.
- Regression coverage confirms key-order equivalence and rejects cross-World payload substitution.

## 2026-12-04 — Fail-closed multi-World Tick capability

- Per-World Tick concurrency is now conditional on `transport.capabilities.multiWorld === true`.
- Hosts that do not advertise multi-World support retain the original global unresolved-Tick barrier even when callers supply different World IDs.
- Added regression coverage proving a singleton/non-capable host cannot concurrently advance World A and World B.

## 2026-12-04 — Validate V3 World checkpoint identity before Inbox commit

- The World Pulse Port now validates the Tick result against the World requested for that ship.
- A result must contain the exact expected `worldId` and a non-negative integer `worldVersion`; wrong-World, missing-version, and malformed-version results remain Unknown.
- Invalid results are not ingested or committed to the Space Inbox, so a malformed host response cannot release the Tick barrier or be attributed to another World.
- Added regression tests for World identity mismatch and invalid checkpoint version. Durable checkpoint persistence/recovery remains a host-side requirement.

## 2026-12-04 — BattleRuntime multi-World Tick vertical integration

- Added an integration regression using two eligible ships bound to separate V3 Worlds and one shared Space BattleRuntime pulse.
- Both requests are created from the same BTU pulse, independently resolved through the capability-gated World Pulse Port, validated against their own World checkpoint identity/version, and committed to the shared Space Inbox.
- The test asserts one Tick per World, both K budgets consumed exactly once, and no Pending/Unknown barrier remains after both commits.
- This verifies the Space-side multi-World vertical slice against a contract fake; it does not verify a real V3 Host implementation.

## 2026-12-04 — Immutable ship-to-World binding

- V3 World Pulse Port now pins each ship to the first valid World ID observed during its Battle session.
- A later resolver change for that ship is rejected with `WORLD_BINDING_CHANGED` before any V3 transport call, preventing an in-flight Battle from silently switching authoritative Worlds.
- Regression coverage confirms the mapping is stable across eligibility and Tick resolution.

## 2026-12-04 — Authored weapon data migration slice

- Legacy Scenario DTO now validates and preserves an optional weapon definition with explicit ID, damage, shield damage, range, and projectile BTU.
- Legacy Runtime Adapter forwards only the authored weapon data. A missing weapon remains `null`; no arbitrary default weapon is injected.
- Regression tests cover schema normalization/rejection, DTO immutability, adapter propagation into Ship Domain, and BattleApplication `LaunchWeapon` scheduling through projectile Impact damage.
- The existing Runtime projectile pipeline remains the sole execution authority. The formal product entry still needs target selection, range/LOS preview, launch controls, and browser smoke coverage.



## 2026-12-04 — Weapon action slot and post-movement Launch admission

- `BattleRuntime.scheduleWeapon` no longer defaults directly to `currentBTU + 1`; it resolves the earliest legal Launch BTU after the actor's final planned movement segment.
- Admission checks projected actor/target positions against weapon range. BattleSim retains the final live-position range check when the Launch event executes.
- Weapon scheduling now consumes the actor's per-round action slot, preventing a second weapon/skill/guard/melee action from being committed by the same ship in one round.
- Added Runtime regressions for duplicate weapon scheduling and firing only after a movement segment brings the target into range.
- Test source was added; tests were not run here. No CI run was started or awaited. The implementation remains on `feature/space-battle-integration`.
- Remaining weapon work: migrate weapon definitions into the formal Legacy adapter; model projectile trajectory/guidance and target-loss policy; define ammo and recovery semantics from explicit content contracts; add active defense/interception as a separate reaction system.


## 2026-12-04 — Weapon migration boundary clarification

- The versioned Legacy Scenario DTO validates and preserves explicitly authored weapon data; the Legacy Runtime adapter maps that data into Space Ship Domain without synthesizing a starter weapon.
- The default product scenario still needs an authored primary-weapon content decision, and the formal product UI still needs target selection, range preview, and fire control.
- The current Runtime action-admission change builds on the existing authored-weapon vertical slice; it does not replace or regress that DTO mapping.


## 2026-12-04 — Formal HUD primary-weapon targeting

- Added `weapon-btn` to the formal product entry. The button toggles aiming, confirms a selected target, or cancels targeting.
- The weapon range overlay is computed from the player's planned post-movement position and the authored weapon range. The selected hostile target is highlighted.
- Target admission in Presentation is limited to operational hostiles in `readForTeam('A')` at their currently observed positions; Intel ghosts, hidden units, and hidden future movement endpoints cannot be selected or used for range preview.
- Confirmation dispatches `LaunchWeapon` through BattleApplication. Runtime remains authoritative for action-slot, movement ordering, projected range and Launch-time range checks.
- Added source-level product-entry assertions. Not executed here; no CI run was started or awaited. The formal product scenario now supplies an explicit starter Railgun; generic Legacy DTOs still do not invent weapons. Headless Chromium smoke verifies the weapon control enters/cancels aim mode; actual launch/impact is covered by Application and Runtime tests.
- Open design: guided/retargeting weapon types, en-route collision/dynamic obstruction, ammunition/recovery, and interception. Direct Railgun LOS, fixed-aim trajectory and target-loss behavior are implemented.


## 2026-12-04 — Branch progress reconciliation and weapon terrain LOS

- Reconciled remote branch history after prior checkpoint `c1ddc560`: the branch already contained two follow-up commits, `bb917052` (explicit starter Railgun on the formal product player unit) and `3664cb58` (expose equipped weapon range as presentation metadata). The previous roadmap/log statements that the default product scenario had no weapon were stale and have now been corrected.
- Changed `space/src/battle/runtime.js`: weapon admission now rejects targets blocked by `this.grid.hasLineOfSight`; BattleSim receives a deferred LOS callback so the final Launch check uses the initialized current grid.
- Changed `space/src/battle/battle-sim.js`: optional `lineOfSightAt` callback is validated and used at Launch; blocked launches log `weapon.obstructed` and do not create projectiles.
- Changed `space/src/presentation/battle-product-entry.js`: range overlay now filters cells using the shared Bresenham `hasTerrainLineOfSight` helper; target selection rejects targets behind walls/crates.
- Changed tests: `battle-runtime.test.mjs`, `battle-sim-runtime.test.mjs`, and `product-entry.test.mjs` now cover planning-time obstruction, Launch-time revalidation, and HUD LOS behavior.
- Space CI Run #802 passed the complete unit/content suite, generated-bundle verification, and Browser smoke. Manual GUI acceptance remains open.
- Remaining: projectile travel/guidance and target-loss semantics; visible projectile/impact feedback; ammo/recovery; interception and defensive reaction windows.


## 2026-12-04 — Deterministic BTU projectile flight

- Changed `space/src/battle/combat.js`: Projectile now captures immutable launch origin and target aim position, current position, flight duration and BTU progress. Weapon projectile duration is validated as an integer BTU. Added pure `advanceProjectile` interpolation.
- Changed `space/src/battle/battle-sim.js`: positive-duration projectiles schedule `projectile.advance` events once per BTU in the Impact phase; those events update spatial position without applying damage. The existing `projectile.impact` remains the only damage event.
- Impact uses fixed launch-time aim: if the target is destroyed or has moved from its locked position, the projectile is removed and logs `projectile.missed`; no damage is applied. Zero-BTU weapons retain immediate impact. Projectiles are independent of their owner and continue through terminal draining even after the firing ship is destroyed.
- Changed `space/tests/battle-sim-runtime.test.mjs`: added coverage for intermediate BTU positions, target movement causing a miss, and owner destruction not cancelling an in-flight projectile.
- Changed `space/docs/SPACE-BATTLE-RUNTIME-CONTRACT.md`, `SPACE-BATTLE-IMPLEMENTATION-GUIDE.md`, and `SPACE-PRODUCT-INTEGRATION-ROADMAP.md` to record the new contract and remaining work.
- Space CI Run #802 passed the projectile flight regression suite, complete unit/content tests, generated-bundle verification, and Browser smoke.
- Remaining: impact/miss effect feedback, guided/retargeting behavior, en-route collision and dynamic obstruction, ammunition/recovery, active defense/interception.


### Follow-up — team-safe projectile presentation

- Reconciled concurrent branch commits that added launch-time source/target visibility evidence and exposed projectiles through team-scoped Runtime Read Models. Preserved those changes and removed a duplicate visibility-field declaration introduced while both work streams were advancing.
- Updated `space/src/presentation/battle-canvas.js` to draw visible in-flight projectiles and draw an origin trail only when the Read Model supplies a disclosed origin.
- Added Canvas rendering and Runtime team Read Model regression tests. Hidden hostile launcher identity remains omitted while the friendly target can still see an incoming projectile.
- Updated the Runtime contract, implementation guide, and roadmap. Space CI Run #802 passed the complete unit/content suite and Browser smoke; manual GUI acceptance remains open.


### Follow-up — Safe projectile miss narration

- Added the firing ship ID to internal projectile miss facts so `BattleApplication` can project only friendly misses into that team's CombatLog.
- Hostile weapon-launch narration now gates target identity on launch-time target visibility evidence; source visibility alone no longer authorizes target disclosure.
- The formal product combat log distinguishes target movement from target destruction/invalidity. No projectile ID, hidden target ID, or visibility metadata is exposed.

## 2026-12-04 — GuardShip mitigation now participates in Impact

- Fixed a behavior gap: GuardShip previously set `tacticalState.guarding` and logged a 30% reduction but the damage resolver ignored that state.
- Impact resolution now applies a deterministic 30% reduction to shield and hull damage channels, rounding the remaining damage upward to avoid exceeding the advertised mitigation.
- The mitigation runs before charged passive defense; GuardShip remains active until RoundStart clears it and consumes the ship's action slot.
- Added combat math and Runtime action regression tests, plus a team-safe `guarded` damage fact and UI narration. Active projectile interception remains a separate future gate.


### 2026-12-04 — Projectile terrain-path collision and dynamic obstruction

- Added a deterministic supercover grid traversal for each BTU projectile segment in `space/src/battle/battle-sim.js`, including side cells touched at diagonal corners. The projectile is removed at the first blocking cell and emits `projectile.blocked`; the scheduled Impact event then safely becomes a no-op.
- Added the `projectileBlockedAt` callback to BattleSim and bound it in `space/src/battle/runtime.js` to the current Grid's bounds and `isBlocked` state. This avoids relying on the terrain snapshot captured at launch and makes blockers introduced during flight effective on the next BTU advance.
- Added three focused tests in `space/tests/battle-sim-runtime.test.mjs`: static terrain collision along a multi-cell BTU segment, a dynamic blocker appearing between projectile advances, and diagonal corner-touch collision. `space/src/battle-application.js` now projects friendly blocked-shot facts without target identity, and `space/src/presentation/battle-product-entry.js` renders a terrain-blocked message; `space/tests/product-entry.test.mjs` covers that presentation.
- Updated the Runtime contract, implementation guide, migration map, product roadmap, and acceptance plan. Tests have not been executed in this work session; no CI was started or awaited.
- Remaining: moving-unit interception/collision, guided/retargeting behavior, impact/miss effects, ammunition/recovery, and active defense/interception.

## 2026-12-04 — Projectile terrain collision and blocked-shot feedback verified

- Projectile flight now checks every BTU segment against the live battle grid and terminates at the first blocking terrain cell.
- Supercover traversal includes cells touched at exact diagonal corners, preventing shots from slipping through a wall corner.
- The owning team's CombatLog receives a sanitized `projectile.blocked` fact with the blocked cell and no opposing target ID; the product HUD explains the terrain block.
- Space CI Run #837 passed the complete unit/content suite, generated browser bundle verification, and headless Chromium Browser smoke.

## 2026-12-04 — Active projectile interception ADR

- Drafted `SPACE-ACTIVE-DEFENSE-INTERCEPTION-ADR.md` after GuardShip mitigation was made effective.
- The ADR separates passive charged defense, round-long GuardShip mitigation, and provider-owned projectile interception.
- Recommended interception semantics include explicit responseBTU cost, no cost without a valid threat, deterministic same-window capacity arbitration, fail-closed provider failure, and non-recursive reactions.
- This is a design contract only; active interception remains unimplemented and no V3 files were changed.

## 2026-12-04 — GuardShip lifecycle verified

- Added Runtime regression coverage proving GuardShip consumes the ship's action slot, its 30% Impact mitigation is active during the committed round, and the guarding flag clears at RoundStart.
- Space CI Run #848 passed unit/content tests, generated browser bundle verification, and headless Chromium Browser smoke.



## 2026-12-05 — Projectile collision with moving hostile ships

- BattleSim evaluates each projectile's current BTU segment against live operational ship positions after terrain supercover checks. The first hostile ship touched along the segment receives the projectile damage channels; the projectile is removed, so its scheduled original-target Impact becomes a no-op.
- Friendly ships are transparent. Friendly fire remains disabled because the current Weapon contract has no explicit friendly-fire capability.
- Collision damage joins the same BTU EffectBatch. The original target at its locked endpoint remains handled by the existing Impact event.
- Added two BattleSim regression tests: a hostile unit moving into the next live projectile segment is hit instead of the locked target; a friendly unit does not block the projectile. Added product-log narration coverage and acceptance cases T-035/T-036.
- BattleApplication projects the collision only to the firing team and omits the struck ship identity, exposing only the collision position.
- Tests have been authored but not executed here. No CI was started or awaited. No files under v3/ were changed.


## 2026-12-05 — Provider-owned active projectile interception

- Added validated, explicit InterceptionProvider definitions and passed them through BattleRuntime into BattleSim. No default provider is synthesized and GuardShip remains a separate mitigation action.
- Projectile advances are batched before interception collection. Eligible hostile threats open a delayed response at currentBTU + responseBTU; responses that complete at/after Impact deadline fail without charge consumption.
- Revalidation at response completion checks provider activation, provider ship status, projectile existence, hostile ownership, deadline, radius and optional LOS. Successful interception removes the projectile and then consumes one charge.
- Multi-provider threats are reserved by provider priority and stable provider ID. A failed provider reservation is not silently substituted to a lower-priority provider. Same-provider threat ranking is deterministic; reaction resolution does not recursively open another response.
- Added regression coverage for no-threat/no-cost, multi-threat capacity, insertion-order invariance, provider failure/no substitution, late response and team-safe log projection. HUD narration and runtime/ADR/roadmap/acceptance docs were updated; acceptance cases T-037 through T-039 cover the new rules.
- Tests are authored but not executed. No CI was started or awaited. No files under v3/ were changed.


## 2026-12-05 — Mission Objective projection vertical slice

- Added `space/src/battle/objectives.js` as a pure projection module. Current supported objective contract: `eliminate-faction` for player/enemy factions; unsupported objective kinds are surfaced explicitly rather than guessed.
- Team Read Models derive objective progress from the full internal destruction-event history after projecting it into anonymous, team-scoped aggregate facts. The objective stream is not truncated with the HUD's last-100 CombatLog entries; no opposing unit ID is included in the player-facing facts.
- The formal HUD reads the Application's objective projection. Runtime's internal objective recount remains available for diagnostics and is not the formal HUD source.
- Added reducer tests for replay, clamping, unsupported kinds, immutability, complete-history projection beyond the HUD log window, and identity de-duplication, plus an Application integration test proving a real kill completes the objective without leaking the hostile ID.
- This is the first independent objective slice. Ordered/multi-stage objectives, escort/hold/collect conditions, richer failure conditions, and persistence remained future work at this checkpoint; ordered sequences and objective-linked success/failure evaluation were added in subsequent slices.


## 2026-12-05 — Homing projectile and terminal lock-loss slice

- Extended `createWeapon` with validated `guidanceMode` (`direct` default, `homing`) and `guidanceRange`; extended immutable Projectile state with guidance state, fixed speed, and last velocity.
- Homing launch computes speed from the initial endpoint and fixed projectileBTU. Every Impact advance updates the lock to the target's current committed position and steers toward it while the target is operational, in guidance range, and visible by LOS.
- Target destruction, guidance-range exit, and LOS loss transition once to terminal `lost` state and append `projectile.lock-lost`. The projectile continues with its last velocity; no automatic reacquisition or deadline extension occurs. At Impact, a homing projectile that has not reached its locked target position records `projectile-shortfall` and misses.
- Team Read Model exposes lock-loss reason only to the firing team and omits target ID; formal HUD narration is connected.
- Added authored tests for direct default/invalid guidance config, moving-target tracking, range/LOS/target-destroyed lock loss, post-loss continued flight, application team privacy, and HUD narration. Tests have not been executed; no CI was started or awaited.


- Verification note: these tests were added to the branch but have not been executed in this work session. Do not treat the module as test-passing until the local test suite or CI reports a successful run.


## 2026-12-05 — Ordered Mission Objective sequence module

- Added `kind: sequence` as a pure projection contract with ordered child stages. The first version supports `eliminate-faction` stages only; escort, hold, collect, timed, and branching stages remain explicitly unsupported.
- Each stage consumes only the remaining ordered event facts after its predecessor completes. A fact with an aggregate count may be partially consumed, allowing one multi-destruction event to complete one stage and advance the next without leaking enemy identities.
- The Read Model exposes aggregate mission progress, remaining work, per-stage completed/active/locked state, and active stage. HUD renders the active stage title.
- Invalid stage arrays, duplicate IDs, unsupported kinds/factions, and invalid counts fail closed. Existing flat objectives remain compatible.
- Added tests for sequence progression, unlock timing, aggregate batch allocation, and malformed definitions. No local test command or CI result was available during this change; do not mark the tests as passing.


## 2026-12-05 — Mission Outcome evaluation slice

- Added `space/src/battle/mission-outcome.js`, a pure evaluator over objective projection results. It is independent of BattleRuntime's winner/result and has no Runtime, DOM, persistence, reward, or V3 dependencies.
- Policy contract: success requires an `all` or `any` objective ID rule; optional failure objective IDs use any-match semantics. Failure wins simultaneous ties. Missing policy, invalid modes/IDs, unknown references, and referenced unsupported objectives return explicit `unsupported`.
- The evaluator preserves a prior terminal outcome when supplied, preventing a terminal state from being reversed by later inputs.
- Runtime transports optional authored policy through the team snapshot; Legacy Scenario DTO and adapter preserve it; BattleApplication evaluates it from team-safe objectives; HUD distinguishes mission success/failure from combat result.
- Added pure reducer, DTO, Application integration, and Presentation source tests. Not run in this session; no passing result is claimed.

## 2026-12-05 — Integration verification of projectile and mission outcome slices

- Verified branch commit `fe3e79fd41c70881efa766c7daa38f01098fac3d` with Space CI Run #985: [workflow evidence](https://github.com/Lazyair150/space-game/actions/runs/47378361138).
- The full CI job passed dependency installation, browser bundle generation/check, unit tests, architecture checks, content checks, build verification, Chrome setup, and headless browser smoke for the formal product, legacy entry, and battle application.
- The run includes the ordered Mission Objective projection, Mission Outcome evaluator, projectile persistence/collision, homing lock-loss, and active interception regression suites.
- During verification, corrected test fixtures to respect BTU flight duration and the Runtime's requirement that scheduled actions occur after the current BTU. No production combat rule was weakened.
- This verifies automated CI only. Manual desktop/mobile GUI acceptance, full mission/reward progression, persistence/recovery, and the V3 Gate E contract remain open.
- No files under `v3/` were changed.



## 2026-12-05 — Mission Outcome CI verification boundary

- Space CI Run #47378566743 passed on commit `879589e3f65ef64eb35548fa8476f7de5bb5bac3`, including the evaluator, policy transport, DTO/adapter, team Read Model, formal HUD, and tests present in that commit.
- Added a real player-loss Application regression afterward in commit `90167d9ee17cfe2990a8111f0eaae2035d9c77bb`; Space CI Run #47378754634 completed successfully.
- The formal product scenario authors `clear-hostiles` as success and `protect-player` as failure. Generic scenarios remain policy-neutral unless they explicitly author a policy.


## 2026-12-05 — Mission Reward manifest projection

- Added `space/src/battle/mission-rewards.js`, a pure projection from terminal Mission Outcome plus authored reward definitions into deterministic claims.
- Supported claim kinds are `currency`, `unlock`, and `capacity`; quantity validation applies to currency/capacity. Unknown kinds, duplicate IDs, invalid targets, or malformed quantities return `unsupported` with no partial claims.
- Claims use stable `missionId:rewardId` identifiers. Failure outcomes create no claims; active outcomes remain pending; unsupported outcomes remain unsupported; successful outcomes without authored rewards return explicit none.
- Runtime and Legacy DTO/adapter preserve authored reward definitions; BattleApplication emits the team-scoped manifest; victory UI calls claims “pending settlement”.
- This module does not grant inventory, persist claims, or call V3. Pure reducer, DTO, adapter, Application, and Presentation tests have been authored; the newest reward-manifest suite has not yet been verified by CI.


### Mission Reward CI evidence

- Reward projector, stable mission identity, scenario DTO and Application/HUD integration passed Space CI Run #47379700020 on commit `2f7be59b`.
- The later adapter identity-propagation test initially failed because its fixture did not pass `missionId` into the DTO. The fixture was corrected in commit `08922ca6`; workflow Run #47379822030 was still in progress at the latest check. Treat that additional adapter test as pending until its run completes.


### Mission Reward owner-team verification

- Added explicit `missionOwnerTeam` (default A) to Runtime and Legacy Scenario DTO/adapter. Mission Outcome and Reward claims are evaluated only for that team; the opposing team receives `not-mission-owner` with an empty claim list.
- Added a Team B owner integration case proving the opposing Team A cannot receive Team B mission claims.
- Space CI Run #47380139384 passed on commit `141440784cbc4faa4e18b57424f8f3ea79f8cebd`, including the reward manifest suite, owner-team projection, adapter transport, and non-default owner regression.
- Reward claims remain a deterministic preview only. No inventory grant, profile mutation, persistent claim ledger, or V3 call exists in this slice.

### Combat impact visibility and canvas feedback

- Captured target visibility at damage Impact time. The team-safe combat log includes the impact position only for teams that could see the target at that exact event; it never adds the hostile target ID.
- Battle Canvas draws recent, deterministic markers for visible damage impact, projectile strike/block, interception, miss, lock loss, unavailable interception, and friendly damage. Event markers expire after one BTU and do not depend on wall-clock timing.
- Added Application privacy and Canvas regression tests. Space CI Run #47380139384 passed on commit `141440784cbc4faa4e18b57424f8f3ea79f8cebd`; no V3 files were changed.
