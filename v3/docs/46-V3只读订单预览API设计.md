# 46 — V3 只读订单预览 API 设计

> 状态：实现已提交并通过自动化验收（API-009；V3 Core CI 384/384，FPS Integration Smoke PASS，2026-12-07）
> 适用范围：V3 Contracts / Runtime / Core，以及 Godot 等游戏宿主
> 目标：在不创建 Execution、不锁定 Jar、不预留液体、不改变 World 的前提下，回答某个订单需求在当前世界中是否可启动，并给出可解释的计划摘要。

## 1. 背景与问题

当前公开 Runtime 只提供 `V3WorldSession.StartOrder(request, out handle)`。该调用不是查询：它会通过 `WorldScheduler.TryStart` 创建 Core Execution，执行锁定 Jar、预留液体、登记执行实例等写操作，并触发 Runtime 状态变化通知。

Core 的 `ModelPlanner.Solve(ModelWorld)` 是纯规划，但只调用它不足以完整模拟 StartOrder 的可行性检查。真正启动还会进行：
- Route A/B 的工作台槽位前置检查；
- 从模型初始状态中选择可锁定的真实 Jar；
- 将计划中的工作台操作目标关联到同一只真实 Jar；
- 计算各区所需液体预留，并检查液性与可用数量；
- 检查计划初始阶段的资源条件。

如果宿主自行复制这些规则，Core 与 Godot 会产生两套规则；如果用 StartOrder 后立即 Abort 模拟预览，则会真实写入世界、分配执行身份、提交锁定/预留、触发通知，不能称为只读预览。

## 2. 目标与非目标

### 目标

1. 提供公开的同步只读查询：`PreviewOrder(request)`。
2. 预览与实际启动共用同一套计划构造和启动前只读预检逻辑。
3. 返回机器可判断的可行性/拒绝码，以及游戏 UI 能呈现的计划摘要。
4. 不产生 ExecutionHandle，不分配 Core ExecutionId，不锁定 Jar，不预留液体，不写入 Commit，不增加 WorldVersion / SessionRevision，不触发 StateChanged。
5. 保持 Contracts 不引用 Core；Runtime 公开签名只暴露 Contracts/BCL 类型。

### 非目标

- 不保证预览之后世界仍然不变；预览结果不是资源预留或承诺。
- 不创建“预览 Execution”，不进入 Scheduler，不推进 Tick。
- 不负责技能 ID、技能冷却、技能解锁、伤害数值、角色属性或游戏存档。
- 不将 `ModelPlan.Cost` 解释为散装液体消耗或游戏内元气消耗。
- 不提供自动重规划、并发写入或后台异步查询。

## 3. API 语义

建议公开方法：

```csharp
public V3OrderPreview PreviewOrder(V3OrderRequest request);
```

建议公开 DTO（名称可在实现时按现有 Contracts 命名风格微调）：

- `V3OrderPreview`
  - `Feasible`：当前快照下是否通过完整启动前预检。
  - `ErrorCode` / `Message` / `DetailCode`：不可行时的稳定诊断。
  - `WorldVersion`、`SessionRevision`：本次预览所依据的版本。
  - `TotalJars`、`PlannerCost`：需求 Jar 总数与规划器逻辑成本，字段说明必须明确。
  - `Route`：有序路线节点（Resource → Main/Secondary → Order）。
  - `Actions`：有序的 Gate / Workbench / PhaseAdvance 计划摘要。
  - `JarRequirements`：计划需要锁定的初始 Jar 类型、数量和所在区域。
  - `LiquidRequirements`：按区域与液性汇总的启动预留需求。
  - `LiquidConsumed`、`LiquidRecovered`、`LiquidTransferred`：分别表达加工消耗、Drain 回收和闸门跨区转移；不能合并成一个含糊的“消耗值”。

DTO 不得包含 `ModelPlan`、`ModelAction`、`Jar`、`Zone`、`Workbench` 等 Core 类型或可变对象引用。集合必须是防御性复制的只读快照。

## 4. 预览与启动必须共享的逻辑

建议将 Execution 的创建过程收敛为一个明确的“准备（Prepare）”阶段：

1. 校验请求并构造 `OrderDemand`。
2. 检查订单路线所需工作台槽位。
3. 从当前 World 构造 `ModelWorld`。
4. 调用 `ModelPlanner.Solve` 得到计划。
5. 在尚未写入 World 的前提下，执行与启动一致的只读预检：
   - 选择计划需要锁定的真实 Jar；
   - 关联工作台操作的源/目标 Jar；
   - 计算并验证液体预留；
   - 验证初始阶段条件。
6. 形成仅供本次调用使用的内部候选 Execution。它只承载计划、锁定 Jar 的选择映射和液体预留计划；不得加入 Scheduler，不得分配 ExecutionId，也不得写入 World。候选对象不对宿主公开。

`PreviewOrder` 只消费准备结果并投影为 Contracts DTO，然后返回。

`StartOrder` 必须消费同一准备结果，再进入现有 Lock 提交过程；不能另写一套“看起来差不多”的校验。若准备失败，保持现有结构化拒绝语义；若准备成功，才分配正式执行身份并开始写入。

