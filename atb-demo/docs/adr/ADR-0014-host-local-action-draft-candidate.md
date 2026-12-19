# ADR-0014 Host 本地行动草稿表现层的最小适配

- 编号：ADR-0014
- 状态：已接受（2026-12-19 用户确认；实现与实测见 `33`）
- 日期：2026-12-19
- 相关决策项：Q16/Q17 的最小单机 Host 本地表现层适配；`29` §5 的 F3 后继表现面（不计入 F4、不关闭 Q13–Q21 扩展）
- 上游/依据：`29` §5、ADR-0006（依赖方向）、ADR-0011（已接受）、ADR-0013（已接受）、`28`、`32`、`33`
- 影响面：文档（`33`、`09`、`32`、`29`、`README`、根说明书）；契约（无 `AtbDuel.Contracts`/Transport 线协议改动；只在 Host 内新增本地 HTTP DTO/enum）；工程（`AtbDuel.Host` 的本地草稿端点、P0 绑定适配、专用线程和页面）；测试（`HostHttpTests` 2→4；next 184）；回放/内容（无改动）
- 替代/被替代：无；不替代 ADR-0011/0013 的草稿语义或线协议

## 1. 背景与问题

F1 的权威私有草稿和 F3 的进程内线协议都已经落地，ADR-0011/0012/0013 已接受；但现有 `AtbDuel.Host` 仍只提供 `/api/meta`、`/api/state`、`/api/new`、`/api/intent`，页面点选行动会立即提交公开 `SubmitPlan`，看不到「编排—回退—确认」这一实际运转方式。用户确认 ADR-0013 后要求继续；下一步需要一个能在当前单机夹具中被看见、可点击验证的最小 Host 表现面，同时不把 v3、规则或草稿语义复制到 UI/Host。

这里有两个需要明确的边界：

1. **Host 不能用 F3 的线协议作为依赖**。ADR-0006 及其架构白名单限定 `AtbDuel.Host` 的 `ProjectReference` 仅 `Contracts`/`Authority`/`Characters`，不得引用 `Transport`。本轮曾先让 Host 组装 `InMemoryTransportHub`/`AuthorityTransportGateway`；`Architecture.Tests` 随即报 forbidden project reference，且类型可直接经 Authority 传递访问并不等于依赖允许。最终改为直接调用 `AuthoritySession` 已公开的草稿业务方法（ADR-0011），Host 不引用 Transport，架构门恢复。若将来要让 Host 真正消费 F3 线协议，必须先修订 ADR-0006/架构白名单，不能靠传递引用或绕过测试。
2. **表现层不能变成第二套草稿权威**。HTTP 只有单机夹具的已绑定座位 Player0；所有打开、追加、回退、取消、查看、确认都在 `LocalDuelLoop` 专用线程进入 `AuthoritySession`；Host 只保存当前草稿 id 供刷新后从 `state.draft` 恢复，不保存动作前缀、不自行重放、不判断动作合法性、不计算 HP/生产结果、不生成事件或公开修订。

需要决定的是上述最小适配的形状、HTTP 请求/响应与验收边界。**本 ADR 最初作为待评审提案提交，用户已于 2026-12-19 明确确认接受；它只批准下述本地单机 Host 适配，不表示 F4、真实网络或任何未列扩展已经获批。**

## 2. 决策（已接受）

