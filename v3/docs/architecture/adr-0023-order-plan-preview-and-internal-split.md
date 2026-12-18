# ADR-0023：订单预览只读规划结果与 World/Execution 内部职责拆分

- 决策状态：**已批准**（2026-12-15 用户指示进入 B6）
- 实现状态：**已完成**（B6，2026-12-15；Debug/Release 646 用例全绿）
- 日期：2026-12-15
- 关联 ADR：[ADR-0007](adr-0007-process-contract.md)、[ADR-0008](adr-0008-projection-contract.md)、[ADR-0016](adr-0016-world-capability-catalog-and-movement-channel.md)、[ADR-0017](adr-0017-decision-and-implementation-status.md)、[ADR-0019](adr-0019-single-jar-identity-ownership.md)、[ADR-0021](adr-0021-core-visibility-boundary.md)
- 替代登记：无（纯内部结构重构；不改变任何公开或内部契约语义）
- 影响面：`JarSystem.V3.Core.Solving`（新增只读 `OrderPlanPreview`，`Execution` 不再暴露预览用内部字段）、`JarSystem.V3.Runtime`（`V3WorldSession.PreviewOrder` 与 `V3SnapshotProjector.CaptureOrderPreview` 改读只读规划结果）；**不改公开 DTO、不升 API 版本**（仍为 `1.0.0-preview.23`）
- 前置条件：台账 CP-06 / CP-10；Core 类型已全 internal（ADR-0021）

## 问题

1. **预览耦合（CP-10）**：`V3WorldSession.PreviewOrder` 直接调用 `Execution.PrepareForStart` 获得一个“候选 Execution”，`V3SnapshotProjector.CaptureOrderPreview` 再读取其 `PreviewModel` / `PreviewLockedJars` / `PreviewLiquidReservations` / `Plan`。预览语义是只读，却以真实执行对象作为载体；Runtime 依赖 Solving 内部类型形状，`Execution` 的任何内部重构都会传导到 Runtime 投影。
2. **巨类过载（CP-06）**：`Domain/World.cs` 约 1578 行，同时承担状态所有权、四区拓扑/身份查询、资源与工作台命令、移动通道、提交管线、观察者通知；`Solving/Execution.cs` 约 1244 行，同时承担状态机、阶段观察、事件记录、工作台/交付驱动与故障处理。单个文件难以独立阅读和审阅，任何改动都可能触及无关职责。
3. 风险：内部重构极易无意改变事件顺序、提交编号分配、故障记录顺序或预览只读性；需要先有可逐字节对比的基线。

## 决策

### 1. 预览结果类型化（`OrderPlanPreview`）

- 在 `Core.Solving` 新增内部只读规划结果 `OrderPlanPreview`：
  - 一次性完成与启动相同的只读预检（主/从工作台非空、因子化规则空间选路、`ModelWorld.From`、`RulePath.BuildPlan`、物理资源绑定计划）。
  - 只暴露只读预览数据：`Model`、`Plan`、`TotalJars`、`LockedJars`、`LiquidReservations`。
  - 不持有可推进的 `Execution`；只能通过 `CreateExecution(onEvent)` 在真正启动时生成 `Execution`。
- `Execution.PrepareForStart` 保留为内部薄包装（供既有只读测试使用），内部委托 `OrderPlanPreview.Prepare(...).CreateExecution(...)`。
- `V3WorldSession.PreviewOrder` 与 `V3SnapshotProjector.CaptureOrderPreview` 改为只接收/读取 `OrderPlanPreview`；Runtime 不再出现预览候选 `Execution`。
- 预览与启动继续共用同一条预检逻辑，保证“预览结果与随后启动一致”；不改变 `V3OrderPreview` 公开 DTO 或只读性。

### 2. World / Execution 职责分文件（partial class，行为保持）

- `World` 保持单一状态所有者与命令门面；按职责把方法分入独立文件，字段仍只在 `World` 声明一次：
  - `World.cs`：字段、构造、拓扑/身份查询、版本与区路由。
  - `World.Commands.cs`：资源与工作台命令（Jar/液体/装/卸工作台的 Add/Remove/Transfer 与 Check→Apply 协调）。
  - `World.MovementChannels.cs`：边界通道登记、处理、取回、取消与依赖索引。
  - `World.Transitions.cs`：`RunTransition` 提交管线、故障记录、封存校验、观察者/参与者通知与快照捕获。
