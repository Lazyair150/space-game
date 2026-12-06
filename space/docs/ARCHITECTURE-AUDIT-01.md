# SPACE TACTICS 世界模型与转移边界审计 01

> 状态：事实审计 + 目标契约 + 迁移建议  
> 日期：2026-12-04  
> 范围：`space/`（JavaScript 游戏本体）  
> 约束：本文件只审计、记录、设计和验收，不修改游戏代码。  
> 对应基线：仓库 `6f27c3ff`，`space/` 目录最后一次变更为 `f314310`（Initial commit）。

---

## 0. 结论摘要

Space 已经具备可玩的战术循环、数据化技能、同源几何预览和承诺式敌方意图，这些设计资产应当保留。

但当前 Space 没有一个真正的“世界运行边界”：

- 全局 `state` 同时承载世界状态、UI 状态、表现状态和统计信息；
- `actions`、`combat`、`battle`、`ui`、`main`、`vision`、`intent`、`geometry` 都直接写这份状态；
- 玩家命令没有统一的结果类型、失败语义和事件输出；
- AI 的“规划”函数会顺手修改敌人警觉和巡逻索引；
- 渲染层会裁剪 `state.fx`；
- 规则入口的阶段校验不完整，且存在一个已确认的形态切换 UI 契约错误；
- 工程门禁 `arch` / `content` 指向不存在的文件，smoke 仍指向旧项目路径。

因此，下一步不是把 V3 的 Zone/Workbench/TransitionScope 搬进 Space，而是建立一个**最小规则内核**：

```
WorldState  —— 保存世界数据，不执行规则
Rules       —— 纯计算与查询，不修改状态
Commands    —— 唯一合法写入入口，先验证后提交
Invariants  —— 只检查，不修复
Host        —— 输入、渲染、表现，不直接修改世界
```

本审计不主张一次性重写。迁移应按“门禁 → 事实基线 → 状态拆分 → 命令边界 → 不变式/事件 → AI 意图 → 确定性对账”的顺序切片推进。

---

## 1. 审计范围与方法

### 1.1 审计范围

本文件覆盖：

- `state.js`：状态字段与所有权；
- `actions.js`、`combat.js`、`battle.js`：玩家行动、战斗原语、回合推进；
- `ai.js`、`intent.js`、`main.js`：敌方规划、意图提交、敌方回合调度；
- `ui.js`、`ui/panels.js`、`geometry.js`、`vision.js`、`render.js`：宿主与表现层对状态的写入；
- `terrain.js`、`terrain/generate.js`、`pathfinding.js`、`skills.js`：纯规则/数据依赖；
- `package.json`、`tests/selftest.mjs`、`tests/smoke.mjs`、`build.mjs`：工程门禁与构建链。

### 1.2 审计方法

1. 逐文件读取公开导出与 `state` 引用；
2. 用写入点扫描找出所有直接赋值/自增/数组修改；
3. 对每个写入点判断它属于：世界状态、UI 状态、表现状态、统计/复盘；
4. 对每条规则入口检查：阶段、资源、目标、失败语义、写入集；
5. 运行现有 `npm test` 作为行为基线；
6. 检查 `node build.mjs` 的产物稳定性与 `bundle.js` 一致性。

### 1.3 非目标

本次整改明确不做：

- 不重写战斗系统；
- 不修改现有技能数值；
- 不重新设计敌人 AI；
- 不改变地图生成算法；
- 不迁移到 C#；
- 不引入 ECS；
- 不引入完整 Event Sourcing；
- 不建立通用游戏引擎；
- 不为架构统一而拆分没有实际职责冲突的模块。

---

## 2. 事实基线

### 2.1 运行与测试

