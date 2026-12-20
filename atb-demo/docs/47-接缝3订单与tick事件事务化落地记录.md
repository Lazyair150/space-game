# 接缝③落地记录：订单执行与 tick 末事件的权威事务边界

> 状态：已实现并全量实测（2026-12-19）；对应 [ADR-0022](adr/ADR-0022-transactional-order-and-tick-event-boundary.md)（已接受）。
> 性质：阶段落地记录，不是新的总路线；范围只覆盖接缝③的工程事务边界，不是 F4 全量、完整玩法循环或真实联机。
> 上游：`交接文档/21`（下一刀③）与用户 2026-12-19“按你的方案实施到底。不要中途回来问我确认……”的直接授权；基线为 `docs/20` 的 824/824。
> 后继记录：接缝④“订单=技能”已在 ADR-0023 下实现并全量实测（`docs/48`，next 840×2、Authority 47）；③的事务与回滚边界继续作为④异常/不变量失败的基础。装配/管理命令仍留事务外，按用户指示登记待以后。

## 1. 开始时的真实断口（不是文档猜测）

开工先实跑并读源码，未改任何生产代码：

- Debug/Release 0 警告 0 错误；十个测试程序集各 824/824；旧冻结原型各 79/79；ContentTool validate OK。
- `AuthoritySession.ProcessAdvanceTick` 原先直接调 `_match.AdvanceTick()`，提交后全局 tick 由 `OnKernelTickEnded` 记录；Kernel 已经把候选状态写出去了。
- `AuthoritySession.ProcessSubmitPlan` 原先在 Kernel 的候选状态里执行 `Resolve`，再经订单端口直写角色域，最后才 `_match.SubmitPlan` 提交。过程中任何异常会留下已消费罐/已推进订单但公开状态未提交的裂缝。
- `CharacterDomain` 与 `V3DomainBackend` 没有分叉能力；`V3WorldSession` 是冻结自 v3 的会话，没有公开 Restore/Fork/Clone。`AtbDuel.ResourceWorld.*` 不能为了本刀改核心。
- `RebuildConfirmedState` 仅重放 `_history` 并返回根；漏记一条已接受状态变化时，它会静默少一笔。
- 既有旧测试 `Failed_blocked_cancelled_and_limit_order_actions_are_distinct_and_do_not_rollback_world` 曾在终局结果下断言副作用/`Acted` 已提交；这体现“终局结果不是异常”的业务语义，但名称容易与本刀“异常回滚”混淆。

## 2. 设计选择（已由实施决策定稿，写入 ADR-0022）

放弃的三条路：

- 给 `V3WorldSession`/ResourceWorld 核心加 Restore/Clone：违反不改冻结核心约束，还牵扯身份与缓存。
- 每个命令整 Authority 重建后替换：成本大，并且会让调用者持有的域/模块引用失效，破坏存量语义。
- 只 catch `SubmitPlan` 而不处理 tick 末观察者：最省事，但留另一半断口，不解决“统一 tick 事件”。

采用：

1. **事务发生在 Authority 的域级**：角色域 `CreateFork/AdoptFork` 输出候选；提交时把候选状态拷回同一批 live 模块实例，不换壳。`AdoptFork` 先检查模块类型/数量兼容，再拷贝，避免半途改坏 live 域。
2. **v3 用确定性重放构造分叉**：新增 `IForkableCharacterDomainBackend`，`V3DomainBackend.CreateFork()` 需要时在新会话上重放同一确定性身份、构造记录和资源操作；上一轮的退役根留作热备，提交时吸收分叉的增量（旧根 Replay 增量/New 增量式）。无热备时才全量 replay；没有给 v3 核心新增还原 API。
3. **Kernel 观察放入提交前**：`KernelMatch.Run` 在 `_state/_rng` 写出前调用 `OnTickEnded`（tick 末），异常则不写出；`ProcessAdvanceTick` 同时用 staged 域。事务性 `SubmitPlan` 同理。
4. **终局结果仍提交，异常才回滚**：`Delivered/Failed/Blocked/Cancelled/LimitReached/Aborted` 是业务结果，不是事务失败。用户可见的已确认历史仍不可撤；Q21 结论不变。
5. **历史守卫 fail-closed**：`RebuildConfirmedState()` 在重放后比较 live 与重建根的确定性已确认指纹（公开修订、状态、全局 tick、回放摘要/三视角公开回放投影），不相等抛 `InvalidOperationException`。只用于防漏记，不用于修复历史。

