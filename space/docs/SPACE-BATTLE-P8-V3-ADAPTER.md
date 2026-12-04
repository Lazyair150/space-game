# Space Battle P8：V3 Adapter 边界骨架

状态：**P8 边界骨架已实现，不代表 P8 完成，也不代表技能释放闭环完成。**  
日期：2026-12-04

## 1. 实现范围

代码：

- `space/src/battle/v3-adapter.js`
- `space/tests/battle-v3-adapter.test.mjs`（11 个单元用例）
- `space/tests/v3-adapter.integration.test.mjs`（真实 V3 HTTP，需 `V3_BASE_URL`）

实现：

- Adapter 自己的请求交付状态：`pending / accepted / rejected / unknown / completed`；
- 稳定 `RequestId`，重复提交不二次调用 transport；
- `OrderCreate / OrderSelect / Tick / StateRead` 四类请求；
- 结果 `ResultId` 去重，最多一次 `commitInbox`；
- `unknown` 只走 `reconcile`，不创建第二个请求；
- HTTP transport 映射 V3 公开 Web API：
  - `POST /api/orders`
  - `POST /api/select/{index}`
  - `POST /api/tick`
  - `GET /api/state`
- V3 返回 400 映射为 `rejected`，网络/5xx 抛给 Adapter 并进入 `unknown`。

没有实现：

- Space 技能释放与 V3 Order 的业务映射；
- V3 `Ready` 事实到战场效果的转换；
- 按 `OrderId` 查询 V3 生命周期（V3 当前没有该端点）；
- 真正的恢复对账（V3 不提供 RequestId 查询，只能由上层通过 `/api/state` 辅助）；
- 战斗运行时战斗循环接线。

## 2. 身份边界

- `RequestId` 是 Space Adapter 的本地协调身份；
- `orderRef` 是 V3 返回/上层提供的订单关联信息，不作为 RequestId；
- 不得把 Space 的 BTU、ActionId、组件能力或技能语义传给 V3；
- 不得复制 V3 资源余额作为可写权威。

## 3. 请求状态机

```text
pending -> accepted -> completed
pending -> rejected
pending -> unknown -> accepted/rejected/unknown
completed --commitInbox--> 已提交
```

- `rejected` 不接收结果；
- `unknown` 不自动变成失败，也不能重复提交；
- `completed` 后重复 `ingest` 同一 ResultId 被拒绝；
- `commitInbox` 只能一次。

## 4. HTTP 映射

`createV3HttpTransport({ baseUrl })` 是唯一知道 V3 URL 的地方。

请求：

```js
await adapter.submit({
  requestId: 'battle-1:order-create',
  kind: 'order.create',
  payload: { config: { type: 'A', demand: [...] } },
});
```

HTTP transport 不缓存 V3 余额，不推断 Order 生命周期，不因超时自动重发。

## 5. 测试

单元：

```bash
node tests/battle-v3-adapter.test.mjs
```

覆盖 accepted/rejected/unknown、重复 RequestId、重复 ResultId、未 Accepted 拒绝结果、Inbox 一次性、reconcile 不新增请求、快照不可变、HTTP 400 映射、非法 select index。

真实 V3 HTTP：

```bash
V3_BASE_URL=http://127.0.0.1:5080 node tests/v3-adapter.integration.test.mjs
```

已验证：状态读取、创建订单、选择订单、推进 Tick，全部返回 accepted；测试会修改当前 V3 内存世界，仅用于本地联调。

## 6. 明确未覆盖

- 未把 Adapter 接入 `BattleTimeline` 或技能释放流程；
- 未实现 P6 武器/弹体、P7 防御；
- 未实现 V3 Ready 结果到 Space 效果的转换；
- 未实现 V3 请求的中断恢复和真实结果对账；
- 未实现存档/回放中的 Adapter 状态恢复；
- 未实现 UI 调试面板。

## 7. 下一步

1. 先完成 P6、P7（武器/弹体、防御）——当前顺序已越过 P6/P7，需补课；
2. 将 Adapter 的 `StateRead` 结果与 V3 `world/orders/scheduler` 投影对齐；
3. 定义 Space 技能请求到 V3 Order 的显式映射；
4. 将 `unknown -> reconcile -> Inbox` 接入战斗逻辑屏障；
5. 再做存档/恢复与 UI。

本文件只记录当前代码与测试证据，不宣称 P8 或 Gate 通过。
