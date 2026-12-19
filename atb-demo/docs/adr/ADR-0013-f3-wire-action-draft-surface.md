# ADR-0013 F3 行动草稿的进程内线协议公开面

- 编号：ADR-0013
- 状态：已接受（2026-12-19 用户确认）
- 日期：2026-12-19
- 相关决策项：Q16（草稿可见性）、Q17（草稿打开期间失效与过期确认）、`29` §5 F3；仅进程内线协议范围
- 上游/依据：`29` §5 F3、ADR-0011（已接受）、ADR-0012（已接受）、`32`；现有 `AtbDuel.Transport`/`AuthorityTransportGateway`
- 影响面：文档（`32`、`09`、`29`、`README`、根说明书）；契约（`AtbDuel.Transport` 线协议面扩展；`AtbDuelApi.Version` 升到 `0.1.0-preview.3`）；工程（`AtbDuel.Authority` 网关转发与映射，无新规则）；测试（`ActionDraftTransportTests` 5 项）；回放/内容（无改动）
- 替代/被替代：无

## 1. 背景与问题

F1/F2 已在 `AuthoritySession` 内验证所有者私有、可回退的行动草稿，确认走普通 `SubmitIntent(SubmitPlan)`，公开面只在确认后改变。但该切片只有进程内 API，`AtbDuel.Host` 与 `AtbDuel.Transport` 尚不能承载草稿；`29` §5 F3 要求“接入 ATB 稳定承载边界（不先做 UI）”：草稿只出现在所有者的合法私有投影中，执行/回退/确认语义仍在权威层，内核不引用 v3，Contracts 不泄漏 v3 DTO。

需要决定的是草稿的最小合法公开面。若把草稿留在 Authority 的内部方法，Host/任何未来客户端都必须绕过已有传输边界直连权威；若直接开 HTTP/UI，又会在边界未稳定时把协议固定为“网页端点”；若把 v3 订单 DTO 直接带上线，则破坏依赖方向与信息边界。R4 已有进程内 `InMemoryTransportHub`、令牌握手、每连接视角绑定、协议版本校验与意图入口，可以先用它验证线协议语义。

## 2. 决策

