# ADR-0022：订单执行与 tick 末事件的权威事务边界（接缝③）

- 编号：ADR-0022
- 状态：已接受（2026-12-19；用户明确授权“按你的方案实施到底”，由实施决策定稿）
- 日期：2026-12-19
- 相关决策项：Q21 后续的工程实现边界；不改变 Q21 的“已确认公开行动不可撤”结论
- 上游/依据：`交接文档/21` §目标态与五条主权；`docs/47`；`docs/09` §5；`docs/43`
- 影响面：文档（`47`、`09`、`README`、根说明、交接 `22`）；契约（无公共线协议/版本变化）；工程（Authority、Characters、V3Integration、Kernel）；测试（Authority +3，并调整既有旧语义断言与夹具）；回放/内容（无内容版本变化）
- 替代/被替代：不替代 ADR-0003/0008/0011/0012；补充 ADR-0011 的根重建保证。未写入 `v3/` 核心或旧原型

## 1. 背景与问题

目标态的“角色是一座完整世界、时间是内生的”要求：一次行动中的订单效果最终应只结算一次；若执行异常，应像事务一样整步不生效，而不是留下半笔伤害、半罐资源或一个已经消费掉的订单。

2026-12-19 基线（`docs/21`）有三处断口：

1. `AuthoritySession.SubmitIntent(SubmitPlan)` 先在 Kernel 的候选状态里执行 `Resolve`，再让 `OrderActionResolved` / `Resolved` 动作通过订单端口调用角色域，最后才提交 Kernel。角色域（尤其内嵌 v3）的突变与 Kernel 的提交不是同一原子边界。
2. `KernelMatch.AdvanceTick` 先把候选状态提交为已确认状态，之后才在 `OnKernelTickEnded` 里驱动扩展、读条进度与周期生产。任一角色域末尾抛错都会留下“Kernel 已前进、部分域已产资源、部分域没有”的半状态。
3. 确认根重建依靠 `_history` 重放；如果某条接受过的公开状态变化漏记，重建会静默地少一笔，破坏可逆性而不报警。

另有一条语义不能混淆：`OrderActionResolved.Outcome = Failed/Aborted/Blocked/LimitReached/Cancelled` 是**成功提交的一步里的终局结果**，不是抛异常。它已经发生，有公开事件，必须提交；不得把它误当回滚条件。用户没有授权把“已确认公开行动”变成可撤销历史——本 ADR 只覆盖尚未提交/正在提交的技术事务。

## 2. 决策（已接受）

### 2.1 事务对象与边界

1. **必须**以 `CharacterDomain` 的分叉 `CreateFork()` 为暂存单位；提交只交换回同一批 live 域对象（或其稳定状态），不得重新 `new` 一个对调用方不可见的域来替代。
2. **必须**为 Authority 的公开动作提交（`SubmitPlan`，含结束行动、空计划）和公开 `AdvanceTick` 提供同一边界：先作用于暂存域；全部通过后一次提交；任何一步被拒或抛异常则撤销全部未提交变更。
3. **不得**把公开拒绝/终局结果本身当异常：计划被校验拒绝时不改任何状态；终局结果 `Failed/Aborted/Blocked/LimitReached/Cancelled` 在正常提交后仍如旧提交相应域变化、事件与 `Acted` 标记。
4. **异常策略**：动作或 tick 末观察者抛异常时，Authority 必须撤销候选域与候选时间，再把原异常向调用方传播；不吞异常、不改为成功/业务拒绝，也不留下“已确认但返回失败”的状态。
5. **不得**在失败分支推进 `_publicRevision`、写已接受事件或追加 `_history`；`_match` 的候选状态/随机数/日志也不得成为已确认。

### 2.2 内嵌 v3 域的分叉与提交

1. `ICharacterDomainBackend` **可以**实现新可选契约 `IForkableCharacterDomainBackend`：`ICharacterDomainBackend CreateFork()` 与默认 `bool RetainAfterFork(ICharacterDomainBackend adoptedFork) => false`。不实现者不能参与角色域事务（`CreateFork` fail closed）。
2. `V3DomainBackend` **必须**提供可提交的分叉：若已有上一次遗留的退役实例，可作为热备；否则在一个新的 `V3WorldSession` 上用同一确定性世界身份/id 种子和同一构造重放资源落账与工作台/订单构造/装配记录，直到当前状态。分叉不得触碰 live 根。
3. 在分叉上执行 `AddJar/AddLiquid/…/ExecuteOrder` 仍走既存 v3 核心；**不得**为回滚修改 `v3/` 或 `AtbDuel.ResourceWorld.*` 的冻结核心求新还原 API。
4. 提交时 live 根吸收分叉新增的增量，旧的 live 根被退役并可被下一事务复用（无增量时可直接复用）；退役/释放失败不得破坏已提交的可见状态。`Dispose` 必须释放所有双份与日志。
5. v3 的订单仍由既有 `IOrderMacro`/端口执行；本决策不把它改成 ATB 原生多步技能，也不把每次订单调用从 tick 中重新定义。订单的“一次行动结算”语义由入口/调用次数与现有宏路径保证。

