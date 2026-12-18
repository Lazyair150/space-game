# 替代登记表：旧设计条目的状态与证据

> 状态：v0.3（2026-12-15 源码行号复核），**待评审**。
> 依据：[ADR-0009 设计继承与废止规则](adr-0009-design-supersession-policy.md) §3。
> 用途：记录"哪些旧结论可能被舍弃、依据是什么"。**本表不替用户作决定。**
>
> 2026-12-15 复核：SUP-002 的 `World.cs` 行号由 105-111 更新为 127-133；SUP-011 的 `OrderDemand.cs` 行号由 12-35 更新为 12-39。其余条目状态不变（仍全部「待重验」）。

## 2026-12-10 文档清理对本表的影响

本表 v0.1 的「旧条目」「本轮证据」大量引用过程文档（`docs/00`–`docs/60`）与 V3 外部的宿主工程文件。
这些文档已在本轮清理中硬删除，外部宿主文件按隔离要求不再被 V3 文档引用。因此：

- **条目本身全部保留**：它们是"旧结论可能被舍弃"的唯一记录，删掉就失去了 ADR-0009 要求的证据链。
- **证据改写为当前可验证的源码事实**；源文档已删除的，在条目内注明。
- **状态一律不变**：12 条仍全部为「待重验」。本轮只做证据核对，不做封存判定。

## 状态定义

| 状态 | 含义 | 可否作为新改动依据 |
|---|---|---|
| 现行 | 与已评审契约一致，且被当前实现遵守 | 可以 |
| 待迁移 | 仍有效但当前实现未满足，或需要后续改造 | 可以，须注明缺口 |
| 待重验 | 疑似基于错误理解，证据已核但结论未定 | 不可以 |
| 已封存 | 已被明确替代，仅保留为历史证据 | 不可以 |

**当前全部 12 条均为"待重验"。** "证据已核"不等于"结论已定"。

---

## 登记表

### SUP-001 recipe 层作为现行求解/执行方案

- **旧条目**：早期设计文档把 recipe（"一只倒液、一只改形"的组合）写进规则表与求解章节。源文档已删除。
- **疑似问题**：recipe 绕过"一 Jar 一次操作"。
- **可能替代**：ADR-0007 S3。
- **当前源码证据**：`src/JarSystem.V3.Core/Solving/` 下不存在 `Recipe` / `RecipeSolver` / `GatePlan` 类型；执行直接消费 `ModelPlan`（`ModelAction` 只有闸门动作与工作台动作两类）。
- **待确认**：无（缺口已闭合）；是否封存由用户决定。
- **状态**：待重验。

### SUP-002 声称路线/形状集可参数化

- **旧条目**：早期 README 措辞——"所有容量、形状集、液性集、路线都是世界配置的一部分，不写死在世界类里。"
- **疑似问题**：与固定机器本体冲突。
- **可能替代**：ADR-0004、ADR-0006、ADR-0012。
- **当前源码证据**：`World.cs:127-133` 暴露固定的 `Resource` / `Main` / `Secondary` / `Order` 四区；`Contracts/V3ApiContracts.cs` 的 `V3Zone` 与 `V3OrderType`（A/B）是固定枚举。形状集、液性集、容量、初始资源由 `V3WorldOptions` / `ShapeCatalog` 配置。
- **待确认**：该句是描述"配置来源"还是承诺"可替换拓扑"。
- **状态**：待重验。

### SUP-003 Workbench 作为订单执行发动机

- **旧条目**：早期文档中"Workbench 实现订单执行过程"的解释。源文档已删除。
- **疑似问题**：把订单级控制权塞进槽位元件。
- **可能替代**：ADR-0007 §5。
- **当前源码证据**：订单级状态机在 `Solving/Execution.cs`；工作台只提供 `WorkbenchOperationQueue`（FIFO 队列）与槽位容量/形状集/液性约束，不持有订单进度。
- **待确认**：现行说明见 [01 概念与术语](../01-概念与术语.md) §工作台；是否还有遗留旧框架表述需在后续评审中确认。
- **状态**：待重验。

### SUP-004 Main/Secondary 作为玩家构筑模型