1. **依赖与线程边界**：`AtbDuel.Host` 继续只引用 `Contracts`/`Authority`/`Characters`，保持 `Host → Authority → Characters/V3Integration → v3` 的既有依赖方向，不引用 Transport、Kernel 或 V3Integration。`LocalDuelLoop` 增 `ApplyDraft(HostDraftRequest)`，与 `GetState/Reset/Submit` 一样通过唯一的 `BlockingCollection<Action>` 和 `"atbduel-local-session"` 专用线程执行；HTTP 处理器不得直接调用 `AuthoritySession` 或 v3。
2. **Host 本地请求只表达用户意图，不携带权威身份/版本**：在 `LocalDuelService.cs` 增 `HostDraftOperation { Open=0, AppendStep=1, Rollback=2, Cancel=3, Confirm=4, View=5 }` 与 `HostDraftRequest { HostDraftOperation? Operation; string? DraftId; ActionPlanStep? Step; int? Depth; }`。浏览器不发送 seat/owner/token/ApiVersion/ExpectedRevision/IntentId；Host 固定绑定 `PlayerSide.Player0`，确认时生成 `host-p0-{counter}` 的 intent id 并使用当前 `_session.Revision` 作为 expected revision。请求缺 Operation（或空请求体）由 `/api/draft` 返回 HTTP 400；Open 外缺少/空白 DraftId 或缺 Depth 等本地结构错误返回 `Accepted=false, Reject=MalformedRequest` 且不改公开/私有状态。
3. **端点与响应**：新增 `POST /api/draft`，JSON 选项继续 camelCase、枚举字符串。Host DTO：`HostDraftRejectCode { SessionNotActive, NoPendingActor, NotYourTurn, DraftNotOpen, DraftNotOwned, InvalidDepth, MalformedStep, SeatNotBound, MalformedRequest, EmptyDraft }`；`HostDraftResponse { HostDraftOperation Operation; bool Accepted; HostDraftRejectCode? Reject; ActionReject? ActionReject; IntentAck? Ack; HostStateDto State; }`。`HostStateDto` 增可空 `ActionDraftProjection? Draft`。`HostDraftRejectCode` 只镜像本地适配边界会用到的 Authority 码和两个 Host 本地请求码；不复制 F3 的 NotAuthorized/UnknownOperation 等传输网关码，也不新增 Transport 公开类型。只有 Authority 步骤的规则拒绝带 `ActionReject`；确认的原始提交回执放 `Ack`。每次响应都带 `State = Snapshot()`，使拒绝后前端仍显示当前权威私有帧。
4. **六类操作直接委托 Authority，不复制语义**：Open→`OpenActionDraft(PlayerSide.Player0)`；AppendStep→`TryAppendActionDraftStep(PlayerSide.Player0,draftId,step)`；Rollback→`RollbackActionDraft(PlayerSide.Player0,draftId,depth)`；Cancel→`CancelActionDraft(PlayerSide.Player0,draftId)`；View→`GetActionDraftView(PlayerSide.Player0,draftId)`；Confirm→先 `GetActionDraftView` 确认草稿属于已绑定座位且非空，再 `ConfirmActionDraft(PlayerSide.Player0,draftId,intentId,expectedRevision)`。确认不用 `/api/intent` 另走一次普通意图，也不先清本地草稿 id 再提交；规则拒绝保留权威草稿，超时/过期等 `Ack.Accepted=false` 原样返回并保留草稿和 Ack，成功确认才清当前 id 并 `DriveAi()`。`ApplyDraft` 对 Authority 的 `ActionDraftResult`/`IntentAck` 只做结构映射，不新增合法性规则。
5. **状态快照包含所有者私有草稿，但公开面不变**：`LocalDuelService.Snapshot()` 仍取 `GetView(Player0)`、`GetEventsAfter(Player0,0)` 与原有 awaiting/AiNote/ReplayDigest；若 Host 有 `_draftId`，取 `GetActionDraftView(Player0,_draftId)` 作为 `Draft` 随 `HostStateDto` 返回；不存在则清 id 返回 null。`_draftId` 只记录候选/成功结果的 draft id，不记录步骤/状态。公开 `View.Revision`、事件、HP/领域投影只在确认（或普通公开意图）成功时变化；`/api/state` 在刷新后仍返回当前 draft，所以同一页面刷新能恢复私有编排视图。新局 `Reset` 清 `_draftId`；普通意图成功后清 id（Authority 本身也会让旧草稿失效）；草稿被 Authority 拒绝时保留原 id/帧。
6. **页面只做表现与编排交互，不计算规则**：待行动 P0 的攻击、可行订单（带 `moduleId`/读数令牌）、`prep.switch` 按钮改为「加入草稿」；无草稿时先 `Open` 再 `AppendStep`，已有草稿则直接在当前帧追加；`AdvanceTick` 只在没有轮到 P0 时通过普通 `/api/intent` 换轮。既有「空计划（直接公开跳过本次行动）」保留为普通公开 `SubmitPlan([])`，但存在未确认草稿时禁用，避免无意绕过草稿。页面新增「行动草稿（仅自己可见）」卡片：显示草稿编号、公开基线修订、当前深度、已编步骤及每步「回退到此步前（保留 N 步）」、确认/取消按钮、以及按钮动作后的私有分支预览（单位 HP/己方域）；预览如实标注「尚未公开」并与公开战场/事件流并列但不清空公开区。拒绝提示读取 Host/Authority 返回的结构化 `reject`/`actionReject`/`ack`，不在前端重算合法步或结果。确认后的公开历史仍只由 Authority 公共投影/事件承载，不写草稿步骤/尝试/回退记录。
7. **范围、版本与兼容**：只扩展现有 `AtbDuel.Host` 本地 HTTP 与静态页面、其测试和文档；不修改 `v3/`、Kernel、Characters、V3Integration、Contracts 领域 DTO、Transport 线协议/网关或 `AtbDuelApi.Version`（仍 `0.1.0-preview.3`）。这是单机夹具 Player0 的本地适配，不是账号/鉴权/多座位热座、房间、真实网络、跨回合/多草稿或持久化。任何将 `/api/draft` 或 `HostDraft*` 提升为跨实现正式契约、将 Host 改为消费线协议、或扩大草稿规则的改动，须另立/修订 ADR 并重新接受；本适配不改变 Q13–Q21 的既有确认范围。