## 3. 已落盘的代码改动

### Characters

- `next/src/AtbDuel.Characters/Ports/ICharacterDomainBackend.cs`
  - 新增 `IForkableCharacterDomainBackend`：`CreateFork()`、默认 `RetainAfterFork(...) => false`。原有 `ICharacterDomainBackend` 原样保留（第三方非可分叉后端继续可构建，但不能参与事务）。
- `next/src/AtbDuel.Characters/Domain/CharacterDomainModels.cs`
  - 新增 `IForkableOrderLifecyclePolicy : IOrderLifecyclePolicy`（`CreateFork()`）；内建 `StatelessOrderLifecyclePolicy` 实现并返回共享无状态实例。
- `next/src/AtbDuel.Characters/Domain/CharacterDomain.cs`
  - `CreateFork()`：要求 backend 可分叉、lifecycle 可分叉，复制核心数值、列表、刷新读数和模块；模块实例独立克隆。
  - `AdoptFork(fork)`：验证兼容后写回 live 模块状态并更新 backend/lifecycle 等；退役/清理旧 backend 放在成功 adopt 之后，清理异常不覆盖成功。
  - `Dispose` 落实分叉生命周期；分叉后旧 fork 标记失效。

### V3Integration

- `next/src/AtbDuel.V3Integration/V3DomainBackend.cs`
  - 仅在此适配层保留本域资源/工作台/订单构造/装配等的可变日志与确定性身份；`CreateFork` 优先用退役 standby，否则重放日志构造新 `V3WorldSession`。
  - 分叉只在独立会话上运行；`RetainAfterFork` 让旧 live 根吸收新根相对自身的新增操作，变热备；无新操作可复用；`Dispose` 释放两套会话/清日志。没有改 `AtbDuel.ResourceWorld.*` 或 `v3/`。
  - 修过一版问题：一开始构造时预创建空 standby；standby 在根历史回放之后仍为空，订单看到空世界而拒绝。最终去掉了预创建，只在实际有退役根时复用，否则按当前日志重放。这也让固定夹具能走到真实订单。

### Kernel

- `next/src/AtbDuel.Kernel/KernelMatch.cs`
  - `AdvanceTick` 的末观察者改走 `Run` 的提交前回调/路径：先让候选状态的 tick 末事件驱动扩展域，成功才让 `_state` 成为已确认。
  - 提交前异常不写 `_state/_rng/命令日志`；终局业务结果路径不变。

### Authority

- `next/src/AtbDuel.Authority/AuthoritySession.cs`
  - 新增 staged 域（字典）与 staged 全局 tick，事务 helper：`BeginDomainTransaction/CommitDomainTransaction/AbortDomainTransaction`。
  - `ProcessSubmitPlan`：校验→Begin→`_match.SubmitPlan`→成功 Commit（adopt staged 域）；拒绝 Abort；异常 Abort 后原样抛出。
  - `ProcessAdvanceTick`：Begin→`AdvanceTick`→拒绝/异常 Abort；成功 Commit。
  - `OnKernelTickEnded`：在暂存事务中写 staged 全局 tick，成功提交时才推进已确认全局 tick。
  - `ApplyAssemblyChange` 与 `AdminKill` 等路径未纳入本事务（见 §6 边界）。
- `next/src/AtbDuel.Authority/AuthoritySession.ActionDrafts.cs`
  - `RebuildConfirmedState` 加 `CaptureConfirmedFingerprint` 比对；不一致抛异常并释放重建根；控制器绑定/私有草稿不参与指纹。

### Tests（含非新增改动）

