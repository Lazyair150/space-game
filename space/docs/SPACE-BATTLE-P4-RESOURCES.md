# Space Battle P4：能力、占用与资源预留骨架

状态：**P4 骨架已实现，不代表 P4 完成，也不代表 Gate 通过。**  
日期：2026-12-04

## 1. 本阶段实现范围

代码：`space/src/battle/resources.js`  
测试：`space/tests/battle-resources.test.mjs`（20 个用例）

实现的是“资源/能力账本骨架”，不是完整战术资源系统：

- 资源池类型：库存、容量、独占、流量、瞬时；
- 时间区间的容量型与独占型仲裁；
- 预留生命周期：active → committed / released；
- 批量预留原子性；
- 能力提供（provision）与状态解析；
- 稳定错误码；
- 快照容器不可变。

## 2. 资源池

| 类型 | 语义 | 预留 | 提交 | 释放 |
|---|---|---|---|---|
| `inventory` | 有限库存 | 扣可用量 | 永久消耗 | 仅 active 可释放 |
| `capacity` | 区间容量 | 按 BTU 区间占用 | 仍占用区间 | 释放区间 |
| `exclusive` | 独占租约 | 不允许重叠区间 | 仍占用区间 | 释放租约 |
| `flow` | 持续流量 | 按 BTU 区间占用 | 仍占用区间 | 释放区间 |
| `instant` | 瞬时资源 | 不允许 reserve | `consume` 立即消耗 | 不适用 |

容量型、独占型、流量型必须显式给出 `fromBTU / untilBTU`；库存型可以不带区间。所有容量和数量都是正整数，没有默认资源池或默认容量。

## 3. 预留规则

`ResourceBook.reserve()` 接受：

```js
{
  id: 'reservation-id',
  poolId: 'pool-id',
  actionId: 'action-id',
  phaseId: 'phase-id',
  amount: 1,
  fromBTU: 0,
  untilBTU: 10
}
```

规则：

1. 预留 id 全局唯一；
2. 库存型可用量 = `total - committed - activeReserved`；
3. 容量型/流量型同一区间内已占用量加新预留不得超过容量；
4. 独占型同一区间最多一个 active/committed 预留；
5. `reserveBatch()` 先全部校验，再统一写入；任一失败不产生部分预留；
6. 提交库存型会永久消耗；提交容量/独占/流量型仍占用区间，直到释放；
7. 释放不存在的预留、重复提交、释放已释放预留都返回 `INVALID_STATE`；
8. 非法区间返回 `INVALID_INTERVAL`，容量不足返回 `INSUFFICIENT_CAPACITY`。

稳定错误码：

```text
INVALID_POOL
UNKNOWN_POOL
DUPLICATE_POOL
INVALID_KIND
INVALID_RESERVATION
DUPLICATE_RESERVATION
INSUFFICIENT_CAPACITY
EXCLUSIVE_CONFLICT
INVALID_STATE
INVALID_INTERVAL
INVALID_CAPABILITY
```

## 4. 能力提供

`createCapabilityProvision()` 生成不可变 provision：

```js
{
  id,
  capabilityId,
  providerId,
  status: 'available' | 'degraded' | 'restricted' | 'unavailable' | 'unknown',
  capacity,
  dependsOn
}
```

`CapabilityProfile.resolve(capabilityId)` 按以下优先级选择：

```text
Available > Degraded > Restricted > Unavailable > Unknown
```

没有 provision 时返回 `Unknown / available: false / reason: NO_PROVISION`。  
`Unknown` 不允许被静默当作可用。

## 5. 已覆盖的测试

`node tests/battle-resources.test.mjs`，20 个用例：

- 池定义与重复 id；
- 库存预留、提交、释放；
- 库存不足与零副作用；
- 容量型重叠/不重叠区间；
- 容量提交后仍占用；
- 独占租约冲突与首尾相接；
- 批量预留原子性；
- 预留 id 唯一；
- 非法区间与非法数量；
- 非法状态转移；
- 库存/瞬时 consume；
- 流量型区间共享；
- 未知能力与状态优先级；
- provision 校验；
- 能力/资源快照不可变。

## 6. 明确未覆盖

- 资源容量下降后的重算与仲裁；
- 多资源预留的依赖图与死锁检测；
- 按 BTU 的持续流量结算；
- 预留过期、跨回合续租、优先级抢占；
- 能力提供者的动态禁用/恢复/降级；
- 行动阶段与预留的自动绑定（P4 只提供账本，不替行动做准入）；
- 真实 V3 Adapter、Tick Request、Inbox；
- 数值平衡、UI 展示与动画。

## 7. 接口边界

- 本模块只维护资源/能力账本，不推进 BTU，不调度事件，不创建行动；
- 不包含 V3 的 World、Order、Zone、资源或执行状态；
- 不修改旧原型 `state`、技能、AI、地图和战斗规则；
- 错误通过 `ResourceError.code` 表达，调用方必须显式处理，不能静默忽略。

## 8. 下一步

按实施指导书继续 P4 的未覆盖面，再进入 P5：

1. 资源容量下降时的重算与冲突原因；
2. 预留过期与跨回合续租；
3. 行动准入到预留的显式绑定；
4. 能力提供者失效与降级；
5. P5 移动路径段与位置提交。

本文件只记录当前代码与测试证据，不宣称 P4 已完成。
