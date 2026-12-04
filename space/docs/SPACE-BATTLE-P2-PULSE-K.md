# Space Battle Runtime P2：固定系统脉冲与 K 额度（骨架）

> 日期：2026-12-04  
> 状态：P2 脉冲/K/请求/Inbox 屏障骨架已实现并通过单元测试；不代表 P2 完成，也不代表 L/P/N/Kmax 或 Gate E 协议已冻结。  
> 实现位置：`space/src/battle/pulse.js`  
> 测试位置：`space/tests/battle-pulse.test.mjs`

## 0. 这份实现做了什么

在 P1 逻辑时间内核之上，实现 P2 的最小可验证骨架：

- 固定脉冲表：每个回合内部由显式 `pulseTimes` 定义；
- 每回合开始时显式锁定每艘飞船的 K；
- 每个脉冲对全部飞船做一次 Eligibility Snapshot；
- 只对“有资格且 K 剩余 > 0”的飞船请求 Tick；
- K 采用前段集中：前 K 次有资格的脉冲消费额度，之后不再请求；
- 无资格跳过，不消耗 K，也不补执行；
- Tick RequestId 稳定为 `pulse:{btu}:{shipId}`；
- Accepted 扣 K，Rejected 不扣，Unknown 不当作拒绝；
- Accepted 结果未进入 Inbox 前，禁止推进到下一脉冲；
- 可序列化快照。

**没有实现**：真实 V3 Tick、V3 Adapter、技能释放、战术行动、同刻攻击与脉冲的联合批次、资源仲裁、终局结算、持久化、UI。

## 1. 为什么没有默认参数

首版 `L/P/N/Kmax` 仍未冻结，因此：

- `roundLength` 必须显式传入；
- `pulseTimes` 必须显式给出，且严格递增、位于 `[0, roundLength)`；
- `kMax` 必须显式传入；
- `kForRound` 可选，用于表达“回合开始锁定的 K”；
- 不根据 `roundLength / pulseTimes.length` 推导 K 或脉冲间隔。

调用方必须自己决定首版数值；代码不替设计做决定。

```js
import {
  BattlePulseDriver,
  createPulseConfig
} from './src/battle/pulse.js';

const config = createPulseConfig({
  roundLength: 20,
  pulseTimes: [0, 5, 10, 15],
  kMax: 2
});

const driver = new BattlePulseDriver(config, {
  ships: ['A', 'B'],
  isEligible: (shipId, context) => true,
  requestTick: request => ({ status: 'accepted' })
});
```

## 2. 对外 API

### `createPulseConfig(input)`

| 字段 | 约束 |
|---|---|
| `roundLength` | 正整数 BTU |
| `pulseTimes` | 非空、严格递增、唯一、`[0, roundLength)` 内整数 |
| `kMax` | 非负整数 |

返回冻结配置；不提供默认值。

### `new BattlePulseDriver(config, options)`

`options`：

| 字段 | 约束 |
|---|---|
| `ships` | 非空数组；每项是字符串 id 或 `{ id }`；id 唯一 |
| `isEligible(shipId, context)` | 必须返回布尔值；每个脉冲对每艘飞船调用一次 |
| `requestTick(request)` | 返回 `{ status: 'accepted'|'rejected'|'unknown', payload? }` 或状态字符串 |
| `kForRound(shipId, roundIndex)` | 可选；返回该回合锁定的 K，必须是非负整数 |

`request` 包含：

```js
{
  requestId,   // pulse:{btu}:{shipId}
  shipId,
  btu,
  pulseId,     // {btu}:pulse
  roundIndex,
  pulseIndex
}
```

### 状态读取

- `currentBTU`：下一次脉冲所属 BTU；
- `roundIndex` / `pulseIndex`；
- `kRemaining(shipId)`；
- `pendingRequestIds`：Accepted 但尚未进入 Inbox 的请求；
- `unknownRequestIds`：尚未对账的请求；
- `inbox`：已提交的 Tick 结果；
- `snapshot()`：不可变状态副本。

### 运行

- `runPulse()`：处理当前脉冲并推进到下一脉冲；若有 Accepted 未进 Inbox 或 Unknown 未对账，抛 `PULSE_BARRIER`，不推进状态。
- `resolveRequest(requestId, status, payload?)`：只允许把 Unknown 对账为 Accepted/Rejected；已确定请求不能改写。
- `commitInbox(requestId, result)`：把 Accepted 结果写入 Space Inbox，解除该请求屏障；重复写入拒绝。
- `close()`：关闭终局屏障，之后 `runPulse()` 拒绝。