1. **复用现有 `ClientMessage`/`ServerMessage` 信封扩展草稿面，不新开旁路**：新增 `ClientMessageKind.Draft = 4`、`ServerMessageKind.Draft = 6`，并在 `AtbDuel.Transport` 新增 `DraftMessages.cs`：`DraftOperationKind`（Open/AppendStep/Rollback/Cancel/Confirm/View）、`DraftRejectCode`、`DraftRequest`、`DraftProjection`、`DraftResponse`。`AtbDuel.Transport` 继续只引用 `AtbDuel.Contracts`，不引用 Characters/V3Integration/Authority，也不新增 v3 类型。
2. **所有身份与授权来自网关已认证的连接绑定，不来自请求载荷**：`DraftRequest` 不携带 seat/owner/token；`AuthorityTransportGateway` 按 `binding.Viewer.Seat` 转发到对应 `AuthoritySession` 草稿方法。观战绑定任一草稿操作返回 `DraftResponse{Accepted=false, Reject=NotAuthorized}`；若信封携带了 `SessionToken` 且与连接绑定的令牌不同，返回 `ServerMessage.Rejected(TransportRejectCode.NotAuthorized)`；`message.Draft` 为 null 返回 `Rejected(MalformedMessage)`。
3. **草稿操作成功的响应只发回请求连接**：Open/AppendStep/Rollback/Cancel/View/Confirm 的结果由 `ServerMessage{Kind=Draft, Draft=DraftResponse}` 承载，不广播给对手、观战或其他连接；草稿投影 `DraftProjection` 含 `DraftId/Owner/BaseRevision/Depth/Steps/View`，`View` 是所有者视角的权威 `PlayerView`。没有事件或公开修订变化。
4. **权威草稿语义不在网关复制**：Open 直接调用 `OpenActionDraft(seat)`；AppendStep 调用 `TryAppendActionDraftStep(seat, draftId, step)`；Rollback 调用 `RollbackActionDraft`；Cancel 调用 `CancelActionDraft`；View 调用 `GetActionDraftView`，不存在或他人的草稿统一返回 `DraftRejectCode.DraftNotOpen`（不区分存在性）；Confirm 先 `PeekActionDraftReject`，再检查草稿存在且深度非零，然后调用 `ConfirmActionDraft`。空草稿确认返回 `DraftRejectCode.EmptyDraft` 且响应带回当前私有帧，不调用普通意图提交。
5. **确认沿用普通意图提交的最终门**：`ConfirmActionDraft` 内部走 `SubmitIntent(SubmitPlan)`。成功时响应 `Accepted=true`、`Ack.Accepted=true`、`Draft=null`，公开修订与事件只由这一次普通提交产生；过期确认时顶层 `Accepted=false`，`Ack` 为权威原始回执（例如 `Ack.Reject=StaleRevision`），且 `Draft` 保留当前帧，绝不半提交。步骤的规则拒绝以 `Accepted=false` + `ActionReject` 表示并保留上一帧；传输/授权/结构错误以 `Accepted=false` + `DraftRejectCode` 表示。
6. **线协议上的草稿仍是所有者私有且可断线重连**：同一令牌重新 Hello 得到新连接后，凭原 draft id 仍可 View 同一草稿（草稿身份属于权威 seat 与令牌主体，不属于旧 connection）；旧连接已断开，不能再发消息。不同令牌/座位不能读或改；公共权威状态变化后旧 draft id 的 View/Append/Rollback/Cancel/Confirm 统一 `DraftNotOpen`。断开连接本身不取消草稿，也不产生公开事件；这仅是本轮进程内网关语义，不等于持久化或真实网络重连 SLA。
7. **步骤载荷只复用现有 `ActionPlanStep`**：其已有 `ActionId/TargetUnitId/OptionId/OptionVersion` 足以让 `combat.order` 的读数选项在线协议上往返，v3 订单只在权威内嵌后端真实执行；v3 类型、票据、会话对象不上线、不进 Contracts。Append 对缺失/畸形步骤返回 `MalformedStep`；畸形请求字段（缺 draft id、缺 depth、未知操作等）由网关映射到 `MalformedRequest`/`UnknownOperation`，不修改草稿。
8. **版本治理**：线协议 `TransportProtocol.Version` 仍等于 `AtbDuelApi.Version`；新增线协议类型属于 preview 契约的公开面变化，`0.1.0-preview.2` → `0.1.0-preview.3`，同步更新契约公开面快照与镜像测试。没有新增核心 `AtbDuel.Contracts` 领域 DTO、意图、事件或 Kernel 行为；`AtbDuel.Host` 与 HTTP 端点本轮不接草稿。

## 3. 未决与边界

- **范围**：仅实现进程内 `InMemoryTransportHub`/`AuthorityTransportGateway` 上的草稿线协议与 5 项测试；不是真实网络传输（WebSocket/TCP/HTTP）、不是 Host 页面/API、不是账号/匹配/持久化。
- **未决扩展**：多草稿、跨回合草稿、随机草稿（Q14）、超时/并发、两层时钟（Q18）、v3 供给归属（Q19）、A/B/混合可逆机制（Q15 扩展）、3v3/全部角色域状态（F4）均未决定，本 ADR 不使它们获批。
- **授权模型**：Owner 是经网关认证绑定的 seat；同一令牌重连恢复草稿依赖 F1/F2 现有权威所有权语义；未实现多设备并发会话或令牌撤销后的草稿迁移策略。连接断开不会把草稿公开或丢弃，这是现有 F1 所有权语义在线协议上的自然结果，如未来要改须另立 ADR。
- **确认幂等回执**：Confirm 只返回现有 `IntentAck`；它不是新的独立幂等收据类型；重复 intent id 的重放语义继承 `SubmitIntent`。未实现新确认幂等扩展。
- **错误翻译**：`DraftRejectCode` 0–7 是 Authority `ActionDraftRejectCode` 的一一映射，8–11 是传输层新增的 NotAuthorized/MalformedRequest/UnknownOperation/EmptyDraft；无未映射编码静默降级。
- **Host**：`AtbDuel.Host` 仍只消费公开投影并只接普通意图，没有草稿 API/UI；F4 才接表现层。