## 3. 未决与边界

- **接受状态与范围**：用户于 2026-12-19 确认接受本 ADR；接受的仅是下述最小单机 Host 本地适配，不改 F1/F2/F3 的已接受范围，不自动授权 F4、真实网络、多座位或 Q14/Q18/Q19/Q20 等扩展。
- **仅本地单用户夹具**：没有 HTTP 认证/授权、多连接、座位切换、房间或真实网络；Host 固定 P0，人类对手由基线 AI 自动推进。拒绝码省略传输层 NotAuthorized/UnknownOperation 等是有意缩小，不代表 F3 取消这些码或线协议变成共用协议。
- **UI 行为边界**：页面演示草稿分支的可见性、追加/回退/重编/确认/取消与刷新恢复；不证明多标签并发、长时间空闲、超时、服务器重启恢复或任何持久化。草稿仍是单个待行动单位一次 plan 的步骤前缀（ADR-0011 原语义）。打开空草稿、拒绝后保留帧、回滚清空前缀、确认/取消的语义全部继承 Authority；Host 只把空草稿确认映射为 `EmptyDraft` 且不提交。
- **不自动启动 F4**：3v3/完整角色域、Q14 随机草稿、Q17 并发/超时扩展、Q18 两层时钟、Q19 供给归属、Q20 等仍未决；不宣称已接真实联机、不新增玩法/配平/数值。
- **验证边界**：Host 自测是 Debug/Release HTTP 黑盒与构建；浏览器无头冒烟只作为本地实测证据，不进入仓库自动化门。全量 `verify` 是当前回归门；接受状态依据是用户明确确认，不是绿灯本身。

## 4. 替代方案与取舍