- `Execution` 同样按职责分文件，不改其状态字段与私有辅助类的协作方式：
  - `Execution.cs`：状态字段、构造/工厂、状态与只读属性、主循环 `Run`/`Step` 与阶段评估入口。
  - `Execution.Actions.cs`：放闸/工作台动作的推进、资源锁/预留、交付与终态清理。
  - `Execution.Observation.cs`：故障记录、跳过/失败路径、阶段检查、事件发射与可见性守卫。
- 不改变任何方法体逻辑、调用顺序、事件发射顺序、`CommitId` 分配或异常路径；不把状态字段复制到多个所有者。

### 非目标（本批）

- 不把 `World` 拆分降级为多账本；`Zone`/`Workbench` 本地索引与 `World` 统一查询的所有权不变。
- 不改变 `MovementChannelProcessor` 的执行/事实构造边界（列入后续可选评估；本批先完成上述两项）。
- 不改变公开 API、DTO、版本号、调度顺序或确定性契约。
- 不追求新增协调者对象而引入 World 反向引用；先取得可独立阅读的分文件与清晰依赖，再按需要演进。

## 验收标准

1. **先加 golden trace 测试**：`GoldenTraceTests` 在重构前通过并锁定两段确定性场景的提交序列（`CommitId`/`Transition`/`ExecutionId`/`Version`/`Facts`）与执行事件序列（`Sequence`/`Kind`/阶段/代价/检查数等）；重构后逐字节一致。
2. **测试先行**：`OrderPlanPreviewTests` 引用尚不存在的 `OrderPlanPreview` 先构建失败；实现后通过。断言：预览不产生执行/不改变世界版本与会话修订；重复预览结果一致；预览结果可直接驱动与 `PreviewOrder` 相同的投影；启动后仍正常交付；`Execution` 不再暴露预览成员。
3. 全量测试 Debug / Release 通过；构建 0 警告 0 错误。
4. `ApiPublicSurfaceTests` 无变化；`V3WorldSession` 公开面与 API 版本 `1.0.0-preview.23` 不变。

## 迁移与回退

- 纯内部重构，无数据/契约迁移。每步保持可构建可测试；若 golden trace 或行为测试不等价即回退该步并在台账记录。
- 回退方式：还原新增 `OrderPlanPreview` / 分文件改动即可，不影响已有公开 API 或持久化/重放契约。


## 实施结果（2026-12-15，B6）

- **先加 golden trace（重构前通过）**：新增 `tests/JarSystem.V3.Tests/GoldenTraceTests.cs`（2 项），锁定两段确定性场景的预览内容、提交序列（CommitId/Transition/ExecutionId/Version/Facts/区数/移动登记数）与执行事件序列（Sequence/Kind/ActionIndex/Stage/Cost/StepStatus/检查数/Description）；覆盖移动通道、工作台 Fill 队列与交付。
- **测试先行（先红后绿）**：新增 `OrderPlanPreviewTests.cs`（3 项），引用尚不存在的 `OrderPlanPreview` 先构建失败；实现后通过。
- **预览结果类型化**：新增 `Core/Solving/OrderPlanPreview.cs`（只读 `Model` / `Plan` / `TotalJars` / `LockedJars` / `LiquidReservations`，一次性 `CreateExecution`）；`Execution` 构造函数接收规划好的 `ExecutionResourceBindings`，移除 `PreviewModel` / `PreviewLockedJars` / `PreviewLiquidReservations`，`PrepareForStart` 改为委托 `OrderPlanPreview` 的薄包装；`V3WorldSession.PreviewOrder` 与 `V3SnapshotProjector.CaptureOrderPreview` 只读取 `OrderPlanPreview`。
- **职责分文件（partial class，行为不变）**：
  - `World.cs` 334 行 + `World.Commands.cs` 610 行 + `World.MovementChannels.cs` 218 行 + `World.Transitions.cs` 431 行；字段仍只在 `World.cs` 声明一次。
  - `Execution.cs` 331 行 + `Execution.Actions.cs` 291 行 + `Execution.Operations.cs` 431 行 + `Execution.Observation.cs` 149 行；状态字段与既有处理器协作方式未变。
- **非目标确认**：未提取带 World 反向引用的协调者对象，未拆分 `MovementChannelProcessor`；二者作为后续可选重构，不影响本 ADR 验收。
- **验证**：Debug 构建 0 警告 0 错误；Release 构建 0 警告 0 错误；Debug 测试 **646 / 0 失败**（11.9 s）；Release 测试 **646 / 0 失败**（9.9 s）；`ApiPublicSurfaceTests` 不变（`1.0.0-preview.23`）；golden trace 前后逐字节一致。