## 3. 已实现的不变量

- **K 在回合开始锁定**：不会因为回合中资格变化而追溯重算。
- **前段集中**：K 小于脉冲数时，前 K 次有资格的脉冲消费；无资格不消耗、不补执行。
- **无资格不消耗**：跳过脉冲不扣 K。
- **Accepted 扣 K**：只在请求被接受时扣减。
- **Rejected 不扣 K**：明确拒绝且保证未推进的请求不消耗额度。
- **Unknown 不等于 Rejected**：Unknown 进入待对账集合，并阻塞下一脉冲。
- **RequestId 稳定**：同一脉冲同一飞船的 RequestId 可重复识别；缓存请求不会被重复创建。
- **Inbox 屏障**：Accepted 结果未提交前不推进到下一脉冲。
- **同刻资格快照**：每个脉冲开始时一次性读取所有飞船资格，结果冻结。
- **无墙钟**：不引用 `Date`、`setTimeout`、`requestAnimationFrame`。
- **输入隔离**：请求 payload 与 Inbox result 深复制并冻结。
- **确定性顺序**：请求按 `ships` 声明顺序生成；RequestId 由 BTU 与 shipId 决定。
- **快照隔离**：`snapshot()` 返回容器副本，不暴露内部 Map/Set。

## 4. 测试

```bash
cd space
npm run test:battle
```

当前结果：

```text
16 通过 / 0 失败   （P1 时间）
17 通过 / 0 失败   （P2 脉冲/K）
```

覆盖：

- 配置校验；
- 前 K 次有资格脉冲；
- 无资格跳过不扣 K；
- K=0 无请求；
- Rejected 不扣 K；
- Accepted 扣 K 且未进 Inbox 阻塞下一脉冲；
- Unknown 不当作拒绝；
- Unknown 对账 Accepted 扣 K 且不重复请求；
- Unknown 对账 Rejected 不扣 K；
- RequestId 稳定；
- 每回合重新锁定 K；
- `kForRound` 显式变化；
- Inbox 重复写入拒绝；
- 快照不可变；
- 终局关闭；
- 非法请求状态；
- 非布尔 eligibility；
- 批次结果冻结。

## 5. 明确未覆盖

| 项目 | 状态 | 原因 |
|---|---|---|
| 同刻攻击与脉冲联合批次 | 未实现 | 需要 P3/P6 的战斗效果与批次仲裁 |
| V3 Adapter / 真实 Tick 接受确认 | 未实现 | 依赖 V3 请求幂等与结果查询协议 |
| Tick 生命周期完整状态机 | 部分 | 只区分 Accepted/Rejected/Unknown 与 Inbox，尚未区分 AcceptedPending/Completed/InboxPending |
| 异步 Tick 与逻辑屏障 | 未实现 | 当前 API 是同步适配器；异步需要明确的暂停/恢复协议 |
| 脉冲事件写入 P1 时间线 | 未实现 | P2 驱动独立推进脉冲，尚未与 BattleTimeline 合并为单一事件源 |
| K 与技能/行动资源的关系 | 未实现 | K 只约束 V3 Tick，不是行动点 |
| 多回合/终局胜负 | 未实现 | 属于 P9 |
| 持久化/回放 | 未实现 | 属于 P9 |
| UI/旧原型集成 | 未实现 | 不碰 `state.js` 和 UI |

## 6. 关键边界

- 本模块**不修改 V3**，也不假定 V3 一定接受请求。
- `requestTick` 是同步适配器；真实 V3 接入时必须自行实现幂等、接受确认与结果恢复，再替换本适配器。
- `commitInbox` 只代表结果已进入 Space 可观察 Inbox，不代表胜负、奖励或存档已经结算。
- `PULSE_BARRIER` 是逻辑屏障：墙钟可以等待，但 BTU 不前进。
- 当前 K 扣减发生在 Accepted；如果 Gate E 最终要求不同的接受/恢复协议，应修改本模块而不是让 UI 猜测。

## 7. 下一步

1. 先完成 P0 规则收口决策表，冻结首版 `roundLength / pulseTimes / kMax / causalPhases`。
2. 在 P2 骨架上补 Tick 生命周期完整状态机与异步暂停/恢复协议。
3. 把脉冲写入 P1 时间线，形成单一事件源。
4. P3 行动内核必须在脉冲/K 屏障之上实现，不能绕过 `runPulse` 的确定性约束。
5. 任何阶段都不得修改 `v3/`，除非新的独立设计明确要求。