## 4. 替代方案与取舍

- **只在 Authority 内部提供进程内 API（现状 F1/F2）**：不改变任何边界，但 F3 要求的稳定承载面没有落地，未来每种入口都要重复接线；放弃作为 F3 终点。
- **新增独立草稿服务/公开 REST 端点**：会让草稿语义、权限、修订校验出现第二份实现，且把 Host/HTTP 细节提前固化为契约；本轮明确不先做 UI，放弃。
- **把所有 Authority 草稿 DTO 原样提升进 `AtbDuel.Contracts`**：会扩大核心公开面并跨越层边界（动作计划、私有视图的线协议形状应由传输适配承担）；仅在 Transport 新增线协议 DTO，Contracts 只做版本号更新，放弃。
- **线上携带 v3 订单/快照类型或客户端直接操作 v3**：泄漏 v3 DTO、破坏“权威内嵌执行、内核零 v3 引用”；放弃。复用已有 `ActionPlanStep.OptionId/OptionVersion` 是最小且已足够。
- **把草稿操作做成普通 Intent**：会污染动作/幂等/回放语义并把私有草稿混入公开意图流；放弃。

## 5. 影响与迁移

- **现状与目标差异**：F1/F2 进程内草稿 API 已在；F3 在其外加了同一信封上的线协议面与网关转发/错误映射，权威层没有新增规则。版本从 preview.2 升至 preview.3；preview 阶段不承诺旧版本二进制兼容，客户端须同步版本头。
- **对旧文档/旧原型/旧契约的处置**：不替代任何 ADR；ADR-0011/0012 继续有效。旧原型冻结不变、v3 pin `1.0.0-preview.24` 不变、`v3/` 不改。根说明书与 `docs/09/29/30/31` 同步状态指向 `32` 与 ADR-0013；`AtbDuel.Host` 不动。
- **迁移/兼容策略**：线协议旧客户端使用 preview.2 版本头会被作者网关按现有版本校验拒绝（`VersionMismatch`），需随仓库重新编译/升级；没有持久化格式迁移。`ClientMessage`/`ServerMessage` 新增可空成员，旧构造若不填 Draft 不会触发草稿路径。发布前若需正式兼容计划按 ADR-0005 另行处理。
- **层边界**：`DraftMessages.cs` 位于 `AtbDuel.Transport`，只使用 `AtbDuel.Contracts` 的公开枚举/记录（`PlayerSide`、`ActionPlanStep`、`PlayerView`、`IntentAck`、`ActionReject`）；网关映射到 Authority 结果，不把 `ActionDraft*` 等 Authority 内部类型上线。架构测试（Kernel 零 v3、Contracts 无 Characters/V3）须继续绿。

## 6. 验证与验收

- **新增测试**：`atb-demo/next/tests/AtbDuel.Authority.Tests/ActionDraftTransportTests.cs` 5 项：线协议完整开/追加/回退/重选/确认闭环与确认前公开不可见；所有权与结构化拒绝不改帧；断线同令牌恢复与过期确认保留帧；公开权威变化使线协议草稿失效且无半提交；v3 订单草稿经线协议真实改变私有分支、确认后只公开一次。Debug 实跑 Authority 34/34（29+5）。
- **回归门**：`atb-demo/verify.bat --no-pause` exit 0（治理 + 旧原型 79 + next 全测试 Debug/Release 182 + v3 契约 672 等基线），`check-governance.py` 通过；契约公开面/镜像测试与架构白名单通过；v3 pin 不变。
- **验收判据与接受记录**：用户于 2026-12-19 确认本 ADR 内容，将其由待评审提案转为**已接受**；Q16/Q17 的进程内线协议范围按第 2 条行为记为已验证/接受。F4、Host 表现层接入、真实联机与任何 Q14/Q18/Q19 扩展不因本 ADR 或测试通过自动获批，仍须另立工作项/ADR 评审。