- `npm test`：20 个 case 全部通过（`selftest-world.js` 10 + `selftest-rules.js` 10）。
- `tests/smoke.mjs`：默认 `APP_URL` 仍为旧项目路径 `file:///D:/godot/programs/jar-system-dotnet/poketactics/space/index.html`，当前目录下不可直接使用。
- `package.json` 的 `arch`、`content` 指向 `../tools/arch-check.mjs`、`../tools/content-check.mjs`，仓库根没有 `tools/`，`npm run check` 必然失败。
- `build.mjs` 会把 `src/*.js` 打成 `src/bundle.js`；当前源码为 CRLF，构建器在 `body.replace(/^/gm, '  ')` 时会在 CRLF 的 `\r` 之后插入两个空格，导致重新构建后 `bundle.js` 出现全文件行尾空格差异。构建产物不稳定，是门禁问题，不是内容差异。
- `space/docs/` 原先不存在；`SPACE.md` 引用的 `docs/WORLD.md`、`docs/LEVELS.md`、`docs/COMBAT_AI.md`、`docs/METHOD.md` 等文档全部缺失。

### 2.2 模块职责现状

| 模块 | 当前职责 | 是否写 `state` | 备注 |
| --- | --- | --- | --- |
| `state.js` | 单一状态树 + camera/view | 定义 | 世界/UI/表现/统计混在一起 |
| `actions.js` | 玩家移动、变形、技能、近战、戒备 | 是 | 实际上的玩家命令层，但无统一结果 |
| `combat.js` | 伤害、命中、击退、地形、日志、回合结束、胜负 | 是 | 原语和流程混在一起 |
| `battle.js` | 单位构造、地图重置、回合计时、资源回复 | 是 | `resetGame` / `startPlayerTurn` 是隐式命令 |
| `ai.js` | 敌方选招、移动规划 | 是 | `planEnemyMove` 规划时会改警觉/巡逻 |
| `intent.js` | 敌方意图提交/清除 | 是 | 意图是“承诺”，应属于世界状态 |
| `main.js` | 启动、主循环、敌方回合调度 | 是 | 直接移动敌人、推进阶段 |
| `ui.js` | 面板、输入、提示 | 是 | 直接改 `phase` / 瞄准状态 |
| `ui/panels.js` | 图鉴/装载面板 | 是 | 改 panel 标志与 `playerSkillIds` |
| `geometry.js` | 几何/覆盖计算 | 是 | `computeAim/getCoveredTiles` 纯，但 `refreshAim` 写 state |
| `vision.js` | 视野、残影 | 是 | `updatePlayerVisibility` 写 `visible/explored` |
| `render.js` | 渲染 | 是 | 末尾裁剪 `state.fx` |
| `terrain.js` | 地砖数据/恢复 | 否 | 纯 |
| `terrain/generate.js` | 地图生成 | 否 | 但读取 `state.map` 判断阻挡，生成依赖当前世界 |
| `pathfinding.js` | BFS/可达/距离 | 否 | 纯查询 |
| `skills.js` | 技能数据 | 否 | 纯数据 |

结论：Space 的“模块划分”是文件职责划分，不是写权限边界。几乎所有玩法模块都拥有对全局状态的部分写权限。

---

## 3. 状态所有权

### 3.1 当前 state 字段分类

| 类别 | 字段 | 应有权威 | 当前实际写入者 |
| --- | --- | --- | --- |
| 世界核心 | `turn` | World | `battle.startPlayerTurn` |
| 世界核心 | `phase` | World | `combat.endPlayerTurn`、`combat.checkGameOver`、`battle.startPlayerTurn`、`ui.toggleSkill/cancelSkill`、`main` |
| 世界核心 | `mode` | World | `actions.setMode`、`battle.resetGame` |
| 回合标记 | `hasMoved` / `hasActed` / `hasModeSwitched` | World | `actions.*`、`battle.startPlayerTurn` |
| 世界核心 | `map` | World | `battle.resetGame`、`combat.scorchTiles` |
| 世界核心 | `player` / `enemies` | World | `battle.resetGame`、`actions.*`、`combat.*`、`main.runEnemyTurn`、`vision.syncEnemyGhosts` |
| 世界核心 | `intents` / `enemy.intent` | World | `intent.computeIntents/clearIntents` |
| 世界核心 | `result` | World | `combat.checkGameOver` |
| 配置 | `playerSkillIds` | World/Bootstrap | `main.boot`、`ui/panels` |
| UI | `selectedSkill`、`aim`、`coveredTiles`、`reachable` | Host | `ui.*`、`geometry.refreshAim`、`actions.*` |
| UI | `mouseWorld`、`hoverTile`、`uiDirty`、`loadoutOpen`、`codexOpen` | Host | `ui.*`、`main.frame`、`render` |
| 表现 | `fx` | Host | `actions.*`、`combat.*`、`render`（裁剪） |
| 复盘 | `log`、`stats` | Meta | `combat.pushLog`、`actions.*`、`combat.*` |
| 视野投影 | `visible`、`explored` | World-derived | `vision.updatePlayerVisibility` |