- **旧条目**：外部宿主工程文档中"固定槽位即玩家构筑主模型"的表述。**该证据位于 V3 之外，按隔离要求已从本表移除路径引用。**
- **疑似问题**：把当前底层拓扑当成最终玩家概念模型。
- **可能替代**：ADR-0006、ADR-0008。
- **当前源码证据**：V3 侧只承认"固定两个工作台槽位（Main/Secondary）+ A/B 两条路线"是机器本体（ADR-0012）；`V3WorkbenchDefinition` 的容量、形状集、液性全部可配，Core 不表达任何玩家构筑概念。
- **待确认**：宿主侧旧文档的状态标签由宿主工程自行判定，V3 不代为决定。
- **状态**：待重验。

### SUP-005 宿主用数组下标 + 类型字符串当 Jar 身份

- **旧条目**：外部宿主工程中 `TransferJarToWorkbench(int resourceIndex, …, string expectedType)` 与携带 `Index` 的 Jar DTO。**该证据位于 V3 之外，按隔离要求已从本表移除路径引用。**
- **疑似问题**：插入 Jar 后下标漂移，视觉与命令串号。
- **可能替代**：ADR-0005、ADR-0008 V1/V2。
- **当前源码证据**：Core `Jar.Id` 稳定；Contracts 的 `V3JarId` 由 Core 身份派生；`V3WorldSession` 的 Jar 命令一律以 `V3JarId` 寻址，地址用 `V3ResourceAddress`（区或工作台身份），没有下标入口。
- **待确认**：无（V3 侧缺口明确已闭合）；宿主侧是否仍有下标入口由宿主工程自查。
- **状态**：待重验。

### SUP-006 Web 会话门面直连 Core

- **旧条目**：早期 `JarSystem.V3.Web.csproj` 直接引用 Core，并由 Web 自建会话语义。相关源文件已不在当前项目树中。
- **疑似问题**：与 Runtime `V3WorldSession` 形成两套门面，语义可能漂移。
- **可能替代**：ADR-0008 §3、design-note-0005。
- **当前源码证据（2026-12-10）**：`JarSystem.V3.Web.csproj` 只引用 Contracts + Runtime；`Program.cs` 通过 `V3SessionDispatcher` 调用 `V3WorldSession`，`WorldSimulationRunner` 通过 Dispatcher 推进供给与调度。`V3PublicApiBoundaryTests.ProjectReferencesFollowTheV3LayerDirection` 断言 Web 不引用 Core。
- **当前结论**：旧的 Web 直连 Core 门面已迁移，不再登记为当前缺口；是否封存由 ADR-0009 的四态评审决定。
- **状态**：待重验。

### SUP-007 多液性资源区用单液种 API 判断

- **旧条目**：`Zone` 的 `StoredLiquidType` 单值路径（`Zone.cs:230`）。
- **疑似问题**：多液种区返回 Empty，规划可行但启动拒绝。
- **可能替代**：ADR-0006 P4、design-note-0003。
- **当前源码证据**：
  - `Zone.StoredLiquidType` 只对工作台区有意义；普通区调用无液种重载会抛 `InvalidOperationException`（`Zone.cs:347-348`、`738-741`）。
  - 无液种移除在区内含多种液体时明确拒绝（`Zone.cs:921-922`）；按液种路径 `CheckRemoveLiquidOfType` / `ApplyRemoveLiquidOfType` 已存在。
  - `ModelWorld` 按液种复制可用量，模型侧支持多液种。
- **待确认**：会话层 `V3WorldSession.RemoveLiquid` 此前只有无液种重载，宿主无法从多液性 `Resource` 区移除指定液性——**该缺口已在 2026-12-10 补齐**（见 [05 对外 API](../05-对外API.md)）。剩余待确认：还有哪些调用点属于"必须改"，哪些是工作台单液种约束的合法表达。
- **状态**：待重验。

### SUP-008 将中途动作偏差裁决为订单失败

