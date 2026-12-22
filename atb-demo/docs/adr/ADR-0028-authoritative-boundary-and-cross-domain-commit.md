# ADR-0028：权威边界收口与跨领域提交语义（G1）

- 状态：已接受（2026-12-20 用户批准 D1–D4，按提案进入 G1 实施；§2–§4 保留提案背景，实施结果以落地记录为准）
- 日期：2026-12-20
- 范围：架构治理 G1（当前状态所有权与运行链见 [engineering/02](../engineering/02-运行链与状态所有权.md)）；不包含 G2 语义收口、G3 V3 改造、G4 拆分或新玩法。
- 关联：`docs/57`、`docs/58`、ADR-0022、ADR-0026、ADR-0027；用户转来的《方向可保留，运行边界需要治理》与行动指南。
- 基线：`atb-demo/next` HEAD `f6a9c58b702e7af5e0aa63e5234d0ba03ab110e6`；已有 874 用例基线不改断言。

## 1. 要解决的已核实问题

1. **配置没被真正冻结**：`ProcessBeginBattle` 的成功路径只向 Kernel 登记订单来源并启动战斗；`CreateModule` 只拒 Closed/Paused 与 `domain.IsFrozen`，`ApplyAssemblyChange` 只拒 Closed/Paused。准备编译后的 Active 会话仍可创建模块或安装/卸载/启停模块。源码注释说配置在 BeginBattle 冻结，但无对应状态或拒绝路径。
2. **现有 `CharacterDomain.IsFrozen` 不能拿来做开战配置锁**：它是单位死亡/CommitFaulted 的生命周期冻结，`OnWorldTickEnd`、订单宏、候选预览都把它当作不可继续操作。把它们设 true 会停生产/订单。配置锁必须是独立概念。
3. **Kernel 与域不是同一提交点**：`KernelMatch.Run` 在 working clone 上执行成功后立即替换 `_state/_rng` 并追加事件；Authority 之后才 `CommitDomainTransaction` 逐个 `AdoptFork`。中途抛异常时 catch 仅丢弃未 adopt 的 staged 分支并重抛，Kernel 与部分域已变，Authority 仍可能 Active。
4. **装配变更绕过事务/阶段边界**：`ApplyAssemblyChange` 先改域、再单独提交 Kernel 的 `AssemblyVersion`、再 `_history.Add`；`Create*` 也只修改域。成功时 `_history` 用于草稿重建，失败时没有整体回退。
5. **故障隔离覆盖有限**：正常返回后 `OnPublicCommandAccepted` 看 `IsWorldFaulted` 置 `Faulted`，但 adopt 异常不会走那里；V3 订单内 `CommitFaulted` 的“不恢复”边界也不能被误说成任意异常可回滚。

## 2. 决策提案（逐项待批）

### D1 — 配置锁与生命周期冻结分离

- 在角色域引入独立的**配置锁**（名称由实现定，如 `ConfigurationLocked`），只约束「新增模块实例、安装/卸载、启停、更换定义/参数」；不改变 `OnWorldTickEnd` 生产、读数刷新、订单执行、ATB 进度或 `IsFrozen` 的生命周期含义。
- `AuthoritySession` 在每个 Setup 入口有明确阶段闸：只有未开战的 Setup 可走 Prepare/管理路径；`BeginBattle` 一旦接受，配置锁随已接受命令一起生效。建议在成功执行前对全部真实域上锁（上锁无失败分支），并在 BeginBattle 失败/被拒时恢复锁状态；锁随 `CreateFork/AdoptFork` 复制。具体置锁时点与失败恢复由红灯测试钉死。
- Active/Paused/Faulted/Closed 一律拒绝创建/装配变更；其中 Closed 保持现有返回，其余在会话级返回/抛出稳定、不可误解的拒绝，不修改任何域、Kernel AssemblyVersion、历史、草稿或公共修订。准备会话（编译前）可配置的现有体验不变。
- `IsFrozen=true` 的域仍按现有规则拒绝，不会因配置锁而停止生产。开战后正常单位必须能继续生产、订单 Deliver、草稿/回退。
- 没有战中动态注册；`BeginBattle` 继续只登记当时 installed+enabled 的订单来源。

### D2 — 提交异常语义：业务拒绝回滚；已进入提交后的非预期异常终态隔离

`AdvanceTick` / `SubmitPlan` 维持现有正常路径：先 staged 域与 Kernel working 试算；明确业务拒绝不改变 Kernel、域、global tick、公开视图与草稿。提案接受以下**失败原子性边界**（推荐 Option B）：

- **Kernel 尚未接受**时任何异常：丢弃 staged 域并让 Kernel working 不提交（现状保持），不把会话误置 Faulted。
- **Kernel 已提交后**（`_match.AdvanceTick/SubmitPlan` 返回成功）在域采纳、global tick 提升、后续事务收尾中出现任何异常：不再伪称可回滚、也不允许像普通命令失败一样重试。Authority 必须进入既有不可恢复的 `AuthoritySessionStatus.Faulted` 终局，清草稿；不提升公开 revision、不投影半成功事件、不接受后续意图（只读视图可保留最后已公布快照/只读回放上限）。
- 为让边界可判定，Authority 层应显式区分事务阶段（尚未 Kernel 接受 / Kernel 已接受待收口），测试以故障注入覆盖“第一个域 adopt 成功、第二个抛异常”，确认会话终态、草稿失效、后续意图拒绝且不再发布状态。
- **不承诺**跨任意 `ICharacterDomainBackend` 的自定义异常全回滚，也不新增恢复/回滚 API。若未来要真正全原子，须另案收紧后端提交协议（例如可预检的无异常 commit）；本 ADR 不拿来偷渡该大改。