关键问题不是“字段太多”，而是**同一个字段有多个语义不同的写入者**。例如 `phase` 同时被战斗流程和 UI 瞄准逻辑改写；`state.player` 同时被移动命令、伤害原语和敌方回合改写。

### 3.2 直接写入点清单（首轮）

玩家行动：

- `actions.js:22-28`：移动写 `player.r/c`、`hasMoved`、`reachable`、`uiDirty`；
- `actions.js:36-40`：变形写 `player.mode`、`mode`、`hasModeSwitched`、`reachable`；
- `actions.js:76`：技能扣资源；
- `actions.js:99-106`：冲刺写玩家位置和 `reachable`；
- `actions.js:111`：泄压写玩家热量；
- `actions.js:137-150`：技能写 `stats`、`hasActed`、`selectedSkill`、`aim`、`coveredTiles`、`uiDirty`，并调用 `endPlayerTurn`；
- `actions.js:164-176`：近战写 `stats`、`hasActed`、`uiDirty`，并调用 `endPlayerTurn`；
- `actions.js:188-198`：戒备写 `guarding`、`stats`、`stab`、`hasActed`、UI 字段，并调用 `endPlayerTurn`。

战斗/回合：

- `combat.js:17-20`：`pushLog` 写 `log`、`uiDirty`；
- `combat.js:24-32`：`endPlayerTurn` 写 `phase`、`selectedSkill`、`aim`、`coveredTiles`、`reachable`、`uiDirty`；
- `combat.js:95-116`：`applyDamage` 写 `hp`、`stab`、`stunned`、`alive`、`fx`；
- `combat.js:119-141`：`damageUnit` 写 `stats`、`alerted`、`lastKnown`；
- `combat.js:144-160`：`knockback` 写 `r/c`；
- `combat.js:163-169`：`scorchTiles` 写 `map`；
- `combat.js:172-189`：`checkGameOver` 写 `phase`、`result`、`uiDirty`。

回合/调度：

- `battle.js:105-140`：`resetGame` 整体重写 `state`；
- `battle.js:152-167`：`regenUnit` 写 `energy`；
- `battle.js:173-183`：`beginUnitTurn` 写 `energy`；
- `battle.js:185-223`：`startPlayerTurn` 写 `turn/phase/UI/行动标记/guarding/skipPlayerTurn/energy`，并调用 `applyDamage`；
- `battle.js:225-228`：`finishEnemyPhase` 推进到下一回合。

AI/意图/主循环：

- `ai.js:38-83`：`planEnemyMove` 在“规划”时写 `enemy.alerted`、`enemy.lastKnown`、`enemy.patrolIdx`；
- `intent.js:12-37`：`computeIntents` 写 `state.intents` 和 `enemy.intent`；
- `main.js:64-103`：`runEnemyTurn` 直接写 `enemy.r/c`，调用 `beginUnitTurn`、`executeSkill`、`finishEnemyPhase`；
- `main.js:28/48`：启动写 `playerSkillIds`、`skipPlayerTurn`。

UI/表现：

- `ui.js:251-256`：选择技能写 `phase='SKILL_PHASE'`、`selectedSkill`、`reachable`；
- `ui.js:264-273`：取消技能写 UI 字段并恢复 `phase='MOVE_PHASE'`；
- `ui.js:294-299`：施法后清 UI 字段；
- `ui.js:304-314`：结束回合清 UI 字段并调用 `endPlayerTurn`；
- `ui.js:337-345`：形态切换调用 `setMode`，但把返回值当对象用；
- `ui/panels.js:51/56/103/108/144`：写 `codexOpen`、`loadoutOpen`、`playerSkillIds`；
- `geometry.js:157-164`：`refreshAim` 写 `aim`、`coveredTiles`；
- `vision.js:51-62`：`updatePlayerVisibility` 写 `visible`、`explored`；
- `render.js:413`：渲染末尾写 `state.fx`（过滤已消亡特效）。