- **旧条目**：早期 `Execution` 在 Gate/Workbench/Stage 的中途条件不满足时直接进入订单 `Failed`。
- **疑似问题**：把"物理动作是否发生""预测阶段是否满足"与"订单最终成果是否满足"混成同一种判定。
- **替代**：ADR-0007 D9。
- **当前源码证据**：局部动作偏差记录为 `ActionSkipped` / `Partial` / `ObservedMismatch` 并继续推进；最终只在交付时按订单需求向量判定 `Delivered` / `Failed`；宿主主动终止为 `Aborted`。见 [03 三层契约](../03-三层契约.md) §失败语义。
- **待确认**：ADR-0007 全文仍待整体评审；本条仅记录 D9 已获用户确认。
- **状态**：待重验（实现已按新语义迁移，待整体 ADR 评审）。

### SUP-009 阶段要求只按 JarType 计数

- **旧条目**：早期 `ModelStage` 按 `JarType` 聚合阶段要求，丢掉 `Operated`。
- **疑似问题**：阶段假通过，闸门按 `(Type, Operated)` 才失败。
- **可能替代**：ADR-0007 S2。
- **当前源码证据**：缺口已闭合。`StageRequirement` 携带 `Operated`（`ModelStage.cs:15`）；闸门与工作台动作生成要求时透传 `jar.Operated` / `operation.Source.Operated`（`ModelStage.cs:60`、`78`）；`ExecutionStageEvaluator.cs:32` 按 `resources.IsOperated(jar) == requirement.Operated` 判定。
- **待确认**：无（缺口明确已闭合）；是否封存由用户决定。
- **状态**：待重验。

### SUP-010 模板 Id/Tier/Tags/Intent 在 ToDemand 时丢弃

- **旧条目**：`OrderLibrary.cs:53-63` 的 `ToDemand` 只传需求。
- **疑似问题**：执行轨迹找不到来源模板。
- **可能替代**：待定——可能属于追溯链，不是物理语义。
- **当前源码证据**：`OrderTemplate` 确实携带 `Id` / `Tier` / `Tags` / `Intent`（`OrderLibrary.cs:38-47`），`ToDemand` 未传递；`OrderDemand` 也不含模板字段。
- **待确认**：这是刻意"配置与运行分离"还是来源链断裂。
- **状态**：待重验。

### SUP-011 OrderDemand 未强制 1–9 件

- **旧条目**：`OrderLibrary.TierFor`（`OrderLibrary.cs:95-101`）把 1–9 件分级，越界抛异常。
- **疑似问题**：1–9 可能只是模板展示分类，不是物理上限；直接构造订单可绕过。
- **可能替代**：待定。
- **当前源码证据**：`OrderDemand` 构造只校验"非空、数量为正、不可阴阳混装"（`OrderDemand.cs:12-39`），**不校验总件数**；`TierFor` 只对模板生效。因此宿主直接构造订单确实可以超过 9 件。
- **待确认**：用户意图是"分类"还是"硬约束"。
- **状态**：待重验。

### SUP-012 Web 编辑订单列表终止全部在跑执行

- **旧条目**：早期 Web 会话在重建订单列表时 Abort 全部执行并清空执行集合、调度器与缓存。**相关源文件已不在当前项目树中。**
- **疑似问题**：宿主策略制造不必要变数，不属于 V3 物理规则。
- **可能替代**：ADR-0007 §4。
- **当前源码证据**：当前 Web 宿主（`V3SessionDispatcher` / `V3WorldEndpoints`）没有"重建订单列表"路径；订单命令是 `StartOrder` / `CancelOrder` 单条语义。Core 侧 `Execution` 终态清理只作用于被取消的那一个执行。
- **待确认**：无（V3 侧缺口已随旧门面移除而消失）；是否封存由用户决定。
- **状态**：待重验。

---

## 本轮未做

- 未把任何条目改为"已封存"或"现行"。
- 未修改任何源码、契约版本或公开 DTO。
- 未执行测试；本表只做文档与源码对照。

## 相关决策

- [ADR-0009：设计继承与废止规则](adr-0009-design-supersession-policy.md)
- 现行说明：[02 架构与分层](../02-架构与分层.md)、[03 三层契约](../03-三层契约.md)
