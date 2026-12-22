# ADR-0029：合法换位的附随资源转移

- 状态：已接受（2026-12-21 用户逐条确认规则并授权按共识施工，已实施待用户验收）
- 日期：2026-12-21
- 范围：`atb-demo/next` 中相邻友方 `prep.swap` 成功时的同方跨角色域资源转移；不改 `v3/`、旧原型、内容数值或既有权重/射程。
- 关联：ADR-0022、ADR-0026、ADR-0028；当前运行链与状态所有权见 [engineering/02](../engineering/02-运行链与状态所有权.md)。
- 基线：HEAD `f6a9c58b702e7af5e0aa63e5234d0ba03ab110e6` 及既有未提交 W 线成果；API `0.1.0-preview.11` → `0.1.0-preview.12`，内容仍 `2.5.0`。

## 1. 背景与已达成共识

`prep.swap` 此前只交换两个同方单位的格位。用户要求资源可以随合法换位在两名角色的独立资源世界间流动：X＝发起换位的行动者，Y＝被换位的目标。**它不是新的独立动作，也不是订单**，不额外占锁、不吃订单牌、不单独成为可选行动；它只作为一次合法 `prep.swap` 的附随一次性阶段宏。

必须保留的语义：

1. X、Y 必须是该合法 `prep.swap` 的双方；不满足转移前提时，已获准的换位本身照常完成，只不转移。
2. X、Y 仍是彼此独立的 V3 资源世界；不合并账本、不共享身份空间。沿用各自主工作台、资源区、罐、形状、液性、容量与闸门。
3. 执行顺序固定并由实际持有顺序决定，避免同一事件出现多个可选结果：**X 资源区 → X 主工作台 → 工作台规则 → X 主工作台 → Y 主工作台 → Y 资源区**。X 主台原有罐和从 X 资源区搬入的罐在本事件中没有本质区别；Y 主台原有罐和来自 X 的到达罐同样按实际 FIFO 继续进 Y 资源区。
4. 不修改 Y 工作台的持久定义；所谓“把 Y 主形临时加给 X 工作台”，只是本次 X 工作台的改形目标集合扩展。
5. 资源转移失败属于已获准动作链中的故障：保留此前已经完成的部分，冻结双方与会话，不回滚、不续跑、不重试；不是普通业务拒绝。

## 2. 决定

### 2.1 触发点与同管道顺序

- 触发点在 `PrepSwapAction.Resolve` 成功换位并发出 `UnitsSwapped` 之后；只由真实提交的 Kernel 管道调用，**预览不得执行真实转移**。
- 通过 Kernel 低层可选能力 `IPrepSwapEffectPort.OnPrepSwapResolved(actor,target)` 回接 OrderBridge；未提供该能力的调用方/旧测试保持只换位。
- 转移以双方当前的 staged `CharacterDomain` 为输入，在 Authority 提交域事务前完成；因此同一计划的后续步骤（例如 `combat.order`）仍由同一条 `ActionPipeline` 重新取候选并看到转移后的双域。
- 端口以不抛异常的 `bool` 汇报故障边界：`false` 使 `ActionContext` 请求中止剩余步骤；已完成的换位、已完成的阶段保留，最终由 Authority 观察到故障并进入既有 `AuthoritySession.Status=Faulted` 终局。业务性不满足（非相邻友方、无主工作台、非静谧、无候选）不视为故障：换位成功，只不发生转移。

### 2.2 可转移前提

转移规划是纯快照计算，要求双方世界非 `Faulted`、均有可工作的主工作台、均处于静谧状态：主工作台队列为空或待处理为零，没有在途订单/执行（未终态执行、占用、锁、预留会阻止），各执行均为终态。任一前提不满足即整个附随转移 `NotEligible`；不做部分转移。

### 2.3 X 侧阶段

1. **X.Resource → X.Main，FIFO 补满空位**：按 X 资源区实际持有顺序把 jar 搬入 X 主工作台空位；原有主台 jar 保留在前，移入者接在后。
2. **散装 X 液进入工作台存量**：仅当 X 主台存货液性非空、被该台 `accepted`，且 X 资源区散装账本有可用量时，按 `min(可用, 存量容量−当前存量)` 搬入 X 存量；只扣实际搬入量，可留余量。
3. **工作台规则**（按 X 主台最终持有顺序，X 侧有独立的罐列表）：
   - **同液型**（X 主台与 Y 主台存货液性相同）：对 X 资源搬入后的所有 X 主形空罐，在 X 存量足够时依次各 `Fill` 1 份 X 液；存量用完即止。V3 `Fill` 的普通约束不变。
   - **异液型**：只当 `Y主图形状 ∩ {Y角色资源区形状}` 存在唯一交集 `t` 时改形；否则一个罐都不改。对形状属于 X 主台原主形、且原形不等于 `t` 的 jar（包括 X 原主台罐与 X 资源区搬入罐，统一按最终 FIFO 顺序）：空罐耗 X 存量 1 后变为形状 `t` 的空罐；装有 X 同液型液体的罐耗掉罐内液体后变为形状 `t` 的空罐，不把该液体倒回存量；其他液性/非 X 主形罐不动。已经 `t` 形的罐无需“同形改形”。X 的其他形状不因 Y 而凭空出现，转移结束后临时目标失效。