### 2.3 角色域与依赖分叉

1. `CharacterDomain` **必须**复制角色核心、模块列表（模块实例独立克隆）、域内账本/序号/事件列表/只读缓存到分叉；只读/派生缓存不共享可变引用。
2. `AdoptFork(fork)` **必须**把分叉状态拷回原模块实例而非换壳丢失外部引用；交换后端、生命周期与集合并使分叉失效；原后端的退役/清理由 adopt 收尾，清理异常不得覆盖已经成功的 adopt。
3. 模块安装的订单生命周期策略若要用于事务，**必须**是可新建的无状态策略（`IForkableOrderLifecyclePolicy.CreateFork()`；内建 `StatelessOrderLifecyclePolicy` 已实现）。非可分叉的自定义策略在 `CharacterDomain.CreateFork` 上以 `InvalidOperationException` 明确拒绝；本 ADR 不假装它支持回滚。
4. 本决策不授权第四、五、六条接缝：技能/动作绑定、投影与 Host 展示仍另议。

### 2.4 Kernel 与 tick 末事件

1. `KernelMatch.AdvanceTick` / `Run` **必须**把 tick 末观察放进候选状态的提交流程：在所有 Kernel 自身变更与内部候选校验之后、把 `_working` 写成已确认 `_state` 之前，调用观察者/Authority 的暂存域推进。
2. 观察者抛异常时，整个 `Run` 不提交 Kernel 状态、随机数、命令日志或 tick；`AuthoritySession` 同时撤销所有候选域。无异常时才允许一次提交 Kernel，再一次性 adopt 角色域。
3. `SubmitPlan` 的订单/效果调用必须发生在候选域上，Kernel 候选接受后才 adopt 这些域；Kernel 拒绝（含计划校验/非法动作）则撤销域，不产生事件/修订。
4. 动作的语义终局结果仍正常接受；事务失败只指校验拒绝或运行时异常。

### 2.5 历史完整性与 fail-closed

1. `AuthoritySession.RebuildConfirmedState()` 在重放 `_history` 后，**必须**比对 live 与重建根的确定性已确认指纹（修订、状态、全局 tick、回放摘要、三视角公开回放/投影）。
2. 不等 **必须**抛 `InvalidOperationException`，不得继续拿分歧根给草稿使用；错误必须说清是已确认历史漏记导致的回放分歧。该守卫是 fail-closed，不是修复历史。
3. 控制器绑定、私有草稿不是已确认游戏状态，不进入指纹；草稿的工作分支仍从已确认根重放而来。

### 2.6 范围与边界

- 覆盖：公开 `SubmitPlan`（包括其域/订单效果）与公开 `AdvanceTick` 的域周期事件；为二者建立可提交的域分叉/退役复用；确认根重建守卫。
- **不覆盖**：撤销已确认公开历史；暂停/断点恢复持久化；跨线程并发；网络共识；装配配置变更与 `AdminKill` 等管理命令的统一事务保证（它们仍走原有单独路径，后续另议）；④订单=技能、⑤信息边界、⑥Host 页面。
- 不改变内容包、公共 API 版本（仍 `0.1.0-preview.4`）或任何规则数值；不改 `v3/` 源码、旧原型或 git 历史。

## 3. 未决与边界

- 本 ADR 是接缝③在“订单一次行动结算/统一 tick 末事件/异常原子回滚/历史守卫”的实现边界，不意味着完整玩法可通关。
- 事务保证是单 Authority 单线程内的内存回滚；进程崩毁恢复、跨进程重试与异常后的业务文案不在范围内。
- `AdminKill`、安装/卸载/启用/禁用模块等配置或管理命令仍为历史已接受的直接路径；若未来要求它们也全事务化，另立 ADR。
- 崩溃/异常对应的 UI 呈现与离线回放一致性仍需后续切片验收。

## 4. 替代方案与取舍

