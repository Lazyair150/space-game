# ADR-0011：行动内可回退草稿的权威私有边界（F1 首片）

- 编号：ADR-0011
- 状态：已接受（2026-12-18 用户确认；F1 首片验收通过，作为 F2/F3 的已接受起点）
- 日期：2026-12-18
- 相关决策项：`29` §5 F1/F3、Q13/Q16/Q17/Q21；用户 2026-12-18 “按照这个方向去做”“开启此次任务”
- 上游/依据：`29`《ATB 承载 V3 运行逻辑与行动内可回退意图任务档案》；ADR-0009 交互推演内核底座；`23` 权威/投影边界
- 影响面：文档（`30`、`09`、`README`）；契约（`AtbDuel.Contracts` 不变，`AtbDuelApi.Version` 不变）；工程（`AtbDuel.Authority` 新增草稿公开方法）；测试（Authority 新增 5 项）；回放/内容（不变）
- 替代/被替代：无（新增；不替代 `29` 的 Q13–Q21，也不替代 ADR-0009）

## 1. 背景与问题

`29` 指出的目标不是“给 ATB 接一个 v3 服务”，而是把 v3+Web 已验证的运转方式（角色域内部真实的状态转化、供给/订单/工作台等）作为 ATB 角色域的内嵌规则机器，并让 ATB 的一回合行动成为**先真实执行一步、看见中间结果、可退回准备点重选、确认后才公开**的权威事务。

现状（实现前）：

- `KernelMatch.PreviewPlan`/`ActionPipeline` 的预览只读、不产生真实外部状态；`SimulationSession`（G3）只覆盖 `MatchState`，不包含 `CharacterDomain` 的 v3 状态；`V3DomainBackend` 的嵌入 v3 世界没有公开的克隆/回滚能力；
- `AuthoritySession` 是唯一的意图/投影/回放权威，`_match` 与各 `CharacterDomain` 都只随已接受意图推进；公开投影与修订单调；
- `docs/29` 的 F1 要求用最小垂直场景验证“真实 ATB 行动触发 v3 变化且影响下一步、第一步真实执行、可退回起点重选、未确认不可见、确认后与直接路径一致、同进程无 HTTP”。

因此必须先回答一个问题：**草稿存在于哪里，才能既真的改动内嵌 v3 状态，又不污染 ATB 的公开权威与信息边界？** 本 ADR 只固定 F1 首片的边界与做法，不回答全部可逆机制/性能/并发问题。

## 2. 决策

下列条款为 F1 首片的实现约束：

1. **草稿由 `AuthoritySession` 私有持有，公共视图不可见。** 同一时刻最多一个草稿；只有当前 `PendingUnitId` 对应的已绑定座位能打开或拥有它；只有所有者显式查询才能得到 `ActionDraftProjection`。草稿中的分支世界、动作、事件、RNG 进展不得出现在 `GetView`、`GetEventsAfter`、`GetReplayDigest` 等公开结果中。
2. **F1 的可逆机制采用候选 C 的受限形式：从已确认根重建前缀。** 每个草稿分支由当前已确认状态重新构造：从 `_setup` 新建同配置 `AuthoritySession`，重新绑定非游戏状态的座位控制器，重放权威接受过的 `_history`，再用正常 `SubmitIntent`/`SubmitPlan` 执行草稿步骤。追加步骤=在重建的已确认根上执行“旧步骤+新步骤”的整个计划；回滚到深度 d=重建并执行前 d 步；被弃步骤不做原地撤销，直接释放淘汰分支。确认前不得把任何草稿意图记入权威的已接受历史/公开修订。
3. **草稿步骤是真实执行，不是只读预览。** 每个新步骤先在前缀重建的候选会话上经正常动作管线、订单端口、嵌入 v3 后端实际执行；v3 的资源变化/BackendVersion 等真实结果可被下一步读取；F1 不修改 `v3/` 任何源码、不改变 v3 pin。
4. **确认是唯一的公开提交。** `ConfirmActionDraft` 用草稿步骤构造普通 `IntentEnvelope(SubmitPlan)` 经 `SubmitIntent` 公共路径提交；接受时公开修订只加一、公开事件按现有投影产生、草稿清空。因过期修订等被权威拒绝时返回原 `IntentAck`，草稿保持可用且公开状态不变。已接受的其他公开命令、暂停、关闭使草稿失效（不重绑定）。
5. **失败不推进草稿帧。** 被动作规则拒绝的追加步骤返回既有 `ActionReject`（结构见下），保留追加前草稿帧；坏深度、坏 draftId、非所有者、未轮到等返回结构化 `ActionDraftRejectCode`。公开权威在确认前始终不变。
6. **不改的层。** F1 不改 `AtbDuel.Kernel` 的公开语义、不改 `AtbDuel.Contracts` 的公开类型/版本、不改 `AtbDuel.Host`/HTTP/传输实现。新增公开面仅限 `AtbDuel.Authority` 的草稿类型与方法（供同进程权威所有者使用），是 F1 探针 API，不是最终宿主契约。

