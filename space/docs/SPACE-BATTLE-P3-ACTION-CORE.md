# Space Battle Runtime P3：行动生命周期内核（骨架）

> 日期：2026-12-04  
> 状态：P3 行动状态机与类型化阶段骨架已实现并通过单元测试；不代表 P3 完成，也不代表具体行动类型、资源或时间语义已冻结。  
> 实现位置：`space/src/battle/action.js`  
> 测试位置：`space/tests/battle-action.test.mjs`

## 0. 这份实现做了什么

按 [战斗系统实施指导书 §5.3](./SPACE-BATTLE-IMPLEMENTATION-GUIDE.md#53-行动内核) 实现最小行动生命周期：

- `Planned → Locked → Admitted → Executing`；
- `Completed / Interrupted / Failed / Cancelled` 终态；
- 类型化阶段：`Pending / Active / Completed`；
- 阶段完成与进入下一阶段严格分离；
- 全部阶段完成后才能 `complete()`；
- 阶段事件描述（可交给 P1 时间线调度）；
- 行动注册表与不可变快照。

**没有实现**：移动、武器、技能、弹体、资源预留、冲突仲裁、V3 Tick、Blocked/恢复、具体时长和 UI。

## 1. 设计边界

- 行动不拥有全局时间：不读 BTU、不读墙钟、不自动推进阶段。
- 行动只暴露阶段事件描述；何时写入时间线由上层决定。
- `Blocked` 不在行动状态中：它属于 P4 的资源/依赖协议，避免把“等待”伪装成行动失败。
- 没有默认阶段名或默认时长；每个行动必须显式定义阶段。
- `Cancelled` 只允许从 `Planned` 或 `Locked` 进入；已 `Admitted` 的行动不能免费取消，必须走 `interrupt`/`fail` 或显式 Abort 协议。
- `Interrupted` 与 `Failed` 是终态；当前不支持 Resume 状态机，恢复语义留给 P4/P9。

## 2. 对外 API

```js
import {
  ACTION_STATE,
  PHASE_STATE,
  BattleActionRegistry
} from './src/battle/action.js';

const registry = new BattleActionRegistry();
const action = registry.create({
  id: 'A:move:1',
  ownerId: 'A',
  type: 'MOVE',
  phases: [
    { name: 'route-validation', payload: { target: 'B2' } },
    { name: 'traversal' },
    { name: 'arrival-commit' }
  ]
});

action.lock().admit().begin();
const started = action.phaseEventDescriptor('started');
action.completePhase();
action.nextPhase();
```

### 行动定义

| 字段 | 约束 |
|---|---|
| `id` | 非空字符串；注册表内唯一 |
| `ownerId` | 非空字符串 |
| `type` | 非空字符串；本模块不解释具体类型 |
| `phases` | 非空数组；阶段 name 非空且唯一 |
| `phases[].payload` | 深复制并冻结 |

### 行动状态

```text
Planned → Locked → Admitted → Executing → Completed
   │        │          │          ├→ Interrupted
   │        │          │          └→ Failed
   └────────┴──────────┴→ Cancelled（仅未 Admitted）
```

`lock()`、`admit()`、`begin()`、`completePhase()`、`nextPhase()`、`complete()`、`interrupt(reason)`、`fail(reason)`、`cancel(reason)` 均为显式调用。

### 阶段事件

`phaseEventDescriptor('started' | 'completed')` 返回：

```js
{
  type: 'ACTION_PHASE',
  actionId,
  ownerId,
  phaseIndex,
  phaseName,
  event,
  stableKey: `${actionId}:phase:${phaseIndex}:${event}`,
  payload
}
```

不调度；只提供确定性描述。上层可用 `stableKey` 写入 P1 时间线。

## 3. 已实现的不变量

- **状态不可跳级**：必须按 Planned→Locked→Admitted→Executing 推进。
- **终态不可逆**：Completed/Interrupted/Failed/Cancelled 不能再转移。
- **取消边界**：只有 Planned/Locked 可取消；Admitted 之后拒绝免费取消。
- **阶段严格性**：未完成当前阶段不能进入下一阶段。
- **完成严格性**：所有阶段完成之前不能 `complete()`。
- **阶段不自动推进**：完成一个阶段后行动仍停在 Executing，必须显式 `nextPhase()`。
- **事件稳定**：阶段事件 `stableKey` 由 actionId、phaseIndex、event 决定。
- **输入隔离**：定义 payload 深复制并冻结。
- **快照隔离**：行动与注册表快照均为冻结容器副本。
- **无墙钟**：不引用 `Date`、`setTimeout`、`requestAnimationFrame`。

## 4. 测试

```bash
cd space
npm run test:battle
```

当前结果：

```text
16 通过 / 0 失败   （P1 时间）
17 通过 / 0 失败   （P2 脉冲/K）
18 通过 / 0 失败   （P3 行动生命周期）
```

覆盖：

- 定义校验（缺字段、空阶段、重复阶段）；
- 合法生命周期；
- 跳级/重复转移拒绝；
- 阶段完成与下一阶段分离；
- 全部阶段完成后才能完成行动；
- Planned 只能取消；
- Locked 可取消、Admitted 后拒绝；
- Executing 可 Interrupted/Failed；
- 终态不可转移；
- 阶段事件稳定键；
- 阶段索引越界；
- payload 冻结；
- 快照不可变；
- 注册表重复/未知 id；
- 注册表快照；
- 理由校验的零副作用；
- 行动没有 now/tick/schedule。

## 5. 明确未覆盖

| 项目 | 状态 | 原因 |
|---|---|---|
| 具体行动类型（移动/武器/技能） | 未实现 | 属于 P5–P8 |
| 阶段时长与 BTU 调度 | 未实现 | 需要 P0 时间参数与 P1 集成 |
| 一个阶段多个事件 | 未实现 | 当前每个阶段只生成单个 started/completed 描述 |
| 资源预留 / 占用 / 仲裁 | 未实现 | 属于 P4 |
| Blocked / Resume / Checkpoint | 未实现 | 属于 P4/P9 |
| 反应行动与非递归 | 未实现 | 需要 Gate C/D 规则 |
| V3 Tick / 技能释放准入 | 未实现 | 属于 P8 |
| 行动日志持久化 | 未实现 | 属于 P9 |
| UI/旧原型集成 | 未实现 | 不碰 `state.js` 和 UI |

## 6. 关键边界

- 行动生命周期不等于领域事件历史；当前只记录状态机，不保存历史事件。
- `phaseEventDescriptor` 不保证事件已发生；调用方必须把描述调度到时间线后才形成逻辑事件。
- `Interrupted`/`Failed` 的原因只是字符串，不是结构化原因码；P4 需要稳定的 BlockReason 类别。
- 当前没有“行动正在执行”的并发互斥；资源与组件占用必须由 P4 解决。
- 不得把本模块当作完整行动系统；它只是 P3 的最小骨架。

## 7. 下一步

1. 先完成 P0 规则收口，冻结阶段命名与行动类型范围。
2. 把 `phaseEventDescriptor` 接入 P1 时间线，验证阶段事件顺序与可回放性。
3. 实现 P4 资源预留/占用/Blocked，再回到具体行动。
4. P5 移动只使用 P3/P4 的公开契约，不绕过生命周期。
5. 任何阶段都不得修改 `v3/`，除非新的独立设计明确要求。
