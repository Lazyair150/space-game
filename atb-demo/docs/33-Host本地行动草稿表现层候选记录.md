# 33 Host 本地行动草稿表现层落地记录

> 性质：阶段落地记录（F3 进程内线协议之后、在最小单机 Host 上实际呈现权威私有草稿）。
> 状态：已实现并实测通过；**ADR-0014 已于 2026-12-19 经用户确认接受**（原文文件名保留“候选记录”仅作历史链接）。ADR-0011/0012/0013 的已接受状态不变；其后 Q18/Q19 的只读探针与已接受边界分别见 `36`/`37`（ADR-0016/ADR-0017 已接受，仅 §3 范围）。
> 上游：`29` §5、ADR-0006、ADR-0011（已接受）、ADR-0013（已接受）、`28`、`32`。
> 边界：只改 `AtbDuel.Host`、其 `wwwroot`、`AtbDuel.Host.Tests` 和文档；不改 `v3/`、Kernel、Characters、V3Integration、Contracts DTO、Transport 线协议/网关，不改 `AtbDuelApi.Version`（仍 `0.1.0-preview.3`）。仅单机夹具 Player0 对基线 AI，不是 F4、真实联机或持久化存档。

## 1. 目标与起点

F1 已在 `AuthoritySession` 内建立「所有者私有、可真实执行、可回退、确认才公开」的行动草稿，F3 又把它接上进程内线协议并通过全量验证；但最小 Host 页面仍只有四个端点（`/api/meta|state|new|intent`），点攻击/切换按钮会立即以普通意图公开，没有可见的草稿状态。用户确认 ADR-0013 后要求继续，本轮以“让现有单机 Host 页面真实消费权威草稿”为下一步候选，同时不改变已经接受的 F1/F2/F3 规则与 v3 嵌入。

实际阅读当前 Host 源码发现：`LocalDuelService` 是 Authority 的唯一调用入口且所有调用都经 `LocalDuelLoop` 的专用线程；`Program.cs` 只有 JSON 端点与静态页面；`wwwroot/app.js` 中攻击/订单/切换都是原始 `submitPlan`，没有草稿显示区。因此选择在 Host 内增加最小适配与卡片，而不是改 Authority/Contracts/Transport 或另起外部服务。

## 2. 实现（原候选，ADR-0014 已接受）

### 2.1 依赖边界：不从 Host 接 F3 线协议

- 最先尝试让 `LocalDuelService` 组装 `InMemoryTransportHub` 和 `AuthorityTransportGateway`，通过 `DraftRequest`/`DraftResponse` 转发并回传 DTO；`LocalDuelService`/`Program` 临时使用 `AtbDuel.Transport` 类型，`AtbDuel.Host.csproj` 也试加 `ProjectReference`。
- 实跑 **Architecture.Tests 失败**：Host 项目引用 Transport 触犯 ADR-0006 的依赖白名单（Host 只允许 Contracts/Authority/Characters，不引用 Kernel/V3Integration/Transport）。类型能经 Authority 传递可见并不使直接依赖合法；因此**撤销了所有 Transport 引用/线协议 DTO 使用**，不修改架构测试/ADR-0006 来放行。
- 最终 Host 只调用 ADR-0011 已公开的 `AuthoritySession` 草稿方法（`OpenActionDraft`/`TryAppendActionDraftStep`/`RollbackActionDraft`/`CancelActionDraft`/`GetActionDraftView`/`ConfirmActionDraft`），适配并映射结果；不引用 Transport、不复制网关、不新增规则。`DraftMessages.cs` 与网关在本轮没有被修改；F3 线协议仍按 ADR-0013 独立成立，只是 Host 当前不消费它。若以后让 Host 走 F3 线协议，必须另案修订 ADR-0006/架构边界。

### 2.2 Host 本地请求、响应与 `/api/draft`

- `LocalDuelService.cs` 新增本地 DTO/枚举（不进入 Contracts、不进入 Transport）：
  - `HostDraftOperation { Open=0, AppendStep=1, Rollback=2, Cancel=3, Confirm=4, View=5 }`。
  - `HostDraftRequest { HostDraftOperation? Operation; string? DraftId; ActionPlanStep? Step; int? Depth; }`：浏览器不发送座位/令牌/公开期望修订/意图 id；这些由固定 Player0 的 Host 持有。
  - `HostDraftRejectCode { SessionNotActive, NoPendingActor, NotYourTurn, DraftNotOpen, DraftNotOwned, InvalidDepth, MalformedStep, SeatNotBound, MalformedRequest, EmptyDraft }`：前 8 类镜像 Authority；`MalformedRequest`/`EmptyDraft` 是 Host 本地请求级拒绝，不复制 F3 的 NotAuthorized/UnknownOperation 等传输层枚举。
  - `HostDraftResponse(HostDraftOperation Operation, bool Accepted, HostDraftRejectCode? Reject, ActionReject? ActionReject, IntentAck? Ack, HostStateDto State)`；`HostStateDto` 增可空参数 `ActionDraftProjection? Draft = null`。
