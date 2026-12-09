# 替代登记表：旧设计条目的状态与证据

> 状态：v0.1（2026-12-07），**待评审**。
> 依据：[ADR-0009 设计继承与废止规则](adr-0009-design-supersession-policy.md) §3。
> 用途：记录"哪些旧结论可能被舍弃、依据是什么"。**本表不替用户作决定。**

## 状态定义

| 状态 | 含义 | 可否作为新改动依据 |
|---|---|---|
| 现行 | 与已评审契约一致，且被当前实现遵守 | 可以 |
| 待迁移 | 仍有效但当前实现未满足，或需要后续改造 | 可以，须注明缺口 |
| 待重验 | 疑似基于错误理解，证据已核但结论未定 | 不可以 |
| 已封存 | 已被明确替代，仅保留为历史证据 | 不可以 |

**当前全部 12 条均为"待重验"。** 本轮只做证据核对，不做封存判定。"证据已核"不等于"结论已定"。

---

## 登记表

### SUP-001 recipe 层作为现行求解/执行方案

- **旧条目**：`v3/docs/01-设计文档.md:66,178-215,266`（recipe 仍在规则表与求解章节中）。
- **疑似问题**：recipe 的"一只倒液、一只改形"绕过"一 Jar 一次操作"。
- **可能替代**：ADR-0007 S3。
- **本轮证据**：`v3/docs/02-思考文档.md:157-161` 记录了用户指出冲突并删除 `Recipe/RecipeSolver/GatePlan` 派生层；`01-设计文档.md:180` 已自注"本节的 recipe 是早期求解视角……不再生成 recipe"。源码侧执行直接消费 `ModelPlan`。
- **待确认**：`01-设计文档.md` §6.2 是否整体标为历史，还是保留为规则语义说明。
- **状态**：待重验。

### SUP-002 README 声称路线/形状集可参数化

- **旧条目**：`v3/README.md:78` 的旧措辞——"所有容量、形状集、液性集、路线都是世界配置的一部分，不写死在世界类里。"（本轮已修订为固定四区/A-B 路线、形状/液性/容量/初始资源可配置。）
- **疑似问题**：与固定机器本体冲突。
- **可能替代**：ADR-0004、ADR-0006。
- **本轮证据**：`v3/src/JarSystem.V3.Core/Domain/World.cs:125-131` 固定四区；`v3/src/JarSystem.V3.Contracts/V3ApiContracts.cs:4-10` 固定 `V3Zone` 与 A/B 路线；用户已明确"机器本体固定，参数可换"。
- **待确认**：该句是 describes 配置来源还是承诺可替换拓扑。
- **状态**：待重验。

### SUP-003 Workbench 作为订单执行发动机

- **旧条目**：早期文档中"Workbench 实现订单执行过程"的解释。
- **疑似问题**：把订单级控制权塞进槽位元件。
- **可能替代**：ADR-0007 §5。
- **本轮证据**：`v3/docs/02-思考文档.md:344` 明确"Workbench 不是整个 V3 世界的订单执行发动机"；`:459` 记录"本节记录正确的职责模型，并替代此前错误解释"；`:491` 记录用户明确指出旧解释错误。
- **待确认**：是否还有现行文档沿用旧框架而未标历史。
- **状态**：待重验。

### SUP-004 Main/Secondary 作为玩家构筑模型

- **旧条目**：`fps-world/docs/14-战前构筑与V3初始化.md` 中固定槽位作为玩家构筑主模型的表述。
- **疑似问题**：把当前底层拓扑当成最终玩家概念模型。
- **可能替代**：ADR-0006、ADR-0008。
- **本轮证据**：`fps-world/docs/15-资源工作台技能系统主次设计决策.md:6` 已声明本文件高于旧版；`:131` 明确固定双工作台是"当前底层实现能力边界，不是玩家构筑设计必须服从的最终概念模型"；`:190-191` 记录 UI 仍提供两个固定选择框。
- **待确认**：旧 14 号文档的状态标签（待迁移还是已封存）。
- **状态**：待重验。

### SUP-005 FPS 用数组下标 + 类型字符串当 Jar 身份

- **旧条目**：`fps-world/GameSession.cs:327-342`（`TransferJarToWorkbench(int resourceIndex, ..., string expectedType)`）、`:1063`（`ResourceJarStateDto(int Index, string Type, ...)`）。
- **疑似问题**：插入 Jar 后下标漂移，视觉与命令串号。
- **可能替代**：ADR-0008 V1/V2。
- **本轮证据**：Core `Jar.Id` 稳定；Runtime `V3JarId` 由 Core 身份派生；**2026-12-07 FPS 已消费**：`TransferJarToWorkbench(string jarId,…)`、`ResourceJarStateDto`/`FlowJarSnapshotDto` 均携带 JarId，类型字符串仅做乐观校验。
- **待确认**：无（缺口明确）；判定为"待迁移"还是其他，由用户决定。
- **状态**：待重验（实现证据已补齐，等待用户判定是否封存）。

### SUP-006 Web 会话门面直连 Core

