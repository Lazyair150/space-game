# ADR-0026：拥有者完备投影、表现层手动单步、只读回放与故障隔离

- 编号：ADR-0026
- 状态：已接受并落地（方向由用户 m15043 最终裁决；本文为实施后补记，不伪称事前评审；2026-12-20 按用户重申修订 G7 越权部分）
- 日期：2026-12-20
- 决策项：G7 时间体验、G9 回放范围、C1/D2 玩家私有信息层、D3 `CommitFaulted` 故障后语义；C2 紧凑主栏 + 详情展开方向
- 上游/依据：用户 m13927、m14130、m15043（以及用户随后对 G7 越权的纠正）；`docs/51`、`docs/52`、`docs/53`、`docs/54`；已接受 ADR-0002/0008/0011/0014/0022/0024/0025
- 不变量：不改 `v3/` 或旧原型；不改内容 2.5.0；不改既有技能/武器/订单/资源规则；不改变草稿私有/可逆/expectedRevision 事务与“订单仅 Delivered 生效”；不新增自动时钟、暂停/调速/规则状态、回放导入、战中整备或故障恢复
- 影响面（修订后）：Contracts `AtbDuelApi.Version` `0.1.0-preview.7` → `0.1.0-preview.8`；新增只读拥有者明细类型、`AuthoritySessionStatus.Faulted`、`AuthorityRejectCode.SessionFaulted`；Characters/V3Integration 只扩展中立读模型与故障观察；Authority 做 owner 投影与故障隔离；Host 只新增 `GET /api/replay`，前端只呈现详情、手动单步说明与只读回放。

## 0. 修订说明（2026-12-20）

首版把 G7 扩成 Host `POST /api/control` 的 Pause/Resume 控制面及 UI 暂停/恢复按钮，并新增一个 Authority 暂停/恢复 Fact。这**超出用户 m15043 的授权**：用户要求“G7 保守做表现层强化；不添加自动时钟，不新增暂停/调速或规则状态，只把已有手动单步做得更清楚可用”，且明确方向层“收到答复前不要动”的范围。该越权部分已在后续修订中删除：Host 无 `/api/control`、UI 无暂停/恢复按钮、删新增暂停/恢复 Fact；早于本轮存在于 Authority 的 `Pause()/Resume()` 历史 API 与既有测试保留，但**不是本轮交付面**，Host 正常流程不暴露它。以下正文为修订后真实边界。

## 1. 背景

`docs/52` 指出玩家自己的 Jar 形状/液性/身份、散装液分账、预留、队列、执行和武器参数在底层快照存在，却在 `Contracts/Projection.cs` 被压成聚合数字；这是信息接口缺失。`docs/53` 指出 owner 完备投影与保密投影混在一个类型、`Operated` 归属、隐式身份约束以及 `CommitFaulted` 吸收态的语义空白。用户 m15043 已逐项裁决；本文记录边界，防止实现把方向选择误写成逻辑推导结果。

## 2. 决策

### 2.1 C1/D2：拥有者完备投影与保密投影分开

- 公共战场和 Spectator 保持保守聚合快照。只有 `ViewerScope.Player0`/`Player1` 的 `PlayerView.OwnUnits[i].Domain.World` 与 `OwnerUnitProjection.CurrentWeapon/ReserveWeapon` 可携带完整拥有者信息；对手的域、模块、读数、资源账本、武器参数不得进入该席任何投影或回放。
- 拥有者私有域投影新增（均为只读 DTO）：`ProjectedWeapon`（id/category/伤害/多段/速度修正/射程/目标模式/目标数；不虚构名称）；生产器参数（周期/产量/缓冲/累计/产物形状/液性）；工作台参数（槽位/容量/形状集/液性集/储液/句柄）；订单参数（类型/难度/技能绑定/需求）；`ProjectedResourceWorldDetails`（Zones 的 Jar 形状/液性/身份/锁定、液量与散装液存量/预留/可用、液体预留明细、Workbench 队列/罐数/待取结果、Executions 的阶段/步数/事件数/交付/实际成本）。
- 区分 `π_owner_full` 与 `π_public = hide(π_owner_full)`：不再是底层算完却把玩家自己的信息丢弃；公开面仍只暴露聚合数，保密边界不变。`Operated` 等求解层派生标志不伪装成世界持久字段。
- 运行时的 V3 execution handle 是进程内随机 GUID，不是跨分支稳定身份。Owner DTO 不泄漏随机句柄：`ResourceExecutionView.Handle` 映射为快照内稳定序 `exec-N`，`ProjectedJar.LockedBy` 用同一稳定别名；真正持久身份仍是数值 `ExecutionId`。该规范化只用于可重放投影，不回写 V3。此测试发现并修复了 Authority `ReversibilityProbeTests` 两项回归。
- UI 采用紧凑主栏 + `details` 大块明细展开：首屏保留既有卡组；每单位新增可折叠的「完整资源世界明细（仅自己可见）」、模块参数行与武器参数行。未做完整布局重构，未更改公开/保密可见性规则。