实现时应优先提取共享准备逻辑，而不是让 Preview 和 Start 分别复制 `PlanLockInitialJars`、`LinkOperationTargets`、`PlanLiquidReservations` 等规则。共享逻辑只允许修改局部候选对象，不得修改 World、Zone、Workbench、Jar、队列、版本或提交观察状态。

## 5. 成本与资源字段的准确语义

必须区分以下概念：

| 字段/概念 | 含义 | 不应解释为 |
|---|---|---|
| TotalJars | 订单需求中的 Jar 数量 | 技能强度或资源消耗 |
| PlannerCost | Gate payload + Workbench 操作数量构成的模型逻辑成本 | 液体数量、时间或元气消耗 |
| LiquidTransferred | Gate 在区域之间搬运的散装液数量 | 净消耗 |
| LiquidConsumed | Fill 与空 Jar Reshape 等操作实际消耗的散装液 | 所有订单的固定成本 |
| LiquidRecovered | Drain 操作回收的散装液 | 新生成的免费资源 |
| LiquidRequirements | 启动时需预留的液体份额及所在区域/液性 | 执行全过程的净消耗 |

当前 Core 规则中，Fill 消耗 1；空 Jar Reshape 消耗 1；Drain 回收液体；充液 Jar Reshape 消耗 0。液体也可能先经 Gate 转移，再在后续区域被消耗。中性订单的最终需求全为空 Jar，但加工过程仍可能需要 Yin 或 Yang 散装液。

游戏层如需“技能内元消耗”，必须在 SkillDefinition 中定义游戏资源映射；不能把 PlannerCost 或 TotalJars 直接当作游戏内元消耗。

## 6. 预览新鲜度与调用时序

- Preview 与 StartOrder 都在 Session 创建线程同步执行，遵守现有单线程访问规则。
- Preview 返回的 WorldVersion / SessionRevision 仅用于 UI 判断预览是否过期，不是可执行令牌。
- 预览后若角色资源、工作台装配、Jar、液体或其他执行状态发生变化，原预览不再代表当前世界。
- StartOrder 必须重新执行 Prepare；不得接受客户端传回的旧预览计划作为启动依据。
- Preview 无论可行或不可行都不触发 StateChanged；查询异常按现有 Runtime 参数/故障策略处理。

## 7. 验收测试

必须至少覆盖：

1. 可行订单预览返回 Feasible，且摘要与随后实际 StartOrder 使用的计划一致。
2. 不可行订单返回 NotFeasible 和可诊断原因。
3. Main 槽为空时 A/B 路线预览均拒绝；B 路线缺少 Secondary 时拒绝。
4. Jar 数量不足、Jar 已被其他 Execution 锁定时，预览与 StartOrder 一致拒绝。
5. 可用液体不足、液性不匹配、预留竞争时，预览与 StartOrder 一致拒绝。
6. Preview 前后 WorldVersion、SessionRevision、四区资源、Jar 身份/占用、液体预留、Workbench 队列、Execution 列表完全一致。
7. Preview 不分配 ExecutionHandle / Core ExecutionId，不发 StateChanged。
8. 多次连续 Preview 结果确定且无副作用。
9. Preview 之后改变世界，再次 Preview 反映新状态；旧预览不能绕过 StartOrder 的重新预检。
10. Contracts/Runtime 公开签名不泄漏 Core 类型；ApiPublicSurfaceTests 更新并按 docs/43 推进 Preview 契约版本。

## 8. 实施顺序

1. 为共享 Prepare 逻辑建立 Core 层测试，证明 Prepare 本身只读。
2. 重构 Execution.Create / WorldScheduler.TryStart，使实际启动复用 Prepare 结果；保持现有执行行为。
3. 定义 Contracts 预览 DTO 和稳定错误映射。
4. 在 V3WorldSession 增加 PreviewOrder。
5. 增加 Runtime 契约测试、公开面快照测试和 HostSample 演示。
6. 更新 33 未完成清单、35 验收矩阵、36 实施日志及 38 使用手册。
7. CI 全绿后才将 API-009 标为完成。

## 9. 与游戏层的关系

Godot 技能系统负责 SkillId、技能描述、冷却、伤害/控制效果、目标选择和 UI。技能定义携带有序需求行并映射为 `V3OrderRequest`。玩家选择技能或瞄准时，宿主调用 PreviewOrder 展示当前资源条件和路线；确认释放时调用 StartOrder。只有 Execution 达到 Delivered 后，游戏层才应用技能效果并开始冷却。

该 API 只回答“当前 V3 世界能否按这份需求启动执行，以及执行计划摘要是什么”，不负责技能释放规则或战斗效果。


## 10. 当前验收记录（2026-12-07）

API-009 已纳入 `V3WorldSession.PreviewOrder`，与 `StartOrder` 共用 Core Prepare 路径。V3 Core CI run 47689311881：Release 构建 0 warning / 0 error、384/384 tests、HostSample Delivered；FPS World V3 Integration run 47689312000：Release build、V3 integration SmokeTest、JavaScript syntax 与 HTTP Host Smoke 全部通过。公开契约版本为 `1.0.0-preview.3`。正式 1.0.0 发布仍受 GODOT-001 等发布门槛约束，API-009 通过不等于整个 V3 正式发布。
