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
- 移动接入 `BattleSim`（P5 移动模块已有，但切片固定站位）；
- 敌方 AI 规划；
- 存档/回放；
- 现有 Space 主游戏 UI 的接入。

## 4. 运行与测试

```bash
cd space
npm start
# 打开 http://127.0.0.1:5180/battle.html

node tests/battle-combat.test.mjs
npm test
```

当前全量：

```text
20 旧自测 + 16 time + 17 pulse + 18 action + 20 resources
+ 13 movement + 11 adapter + 9 ship + 7 mapping + 10 combat = 141 / 0
```

## 5. 下一步顺序

1. 把 `BattleSim` 接入真实 V3 Adapter：技能订单创建 → Tick → Ready → Inbox；
2. 把移动模块接入战场位置与占用；
3. 补主动防御/拦截和技能内容库；
4. 做战前装配页面：槽位、组件、驱动介质、技能选择；
5. 再把切片接回现有 Space 主游戏或独立战斗入口。