### 2.2 G7：只强化表现层手动单步，不新增暂停/恢复/自动时钟

- 不新增自动推进、倍速、调速、定时器、Pause/Resume 或规则状态。时间仍只由既有普通意图 `AdvanceTick` 显式单步推进；ATB 读条/生产共享时钟未改。
- **Host 不提供暂停/恢复控制面**：无 `/api/control`，无 `HostControlOperation/Response/ApplyControl`。历史 Authority `Pause()/Resume()` 早于本轮存在，保持其 API/语义/测试不动，但不经本轮 Host/UI 暴露，本轮不以其作为 G7 交付。
- UI 仅做清晰的手动单步呈现：
  - `awaitingHuman=true`：显示“手动时间：现在轮到你行动。请从下方选择行动；生产与读条只随显式单步前进，不会自动跑时。”保留原有行动按钮，没有推进/暂停/恢复控件。
  - `!awaitingHuman` 且 Active：显示同样手动提示，并提供显式按钮「继续：单步推进 1 tick（AdvanceTick）」；不自动定时，不补跑。
  - 历史 `Paused` 只做只读提示，不提供恢复按钮。Faulted 状态只给手动提示/回放/新局，无继续入口。
- 验收边界：真实 Edge 的 Active 状态本次处于 `awaitingHuman=true`，已核对静态手动提示与无 Pause/Resume 控件/接口 404；`!awaitingHuman` 的显式按钮代码存在但该分支未在真实浏览器状态强测，不虚构已实测该分支。

### 2.3 G9：只读展示与导出，不含导入/回放控制

- `AuthoritySession.ExportProjectedReplay(viewer)` 既有投影能力继续作为单一来源，返回 `ProjectedReplay { ApiVersion, Viewer, InitialView, Events(complete visible), FinalView }`。
- Host 新增 `GET /api/replay`，返回只读信封 `HostReplayExportDto { Format="atb-duel.readonly-replay.v1", ReadOnly=true, ApiVersion, ContentVersion, Replay }`。不提供 `/api/replay/import` 或任何写入/恢复/重放执行端点。
- UI 增「只读回放」对话框：静态展示初始配置（开战前包含己方私有世界）、当前终局投影与完整可见事件；可下载 JSON；没有导入、上传、继续行动、时间轴跳转或改写控件。回放是导出瞬间的静态快照，打开/导出不改变权威 revision/tick/事件。终局/暂停/故障隔离状态仍可导出查看。
- 范围为只读展示/导出；不做导入恢复、重演执行、逐步回放 UI、二进制格式、长期持久化，也不宣称 `docs/51` 的 G9 全部外延完成。

### 2.4 D3：`CommitFaulted` 是终局隔离态，不自动恢复

- 用户裁决：故障后世界不能继续；一旦会话域进入 `CommitFaulted`，Authority 状态进入新的 `AuthoritySessionStatus.Faulted`，优先于 Active/Completed；行动草稿失效，普通意图以 `AuthorityRejectCode.SessionFaulted` 拒绝，既有 Pause/Resume 对之不适用，Host 不提供继续/恢复入口。
- `ResourceView.Faulted` / `CharacterDomain.IsWorldFaulted` 是故障观察面；后端在执行结果 `OrderMacroOutcome.Faulted` 或 `IsWorldFaulted` 时保持已冻结状态。Authority 仅在公开命令已接受并完成提交边界的记账后检查所有域的故障观察；不会把被回滚的 staged 故障当已提交状态，也不会在故障后回退已接受的提交。不尝试 unfault、撤销已确认事件或回滚故障世界。
- 唯一出路是结束/关闭当前会话并开始新对局（新 `AuthoritySession`）；不持久化旧故障世界，不提供“修复后继续”。回放导出仍只读可用，显示 Faulted。未定义自动恢复不是遗漏，而是本次明确方向。

