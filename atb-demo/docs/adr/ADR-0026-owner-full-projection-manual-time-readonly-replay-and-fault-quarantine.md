# ADR-0026：拥有者完备投影、手动时间控制、只读回放与故障隔离

- 编号：ADR-0026
- 状态：已接受（方向由用户 m15043 最终裁决；本文为实施后补记，不伪称事前评审）
- 日期：2026-12-20
- 决策项：G7 时间体验、G9 回放范围、C1/D2 玩家私有信息层、D3 `CommitFaulted` 故障后语义；C2 紧凑主栏 + 详情展开方向
- 上游/依据：用户 m13927、m14130、m15043；`docs/51`、`docs/52`、`docs/53`、`docs/54`；已接受 ADR-0002/0008/0011/0014/0022/0024/0025
- 不变量：不改 `v3/` 或旧原型；不改内容 2.5.0；不改既有技能/武器/订单/资源规则；不改变草稿私有/可逆/expectedRevision 事务与“订单仅 Delivered 生效”；不提供回放导入、自动时钟、战中整备或故障恢复
- 预期影响面：Contracts `AtbDuelApi.Version` `0.1.0-preview.7` → `0.1.0-preview.8`；Contracts 新增只读拥有者明细类型、`AuthoritySessionStatus.Faulted`、`AuthorityRejectCode.SessionFaulted`；Characters/V3Integration 只扩展中立读模型与故障观察；Authority/Host/前端只做时钟控制、回放导出、展示与隔离。

## 1. 背景

`docs/52` 指出玩家的 Jar 形状/液性/身份、散装液分账、预留、队列、执行和武器参数在底层快照存在，却在 `Contracts/Projection.cs` 被压成聚合数字；这属于信息接口缺失。`docs/53` 指出 owner 完备投影与保密投影混在一个类型、`Operated` 归属、隐式身份约束以及 `CommitFaulted` 吸收态的语义空白。用户 m15043 已逐项裁决；本文记录边界，防止实现把“方向选择”误写成逻辑推导结果。

## 2. 决策

### 2.1 C1/D2：拥有者完备投影与保密投影分开

- 公共战场和 Spectator 保持保守聚合快照。只有 `ViewerScope.Player0`/`Player1` 的 `PlayerView.OwnUnits[i].Domain.World` 与 `OwnerUnitProjection.CurrentWeapon/ReserveWeapon` 可携带完整拥有者信息；对手的域、模块、读数、资源账本、武器参数不得进入该席任何投影或回放。
- 拥有者私有域投影新增（均为只读 DTO）：`ProjectedWeapon`（id/category/伤害/多段/速度修正/射程/目标模式/目标数；不虚构名称）；生产器参数（周期/产量/缓冲/累计/产物形状/液性）；工作台参数（槽位/容量/形状集/液性集/储液/句柄）；订单参数（类型/难度/技能绑定/需求）；`ProjectedResourceWorldDetails`（Zones 的 Jar 形状/液性/身份/锁定、液量与散装液存量/预留/可用、液体预留明细、Workbench 队列/罐数/待取结果、Executions 的阶段/步数/事件数/交付/实际成本）。
- 区分 `π_owner_full` 与 `π_public = hide(π_owner_full)`：不再是底层算完却把玩家自己的信息丢弃；公开面仍只暴露聚合数，保密边界不变。`Operated` 等求解层派生标志不伪装成世界持久字段。
- 运行时的 V3 execution handle 是进程内随机 GUID，不是跨分支稳定身份。Owner DTO 不泄漏随机句柄：`ResourceExecutionView.Handle` 映射为快照内稳定序 `exec-N`，`ProjectedJar.LockedBy` 用同一稳定别名；真正持久身份仍是数值 `ExecutionId`。该规范化只用于可重放投影，不回写 V3。
- UI 采用紧凑主栏 + `details` 大块明细展开：首屏保留既有卡组；每单位新增可折叠的「完整资源世界明细（仅自己可见）」、模块参数行与武器参数行。未做完整布局重构，未更改公开/保密可见性规则。

### 2.2 G7：手动时间控制，不引入自动时钟

- 不新增“自动推进 / 倍速 / 定时器”机制。时间仍由 `AdvanceTick` 普通意图显式、单步推进；暂停/恢复只复接既有 Authority `Pause()/Resume()` 生命周期，不成为新时钟或草稿规则。
- Host 增 `POST /api/control`，请求仅 `Pause|Resume`；拒绝任何其他操作（400）；无效状态返回 `accepted=false` 且不改状态。`AuthoritySessionStatus.Paused` 下所有普通意图继续被拒为 `SessionPaused`，暂停期间读条/生产/订单均不自行推进；恢复回到 Active，不补跑、不赠送 tick。
- UI 在行动区始终显示「手动时间控制」说明与暂停按钮；暂停态保留状态条显示并显示「继续时间（Resume）」，隐藏/不提供任何推进或提交入口；非己方行动时只提供显式「单步：推进时间（AdvanceTick）」与 Pause。无玩家草稿在暂停态可被确认。

### 2.3 G9：只读展示与导出，不含导入/回放控制