- `Program.cs` 新增 `POST /api/draft`，沿用 camelCase JSON 与字符串枚举。空请求体或缺 `Operation` 返回 HTTP 400（`Draft request body is required.` / `Draft operation is required.`）；该方法存在但请求结构非法时由 Host 回 `Accepted=false + Reject=MalformedRequest` 等，不抛业务异常。`/api/meta|state|new|intent` 保持原形状与行为。
- `ApplyDraft` 在 `_gate` 内执行（外层还有 `LocalDuelLoop` 专用线程）：
  - Open：`_session.OpenActionDraft(PlayerSide.Player0)`；结果包含 Draft 时记下 `_draftId`。
  - AppendStep：`TryAppendActionDraftStep(PlayerSide.Player0,draftId,request.Step!)`，成功/规则拒绝的返回通过 `MapDraftResult` 映射：`ActionReject` 原样保留、State 为新快照，不把规则拒绝当成 Host 结构拒绝。
  - Rollback：要求整数 `Depth`，否则 `MalformedRequest`；委托 `RollbackActionDraft`。Cancel：委托 `CancelActionDraft`，成功清 `_draftId`。View：委托 `GetActionDraftView`，null→`DraftNotOpen`，成功则同步 `_draftId` 并返回快照。
  - Confirm：先 `GetActionDraftView(P0,draftId)` 验证所有权/存在；null→`DraftNotOpen`，深度 0→`EmptyDraft`（不调用 Authority 提交）。非空则调用 `ConfirmActionDraft(PlayerSide.Player0,draftId,intentId:"host-p0-{++_intentCounter}",expectedRevision:_session.Revision)`；成功清 `_draftId` 并 `DriveAi()`，返回 `Ack` 与快照；失败保留 `_draftId` 和草稿并返回原始 Ack（如 `StaleRevision`）。确认不经 `/api/intent` 二次提交。
- 请求里 `draftId` 可省略：Host 用已记住的 `_draftId` 兜底（Open 除外）；这是单机夹具单一的本地所有者便利，不是多用户鉴权。未知/无效 id 或公开状态变化后旧草稿由 Authority 统一判 `DraftNotOpen`，不区分跨座席存在性。

### 2.3 线程、状态与公开/私有边界

- `LocalDuelLoop` 增 `public HostDraftResponse ApplyDraft(HostDraftRequest request) => Invoke(service => service.ApplyDraft(request));`，与 `GetState/Reset/Submit` 共用 `BlockingCollection<Action>` 与专用会话线程；HTTP 从不直接碰 `AuthoritySession`/v3。
- `LocalDuelService.Snapshot()` 的公开部分与旧 Host 一致（`GetView(Player0)`、全 Player0 可见事件、awaiting、seed、aiNote、Completed 时 digest）；有 `_draftId` 时附 `GetActionDraftView(Player0,_draftId)`，否则 `Draft=null`（若 Authoritative view 已 null 则清 `_draftId`）。因此 `/api/state` 在浏览器刷新后仍交回当前私有草稿，无需 UI 持久化。
- 草稿打开/追加/回退/取消/查看前后，`state.view` 的公开 revision、战场 HP、事件流与领域公开面不变；草稿分支里的真实 HP/己方域结果只在 `state.draft.view`（类型 `ActionDraftProjection` 的 Owner Player0 视图）可见。对手/观战无接口可读；Host JSON 仍只序列化 Player0 视角。
- `Submit`（普通 `/api/intent`）成功后清 `_draftId` 并 `DriveAi()`；失败不动草稿。`Reset` 在新 session 建立后清 `_draftId`，旧草稿不会泄漏到新局。Confirm 成功后 `DriveAi()` 与 Snapshot 继续沿用旧 Host 的自动对手推进与终局摘要逻辑。

### 2.4 页面表现（`wwwroot/app.js`、`index.html`、`styles.css`）

