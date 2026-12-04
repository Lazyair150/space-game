# V3 Web 公开接口可集成性审计（Space 侧）

日期：2026-12-04  
范围：只读检查 `v3/event-model-contract` 的 Web Host；本文只存在于 `space/docs/`，不修改 V3。

## 1. 已核实的公开 HTTP 路由

依据 `v3/src/JarSystem.V3.Web/Program.cs`：

| 方法 | 路由 | 现有用途 |
|---|---|---|
| GET | `/api/state` | 读取单例 GameSession 状态 |
| GET | `/api/catalog` | 读取场景/目录 |
| POST | `/api/catalog/scenarios/{id}` | 应用一个场景 |
| POST | `/api/tick` | 调用 GameSession.Tick 并返回 StateDelta |
| POST | `/api/select/{index}` | 选择订单并尝试启动执行 |
| POST | `/api/reset` | 重置单例会话 |
| POST | `/api/world` | 替换世界配置 |
| POST/DELETE | `/api/orders...` | 创建/删除订单 |
| POST/DELETE | `/api/place`、`/api/remove` | 修改区域 Jar |

## 2. GameSession 的权威与生命周期事实

依据 `GameSession.cs`：

- Web Host 注册一个 Singleton `GameSession`；当前不是按 ShipId/WorldId 创建隔离的多个 World Session。
- `Tick()` 在锁内调用 `_scheduler.Tick()`，再调用 `_monitor.TickOnce()`。
- `Select(index)` 在同一个会话中调用 `_scheduler.TryStart`；索引对应当前订单列表位置，不是稳定 OrderId。
- `Reset`、`ApplyWorld`、`ApplyScenario` 会重建 World/Scheduler/执行集合；不能把它们当作无损恢复。
- 状态 DTO 暴露 Tick、WorldVersion、Zone、Order、Execution、Scheduler、Frames 等观察数据。
- Web 层没有在路由参数/请求 DTO 中公开 Tick RequestId、幂等键或可查询的 Tick 请求状态。

## 3. 对 Space 融合的直接结论

当前公开 Web 契约不足以支撑已讨论的可靠 V3 Tick 屏障：

1. Space 发出 POST /api/tick 后若连接中断，无法仅凭 RequestId 查询该次调用是否已执行。
2. 再发一次 POST /api/tick 可能推进第二次，不能作为安全重试。
3. `/api/state` 只能读取当前单例状态，不足以证明某个指定 RequestId 的执行结果归属。
4. 单例 GameSession 与多艘飞船各自 World 的身份/隔离模型不匹配。
5. `/api/select/{index}` 使用列表索引，不足以作为长期稳定 OrderId 契约。
6. 当前 Host 是交互式演示/检视台，不应在 Space 侧假设它已提供生产级多 World、幂等命令和崩溃恢复接口。

## 4. Space 侧允许的实施边界

- 可以实现只读契约探测、DTO 映射、连接健康检查和明确的 Accepted/Rejected/Unknown 状态表达。
- 对 Tick POST 的超时/断连必须返回 Unknown 并冻结 Space 逻辑时间；不得自动再次 POST。
- 在没有可证明的请求对账接口前，不得把当前 Web Host 宣称为可靠 V3 生产适配器。
- 不得用本地 Map 模拟 V3 World、伪造 Ready、把 HTTP 200 直接等同技能 Ready。
- 不修改 `v3/`。若未来需要真正可靠集成，必须先由 V3 侧正式发布具备稳定 World/Order/Request 身份、幂等提交和请求结果对账的公开契约；本项目约束下仅记录该依赖，不在此分支实现 V3 改动。

## 5. 发布门禁

真实 V3 融合仍为 BLOCKED，直至公开契约具备：
- 稳定 WorldId/OrderId/RequestId；
- 同 RequestId 幂等提交；
- 可查询请求状态/最终结果；
- 多 World 隔离与会话生命周期；
- Ready 事实与 Inbox 消费边界；
- 进程重启后的请求对账证据。

本审计是对当前源码的事实描述，不是要求修改 V3 的设计提案。


## Space Pulse Port 的强制 Host 能力门禁

Space 侧新增 `createV3WorldPulsePort`，但它不会把当前 Web Demo 当成正式 Host。创建端口前，V3Adapter 的 transport 必须显式声明并通过以下能力：

- `multiWorld)：按独立 WorldId 操作，不依赖全局单例 Session。
- `durableRequestIdempotency)：RequestId 幂等记录在 Host 进程重启后仍有效。
- `requestReconciliation)：Unknown 可按原 RequestId 查询最终状态。
- `persistentInbox)：Accepted 结果可持久化提交/消费，不依赖 Space 进程内存。
- `worldCheckpoint)：World 状态可检查点化并在恢复前完成请求对账。

当前 `createV3HttpTransport` 明确将这些能力标记为 false，因此 `createV3WorldPulsePort` 会拒绝使用它。Integration Smoke 仍可验证 Web Demo 的单例 API，但不代表其满足正式 Space 战斗 Host 契约。

这项门禁是故意的：不允许把 HTTP 200、单例 Tick 或进程内 Map 伪装成多 World、持久幂等和可靠恢复。