4. **X.Main → Y.Main，FIFO**：此时 X 主台中的 jar（原有、搬入、已改形）整体作为待转移序列，只按 Y 主台剩余 jar 空位取队首前 N 个；未取到的留在 X 主台（保留处理后形状/内容），不丢弃。X 只保留实际未离开的 jar/液体；任何随罐离开的液体不返还 X 存量。
5. **Y 侧**：先把 Y 主台原 jar 按原顺序移入 Y 资源区空位（FIFO），再把到达 Y 主台的 incoming jar 追加在其后；随后把 Y 主台（原有未离开者 + incoming）按实际 FIFO 尽量移入 Y 资源区剩余空位。目标满时后到罐留在 Y 主台；原 Y 主台罐优先于 incoming 离开。Y 的原有工作台定义、已存液体规则不被 X 改写。

### 2.4 事件、可见性与回滚边界

- Core：新增 `TransitionKind.ResourceTransfer`、`BusinessIntentKind.ResourceTransfer`、`ResourceTransferAppliedFact`，能力目录登记 atomic Batch/Execution，expected fact 保持目录/枚举一致性。X 侧与 Y 侧各自在自己的 World 事务中执行；脚本先整体校验后改状态，记录 changed 区、JAR 移动与事实。
- Runtime：V3 会话执行双方确定性脚本并记入各自 fork journal，使持久 replay 与 fork 一致；失败会让相关会话进入 `Faulted`。Core不可用/规划为 `NotEligible` 不是故障。
- Domain：完成后各写一条 **owner-private** `ResourceTransferredDomainEvent(Sequence, Counterpart, Direction, MovedJars)`：X 为 `Outgoing`，Y 为 `Incoming`，`Counterpart` 指对方域，`MovedJars` 只统计实际跨越 X→Y 的 jar，不由液体量反推。两域共享同一个触发它们的公开 Kernel 事件作为因果锚。
- Public/Spectator：不出现双方私有域事件、jar 形状/液体明细或对方域身份明细；仍只看到原有 `UnitsSwapped` / 伤害 / 公共世界变化。
- Owner：在现有 `OwnerDomainProjection.DomainEvents` 中看到（展开 owner 详情），`CauseSequence` 指向公开流里的 `UnitsSwapped` 步骤。回放、草稿回退沿用同一投影与分支机制。
- 草稿：选择 swap 即走 staged 分支；私有视图和 `PlanPreview` 都基于转移后的双域，未确认不修改 confirmed 的任一真实世界。后续候选/订单可见新资源；确认才提交，回到/取消草稿恢复原状。预览不产生真实域事件。

## 3. 实现落点

- Core：`World.ResourceTransfer.cs`、`Workbench.ResourceTransfer.cs`、`CommitIntent.cs`、`CommitEnvelope.cs`、`WorldCapabilityCatalog.cs`、`WorldTransitionScope.cs`、`Workbench.cs`。
- Runtime：`V3ResourceTransferEngine.cs`、`V3WorldSession.ResourceTransfer.cs`、`V3WorldSession.cs`、`Properties/AssemblyInfo.cs`。
- Characters/内核桥：`ICharacterDomainBackend.cs`、`CharacterDomain.cs`、`CharacterDomainModels.cs`、`ActionContext.cs`、`ActionPipeline.cs`、`BaselineActions.cs`、`OrderActionPort.cs`。
- Authority/契约：`AuthoritySession.cs`、`AuthoritySession.PlanPreview.cs`、`Projection.cs`、`AtbDuelApi.cs`。公共契约新增 owner-private 的 `ProjectedDomainEventKind.ResourceTransferred`、`ProjectedResourceTransferDirection` 与两个可选字段 `CounterpartDomainId/TransferDirection`，以及公开 `PlanPreview`/事件结果的扩展；仅增量，旧快照按新版本重录。
- Host：`wwwroot/app.js`/`styles.css` 无需新增动作按钮；作为草稿/提交/私有域投影自然显示。真实无头 Edge 证据见交接文档37。

## 4. 测试与验收

- Runtime 新 `ResourceTransferRuntimeTests`（5 Facts）钉住同异液、FIFO、存量上限、改形择优/不改形、无主台不规划；底层沿用既有 World 容量/身份测试与 V3 兼容套件。成功 swap 走 V3 日志 fork/adopt，完成/草稿重放继续由 Authority 集成回归覆盖。
- Authority 新 `ResourceTransferAuthorityTests`（8 Facts）：真实 swap 端到端四阶段与资源守恒；不满足仅换位的正常拒绝/惰性；草稿预览不改 confirmed；owner 私有事件因果与回放投影；故障注入保留已成功阶段并冻结整场。
- 既有 Kernel/Authority/Characters/ResourceWorld/Contracts 套件不改弱断言；公共面快照与版本钉仅随增量更新。最终完整验证由 `atb-demo/verify.bat --no-pause` 实测（见交接37）。

## 5. 明确不做

- 不新增独立 `transfer` 动作、订单、行动锁、按钮、网络协议或内容字段；不改任何角色/武器/工作台/技能数值。
- 不提供跨任意 `ICharacterDomainBackend`、任意世界集合的通用转账协议；当前是 V3 双角色域在合法相邻换位上的具体接入。

## 6. 后续边界与风险

- 不做转移中途故障的恢复/重试/回滚，不重开已确认历史，不增加自动时钟/暂停控制面。
- 未实现前不承诺所有未来单位/多域排列的泛化性能；本轮只证明现有同方合法换位路径。
- 故障回归覆盖“真实转移完成但回报 Faulted 后被 Authority 隔离”与跨接缝 abort-remaining；World 内部更细粒度中段失败由既有单脚本校验/事务测试与实现守卫负责，尚未专门注入每条搬罐语句证明。若用户验收要求更强证据，应新增 Core 层失败测试后再更新本节。