- **旧条目**：`v3/src/JarSystem.V3.Web/JarSystem.V3.Web.csproj:11` 直接引用 Core；`Web/GameSession.cs` 自行实现会话语义。
- **疑似问题**：与 Runtime `V3WorldSession` 形成两套门面，语义可能漂移。
- **可能替代**：ADR-0008 §3、DESIGN-002 A14。
- **历史证据（已过时）**：2026-12-07 的旧快照曾记录 Web 直接引用 Core、使用旧 GameSession 自建 Scheduler；不得作为当前事实。
- **当前源码证据（2026-12-10）**：v3/src/JarSystem.V3.Web/JarSystem.V3.Web.csproj 仅引用 Contracts + Runtime；旧 Web/GameSession.cs 不在当前项目树/编译项中；Program.cs 通过 V3SessionDispatcher 调用 V3WorldSession，WorldSimulationRunner 通过 Dispatcher 推进供给与 Scheduler。Web 的当前提交/执行观察读取来自 Runtime API。
- **当前结论**：旧的 Web 直连 Core 门面已迁移，作为历史候选应由 ADR-0009 的四态评审决定是否封存；不再把它登记为当前缺口。SUP-006 仍待重验，尚未替用户作出封存决策。
- **状态**：待重验。

### SUP-007 多液性资源区用单液种 API 判断

- **旧条目**：`v3/src/JarSystem.V3.Core/Domain/Zone.cs:211,858,876` 的 `StoredLiquidType` 单值路径。
- **疑似问题**：多液种区返回 Empty，规划可行但启动拒绝。
- **可能替代**：ADR-0006 P4。
- **本轮证据**：`ModelWorld.cs:118` 已按液种复制可用量，模型侧支持多液种；`fps-world/docs/15:248` 明确"不得因此削弱 V3 Core 普通 Resource Zone 已支持的多液种库存能力"。
- **待确认**：哪些调用点属于"必须改"，哪些是 Workbench 单液种约束的合法表达。
- **状态**：待重验。

### SUP-008 将中途动作偏差裁决为订单失败

- **旧条目**：早期 `Execution` 在 Gate/Workbench/Stage 的中途条件不满足时直接进入订单 `Failed`。
- **疑似问题**：把物理动作是否发生、预测阶段是否满足与订单最终成果是否满足混成同一种判定。
- **替代**：ADR-0007 D9（2026-12-08 用户明确确认）。
- **本轮证据**：Core 已改为局部动作偏差记录 `ActionSkipped` / `Partial` / `ObservedMismatch` 并继续推进；最终只在 Deliver 按订单需求向量判定 `Delivered/Failed`；宿主主动终止仍为 `Aborted`。
- **待确认**：ADR-0007 全文仍待整体评审；本条仅记录 D9 已获用户确认。
- **状态**：待重验（实现已按新语义迁移，待整体 ADR 评审）。

### SUP-009 阶段要求只按 JarType 计数

- **旧条目**：`v3/src/JarSystem.V3.Core/Solving/Model/ModelStage.cs:52-67`（按 `JarType` 聚合）、`Execution.cs:530-566`（阶段检查）。
- **疑似问题**：丢掉 `Operated`，阶段假通过，闸门按 `(Type, Operated)` 才失败。
- **可能替代**：ADR-0007 S2。
- **本轮证据**：闸门校验按 `(Type, Operated)`（`Execution.cs:871-892`），两侧不同构。
- **待确认**：无（缺口明确）。
- **状态**：待重验。

### SUP-010 模板 Id/Tier/Tags/Intent 在 ToDemand 时丢弃

- **旧条目**：`v3/src/JarSystem.V3.Core/Solving/OrderLibrary.cs:53-62`（`ToDemand` 只传需求）。
- **疑似问题**：执行轨迹找不到来源模板。
- **可能替代**：待定——可能属于追溯链，不是物理语义。
- **本轮证据**：`OrderLibrary.cs:39-47` 模板确实携带上述字段；`:53-62` 的 `ToDemand` 未传递。
- **待确认**：这是刻意"配置与运行分离"还是来源链断裂。
- **状态**：待重验。

### SUP-011 OrderDemand 未强制 1–9 件

- **旧条目**：`OrderLibrary.cs:95-99` 的 `TierFor` 把 1–9 件分级。
- **疑似问题**：1–9 可能只是模板展示分类，不是物理上限；直接构造订单可绕过。
- **可能替代**：待定。
- **本轮证据**：分级函数只对模板生效，公开 `OrderDemand` 构造路径未核对完毕。
- **待确认**：用户意图是"分类"还是"硬约束"。
- **状态**：待重验。

### SUP-012 Web 编辑订单列表终止全部在跑执行

- **旧条目**：`v3/src/JarSystem.V3.Web/GameSession.cs:487-507`（`RebuildOrders()` 全部 Abort 并清空执行集合、调度器与缓存）；`:166` 删除订单另有 Abort。
- **疑似问题**：宿主策略制造不必要变数，不属于 V3 物理规则。
- **可能替代**：ADR-0007 §4。
- **本轮证据**：加一张订单会终止无关执行，行为与用户"订单实现是过程、世界保持物理规则"的判据冲突。
- **待确认**：修法范围（只修 Web 还是同时修 FPS 类似路径）。
- **状态**：待重验。

---

## 本轮未做

- 未把任何条目改为"已封存"或"现行"。
- 未修改任何源码、契约版本或公开 DTO。
- 未执行测试；本表只做文档与源码对照。

## 相关决策

- [ADR-0009：设计继承与废止规则](adr-0009-design-supersession-policy.md)
- [47-开工指导：三层契约落实与系统修正](../47-开工指导-三层契约落实与系统修正.md)
- [33-V3未完成工作总清单](../33-V3未完成工作总清单.md)