---

## 4. 规则入口与失败语义

### 4.1 现状

| 入口 | 阶段检查 | 资源检查 | 目标检查 | 失败返回 | 备注 |
| --- | --- | --- | --- | --- | --- |
| `movePlayerTo` | 有 | 无 | 可达集合 | `{ok:false,reason}` | 较完整 |
| `setMode` | 部分 | 无 | 无 | `boolean` | UI 当对象用，见 5.1 |
| `executeSkill`（玩家） | 无 | 有 | `aim` | `{ok:false,reason}` | 不拒绝 `GAME_OVER` |
| `executeSkill`（敌方） | 无 | 有 | `aim` | 同上 | 由 `ENEMY_TURN` 调度间接保证 |
| `meleeAttack` | 无 | 无 | 相邻敌人 | `{ok:false,reason}` | 不拒绝 `ENEMY_TURN/GAME_OVER` |
| `guardPlayer` | 部分 | 无 | 无 | `{ok:false,reason}` | 允许 `SKILL_PHASE` |
| `endPlayerTurn` | 仅拒绝 `GAME_OVER` | 无 | 无 | `void` | 任何阶段都可调用 |
| `runEnemyTurn` | 有 | 无 | 无 | `void` | 直接改敌人位置 |
| `computeIntents` | 无 | 无 | 可见/存活 | `void` | 写意图 |
| `refreshAim` | 仅 `SKILL_PHASE` | 无 | 无 | `void` | 纯几何模块里的写入口 |

### 4.2 已确认的功能缺陷

**缺陷 A：形态切换 UI 与 `setMode` 返回契约不一致。**

- `actions.js:32-44` 的 `setMode(mode)` 返回 `boolean`；
- `ui.js:337-345` 的 `toggleMode()` 读取 `result.ok` 与 `result.mode`；
- 布尔值的 `.ok` 恒为 `undefined`，因此 `if (!result.ok)` 恒真，函数提前返回；
- 结果是：**按钮和 F 键都无法完成形态切换**，且提示文案为 `undefined`。
- 这是当前真实可复现的行为缺陷，不是仅架构问题。

**缺陷 B：`executeSkill` / `meleeAttack` 缺少完整阶段门。**

- 玩家技能入口不检查 `phase === 'SKILL_PHASE'`，也不拒绝 `GAME_OVER`；
- 近战入口不检查 `phase`，也不拒绝 `ENEMY_TURN/GAME_OVER`；
- 正常 UI 可能不会触发，但规则入口本身不成立，且 `window.__pt` 可直接调用。

**缺陷 C：AI 规划函数带副作用。**

- `planEnemyMove`（`ai.js:38-83`）在返回路径前写 `enemy.alerted`、`enemy.lastKnown`、`enemy.patrolIdx`；
- 同一函数既用于“计算”，又用于“提交部分状态”；
- 若调用方只想预览或重算，世界已被修改，无法保证规划纯度和可重放性。

**缺陷 D：UI/渲染写世界/表现状态。**

- `ui.toggleSkill` 直接改 `phase`，使 `phase` 同时承担“世界阶段”和“UI 瞄准模式”；
- `geometry.refreshAim` 在几何模块中写 `state`；
- `render.js:413` 在渲染中裁剪 `state.fx`；
- `ui/panels.js` 直接改 `playerSkillIds`，装载配置不属于表现层。

**缺陷 E：全局状态对外暴露。**

- `main.js:171` 的 `window.__pt = { state, ... }` 暴露完整状态对象；
- 浏览器控制台、扩展或测试脚本可绕过所有命令直接写世界；
- 它不是“调试便利”与“世界权威”可以共存的理由，至少应改为只读快照或显式调试开关。

---

## 5. 目标契约

### 5.1 分层

