# Space Battle Runtime P1：逻辑时间内核（骨架）

> 日期：2026-12-04  
> 状态：P1 骨架已实现并通过单元测试；不代表 P1 完成，也不代表 Gate A–E 已冻结。  
> 实现位置：`space/src/battle/timeline.js`  
> 测试位置：`space/tests/battle-time.test.mjs`

## 0. 这份实现做了什么

按 [战斗系统实施指导书 §5.1](./SPACE-BATTLE-IMPLEMENTATION-GUIDE.md#51-逻辑时间内核) 实现最小逻辑时间内核：

- 单调递增整数 BTU；
- 固定长度回合边界；
- 确定性事件队列；
- CausalPhase；
- ResolutionBatch；
- 终局屏障 `close()`；
- 可序列化快照。

**没有实现**：移动、武器、弹体、技能、主动防御、V3 Tick、K、Inbox、存档、UI。它们仍属于 P2–P10，且依赖尚未冻结的 Gate 决策。

## 1. 为什么没有默认参数

`L`、因果阶段表、脉冲参数仍未冻结。实现因此不提供默认 `roundLength` 或默认阶段名，调用方必须显式传入：

```js
const config = createBattleConfig({
  roundLength: 10,
  causalPhases: ['move', 'pre-effect', 'effect', 'post-effect']
});
```

这避免把实现者的猜测写进运行时。P0 规则收口后，首版配置才能在正式入口固定下来。

## 2. 对外 API

```js
import {
  BattleTimeline,
  BattleTimelineError,
  createBattleConfig,
  createScheduledEvent
} from './src/battle/timeline.js';

const timeline = new BattleTimeline(config);

timeline.schedule({
  id: 'evt-1',
  btu: 10,
  phase: 'move',
  type: 'MOVE_COMMIT',
  stableKey: 'ship-a:move:1',
  payload: { shipId: 'A' }
});

const batch = timeline.nextBatch();
```

### 事件契约

| 字段 | 约束 |
|---|---|
| `id` | 非空字符串；全局唯一，已消费后也不能复用 |
| `btu` | 非负整数；不能早于当前 BTU |
| `phase` | 必须在 `config.causalPhases` 中 |
| `type` | 非空字符串 |
| `stableKey` | 非空字符串；待处理事件中唯一；默认等于 `id` |
| `payload` | 调度时深复制并冻结 |

### 批次契约

`nextBatch()` 只返回一个批次：

- 同一 `btu`；
- 同一 `phase`；
- 阶段顺序由 `config.causalPhases` 决定；
- 批次内按 `stableKey` 排序；
- 返回对象和事件数组均冻结；
- `roundBoundary` 表示该批次是否跨入新回合。

## 3. 已实现的不变量

- **时间单调**：不能把事件调度到已经越过的 BTU。
- **批次确定**：同一事件集合即使调度顺序不同，批次顺序相同。
- **阶段优先**：同一 BTU 内先执行配置中更早的因果阶段。
- **原子入队**：`scheduleBatch` 任一事件非法，整批不进入队列。
- **身份唯一**：事件 `id` 不能重复；待处理 `stableKey` 不能重复。
- **终局屏障**：`close()` 后拒绝新事件，但已接受事件仍可 drain。
- **无墙钟**：模块不引用 `Date`、`setTimeout`、`requestAnimationFrame` 或帧率。
- **输入隔离**：`payload` 在入队时复制并深度冻结，调用方后续修改不改变已调度事件。

## 4. 测试

```bash
cd space
npm run test:battle
```

当前结果：

```text
16 通过 / 0 失败
```

覆盖：

- 配置校验；
- 调度顺序无关；
- 同 BTU 多阶段拆分；
- 回合边界标记；
- payload 复制/冻结；
- 重复 id / stableKey；
- 批量调度原子性；
- 过去 BTU 拒绝；
- peek 不消费；
- 终局屏障；
- 快照容器不可变；
- 事件 id 跨批次不可复用；
- 未知阶段拒绝；
- 事件工厂校验。

`npm test` 现在先跑原有 20 个自测，再跑这 16 个时间测试。

## 5. 明确未覆盖

| 项目 | 状态 | 原因 |
|---|---|---|
| 回合边界协议（Round Start/End 事件） | 未实现 | 需要 Gate A 冻结回合边界继承规则 |
| 脉冲表、K、Eligibility Snapshot | 未实现 | 属于 P2，参数未冻结 |
| Tick Request / Inbox / 逻辑屏障 | 未实现 | 属于 P2，依赖 V3 契约和 Gate A/E |
| Action / Phase 生命周期 | 未实现 | 属于 P3 |
| 资源预留与仲裁 | 未实现 | 属于 P4 |
| 持久化/回放 | 未实现 | 属于 P9 |
| 旧原型集成 | 未实现 | 先保持纯内核，不碰 `state.js` 和 UI |

## 6. 下一步

1. 先完成 P0 规则收口决策表，确定首版 `roundLength`、因果阶段、K/脉冲参数和明确 Unsupported 项。
2. 在 P1 骨架上增加回合边界事件与批次提交/持久化接口，并补确定性重放测试。
3. 只有 Gate A–E 的首版规则和 L0–L5 测试设计完成后，才进入 P2/P3 集成。
4. 任何阶段都不得修改 `v3/`。