### 2.1 F1 公开面（Authority 内新增）

- `AtbDuel.Authority.ActionDraftRejectCode`：`SessionNotActive/NoPendingActor/NotYourTurn/DraftNotOpen/DraftNotOwned/InvalidDepth/MalformedStep/SeatNotBound`。
- `ActionDraftProjection(DraftId, Owner, BaseRevision, Depth, Steps, View)`、`ActionDraftResult(Accepted, Reject, ActionReject, Draft)`。
- `AuthoritySession`：`OpenActionDraft`、`TryAppendActionDraftStep`、`RollbackActionDraft`、`GetActionDraftView`、`CancelActionDraft`、`ConfirmActionDraft`。
- 所有草稿方法仍只接受投影给所有者的 `PlayerView`；草稿不进入公开事件类型、不新增 Contracts DTO。

### 2.2 语义边界

- 草稿是**一个待行动单位的一次 `SubmitPlan` 内的步骤前缀**，可含多个步骤（如 `prep.switch` + `combat.attack`）；不是跨回合/跨行动的多意图事务。F1 未实现跨回合草稿、同时多草稿、存档或跨进程持久化。
- 重建时绑定的是惰性 `LocalHumanController` 占位，不用于决策；非状态控制器绑定不属于回放内容。草稿投影使用重建候选的所有者视图。
- `TryAppend` 每次都在全新候选上执行整个步骤列表，不沿用 `draft.Working` 做增量修改；该实现以“确定性基线动作 + 进程内嵌入式 v3”为前提，未验证外部副作用动作或随机动作（Q14）的草稿规则。
- 确认被接受后草稿即清空，不保留最后一次确认回执供二次调用；`SubmitIntent` 自身的同 `IntentId` 幂等契约不变，但草稿层不把重复确认当成功回放。
- 本 ADR 不决定：草稿随机性（Q14）、草稿容量/性能预算（Q15）、完整可逆性在 3v3 的覆盖（F2/F4）、草稿对所有者审计、外部触发/并发/断线语义（Q17）、两层时钟（Q18）、v3 Web 供给归属（Q19）、是否把草稿接到 Host 表现层（F3 以后）。这些仍以 `09`/`29` 的待定项为准。

## 3. 评审结果与边界

- **用户验收（2026-12-18）**：用户确认待审文件（“待审文件已确认确认。继续任务”），接受本 ADR 的 F1 首片约束与实现。
- **接受范围**：第二条决策及 §2.2 的 F1 语义——权威私有单草稿、仅当前待行动单位的已绑定所有者、候选 C 的受限根重建形式、步骤经正常 `SubmitIntent/SubmitPlan` 真实执行、外部可见性默认拒绝、确认只走普通 `SubmitIntent(SubmitPlan)`、公共变化使草稿失效而失败/过期保持帧不改。F2/F3 若要扩展（跨回合、多草稿、随机草稿、Host/Transport 公开面等），另立 ADR/修订，不从本条自动扩大。
- **台账口径**：Q13/Q16/Q17/Q21 在 F1 范围内已随本 ADR 接受；其 F2/F3 扩展范围仍按 `09` 待定处理。Q14/Q15/Q18/Q19/Q20 不在本 ADR 决定的范围内。

- **Q13/Q16/Q17/Q21**：F1 内给出并可运行的默认（权威私有、单草稿、公共变更失效、仅未确认行动内回退）已随 ADR 接受；F2/F3 扩展前仍须逐项确认或修订。
- **Q14（RNG）**：F1 只覆盖确定性基线动作；不建立随机草稿的 RNG 规则。
- **Q15（性能/完整可逆）**：未证明根重建在长历史、3v3、多域、大订单上的预算；未比较深克隆/undo 方案；F2 须实测。
- **确认路径的副作用**：`ConfirmActionDraft` 重新在公开权威上执行草稿步骤，而不是把候选对象直接换进权威。对当前纯内嵌、无外部副作用的动作与 v3 世界成立；将来接入不可重入/有外部副作用的动作前须重新评审。