```
WorldState
  ├─ 纯数据，不 import UI/Render
  ├─ 只由 Commands 替换/修改
  └─ 可被 Rules 读取

Rules
  ├─ 纯函数：state -> value
  ├─ 不写 state，不 push fx/log
  └─ 可被 Commands 和 Host 共同调用

Commands
  ├─ 唯一合法写入口
  ├─ validate -> draft -> commit -> events
  └─ 返回 CommandResult

Invariants
  ├─ 只读检查
  ├─ 失败抛错/返回违规列表
  └─ 测试与调试模式运行

Host
  ├─ 输入 -> Command
  ├─ Render <- WorldState snapshot
  └─ 不直接写 WorldState
```

### 5.2 CommandResult

建议统一为：

```js
{
  ok: true,
  events: [
    { type: 'UnitMoved', unitId, from, to },
    { type: 'SkillCast', casterId, skillId, cost, targetTiles },
    { type: 'DamageApplied', targetId, amount, hpBefore, hpAfter },
    { type: 'UnitDied', unitId },
    { type: 'TerrainChanged', tiles, from, to },
    { type: 'TurnEnded', turn },
    { type: 'GameOver', result }
  ]
}
```

失败：

```js
{ ok: false, reason: 'PHASE_NOT_ALLOWED' | 'NO_RESOURCE' | 'TARGET_INVALID' | ..., message: '...' }
```

约束：

- 失败时 `state` 必须与调用前深度相等；
- 事件只描述已提交的变化，不描述“打算做什么”；
- `log` 文本由事件派生，不再由规则函数直接 `pushLog`；
- 不要求全局序号；`turn + commandIndex` 可作为调试关联，但不是世界权威。

### 5.3 原子性

Space 是单线程回合制，不需要事务管理器。建议：

1. 读取当前状态；
2. 完整验证所有前置条件；
3. 计算本命令的写入集；
4. 在 draft 上应用，或确认 apply 阶段不会失败；
5. 一次性提交；
6. 返回 `CommandResult`。

对复合命令（技能 + 伤害 + 击退 + 地形 + 回合结束），优先使用 draft；对单点命令（移动、戒备），验证后直接写即可。不要引入回滚框架。

### 5.4 状态拆分

第一阶段不必大搬家，但至少要区分：

- `world`：`turn/phase/mode/map/player/enemies/intents/result/行动标记`；
- `ui`：`selectedSkill/aim/coveredTiles/reachable/hover/mouse/panel/uiDirty`；
- `view`：`camera/view/fx`；
- `meta`：`log/stats`。

`phase` 建议拆成：

- `world.phase`：`MOVE | ENEMY | GAME_OVER`；
- `ui.aiming`：是否处于瞄准态。

这样 `ui.toggleSkill` 不再修改世界阶段。

---

## 6. 不变式清单

首轮建议实现以下检查（只检查，不修复）：

| ID | 不变式 |
| --- | --- |
| INV-SP-01 | 所有存活单位坐标在地图范围内，且不落在阻挡格 |
| INV-SP-02 | 玩家与存活敌人不共享同一格 |
| INV-SP-03 | `0 <= hp <= maxHp`；`alive === (hp > 0)` |
| INV-SP-04 | 资源 `charge/heat` 在 `0..5` |
| INV-SP-05 | 维稳 `0..3`；`stab === 0` 时 `stunned` 为真 |
| INV-SP-06 | `phase` 只能是 `MOVE/ENEMY/GAME_OVER`（拆分后） |
| INV-SP-07 | `GAME_OVER` 时 `result` 必须是 `win/lose` 且不再接受行动命令 |
| INV-SP-08 | `hasActed` 时玩家不能再次施法/近战/戒备 |
| INV-SP-09 | 死亡单位不能保留有效 `intent` |
| INV-SP-10 | `intents` 只包含可见、存活、未眩晕的敌人 |
| INV-SP-11 | 地图尺寸为 `MAP_H x MAP_W`，每格 `type` 合法 |
| INV-SP-12 | 技能装载为 4 个唯一且存在的技能 ID |
| INV-SP-13 | `turn >= 0` 且只增不减 |
| INV-SP-14 | 命令失败后世界深度相等 |
| INV-SP-15 | 每次命令产生的事件能解释所有可见状态差 |

---

## 7. 事件模型

事件不是日志。首轮只需要命令结果中的结构化事件，不建 Event Store。

建议最小事件集：