- 新增 `next/tests/AtbDuel.Authority.Tests/TransactionTests.cs` 3 Facts：
  1. `A_fault_during_ordered_tick_end_rolls_back_every_domain_and_the_tick`
  2. `A_fault_after_order_execution_rolls_back_the_whole_submit_plan`
  3. `Draft_rebuild_fails_closed_when_an_accepted_state_change_was_not_recorded`
  故障包装 backend 在真实 `AddJar`/`ExecuteOrder` 已改动后抛自定义异常；验证全部域（包括先前已成功者）资源/后端/读数/事件回退、两层 tick 回退、重试无重复生产。
- 修改 `next/tests/AtbDuel.Integration.Tests/R3IntegrationTests.cs`：既有的“失败/阻止/取消/限额结果”测试保留方法名以不掩盖历史来源，但断言/注释更新为新语义：终局结果仍被接受并提交相应域变化，后端副作用不得因非异常被清掉。脚本后端补 `IForkableCharacterDomainBackend` 分叉。
- 其他小改只为实现接口/构造调用对齐；没有删除测试而不说明，未降低断言换取绿色。

## 4. 验证证据（实际执行）

1. `verify.bat --no-pause`（2026-12-19，工作目录 `atb-demo`）：exit 0，`[verify] OK`，0 warning / 0 error。
2. Debug 与 Release 各十程序集：Architecture 5 · Authority **45** · Characters 31 · Contracts 2 · Host 9 · Integration 5 · Kernel 85 · ResourceWorld 617 · Scale 10 · V3Compatibility 18 = **827/827**；旧冻结原型各 79。
3. 相对 `docs/20` 的 824，仅 Authority +3（42→45）；未改变旧原型测试数、未改变内容包哈希。
4. ContentTool validate/smoke：`contentVersion=2.3.0`，`packId=base`，`version=2.3.0`，`contentHash=7da662caa5441560785e9212fbac7643bee1449400b09255a0cd684e891c947c`，shapes=5，weaponCategories=6，weapons=18，skills=6，roles=30，producers=10，workbenches=3，orders=12。
5. 治理门：新任务开始时发现既有 docs/44–46 未入索引；`docs/README.md` 补三条索引后 governance OK。这是之前历史文档已有问题，不算本切面新增内容；其原文未改。
6. 已有 Authority `ReversibilityTests` 与新旧草稿/回放/兼容测试在全量中通过；本切面未改 Host/API UI，因此没有重复做手动浏览器 GUI；S1-c 浏览器证据见 `43`。

## 5. 当前边界（如实列出）

- **已做到**：公开 SubmitPlan 的域效果与 Kernel 提交同成败；公开 AdvanceTick 的末事件/周期生产与 Kernel tick 同成败；异常原子回滚；草稿确认根泄漏 fail-closed。
- **未做**：已确认行动撤回（仍不属 Q21 已接受范围）；进程崩溃中的持久恢复；并发/联机共识；全项目所有方法（包括模块安装/卸载/启停等管理命令、`AdminKill`）的全面事务化；跨分区多线程；性能基准量测不是验收门（仅功能测试）。
- **不代表**：④订单=技能（自定义定义绑定/战前配置/效果落对手）、⑤投影信息边界、⑥Host 分支树都未启动；真实战斗仍停留在 S1-c 第一屏，不能宣称完整游戏已可通关。
- **未修改**：`v3/`、旧 `atb-demo/src` 原型、资源世界核心、冻结旧契约、内容、公共 API 版本（仍 preview.4）、git 历史。

## 6. 读码时容易再踩的点

- v3 核心包/资源身份必须全程确定；分叉重放使用同一 world/workbench/jar identity 派生，否则快照与事件对不上。
- `IOrderLifecyclePolicy` 的自定义实现若带内部可变状态，必须自己实现 `IForkableOrderLifecyclePolicy` 并在 `CreateFork` 返回独立状态；否则分叉会明确拒绝而非偷偷共享。
- `CharacterDomain.AdoptFork` 的“先拷贝状态、后清理旧 backend”顺序很重要；不要为了少几行把 cleanup 提前。
- 事务 guard 比较的是已确认公开状态；不要把手写控制器绑定或未确认草稿 JSON 掺进去，否则正常草稿会误报。
- `V3WorldSession` 没有 Restore/Fork；不要顺手去 ResourceWorld 核心加 API，事务分叉属于 V3Integration 适配责任。