1. **给 `v3/` 加 Restore/Clone 或重写 `V3WorldSession` 快照**：需改冻结核心、身份/调用者大量复制，风险大；决定不改 `v3`，在 `V3Integration` 用确定性重放构造分叉。
2. **每次动作整 Authority 影子重建后替换**：能得原子性，但所有持有域/模块/控制器的引用失效，旧草稿绑定也需重写，成本随历史线性；决定用域级 fork + adopt 保持 live 对象身份。
3. **只给 `SubmitPlan` 加 try/catch 不暂存、不处理 tick 末观察者**：无法覆盖 `AdvanceTick` 后的半状态；决定把内核观察放进提交前流程。
4. **把所有业务终局结果都回滚**：违背已确认语义——`Failed`/`Blocked` 等是结果不是异常，用户已见事件。决定仅异常/校验拒绝回滚，终局结果提交。
5. **重放分叉每次从空重放**：实现最简单，但 `V3WorldSession` 构造/恢复随历史变长、每次动作成本高；决定保留上一代退役根作热备，只有在无热备时才全量恢复。

## 5. 影响与迁移

- **Authority**：`AuthoritySession` 增 staged 域/全局 tick 字段与 `BeginDomainTransaction/CommitDomainTransaction/AbortDomainTransaction`；`SubmitPlan`/`AdvanceTick` 改走暂存域与 adopt；`OnKernelTickEnded` 写 staged tick。`AuthoritySession.ActionDrafts.cs` 的确认根重建增指纹守卫。
- **Characters**：`ICharacterDomainBackend.cs` 增 `IForkableCharacterDomainBackend`；`CharacterDomainModels.cs` 增 `IForkableOrderLifecyclePolicy` 且内建策略实现；`CharacterDomain` 增分叉/采纳与模块复制。既有无状态生命周期实现自动可分叉。
- **Kernel**：`KernelMatch` 增/改 tick 末观察在提交前调用；旧调用方若没有观察者行为不变。
- **V3Integration**：`V3DomainBackend` 增确定性日志、fork/retain/dispose 生命周期；不触碰 `AtbDuel.ResourceWorld.*`。
- **测试**：Authority 42→45（3 个事务/故障注入 Fact）；旧 R3Integration 中“失败结果 do-not-rollback-world”测试保留业务名但改断言以适配“异常回滚 ≠ 终局结果回滚”，并让脚本后端实现分叉；其余测试只是编译/固定夹具配合。不删除旧断言而不说明，所有改动进 `docs/47`。
- **内容/契约/Host**：无版本升级、无内容哈希变化；`play.bat` 可用状态保持。

## 6. 验证与验收（2026-12-19 实跑）

1. **构建与全量质量门**：`verify.bat --no-pause` exit 0 / `[verify] OK`；Debug、Release 各 10 个测试程序集 **827/827**（Architecture 5、Authority 45、Characters 31、Contracts 2、Host 9、Integration 5、Kernel 85、ResourceWorld 617、Scale 10、V3Compatibility 18）；旧冻结原型各 79；0 warnings / 0 errors。`ContentTool` smoke：2.3.0，roles 30/producers 10/workbenches 3/orders 12。
2. **新增故障注入**（`AtbDuel.Authority.Tests/TransactionTests.cs`）：
   - `A_fault_during_ordered_tick_end_rolls_back_every_domain_and_the_tick`：第二域的 tick 生产已进行一次 `AddJar` 后抛异常，所有域（含先完成者）与全局/两层 tick 全部回到事务前，重试不重复生产。
   - `A_fault_after_order_execution_rolls_back_the_whole_submit_plan`：v3 订单宏已推进/改资源后抛异常，资源、后端快照、Kernel 状态/事件/行动标记/全局修订全部回退。
   - `Draft_rebuild_fails_closed_when_an_accepted_state_change_was_not_recorded`：人工去掉一条已接受历史记录后，根重建抛“历史回放 diverged…缺失记录”，不会用碎根继续。
3. **既有测试**：Authority 既有的草稿回退/确认、V3 兼容、Scale、Host 与 Integration 全套通过；`docs/34`/`36` 所依赖的只读行为在新事务下仍成立；集成旧失败/取消结果测试现在验证结果仍提交而异常回滚。
4. **未做/未证明**：不证明真实进程崩溃恢复、并发或网络；不证明所有 admin 命令事务化；无手动浏览器新回归（本切面不改 UI/API 契约）。
5. **防漂移**：本 ADR 录入 `docs/adr/README.md` 与 `docs/09` §4；`docs/47` 记录实现、测试、范围；根说明书/交接 `22`/memory 同步；后续修改事务/生命周期契约必须先改本 ADR 或另立 ADR。