- 所有既有普通行动按钮（攻击、可行订单、切换后备武器）改为「加入草稿」：若 `state.draft` 已在，调用 `POST /api/draft { operation:"AppendStep", draftId:state.draft.draftId, step }`；否则先 Open 再用返回的 draftId AppendStep（`appendDraftStep` 两段，busy 串行保护）。`AdvanceTick` 仍只在未轮到 P0 时作为普通 `/api/intent`；「空计划（直接公开跳过本次行动）」仍为 `/api/intent SubmitPlan([])`，但存在未确认草稿时禁用。
- `index.html` 增 `<div class="card hidden" id="draftCard"><h2>行动草稿（仅自己可见）</h2><div id="draft" ...></div>`；`renderDraft` 显示草稿编号、公开基线修订、当前深度/已编步骤及逐条「回退到此步前（保留 N 步）」，确认/取消按钮；空草稿禁用确认，提示只能追加或取消。详情区域（默认展开）显示分支内 HP 对比（如「玄衣客 HP 3/6（公开 6/6）」）以及由同一 `draft.view` 驱动、带「草稿分支内预览（尚未公开）」标注的己方域。普通公开战场卡片/事件流不被草稿数据替换。
- 前端只读取 Host 返回的 `state.draft.view` 来渲染按钮/读数（如可行订单用 `draft.view` 里的己方域读数与 moduleId/token）；不自行结算伤害/资源/合法步。`submitDraft` 先更新 `state=result.state` 并 `render`，再按 `result.reject`/`result.actionReject`/`result.ack` 显示结构化拒绝（如 `LockAlreadyUsed` 保留 depth=1 提示）；成功/确认/取消清 notice。页面失败不会清空 Host 当前草稿。
- UI 提示文案明确「正在编辑私有草稿…确认前不会写入公开战场或事件流」「这是待确认的行动分支…下面的变化仅你可见」。

## 3. 已接受边界与未决事项

- **ADR-0014 已接受**：用户于 2026-12-19 明确确认本适配方案（“确认：ADR-0014.继续任务”）；接受范围仅本档所述单机 Host 本地草稿表现层，不替代或扩大 ADR-0011/0012/0013。
- 只实现本地单机 P0 固定座位，不增加鉴权、多标签并发、多座位热座、断线重连、持久化、多草稿、跨回合或超时；这些语义的既有限制见 ADR-0011/0013。F4（3v3/全角色状态）未启动，Q20 等仍待定（Q14 其后经 ADR-0015 §3 推荐范围于 2026-12-19 获用户确认接受，仅该范围关闭、其他随机扩展仍待定；Q18 两层时钟、Q19 供给归属其后分别经 ADR-0016、ADR-0017 在 2026-12-19 获接受，仅各自 §3 范围记为基线；Q19 的 ATB 世界 tick 生产承接并替代原 Web 资源供给）；不新增规则/数值/配平。
- Host 不使用 F3 线协议是 ADR-0006 依赖边界的直接结果；未来若要共用线协议需另案修订边界，而非把当前本地 DTO 误称为正式线协议。

## 4. 测试、实测与验收证据

### 4.1 自动化测试

- `atb-demo/next/tests/AtbDuel.Host.Tests/HostHttpTests.cs` 新增两项 HTTP 黑盒：
  1. `Host_draft_http_opens_edits_rolls_back_and_only_confirm_publishes`：Open 空草稿不改公开修订/事件；AppendStep 攻击后 `draft.view` 敌方 HP 下降而 `state.view` 原 HP、公开 revision/事件不变且 Draft Owner=Player0/depth=1；再攻击被锁拒绝（`ActionReject.Code=LockAlreadyUsed`、无 Host Reject）并保留 depth=1；Rollback(0) 恢复分支 HP/清空步骤；append `prep.switch` 到 depth1、再攻击到 depth2；Rollback(1) 留下切换且分支 HP 复原；再攻击回到 depth2；Confirm 成功 `Ack.Accepted=true`、`State.Draft=null`、公开修订/事件/敌方 HP 变化、DamageDealt 事件出现。
  2. `Host_draft_http_cancel_direct_intent_reset_and_bad_body_leave_no_private_ghost`：Cancel 成功清草稿且公开不变，之后旧 draftId 的 View/Append 得 `DraftNotOpen`；打开+追加后普通公开 `/api/intent` 成功会清 `_draftId` 并使旧 id `DraftNotOpen`；`/api/new` 清草稿且旧 id 不存在；缺 Operation/空体等坏请求返回 HTTP 400 且不留私有幽灵；测试还验证确认/重编的清理。
- Host 测试程序集由 2 项增到 **4 项**。本轮实测 Debug/Release Host 构建 **0 警告 0 错误**，Host Tests **4/4**；Architecture.Tests Debug **4/4**（证明没有新增 Transport/Kernel 依赖）；`AtbDuel.Authority.Tests` 等既有测试未改。最终全套结果见 §4.3。

