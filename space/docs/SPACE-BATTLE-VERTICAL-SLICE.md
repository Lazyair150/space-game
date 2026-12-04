# Space × V3 战斗垂直切片

状态：**可运行垂直切片，不是完整游戏，也不代表 P6/P7/P8/P10 全部完成。**  
日期：2026-12-04

## 1. 为什么先做切片

此前 P1–P5 只有内核骨架，模块之间没有形成可玩的因果链；继续加模块会变成更多 skeleton。本切片先用最小闭环证明：

```text
战前装配配置
  → 武器/防御/船体
  → 逻辑时间排程
  → 弹体发射
  → 同批命中结算
  → 技能 Ready 后释放
  → 终局
  → 浏览器可视化
```

它不替代完整战斗设计，但所有已接入部分都是可执行、可测试、可观察的。

## 2. 已实现链路

### 2.1 数据与配置

- `src/battle/ship-assembly.js`：槽位、组件、能力 Profile；
- `src/battle/v3-mapping.js`：V3 四形状↔元素、yin/yang↔驱动介质、技能需求→V3 订单；
- `src/battle/combat.js`：飞船、武器、防御、弹体、效果、同批结算、终局。

### 2.2 时间与结算

- `BattleTimeline`：BTU、因果阶段、批次、稳定排序、终局屏障；
- `BattleSim`：按 Launch/Impact 阶段推进；
- 弹体是独立事实：发射者被摧毁后，已发射弹体仍按 impactBTU 命中；
- 同批效果读取共同快照，两个致命效果都会结算；
- 防御按次数和减伤消耗；
- 终局在因果闭包完成后判定。

### 2.3 技能与 V3 语义

- `createSkill` 定义伤害、护盾伤害、射程；
- 技能必须显式 `markSkillReady` 才能排程；
- `v3-mapping` 把技能的元素需求映射为 V3 订单；
- 当前浏览器切片中的 Ready 由本地场景显式置位，**尚未接真实 V3 Tick 回执**。

### 2.4 浏览器运行效果

入口：`battle.html`（自动跑到终局可加 `?auto=1`）

- 8×5 网格、双方飞船、船体/护盾条；
- “推进一个批次”“自动战斗”“重置”；
- 批次、弹体、伤害、技能、终局日志；
- 完全由 `BattleSim` 驱动，渲染层不写战斗状态。

## 3. 明确未完成

- 战前装配 UI：当前只有装配模型，没有可操作界面；
- 技能定义内容库、战术效果、目标选择 UI；
- 主动防御窗口、拦截弹体、护盾类型；
- 与真实 V3 World 的自动 Tick/Ready 回执闭环；
- 移动已接入 `BattleRuntime`（按 segment BTU 提交、占用阻挡），但演示 UI 仍固定站位；
- 敌方 AI 规划；
- 存档/回放；
- 现有 Space 主游戏 UI 的接入。

## 3.1 2026-12-04 整改记录

针对代码审计发现的确定性、同刻结算和门禁问题，已完成第一批修复：

- Timeline 拒绝同 BTU 已提交因果阶段倒退，并新增 `peekBatch` / `runNextBatch` 保留失败批次。
- Impact 批次内的弹体与技能统一进入 `resolveEffectBatch`，共享同一战前快照。
- 技能射程写入事件 payload 并在释放时复检；技能 Ready 在排程成功后消耗，不能重复释放。
- Pulse 的 Unknown→Unknown 保持屏障；最后一脉冲结果未入 Inbox 前不推进回合；脉冲不得落在 RoundStart。
- 区间容量仲裁改为峰值并发扫描，不再把不重叠区间相加。
- Adapter 保存响应正文，并把 RequestId 作为 `X-Request-Id` 传给 HTTP transport。
- 恢复 `tools/arch-check.mjs`、`tools/content-check.mjs`、`build.mjs --check`、Space CI；smoke 改为仓库相对路径，并新增 `battle-smoke`。

当前门禁：`npm run check`（159 unit + arch + content + build:check + 两个浏览器 smoke）。

**Runtime 总线已接通**：`src/battle/runtime.js` 把 Timeline、Pulse/K、Combat、Action、Resources、ShipAssembly、Movement、V3 adapter port 接到同一 BTU 时钟（9 facts）。真实 V3 的 Ready/Inbox 恢复仍需外部对账端点，见 [Runtime 契约](./SPACE-BATTLE-RUNTIME-CONTRACT.md)。

## 4. 运行与测试

```bat
space\run.bat
```

`run.bat` 会构建、启动 5180、等待就绪后打开 `battle.html`；也支持 `--no-build`、`--no-open`、`--help`。

直接双击 `battle.html` 会因为浏览器禁止 `file://` 加载 ES module 而无法启动，页面会显示明确提示；请用 `run.bat` 或 `node server.mjs`。

```bash
cd space
npm test
```

当前全量：

```text
20 旧自测 + 18 time + 19 pulse + 18 action + 20 resources
+ 13 movement + 13 adapter + 9 ship + 7 mapping + 10 combat + 3 runtime-integration + 9 runtime = 159 / 0
```

## 5. 后续内容

Runtime 总线已接通；后续是内容与表现层：主动防御/拦截、技能内容库、战前装配页面、把切片接回现有 Space 主游戏。