- `AuthoritySession.ExportProjectedReplay(viewer)` 既有投影能力继续作为单一来源，返回 `ProjectedReplay { ApiVersion, Viewer, InitialView, Events(complete visible), FinalView }`。
- Host 新增 `GET /api/replay`，返回只读信封 `HostReplayExportDto { Format="atb-duel.readonly-replay.v1", ReadOnly=true, ApiVersion, ContentVersion, Replay }`。不提供 `/api/replay/import` 或任何写入/恢复/重放执行端点。
- UI 增「只读回放」对话框：静态展示初始配置（开战前包含己方私有世界）、当前终局投影与完整可见事件；可下载 JSON；没有导入、上传、继续行动、时间轴跳转或改写控件。回放是导出瞬间的静态快照，打开/导出不改变权威 revision/tick/事件。终局/暂停/故障隔离状态仍可导出查看。
- G9 范围到此为止：本轮不做导入恢复、重演执行、逐步回放 UI、二进制格式、长期持久化，也不宣称 51 的 G9 全部外延完成。

### 2.4 D3：`CommitFaulted` 是终局隔离态，不自动恢复

- 用户裁决：故障后世界不能继续；一旦会话域进入 `CommitFaulted`，Authority 状态进入新的 `AuthoritySessionStatus.Faulted`，优先于 Active/Completed；行动草稿失效，普通意图以 `AuthorityRejectCode.SessionFaulted` 拒绝，`Pause/Resume` 抛无效状态，Host 不提供继续/恢复入口。
- `ResourceView.Faulted` / `CharacterDomain.IsWorldFaulted` 是故障观察面；后端在执行结果 `OrderMacroOutcome.Faulted` 或 `IsWorldFaulted` 时保持已冻结状态。Authority 仅在公开命令已接受并完成提交边界的记账后检查所有域的故障观察；不会把被回滚的 staged 故障当已提交状态，也不会在故障后回退已接受的提交。不尝试 unfault、撤销已确认事件或回滚故障世界。
- 唯一出路是结束/关闭当前会话并开始新对局（新 `AuthoritySession`）；不持久化旧故障世界，不提供“修复后继续”。回放导出仍只读可用，显示 Faulted。未定义自动恢复不是遗漏，而是本次明确方向。

### 2.5 A1/D4/C2及事实纠错

- 上一轮 `docs/54` 已实现并把判据修为“方向 → 对齐 → 一致”；本轮仅沿用，不改价值裁决。武器数量 18（Single12/Group3/Random3）已在 `docs/51` 勘误，本轮依据它验收 G1 非单体分支。

## 3. 替代方案与否决理由

- G7 自动时钟/倍速：拒绝。会改变 tick 与生产共享时钟的外延，用户只批准手动 Pause/Resume + 单步，不以 UI 掩盖规则变更。
- G9 导入/重演：拒绝。只读数据可展示/导出即可；导入会碰恢复/状态等同与信任边界，范围更大。
- D3 自动修复或继续：拒绝。`CommitFaulted` 已有不完整提交记录，继续会混淆已发生事实；用户明确隔离终局。
- C1 直接把 V3 类型或原始随机句柄透传：拒绝。DTO 仅中立只读类型并规范化随机执行句柄，避免跨分支重放出现非确定差异或破坏层次。

## 4. 契约/版本与验证

- API `0.1.0-preview.8`；内容版本保持 2.5.0。公共面快照随新增 DTO/enums 更新；Kernel 无规则改动，武器/技能数值、订单 Delivered 语义未改。
- 测试：Authority 增 3 Facts（手动暂停/恢复、故障隔离终局、拥有者完备投影与回放快照私有/不可变），Host 增 1 HTTP Fact（暂停→意图拒绝→恢复→只读回放与导出信封）。测试总数以 `docs/55` 与 `verify` 日志为准。
- 真实 headless Edge：核对 details 明细（区/Jar/模块/武器）、暂停 UI 与冻结 tick、只读回放对话框、真实下载 JSON 信封及恢复不补时；仅验证，无新框架。
- 证据路径：`docs/55-拥有者完备投影与手动时间只读回放落地记录.md`、`tests/AtbDuel.Authority.Tests/AlignmentProjectionTests.cs`、`tests/AtbDuel.Host.Tests/HostHttpTests.cs`。

## 5. 未覆盖边界

- 不实现 G3–G6、战中整备、性能/持久化/联机/完整⑤⑥；不提供回放导入执行/时间轴回放；不做自动时钟/速度；不做状态栏整体重构。
- 故障隔离只在 Authority 与真实 V3 域观察面间验证；不定义外部存储/崩溃恢复；不把 `Faulted` 当作可重试或可切换回 Active 的状态。

## 6. 影响、教训与后续

- 影响面：只扩展玩家/Machine 之外的只读呈现面（Contracts 投影）、角色域观察接口、Authority 生命周期与 Host/UI；不修改内容 2.5.0、Kernel 规则、技能/武器数值及“订单仅 Delivered 生效”。旧公共契约版本 pin 与 PublicSurfaceTests 随之升为 preview.8。
- 教训：把 V3 内部 `ExecutionHandle`（随机 Guid）直接放进展示面，会让“草稿分支重放”和“直接执行重放”的只读文本不同，违背投影确定性与回放等价；应在 V3 域适配层按快照中出现顺序映射稳定别名，内部身份/行为仍用原句柄。展示容量哨兵 `Int32.MaxValue` 时 UI 必须显式显示“无上限/∞”，不能当真实容量泄露给玩家。
- 后续：G7 自动时钟/倍速、G9 导入与可执行回放、D3 故障修复/恢复仍是未授权方向，需另开 ADR 与用户裁决；本轮不宣称完成整体信息架构重构或玩法全面对齐，也不以 formal/内部自洽替代方向层价值判断。