- `UnitMoved(unitId, from, to)`
- `ModeChanged(unitId, from, to)`
- `SkillCast(casterId, skillId, cost, element, aim, coveredTiles)`
- `DamageApplied(targetId, amount, hpBefore, hpAfter, stabLoss)`
- `UnitDied(unitId)`
- `KnockbackApplied(unitId, from, to, hitWall)`
- `TerrainChanged(tiles, fromType, toType)`
- `GuardStarted(unitId, stabGain)`
- `TurnEnded(turn)`
- `TurnStarted(turn, regen)`
- `IntentCommitted(enemyId, skillId, tiles)`
- `GameOver(result)`

`log` 由事件生成；`stats` 由事件累计。这样“战斗回放、统计、任务触发”不再需要从文本日志反推。

---

## 8. 迁移顺序

### P0：修复工程门禁

- 修复 `package.json` 的 `arch` / `content` 路径，或删除虚假脚本；
- 修复 `smoke.mjs` 默认路径，改为 `space/index.html` 或环境变量；
- 修复 `build.mjs` 对 CRLF 的处理，保证重新构建 `bundle.js` 无空白漂移；
- 建立 `npm test` 之外的 `npm run check` 基线；
- 验收：三条命令都能在干净工作树运行。

### P0.5：事实基线

- 本文件；
- 建立“模块 → 导出 → state 写入点 → 命令/规则分类”的表；
- 验收：每个写 `state` 的函数都有归属，没有“未知写入者”。

### P1：状态拆分与命令边界

- 新增 `world/` 或至少 `world-state.js`，把 `phase` 拆成世界阶段与 UI 瞄准态；
- `ui.js` 不再直接改世界字段；
- 先包玩家命令：`move / switchMode / cast / melee / guard / endTurn`；
- 修复 `setMode` 返回契约；
- 验收：宿主层不再直接写 `world.*`；命令失败零修改。

### P2：不变式与事件

- 实现 `invariants.js`；
- 命令返回结构化事件；
- `log` 从事件派生；
- 加随机命令序列测试；
- 验收：非法状态可被检测；每个事件能解释状态差。

### P3：AI 意图执行

- `planEnemyMove` 改为纯规划，返回 `{path, intent, nextAlert, nextLastKnown, nextPatrolIdx}`；
- 由命令提交这些变化；
- `main.runEnemyTurn` 只调度命令，不直接写敌人坐标；
- 验收：规划函数对同一输入无副作用；预览/实际一致。

### P4：确定性对账

- 固定 seed + 命令序列 → 状态哈希一致；
- 事件序列一致；
- bundle 与 src 一致；
- 验收：可重放、可对账。

---

## 9. 验收矩阵

| ID | 验收项 | 证据 |
| --- | --- | --- |
| SP-A01 | `arch` / `content` / `smoke` 可运行 | 命令输出 |
| SP-A02 | `bundle.js` 重建无差异 | `git diff --exit-code` |
| SP-A03 | 世界字段无 UI 直接写入 | 写入点扫描 |
| SP-A04 | 命令失败后状态深度相等 | 单元测试 |
| SP-A05 | 不变式在随机序列后成立 | 属性测试 |
| SP-A06 | 事件与状态差一致 | 事件测试 |
| SP-A07 | AI 规划纯函数 | 双调用无差异 |
| SP-A08 | 同 seed 同命令序列同结果 | 重放测试 |

---

## 10. 风险与开放问题

1. **状态拆分成本**：`state` 被 14 个模块 import，直接改结构会牵动 UI/render。建议先加 `world` 视图/别名，再逐步迁移。
2. **draft 复制成本**：地图和单位数组较大，全量深拷贝可能影响性能；建议只对复合命令使用结构化 draft，单点命令用“验证后不可失败写入”。
3. **事件粒度**：技能一次可能造成多目标伤害、击退、地形变化；需要定义“一个 SkillCast + N 个 DamageApplied”还是“一个复合事件”。建议前者。
4. **AI 纯化**：`planEnemyMove` 目前把警觉/巡逻更新混在规划里；拆分后需要明确“规划输入”包含当前警觉状态，避免行为变化。
5. **UI 阶段语义**：`SKILL_PHASE` 到底是世界阶段还是 UI 模式，需要产品决策；本审计建议归 UI。
6. **`window.__pt`**：调试暴露应改为只读快照或显式 debug 开关，不能继续作为正常入口。
7. **工程门禁**：在修复 `arch/content/smoke` 之前，不应宣称“架构整改完成”。