### 4.2 无头浏览器实测（本地证据，不纳入仓库自动化）

- 构建 Debug Host 后以随机/固定本地地址（`ATBDUEL_HOST_URL=http://127.0.0.1:5199`）启动，无头 Edge 通过 CDP 驱动 `ui-e2e-smoke.mjs`（临时脚本，交付前删除）验证新构建产物页面：
  - 首屏 boot；攻击 → 生成私有草稿后 `state.view` rev/事件/敌 HP 不变，`state.draft.view` 敌 HP 4/6（公开 6/6）；
  - 第二次攻击 → 页面提示 `草稿被拒绝：Rejected / LockAlreadyUsed（步骤 2）`，depth 仍 1；
  - 回退到步前 → depth0 分支 HP 恢复公开；追加 `prep.switch` 后攻击（depth2，分支 HP3/6）；页面刷新后草稿仍从 `/api/state` 恢复显示；确认后草稿卡片消失、公开 revision 8/事件25/敌 HP3/6；
  - 取消新草稿后清空且公开不变；全程无未捕获 JS 异常；最终 `{"revision":8,"events":25,"enemyHp":3}`。
- 使用该次页面截图更新 `atb-demo/docs/assets/host-draft-ui.png`；截图/脚本是证据不是规则来源。该次实测也确认普通 `AdvanceTick`、空计划、新局等既有 UI 流程不回归（既有 Host HTTP 两项仍通过）。

### 4.3 全量回归

- 候选落地时复跑 `atb-demo/verify.bat --no-pause`（2026-12-19）：退出码 **0**，`[verify] OK`。治理检查通过；旧原型 Debug/Release 各 **79/79**；next Debug/Release 各 **184/184**（Architecture 4、Contracts 2、Kernel 85、Characters 29、Integration 5、Authority 34、Scale 5、V3Compatibility 16、Host 4）。首次全量运行时治理拒绝 ADR-0014 非规范状态格式（状态被加粗/附加说明），已改为 `- 状态：待评审（…）` 后复跑通过；该修正仅文档格式，不改变实现边界。用户确认 ADR-0014 后的最终状态同步另见文首状态。
- 后续只新增 F4 前置 `MultiUnitDraftProbeTests` 5 项后（不改本档 Host 代码），再次全量 `verify.bat --no-pause` 实测退出码 **0**、`[verify] OK`（2026-12-19）：旧原型各 79，next Debug/Release 各 **189**，其中 Scale 5→10、Host 仍 4；详见 `34` §3。

## 5. 改动清单

- 生产：`atb-demo/next/src/AtbDuel.Host/LocalDuelService.cs`（Host 本地草稿 DTO/枚举、ApplyDraft/ConfirmDraft/MapDraftResult/Snapshot Draft、_draftId 生命周期、Reset/Submit 清理）；`LocalDuelLoop.cs`（ApplyDraft 排队）；`Program.cs`（`/api/draft` 和 400 校验）；`wwwroot/app.js`（draft API、submitDraft/append/rollback/cancel/confirm、renderDraft/预览与按钮改草稿）；`wwwroot/index.html`（草稿卡片）；`wwwroot/styles.css`（草稿布局/预览样式）。
- 测试：`atb-demo/next/tests/AtbDuel.Host.Tests/HostHttpTests.cs` 新增 2 项（Host 2→4）。`AtbDuel.Host.csproj` 未新增依赖（最终与旧相同，仅 Contracts/Authority/Characters）。
- 文档：本档 `33`、ADR-0014（已接受），`README`/`09`/`29`/`32`/根说明书状态同步。
- 未改：`v3/`、Kernel、Characters、V3Integration、Contracts、Transport 线协议/网关、Authority 规则、旧原型、git 提交；未改 `AtbDuelApi.Version`。

## 6. 后续

1. ADR-0014 已由用户确认接受；后续若调整 HTTP 形状、UI 或依赖边界，按新的用户要求另案处理，不改已接受的 F1/F2/F3，也不静默撤销本适配。
2. 下一步另行评估 F4 的核心问题（3v3/完整角色域等）或把 Host 本地草稿能力扩展到更大场景；任何扩展另立工作包/ADR。Q18 时钟与 Q19 供给归属已分别按 ADR-0016、ADR-0017 的 §3 范围确定，更大扩展仍另议；真实网络、数值配平、Q20 等仍不自动获批；Q14 后经用户确认 ADR-0015 按 §3 推荐范围关闭。已先完成只读 F4 前置六单位多域探针（`34`，仅测试），不改变本档 Host 范围。