## 4. 替代方案与取舍

| 候选 | 未采用为 F1 的原因 |
|---|---|
| 原地 undo/事务日志（B） | v3 世界含工作台、订单锁/预留、身份分配、调度/提交历史等隐藏可变状态；未证明完整逆操作前，容易在回退后留下残留。 |
| 深克隆/检查点（A） | 需要给 v3 核心增加克隆/恢复面并证明无遗漏，超出 F1 且触及冻结 v3；本切片不先改 v3。 |
| 继续只用只读 `PreviewPlan`/`SimulationSession` | 不能真实反映 v3 订单的资源/版本变化，无法支撑“第一步真实发生后第二步依赖它”的核心验收。 |
| 从已确认历史根重建前缀（C） | **F1 选用**：复用权威现有的唯一 `SubmitIntent`/`SubmitPlan` 路径与已接受历史，不改 v3 核心、不引入第二规则引擎；代价是每次追加/回滚 O(已确认历史+前缀) 重算，F1 不作长期性能承诺。 |

## 5. 影响与迁移

- 现状与目标差异：F1 之前“行动内真实执行后可回退”的实现为零；F1 之后 `AuthoritySession` 对单个待行动单位提供所有者私有草稿和确认路径；Host/HTTP 尚未暴露，不能从浏览器使用。
- 新增/改动文件：
  - `atb-demo/next/src/AtbDuel.Authority/ActionDrafts.cs`（草稿投影/结果/拒绝码）
  - `atb-demo/next/src/AtbDuel.Authority/AuthoritySession.ActionDrafts.cs`（草稿生命周期、根重建、步骤执行、回滚、确认）
  - `atb-demo/next/src/AtbDuel.Authority/AuthoritySession.cs`（接受意图的 `_history` 记录、映射到草稿失效的公共命令钩子、`IntentEnvelope` 克隆）
  - `atb-demo/next/tests/AtbDuel.Authority.Tests/ActionDraftTests.cs`（4 项）
  - `atb-demo/next/tests/AtbDuel.Authority.Tests/OrderActionDraftTests.cs`（1 项，真实 v3 订单草稿）
- 替代登记：不替代任何既有 ADR；`29` 中 F1 具体实现已随 ADR-0011 接受，Q13–Q21 中仅 F1 范围内的认可随本 ADR 生效，其余扩展仍待评审。
- 迁移/兼容：旧 API `SubmitIntent`、公开快照、回放摘要、v3 pin、冻结原型均不改；新增方法不改变现有调用方行为。

## 6. 验证与验收

- 构建：`dotnet build atb-demo/next/AtbDuel.Next.slnx -m:1 --no-restore`，Debug 0 警告 0 错误。
- 测试：`atb-demo/next` 九个测试程序集全绿，**172/172**（原 167 + 5）：
  - Authority 25：原 20 + `ActionDraftTests` 4（攻击计划私有/确认等价、真实内核步骤与回滚重选、规则拒绝/坏深度保持帧、所有者/失效/过期确认保持） + `OrderActionDraftTests` 1（v3 订单真实执行与确认）；
  - 其余 Architecture 4 / Characters 29 / Contracts 2 / Host 2 / Integration 5 / Kernel 85 / Scale 4 / V3Compatibility 16 不倒退。
- 关键不变量证据（测试）：
  - 草稿追加后公开快照、三视角视图、事件、回放摘要逐字不变；仅所有者草稿投影出现分支世界。
  - 真实 v3 订单在分支上 `JarCount-1`、`BackendVersion` 增长；回滚到 0 后分支恢复根视图；重选同订单仍成功；确认后最终拥有者域值与分支一致、`TelemetryCollector.OrderActions==1`、观战可见 `OrderActionResolved`。
  - 两步骤 `prep.switch`→`combat.attack` 的最终公开快照与同一直接 `SubmitPlan` 参考会话逐字一致（`PublicSnapshot` + digest）。
- 治理：`python atb-demo/scripts/check-governance.py` 通过（文档同步后复跑）。
- 未通过项/未覆盖项：F2 的完整状态对比、随机性、异常/性能预算；F3 宿主接入；v3 pin/差分与旧原型本轮不改故未作为 F1 新证据。
