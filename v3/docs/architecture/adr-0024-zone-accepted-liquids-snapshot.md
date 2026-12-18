# ADR-0024：区快照暴露接受液性约束与 P2 宿主跟进

- 决策状态：**已批准**（2026-12-15 用户指示继续 Web 宿主审查 P2）
- 实现状态：**已完成**（P2，2026-12-15；Debug/Release 构建 0 警告 0 错误，672 用例全绿）
- 日期：2026-12-15
- 关联 ADR：[ADR-0006](adr-0006-physical-world-contract.md)、[ADR-0010](adr-0010-observation-stream-contract.md)、[ADR-0015](adr-0015-api-version-governance.md)、[ADR-0018](adr-0018-commit-snapshot-structural-sharing.md)
- 替代登记：无（向后兼容的新增字段与宿主侧展示，不改变既有语义）
- 影响面：`JarSystem.V3.Contracts`（`V3ZoneSnapshot` 新增可选尾部字段 `AcceptedLiquids`；`V3ApiVersion.Version` 推进到 `1.0.0-preview.24`）、`JarSystem.V3.Runtime`（`V3SnapshotProjector` 实时与提交两条区快照投影填充该字段）、`JarSystem.V3.Web`（控制台展示区接受液性、启动配置表单暴露初始散装液、静态资源可读性整理）
- 前置条件：Web 宿主审查报告 P2 项（`.workbuddy/reviews/v3-web-host-review-2026-12-15.md` §6）

## 问题

1. **区接受液性不可从快照观测**：Core `Zone` 已持有 `AcceptedLiquids`，且 `WorldResourceSnapshotProjector` 已把它写进内部 `ZoneResourceSnapshot`；但 Runtime 投影到公开 `V3ZoneSnapshot` 时没有携带该字段。宿主只能从启动 `V3WorldOptions.ResourceAcceptedLiquids` 记忆或猜测默认值，且无法观测工作台区（`Main` / `Secondary` 的接受液性来自已安装 Workbench）与 `Order` 区不接受液性的真实约束。
2. **启动配置表单未暴露初始散装液**：配置文件与 API 已支持 `InitialResourceLiquidType` / `InitialResourceLiquidCount`，但控制台启动表单固定发送 `Empty / 0`，页面展示的初始液只能从 `worldOptions` 间接获得。`InitialJars` 仍属于高级启动/重放输入，是否提供 UI 需产品决策。
3. **静态资源可读性**：`styles.css` 将大量规则压在同一行（单行约 10 KB），批改样式易误伤；`app.js` 缺少分节导航。

## 决策

### 1. `V3ZoneSnapshot.AcceptedLiquids`（Minor 新增）

- 在 `V3ZoneSnapshot` 末尾追加可选参数：
  `IReadOnlyList<V3Liquid>? AcceptedLiquids = null`
  以保持既有位置构造调用兼容；新宿主可把它当作始终存在的字段（Runtime 保证填充，与 `LiquidStocks` / `Reservations` 的可选写法一致）。
- Runtime 两条区快照投影都填充：
  - 实时路径 `V3SnapshotProjector.CaptureZone`：`zone.AcceptedLiquids` 按内部枚举排序后映射为 `V3Liquid`。
  - 提交路径 `V3SnapshotProjector.CaptureCommitZone`：直接读取 `ZoneResourceSnapshot.AcceptedLiquids`（Core 已排序）并映射。
- `Order` 区按 Core 规则映射为空列表；空槽位工作台区返回该区的默认接受液性，已安装工作台时返回工作台声明的接受液性（与 Core `Zone.AcceptedLiquids` 语义一致，不另造规则）。
- `V3CommitSnapshotCache.ZoneKey` 不需要新增字段：区版本、WorkbenchId 与槽位代次变化已覆盖能改变接受液性的装配变化；工作台定义本身不可变。
- 按 ADR-0015，新增公开属性属 Minor 兼容变更：`V3ApiVersion.Version` 推进到 `1.0.0-preview.24`，更新 `ApiPublicSurfaceTests` 的 DTO 属性快照与版本断言。

### 2. 控制台展示与启动表单（宿主侧）

- 区接受液性优先读取快照 `zone.acceptedLiquids`；仅在字段缺失（旧宿主）时回退到 `worldOptions.resourceAcceptedLiquids`。四区流动视图、`当前资源区约束`、Workbench 卡片与流动视图工作台区均显示接受液性；无接受液性（如订单区）显示「不接受液性 / 无」。
- 启动配置表单新增「初始散装液性 / 初始散装液量」字段，默认值对齐演示配置（阴液 6），提交前校验：数量为 0..ResourceLiquidCapacity 整数；数量 > 0 时必须选择被资源区接受的阴液或阳液。
- 世界 ID 变化（首次读取、重建、读取配置）时用宿主实际发布的 `worldOptions` 同步启动表单，避免表单显示与真实启动配置漂移；同一世界内不覆盖用户正在编辑的内容。
- **产品决策（初始 Jar）**：`InitialJars` 不进入控制台表单，保留给 API/重放配置；控制台已有手动注入、生产器与订单装配覆盖日常操作。配置导出仍不包含 `InitialJars`。

### 3. 静态资源可读性（可选）

- `styles.css` 按规则/声明展开为可读多行（语义不变；补充 `.flow-accepted` 样式）；未删除既有类。
- `app.js` 增加顶层分节注释（常量/状态、视图与诊断、世界快照、Workbench、形状目录、启动配置、供给、运行器、订单、执行、回放、调度器、配置导入导出、提交与初始化），保持单文件与既有事件绑定不变；完整模块拆分暂缓。

## 验收标准

1. 测试先行：新增 `ZoneAcceptedLiquidsSnapshotTests`（2 项）覆盖实时快照与提交区快照的四区接受液性（Resource 自定义、Main/Secondary 来自工作台、Order 为空）；实现前编译失败，实现后通过。
2. `ApiPublicSurfaceTests` 更新 `V3ZoneSnapshot` 属性快照并锁定 `1.0.0-preview.24`；`WebConsoleContractTests` 新增 1 项覆盖表单字段、快照字段来源与表单同步函数。
3. 全量测试 Debug / Release 通过，构建 0 警告 0 错误；Web 控制台无头渲染正常。
4. 文档同步：ADR-0015 版本记录、`docs/01`、`docs/05`、`docs/07`、审查报告 §10 与当日 memory。

## 迁移与回退

- 纯新增字段与展示：既有宿主的构造函数/JSON 反序列化不受影响；新版宿主可忽略 `AcceptedLiquids`。
- 回退契约改动时同步回退版本号到 `1.0.0-preview.23`、移除字段与投影两处传参；控制台的 `zone.acceptedLiquids` 已有 `worldOptions` 回退，可平滑兼容旧宿主。
