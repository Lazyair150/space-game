# ADR-0033：多步骤 Intent 根 OperationId 与事件因果关联

- 状态：已接受并实施（2026-12-22）
- 范围：为一份多步骤战斗计划提供稳定根追踪身份；不合并 Kernel、CharacterDomain、ResourceWorld 的事件流或提交所有权。
- 基线：skill-domain-rework。
- 关联：ADR-0022、ADR-0027、ADR-0028、ADR-0032。

## 1. 问题

现有 CauseEventId 表达同一命令内的直接因果边，能够追踪某个 PlanStep 及其附随的订单阶段、资源域提交和事实变化。但一份 SubmitPlan 可以包含多个 PlanStep，逐事件因果链没有共同的根身份，无法直接按整份 Intent 聚合所有 Kernel 事件。

Authority 已有 seat-scoped IntentId 用于幂等去重。它与 OperationId 是不同身份：前者属于传输请求，后者属于权威 Kernel 命令；两者不应混用。

## 2. 决策

1. Kernel 在 SubmitPlan 通过校验、进入提交事务前，按下一条 Kernel 修订序号生成稳定 OperationId：kernel.submit-plan:{nextRevision}。该 ID 在单场对局的命令流内唯一；不依赖客户端 IntentId、席位或随机数。
2. OperationId 作为强类型值进入 KernelMatch.SubmitPlan，并由该命令的 TimingContext 持有。
3. 该次 SubmitPlan 产生的每一条 LoggedKernelEvent 都记录相同 RootOperationId；不同 PlanStep 不生成彼此独立的根 ID。
4. CauseEventId 继续表示直接因果边，不改成 OperationId，也不以根 ID 代替事件序号。
5. DomainEvent、WorldCommitRecord 和 StateFactEntry 继续保存其既有 CauseEventId。需要跨域聚合时，沿 CauseEventId 回到 Kernel LoggedEvent，再读取 RootOperationId。
6. KernelCommandRecord 将 RootOperationId 写入确定性回放命令；事件与命令的 canonical digest 在存在该字段时纳入其值。字段缺省时不写额外字节，以保留既有无 OperationId replay v1 日志的规范摘要兼容性。
7. OperationId 仅存在于权威内部事件日志/回放，不加入 Public、Owner 或 Spectator 投影，不改变现有信息可见性。

## 3. 范围边界

- 首版只覆盖多步骤 SubmitPlan，这是本次已确认的整份 Intent 聚合追踪缺口。
- BeginBattle、AdvanceTick、RescheduleTarget 等其他 IntentKind 不自动扩展；如未来有跨域排障需求，再单独提出具体追踪需求。
- OperationId 不拥有状态，不负责授权、合法性、事务、提交、回滚或投影。
- 不引入全局事件总线，不合并 KernelEvent、DomainEvent、WorldCommitRecord。
- 不改变事件序号、CauseEventId 规则、公开 DTO、API 版本或回放格式版本。

## 4. 验证

- 新增 Kernel Replay 测试：一个多步骤计划的事件均带相同 RootOperationId。
- 导出并重放后，事件序列、直接因果边与 RootOperationId 保持一致。
- 现有无 OperationId 的命令和事件保持原 canonical 编码路径，不追加缺省字段字节。

## 5. 后果

- 一份多步骤 SubmitPlan 的 Kernel 事件现在可以按 RootOperationId 聚合；逐事件因果分析仍使用 CauseEventId。
- 通过 Kernel revision 生成身份，使相同已确认前缀的草稿重建、直接执行和回放具有相同 ID；传输层重试/随机请求 ID 不影响规则摘要。
- 新回放日志的 canonical digest 会覆盖根 ID；旧日志中字段缺省时不写入额外字节，维持旧摘要路径。
- 该 ID 是单场对局内的命令身份，不是跨对局全局 UUID；外部持久化系统若需要全局主键，应在其自身命名空间中组合 MatchId。
- 内部事件日志增加元数据，但公开投影不增加字段，因此玩家、对手和观战者的可见信息不变。

## 6. 备选方案

- 直接复用 IntentId：拒绝。IntentId 属于传输去重域，等价草稿重建可能使用不同请求 ID，会破坏确定性回放摘要。
- 为每个 PlanStep 单独生成 OperationId：拒绝。无法用单一根 ID 聚合整份多步骤操作。
- 将 Kernel、CharacterDomain、ResourceWorld 合并到全局事件总线：拒绝。会混淆领域身份、提交所有权和故障边界；现有 CauseEventId 已提供跨域直接因果连接。
- 暂不提供根 ID：拒绝。已确认的多步骤 Intent 聚合追踪缺口需要一个最小、可回放且不改变公开权限面的实现。