---

## 11. 附录：首轮写入点索引

- `actions.js:16-30` 移动
- `actions.js:32-44` 变形
- `actions.js:67-154` 技能
- `actions.js:157-178` 近战
- `actions.js:181-200` 戒备
- `combat.js:17-33` 日志/回合结束
- `combat.js:95-117` 伤害
- `combat.js:119-142` 伤害结算
- `combat.js:144-170` 击退/地形
- `combat.js:172-189` 胜负
- `battle.js:105-141` 重置
- `battle.js:152-183` 资源回复
- `battle.js:185-228` 回合开始/结束
- `ai.js:38-83` 敌方移动规划（含副作用）
- `intent.js:12-42` 意图提交/清除
- `main.js:60-121` 敌方回合
- `main.js:171-185` 调试暴露
- `ui.js:251-345` 瞄准/施法/回合/变形/戒备
- `ui/panels.js:51-144` 面板与装载
- `geometry.js:157-164` 瞄准刷新
- `vision.js:51-62` 视野更新
- `render.js:413` 特效裁剪

---

## 12. 结论

Space 不需要变成 V3。它需要的是一个**小到能守住、又硬到能验证**的规则内核：

- 世界状态只有一个写入边界；
- 规则计算保持纯粹；
- 命令负责合法转移；
- 不变式负责自我审计；
- 宿主只负责输入与表现。

在不重写玩法、不改数值、不重做 AI 的前提下，这份审计可以直接作为 P0–P4 迁移的工程依据。


---

## 13. 2026-12-06 实施跟进（当前仓库状态）

本节是对 2026-12-04 历史审计的状态更新；前文记录的是当时基线，不应被当作当前事实。

### 已处理

- SP-A01 工程入口：移除 package.json 中指向不存在工具的 `arch`、`content`、`check` scripts；保留实际存在的 test/build/smoke 命令。
- SP-A01 smoke 路径：默认 APP_URL 改为相对当前测试文件定位 `../index.html`，不再依赖开发机 D: 盘路径。
- SP-A02 bundle 构建：build.mjs 在读取源文件时统一 CRLF/CR 为 LF；只缩进非空源码行，避免空行尾随空格；bundle.js 已清理旧的空白行尾随空格。
- SP-A02 CI：space-ci workflow 在构建后执行 `git diff --exit-code -- src/bundle.js`；run 47642079080 已验证构建后无差异，24 modules / 131.2 KB，bundle 语法检查通过。
- 缺陷 A：修复 toggleMode 把 setMode 布尔返回值当作对象读取的问题；UI 现在根据目标形态显示提示。
- 缺陷 B：executeSkill 对玩家施法要求 SKILL_PHASE、对敌方施法要求 ENEMY_TURN，并拒绝 GAME_OVER；meleeAttack 只允许 MOVE_PHASE。
- 新增三项规则自测：形态切换返回契约、玩家/敌方技能阶段门、近战阶段门；SPACE CI run 47642255703 已验证 23/23 通过。

### 仍未处理

- 缺陷 C：`planEnemyMove` 仍会在规划阶段更新警觉/巡逻状态，尚未拆成纯规划结果与提交命令。
- 缺陷 D：UI/geometry/render 仍直接写入部分世界、视图或表现状态；尚未建立完整命令边界。
- 缺陷 E：已改为仅在 URL 含 `?debug` 时暴露可写调试对象；正常玩家页面不再暴露实时 state。debug 模式仍有意提供写能力，仅供本地测试与开发。
- P1 状态拆分、统一 CommandResult、结构化事件、不变式和确定性重放仍未实施；不应宣称 Space 架构迁移完成。

### 验收边界

本次只修复已确认的 UI 契约与阶段门缺陷，并修复工程构建门禁；没有重写世界状态、AI、事件模型或战斗系统。最终状态以本节后的最新 CI 运行和当前源代码为准。