- **先让 Host 经 F3 的 `InMemoryTransportHub`/`AuthorityTransportGateway` 走线协议**：表面上更接近将来的客户端，但违背 ADR-0006 的 Host 依赖白名单（本轮架构测试实际失败），且 F3 网关面向连接/令牌/版本，Host 是单机固定 P0，仅为一个本地页面引入整套封装会违反既有边界。放弃；如将来确需共享线协议，另案修订 ADR-0006 并重新验收。
- **让浏览器直接调用 `AuthoritySession` 或把草稿状态复制到前端/新服务**：会让草稿规则、修订校验、确认路径出现第二份实现并绕开专用线程；放弃。Host 仅作适配转发与展示，所有权威语义留在 Authority。
- **继续只在页面立即 `SubmitPlan`，不接草稿**：不破坏现状，但无法实际验证已接受的 F1/F3 草稿行为，也不能体现「确认前私有、确认后才成事实」的运转方式；放弃作为本轮下一步。
- **另起正式公共 REST/线协议并升级版本**：会把单机表现层过早固化为跨实现契约，扩大公开面和迁移义务；本轮只在 Host 内定义本地请求/响应，无 Contracts/Transport 版本变化；本次接受仅针对本地适配，没有批准将其提升为跨实现契约。

## 5. 影响与迁移

- **现状与目标差异**：此前 Host 只有普通意图（`/api/intent`）和自动 AI；本适配增加本地 `/api/draft` 与页面草稿卡片，公开意图/视图契约、Kernel/角色/内嵌 v3、版本号与 v3 pin 均不变。`HostStateDto` 增可空 `Draft`，普通意图响应仍带已有 State（草稿为 null 或当前草稿，不影响既有调用方）。
- **文档处置**：新增本 ADR 与 `33`；`README`/`09`/`29`/`32`/根说明书保留 F1/F2/F3 的历史边界，并将本 ADR 与 `33` 同步为已接受状态。
- **兼容/迁移**：页面与 Host 一起构建和发布；`/api/meta` 的 `ApiVersion` 仍 preview.3，未增 line-protocol 字段；没有数据/存档/回放格式迁移。若未来 Host 消费 F3 线协议或提升 `/api/draft` 为正式契约，需另立 ADR 并同步契约镜像/版本治理。
- **对旧原型/旧 ADR**：不替代任何旧 ADR；旧原型仍冻结、不纳入本次改动。

## 6. 验证与验收

- **自动化**：`atb-demo/next/tests/AtbDuel.Host.Tests/HostHttpTests.cs` 新增 `Host_draft_http_opens_edits_rolls_back_and_only_confirm_publishes` 与 `Host_draft_http_cancel_direct_intent_reset_and_bad_body_leave_no_private_ghost`；Host 2→4，next 预期 184（另见 `33` §4 实跑）；原有 2 项 HTTP 回归保留并通过；Architecture.Tests 必须 4/4（证明 Host 不再引用 Transport）；Debug/Release 构建 0 警告 0 错误；全部 next 测试套件与旧原型 79 回归由 `atb-demo/verify.bat --no-pause` 复跑。
- **可执行 HTTP 判据**：`/api/draft` Open 空草稿不改公开 revision/事件/HP；AppendStep 的攻击/订单/切换真实执行在 `state.draft.view`（仅 P0 视图），公开战场与事件不变；第二次冲突攻击被 `ActionReject=LockAlreadyUsed` 结构化拒绝并保留 depth=1；Rollback 恢复前缀与分支 HP；prep.switch+attack 可编到 depth=2；Confirm 成功才让公开 revision/事件/HP 前进且 `state.draft=null`；Confirm 被拒（过期/规则）保留草稿和 Ack；Cancel 释放草稿且公开不变；普通公开意图成功/新局/输入缺 Operation 等会正确清空/拒绝且无残留；`/api/state` 刷新后能恢复草稿；对外序列化不泄漏对方私有域。
- **已做本地浏览器证据**：实现后在无头 Edge 驱动临时验证脚本实测页面 boot、开草稿/追加/规则拒绝保留/回退/续编两层/刷新恢复/确认/取消/无未捕获异常；截图更新 `docs/assets/host-draft-ui.png`。这是人工环境快照，不能替代上面的仓库测试。
- **接受判据与结果**：用户在阅读本 ADR、`33` 与测试证据后明确接受，状态由「待评审」转「已接受」（2026-12-19 用户：“确认：ADR-0014.继续任务”）；本 ADR 不自动授予后续 F4、真实网络、Q18/Q19 或更大范围批准。
