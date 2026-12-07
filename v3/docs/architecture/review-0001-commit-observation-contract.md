# Review 0001：提交后观察 Stage 1 契约审查与成本测量

- 日期：2026-12-04
- 状态：源码审查完成；有条件下通过；仍未公开 API
- 审查对象：`WorldCommitObservation.cs`、`World.cs` 的观察路径、`WorkbenchOperationQueue.cs` 的快照字段、`WorldCommitObservationTests.cs`
- 基线：`v3/event-model-contract` 工作树，Stage 1 内部原型

## 结论

Stage 1 的核心契约成立，可以作为内部原型保留。审查中发现并修复了两个契约漏洞：

1. 快照捕获失败此前被写入 `CommitObserverErrors`，与观察者异常混在一起，可能掩盖 Core 自身的投影错误；
2. `World.Touch` 与 `World.CommitExecutionId` 两个 internal 写入口没有观察者重入保护。

快照不可变性、版本发布顺序、观察者异常隔离与注册表写时复制经代码与测试复核成立。性能测量显示快照成本存在但可量化，尚不足以支持公开 API；继续保留为内部原型。

## 源码审查

### 已修复

- **快照捕获失败与观察者异常分离**：新增 `World.CommitSnapshotErrors`；`WorldCommitInfo.SnapshotCaptureFailed` 标记本次通知没有可用快照。`NotifyCommitted` 不再把捕获失败写入观察者错误列表。
- **internal 写入口重入保护**：`Touch` 与 `CommitExecutionId` 现在调用 `GuardNotObserving`，观察回调中抛 `InvalidOperationException`；`NotifyCommitted` 的异常隔离会记录该异常，外层提交保持不变。
- **`WorldVersion` 语义写入类型注释与 Design Note**：它是快照捕获时已发布的 World 版本，不是全局事件序号，不能用于推导执行之间的业务因果顺序。

### 已验证

- **通知顺序**：`RunTransition` 先 `scope.Commit()`，再 `Publish(scope)`，再 `NotifyCommitted`；快照中的 `WorldVersion` 与提交后读取一致。
- **异常隔离**：`WantsSnapshot` getter 与 `OnCommitted` 的异常分别捕获；后续观察者继续执行；提交结果不变。
- **注册表**：注册/注销写时复制；通知期间注册下一轮生效；重复注册被忽略。
- **不可变性**：`WorldResourceSnapshot.Zones`、`ZoneResourceSnapshot.Jars/LiquidReservations/AcceptedLiquids`、`WorkbenchResourceSnapshot.MainShapes/ExtraShapes/Queue` 都通过 `Array.AsReadOnly` 暴露；测试验证 `IList<T>.Clear()` 抛 `NotSupportedException`。
- **快照内容**：四区、Jar 槽位/占用、液体存量/预留/可用、工作台槽位/队列/未取结果数量；不包含执行生命周期状态。
- **无观察者路径**：`_commitObservers.Length == 0` 直接返回，不捕获快照。
- **队列字段**：`WorkbenchOperationQueue.PendingResultCount` 只读；队列快照在提交后读取。

### 保留风险

- **internal 信任边界**：观察者接口是 internal，Core 内部代码仍可直接调用 `Zone` 的 internal 写方法，绕过 World 命令入口。公开 API 前必须把观察者放到独立程序集边界，或只暴露只读快照，不暴露 `World`。
- **快照捕获失败缺少故障注入测试**：当前实现有标记和独立错误通道，但没有稳定手段让 `CaptureResourceSnapshot` 失败，因此该分支没有被独立测试覆盖。
- **观察者错误列表无上限**：与既有设计一致，只用于诊断；公开前需要上限或采样策略。
- **版本号误用风险**：`WorldVersion` 是提交后版本，不是事件序号；Web 侧不得用它排序业务事件。
- **性能样本是微基准**：不等于 Web 实际负载，也不覆盖真实观察者处理快照的成本。

## 性能测量

### 方法

- 单线程 xUnit 进程，`-maxThreads 1`；每模式 450 次执行（5 轮 × 90，另有 120 轮预热）。
- 场景：`World` 构造后 Bootstrap 两只 Jar 并 `Seal()`；订单 B（长 + 三角），执行包含 Lock、Gate、Operation、Deliver。
- 三种模式：无观察者、观察者 `WantsSnapshot=false`、观察者 `WantsSnapshot=true`。
- 时间按事件切分：Lock 从执行开始到 `Locked` 事件，Gate/Operation/Deliver 按各自事件到前一事件的时间间隔；因此是近似归因，不是逐阶段精确 profiler。
- 分配量用 `GC.GetTotalAllocatedBytes(precise:false)` 的执行前后差值。

### 结果

| 模式 | 总耗时 us/exec | Lock us | Gate us | Operation us | Deliver us | 分配 B/exec | 提交数/exec |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 无观察者 | 643.34 | 618.64 | 4.14 | 6.91 | 5.29 | 1,348,755 | 0 |
| 观察者不取快照 | 625.35 | 598.16 | 4.95 | 7.29 | 4.96 | 1,350,613 | 5 |
| 观察者取快照 | 650.29 | 608.58 | 8.64 | 6.32 | 8.88 | 1,368,032 | 5 |

### 解读

- 取快照相对无观察者约 **+25 us/执行（约 +4%）**；相对“不取快照”也在同一量级。
- 分配量约 **+17–19 KB/执行**，即每次提交约 **3–4 KB**；当前场景每次执行 5 次提交。
- Gate 与 Deliver 的观察成本可见（约 +3–5 us/事件）；Operation 在噪声范围内。
- 固定成本主要来自 `Execution.Create` 的模型规划，而不是快照本身；不能用总耗时判断观察机制“慢”。
- 结论：当前规模下 opt-in 快照可接受；但没有真实消费者、没有 Web 负载、没有大世界/长队列样本，不能据此公开 API。

## 决策

- 保持 internal 原型，不公开 API，不接 Web，不改 `Execution.Events`，不引入 Event Store。
- 单区 `World.Try*` 仍不观察。
- 下一步优先级：真实消费场景成本、快照捕获故障注入、观察者错误上限；通过后再讨论公开契约。

## 相关文档

- [ADR-0001](adr-0001-post-commit-readonly-observation.md)
- [Design Note 0001](design-note-0001-post-commit-observation.md)
- [22-Primitive Transition 统一契约设计与源码差异审计](../22-Primitive-Transition统一契约设计与源码差异审计.md)


## 当前分支决策更新（2026-12-06）

本 Review 的结论“仍未公开 API”属于 Stage 1 审查时点。当前分支已发布公开只读 `World.ObserveCommits`，并由 Web/FPS 消费；原有异常隔离、重入拒绝和提交后快照边界保持不变。当前使用证据见 `docs/19`、`docs/23` 与 `WorldCommitStreamTests`。