### 2.5 A1/D4/C2及事实纠错

- 上一轮 `docs/54` 已把判据修为“方向 → 对齐 → 一致”，本轮沿用；武器数量 18（Single12/Group3/Random3）已在 `docs/51` 勘误，本轮依据它验收 G1 非单体分支。

## 3. 替代方案与否决理由

- G7 自动时钟/倍速/暂停或恢复控制面：拒绝。会改变或伪装 tick 与生产共享时钟的外延，用户只批准保守的表现层手动单步强化；首版擅自扩成 Pause/Resume 已撤回。
- G9 导入/重演：拒绝。只读数据可展示/导出即可；导入会碰恢复/状态等同与信任边界，范围更大。
- D3 自动修复或继续：拒绝。`CommitFaulted` 已有不完整提交记录，继续会混淆已发生事实；用户明确隔离终局。
- C1 直接把 V3 类型或原始随机句柄透传：拒绝。DTO 仅中立只读类型并规范化随机执行句柄，避免跨分支重放出现非确定差异或破坏层次。

## 4. 契约/版本与验证

- API `0.1.0-preview.8`；内容版本保持 2.5.0。公共面快照随新增 DTO/enums 更新；Kernel 无规则改动，武器/技能数值、订单 Delivered 语义未改。
- 修订后 Authority 新增 **2 Facts**（故障终局隔离、拥有者完备投影与回放不可变；不新增暂停/恢复 Fact）；Host 新/改 **1 HTTP Fact**（`GET /api/replay` 信封/拥有者数据/重复读不改状态 + `POST /api/control` 返回 404）。Authority 总计 **69**、Host **12**、next **864**。
- 最终验证记录见 `docs/55` §4 和 `%TEMP%\atb-s7-verify-corrected.log`；Debug/Release 各 864，旧原型各79，治理门OK。
- 真实 headless Edge：核对详情明细；实际 Active awaitingHuman 状态的手动提示、无暂停/恢复 UI，HTTP `/api/control` 404；只读回放对话框真实下载 JSON `readOnly=true/viewer=Player0/Active/16 events/initial+final owner world`；操作未改 revision/tick/status。

## 5. 未覆盖边界

- 不实现 G3–G6、战中整备、性能/持久化/联机/完整⑤⑥；不提供回放导入执行/时间轴回放；不做自动时钟/速度/新增暂停恢复控制；不做状态栏整体重构。
- 故障隔离只在 Authority 与真实 V3 域观察面间验证；不定义外部存储/崩溃恢复；不把 `Faulted` 当作可重试或可切换回 Active 的状态。

## 6. 影响、教训与后续

- 影响面：只扩展只读呈现面（Contracts 投影）、角色域观察接口、Authority 故障隔离与 Host `/api/replay`/前端；不修改内容 2.5.0、Kernel 规则、技能/武器数值及“订单仅 Delivered 生效”。公共契约版本 pin 与 PublicSurfaceTests 随之升为 preview.8。
- 教训一：把 V3 内部 `ExecutionHandle`（随机 Guid）直接放进展示面，会让草稿分支重放和直接执行重放的只读文本不同；应在适配层按快照出现顺序映射稳定别名，内部身份/行为仍用原句柄。展示容量哨兵 `Int32.MaxValue` 时 UI 必须显式显示∞。
- 教训二：用户说“方向层问题收到答复前不要动”，即使自认为已裁决，也不能把保守的表现层授权扩成 Host/UI 控制面/新 Fact/新端点。越权改动必须撤回、文档纠正并重新验证，不能靠事后写 ADR 把未经批准的功能合法化。
- 后续：G7 自动时钟/倍速、G9 导入与可执行回放、D3 故障修复/恢复仍是未授权方向，需另开 ADR 与用户裁决；本轮不宣称完成整体信息架构重构或玩法全面对齐，也不以形式化/内部自洽替代方向层价值判断。