> 未选择的严格替代：Option A「跨 Kernel+所有域真正 all-or-nothing」需要后端参与两阶段可逆提交，改变端口合同并显著扩大范围；G1 不采用，除非用户明确改判。

### D3 — Assembly/管理命令的归类与重放边界

- **推荐 B：准备期事务外管理原语**。`Create* / Install / Uninstall / Enable / Disable` 仅允许在 Setup、配置锁生效前使用；成功后 `_history` 继续用于候选会话的**内部确认态重建**（这是实现机制，不是公开回放入口）。玩家可见回放继续来自已投影事件/只读回放信封，不把管理命令宣称为玩家行动。
- 开战后任何此类管理入口被 D1 拒绝；`AdminKill` 保持现有测试/管理定位，明确不是玩家入口，不纳入本轮公共重放/玩法对齐。
- 不把装配命令并入 `AdvanceTick/SubmitPlan` 的玩家行动事务（它们不是消耗行动/锁的规则动作，且 UI 在 Preparing 后不再暴露）。文档与测试必须准确说「Setup 管理原语，事务外」。
- 若用户希望 AssemblyChange 也严格进入可回放事务，则另立后续 ADR，不在 G1 内顺带改造。

### D4 — 故障优先级与会话终态

- 任何已进入 Kernel 提交后的非预期异常 → Authority `Faulted`；已观察到的角色域 `IsWorldFaulted` → 现有 `OnPublicCommandAccepted` 同样置 `Faulted`。两者都不可由 Pause/Resume/Continue/Advance/Assembly 恢复。`Faulted` 优先于 Completed/Active，草稿失效；既有 D3 边界不改。
- 不将业务层的可预期拒绝（过期修订、非法目标、预算不足、阶段错误、Kernel 正常返回 rejected）归为故障；业务拒绝不产生 Faulted。
- 现有 `Pause/Resume` Authority API 是历史能力，保持；不在 Host/UI 新增加自动时钟/暂停/调速/控制端点。G1 不为它们扩展语义。

## 3. 未决与边界

- D1–D4 均为〔建议〕，用户明确批准前不生效；D2 的 Option A 是未选择的严格替代，不是默认承诺。
- 不决定 G2 语义、G3 v3 核心/故障恢复、G4 拆分；不新增自动时钟、暂停/调速、控制端点、战中管理、联机、数值配平。
- 故障态只能关闭开新局或只读查看；不提供恢复手段。

## 4. 备选方案与不选理由

- **只用 Authority `_status` 守 `Create*`/`ApplyAssemblyChange`，域不加配置锁**：小，但直接使用 `CharacterDomain` 的调用方仍能在开战后装配；「配置是冻结事实」只能停在会话壳。建议 D1 两层都守。
- **复用 `IsFrozen`**：会把正常生产/订单停掉，明确不选。
- **改 Kernel 为所有域接管后统一 swap，但 adopt 仍可抛**：会留下部分根被改写而 Kernel 未切换；需要可逆回滚合同。G1 不做。若测试证明 AdoptFork 在有效原/分支间不会抛，可把它降为内部不变量；但公开失败语义仍需上面的终态隔离。
- **把 Admin/AssemblyChange 全部纳入公共事务历史**：跨范围且破坏「准备期选择冻结」的清晰边界；G1 不采用，先锁边界。

## 5. 影响与迁移

1. `AtbDuel.Characters`：独立配置锁字段、复制/采纳、Create/Install/Uninstall/Enable/Disable 的统一 precheck；不改变运行/冻结行为。
2. `AtbDuel.Authority.AuthoritySession`：Setup 阶段闸、BeginBattle 置锁及失败恢复、事务阶段标志与已提交异常→Faulted 收口；不改变正常命令结果或现有业务拒绝码。
3. 测试（先红灯）：新增配置冻结/生命周期独立性、BeginBattle 失败不锁、第二域 adopt 故障注入、Assembly 被拒与状态不变、正常生产/订单回归、既有 874 全回归；不删/弱任何既有断言。
4. 文档：G1 实施记录、台账、根说明、ADR 状态。无 `v3/`、旧 `atb-demo/src`、内容、版本或 Contracts 公共面变化（除非红灯证明需要且另获批准）。

## 6. 验证与验收（G1）

- 八轴中本轮重点：**状态**（配置锁与生命周期冻结分离）、**归属**（谁有权在何时改配置）、**缺失**（配置不可用表现为阶段拒绝，不泄漏/不半提交）、**回放**（正常成功/业务拒绝/故障分别有何可见后果）、**治理**（前置批准、ADR、红灯→绿灯、全量报告）。涌现轴必须无回归：共享 Combat 锁、每步 re-fetch、候选前缀重放、换武器变招、死亡/耗源断行动、草稿回退。
- G1 绿灯仅表示边界按批准文本收口，不表示 G2 语义债或整体玩法对齐完成。
