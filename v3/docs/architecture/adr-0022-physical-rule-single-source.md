# ADR-0022：物理前置条件单一来源（World 规则原语）

- 决策状态：**已批准**（2026-12-15 用户指示推进 B7）
- 实现状态：**已完成**（B7，2026-12-15；Debug/Release 654 用例全绿）
- 日期：2026-12-15
- 关联 ADR：[ADR-0006](adr-0006-physical-world-contract.md)、[ADR-0007](adr-0007-process-contract.md)、[ADR-0016](adr-0016-world-capability-catalog-and-movement-channel.md)、[ADR-0017](adr-0017-decision-and-implementation-status.md)
- 替代登记：无（行为保持重构；规则结果与拒绝分类不变）
- 影响面：`JarSystem.V3.Core.Domain` 新增内部 `PhysicalRules`；`Zone`、`MovementChannelProcessor`、`Solving/Model/ModelWorld` 改为引用该原语；不改公开契约或版本（仍为 `1.0.0-preview.23`）

## 问题（P-07 规则重复矩阵）

同一物理前置条件目前在多处各自实现：

| 规则 | 现有位置 | 风险 |
|---|---|---|
| 目标区接受 jar（空槽关闭、已在区内、容量上界） | `Zone.CanAcceptJar`、`MovementChannelProcessor.CheckJar` 的重复前置检查 | 条件顺序/分类调整时两处需手工同步 |
| jar 转移的结构性前置（源/目标空槽、源不含、被执行占用） | `Zone.CheckTransferJarTo`、`MovementChannelProcessor.CheckJar` | 拒绝分类与消息由各自维护 |
| 目标区接受散装液（空槽、液性集、容量、工作台单液种） | `Zone.CanAcceptLiquid`、`Zone.CheckAddLiquid`、`MovementChannelProcessor.TryMoveLiquidBatch` | 容量阈值存在 `>=` 与 `+ count >` 两种写法 |
| 路线边界的容量/可接受液性声明 | `ModelWorld.From` 直接按 `toOrder`/空槽位推导 | 声明与运行时接受规则分别编码，仅靠差分测试兜底 |

这些检查出现在不同阶段（模型预测、区 Check、通道处理、放闸验收）是必要的；问题在于**同一规则的知识被复制多份**。

## 决策

1. 新增内部静态 `PhysicalRules`（`Core/Domain/PhysicalRules.cs`），只放无状态纯规则原语：
   - `RouteBoundaryLimits(from, to, toOrder)`：返回边界 jar 容量、液体容量、可接受液性集；`ModelWorld.From` 改为调用它生成 `ModelBoundary`。
   - `CheckJarMove(source, target, jar, executionId, declaredJarCapacity?)`：固定顺序检查源/目标空槽、源包含、占用归属、声明容量、目标接受容量，返回规则枚举；`Zone.CheckTransferJarTo` 与 `MovementChannelProcessor.CheckJar` 各自只做“结果 → 本地结果类型/消息”的映射。
   - `CanAcceptLiquid(target, type, count, liquidCapacity, acceptedLiquids)` 与 `HasLiquidCapacity(target, count, capacity)`：统一散装液接受与容量阈值；`Zone.CanAcceptLiquid` 委托前者，通道批次处理使用同一谓词。
   - `CanAcceptJar(target, jar)`：目标区 jar 接受谓词，`Zone.CanAcceptJar` 委托。
2. 各阶段保留自己的拒绝码与人类可读消息（移动结果仍用 `MovementOutcomeCodes`，区检查仍用 `ZoneCheck`），不改任何现有消息文本与错误分类；只把**判断条件**收敛到 `PhysicalRules`。
3. `ExecutionGateActionProcessor` 不直接重复物理条件：它继续使用 `ModelBoundary` 的声明值，而声明值现在由 `PhysicalRules` 生成。

## 非目标

- 不改变任何物理语义、拒绝顺序、错误码或消息。
- 不把 `Check/Apply` 合并；不改变两段式提交与不回滚公理。
- 不修改 `MovementChannel` 的 FIFO / 逐个体语义；`MovementChannelProcessor` 的“执行/事实构造”拆分仍为后续可选。
- 不引入运行时规则注册表或配置化规则引擎（固定机器本体与容量/形状/液性配置的边界不变）。

## 验收标准（测试先行）

1. 新增 `PhysicalRuleSourceTests`：先引用尚不存在的 `PhysicalRules` 构建失败，实现后通过。覆盖：
   - `RouteBoundaryLimits` 对普通目标、空槽位目标、订单区最后一段的值，以及 `ModelWorld.From` 生成的路线边界与之一致；
   - `CheckJarMove` 的源/目标空槽、缺失、占用、声明容量、目标容量分类矩阵，且 `Zone.CheckTransferJarTo` 的 `ZoneRejectKind`/消息保持原样；
   - `CanAcceptLiquid`/`HasLiquidCapacity` 的容量与液性矩阵，`Zone.CanAcceptLiquid` 与之等价。
2. 全量测试 Debug/Release 通过；构建 0 警告 0 错误。
3. 公开面与 API 版本不变；golden trace 逐字节一致。

## 迁移与回退

纯内部重构，无数据迁移。若任一行为测试或 golden trace 不等价，回退到各调用点原实现并登记台账。


## 实施结果（2026-12-15，B7）

- 测试先行：新增 `PhysicalRuleSourceTests`（4 项），先因缺少 `PhysicalRules` 构建失败，实现后通过。
- 新增 `Domain/PhysicalRules.cs`：`RouteBoundaryLimits`、`CanAcceptJar`、`CheckJarMove`、`HasLiquidCapacity`、`CanAcceptLiquid`。
- 接入点：`ModelWorld.From` 改由 `RouteBoundaryLimits` 生成 `ModelBoundary`；`Zone.CanAcceptJar` / `CanAcceptLiquid` 委托谓词；`Zone.CheckTransferJarTo` 与 `MovementChannelProcessor.CheckJar` 共用 `CheckJarMove`（各自保留拒绝码与消息）；`MovementChannelProcessor` 液体批次使用同一容量/接受谓词。
- 验证：Debug/Release 构建 0 警告 0 错误；全量 654 用例全绿；golden trace 逐字节一致；公开面与 API `1.0.0-preview.23` 不变。
