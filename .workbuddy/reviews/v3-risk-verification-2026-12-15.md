# V3 架构风险事实求证报告（Phase 0）

- 日期：2026-12-15
- 性质：Phase 0 求证记录。**未修改任何源码、测试或项目配置**；探针源码位于系统临时目录 `C:/Users/Administrator/AppData/Local/Temp/v3probe/`，不属于仓库。
- 依据：[架构修正落实安排](v3-architecture-correction-plan-2026-12-15.md) §2；[深度设计审查](v3-deep-design-review-2026-12-15.md)
- 目标负载包线：**尚未由用户确认**。本报告用 64 / 1024 / 8192 Jar 三档做相对趋势测量，结论只用于判断“结构性问题是否真实存在”，不作为最终容量阈值。

---

## 1. 基线（2026-12-15 实测）

| 项 | 命令 | 实测结果 |
|---|---|---|
| 环境 | — | .NET SDK 10.0.302，运行时 10.0.10，16 逻辑核，Windows |
| Debug 构建 | `dotnet build JarSystem.V3.slnx -v q --nologo` | 成功，0 警告 0 错误 |
| Release 构建 | `dotnet build JarSystem.V3.slnx -c Release -v q --nologo` | 成功，0 警告 0 错误 |
| Debug 测试 | `dotnet exec tests/JarSystem.V3.Tests/bin/Debug/net10.0/JarSystem.V3.Tests.dll -noColor` | **Total 636，Failed 0，Skipped 0，10.843s** |
| Release 测试 | `dotnet exec tests/JarSystem.V3.Tests/bin/Release/net10.0/JarSystem.V3.Tests.dll -noColor` | **Total 636，Failed 0，Skipped 0，9.404s** |
| 测试发现 | `dotnet exec ... -list tests` | 614 个测试方法（与 `docs/07` 的 607 Fact + 7 Theory = 614 方法、执行 636 用例一致） |
| 公开 API 版本 | `V3ApiVersion.Version` | `1.0.0-preview.23` |
| 基线提交 | `git log -1` | `b997de56`（2026-12-10），工作区另有既有未提交文档改动，本报告未触碰 |

> 说明：`dotnet test` 在当前环境运行 xUnit v3 MTP 时报「运行了零个测试」；直接用 `dotnet exec` 调用测试程序集可正常运行。测试命令约定应以实测为准。

---

## 2. 探针方法与原始数据

探针项目引用 Core / Contracts / Runtime / Web，Release 运行；每档规模独立进程内顺序测量，测量前 `GC.Collect()`。

### 2.1 P-01 提交与快照随世界规模变化

| Jar 数 | 创建后内存增量 | CaptureSnapshot 中位 | AddJar 中位（20 次） | 保留 20 条提交的内存增量 | 20 条提交 JSON |
|---:|---:|---:|---:|---:|---:|
| 64 | 0.4 MB | 0.01 ms | 0.04 ms | 0.81 MB | 0.25 MB |
| 1024 | 5.6 MB | 0.09 ms | 0.22 ms | 4.56 MB | 3.15 MB |
| 8192 | 4.2 MB（GC 噪声） | 0.44–0.69 ms | 0.68–0.84 ms | **62–72 MB** | **24.8 MB** |

换算：8192 Jar 时每条提交保留约 **3.1–3.6 MB**；256 条缓冲理论上限约 **0.8–0.9 GB**。每次提交拷贝体积随 Jar 数线性增长（20 条提交从 0.8 MB → 4.6 MB → 72 MB）。

### 2.2 P-04 身份索引：RemoveJar 后同 Identity 重建

固定 GUID 在 Resource 区 `AddJar` → `RemoveJar` → 以同一 GUID 再 `AddJar`：
`add1=True remove=True add2=True code2=None`。**正常 RemoveJar 路径无残留**；交付路径仍走 `ExecutionDelivered` 事实字符串对账（见 §3 R2）。

### 2.3 P-05 公开面

| 程序集 | 导出公开类型 | IVT |
|---|---:|---|
| `JarSystem.V3.Core` | **94** | Tests、Runtime |
| `JarSystem.V3.Runtime` | 1（`V3WorldSession`） | Tests、Web |
| `JarSystem.V3.Contracts` | 52 | 无 |

### 2.4 P-06 Web 串行阻塞

`V3SessionDispatcher` 启动后，一个耗时 400 ms 的命令运行期间并发调用 `Invoke(s => s.CaptureSnapshot())`：
**读请求被阻塞 402 ms**。

---

## 3. 事实卡（R1–R9）

### CP-01 / R1 提交快照内存与投影成本 —— **确认**

- 命题：每次提交物化全量区值快照，保留最近 256 条；成本随世界规模线性增长且被提交缓冲放大。
- 证据：
  - `V3WorldSession.cs:24` `CommitBufferCapacity = 256`；`:548-577` 每次提交逐区生成 `V3ZoneSnapshot` 与 `V3WorkbenchSnapshot`；`:579-580` 环形截断。
  - P-01 数据见 §2.1：8192 Jar 20 条提交保留约 72 MB，256 条约 0.9 GB；AddJar 中位从 64 的 0.04 ms 升到 8192 的 0.68–0.84 ms。
- 根因：提交事实与投影值混在同一观察契约；历史款为每个观察者需要快照而捕获全量结构，没有共享/结构共享/延迟投影。
- 反证条件：若目标世界规模 ≤ 数百 Jar 且会话短，内存不构成风险 → 可降级为参数约束。**当前无用户包线，暂按结构风险确认。**
- 结论：**确认**。进入 ADR-0018（版本化读模型）范围。

### CP-02 / R2 身份双账本与线性执行查找 —— **部分确认（结构债，非已复现功能缺陷）**

- 命题：Core 已有稳定 `Jar.Id`，Runtime 仍维护双向 Jar 映射并用 `ExecutionDelivered` 字符串对账；投影按执行线性查找。
- 证据：
  - `V3WorldSession.cs:541-544` 仅当事实包含 `ExecutionDelivered` 时调用 `ReconcileActiveJarIndexes()`；`:583-588` 每次扫描四区全部 Jar。
  - `V3SessionIdentityRegistry.cs:10-14` 双字典；`:102-107` `FindExecutionHandle` 对 `_executions.Values` 线性 `FirstOrDefault`。
  - `V3SnapshotProjector.cs:55,224` 对每只 Jar 调 `FindExecutionHandle`。
  - P-04 实测 RemoveJar 路径正常；旧前提（Jar 无 Core 稳定 ID）已由 ADR-0005 移除。
- 根因：实现前提变更后，Runtime 补偿层未退役。
- 结论：**部分确认**（代码结构确认；未发现正常 API 路径下的用户可见错误；按 R2 设计清理，不做“修 bug”式补丁）。进入 ADR-0019。

### CP-03 / R3 提交投影异常不可见 —— **确认（静态证据，未做故障注入实测）**

- 命题：`OnCommitted` 抛异常被 Core 吞入内部诊断，宿主只看到 `StateChanged` 的 `ObserverErrors`；提交可能在缓冲中静默缺失。
- 证据：
  - `WorldCommitObserverRegistry.cs:139-147` 捕获所有观察者异常写入内部 `_observerErrors`。
  - `World.cs:602` `CommitObserverErrors` 为 internal；Runtime 未读取。
  - `V3WorldSession.cs:97-104` 的 `ObserverErrors` 仅来自 `:758` 的 `StateChanged` 订阅者异常；`OnCommitted` (`:536-581`) 无自带 try/catch，失败后不会写入 `_commits`。
- 反证条件：当前无宿主可从公开 API 读取 `CommitObserverErrors`，未做故障注入证明“失败时确实静默”；需 B4 前补可注入故障测试。
- 结论：**确认（待故障注入复现）**。进入 ADR-0020；涉及公开面诊断成员，按 ADR-0015 走 Minor（preview.24+）。

### CP-04 / R4 Web 单线程请求阻塞 —— **确认**

- 命题：慢命令阻塞同一会话的读请求。
- 证据：`V3SessionDispatcher.cs:76-101` 所有调用经单个 `BlockingCollection` + owner 线程，调用方同步 `GetAwaiter().GetResult()`；`V3ExecutionEndpoints.cs:160` 的 `RunUntilIdle` 直接在 dispatcher 内执行。P-06 实测阻塞 402 ms。
- 结论：**确认**。属宿主层问题（B5），不改 Core 语义；若目标包线允许排队，可只记录为运营约束。

### CP-05 / R5 Core 公开面失控 —— **确认**

- 命题：Core 导出大量公开类型，宿主程序集可直接绕过 Runtime。
- 证据：P-05 实测 Core 导出 94 个公开类型（Runtime 仅 1 个）；`JarSystem.V3.Core/Properties/AssemblyInfo.cs:3-4` 仅对 Tests/Runtime 开 IVT。
- 结论：**确认**。进入 ADR-0021；验收用编译期边界测试（Core 类型全部 internal / 外部不引用 Core）。改动大且纯机械，置于 B1；需确认 Core 不作为对外发布库（当前为 `IsPackable=false` 的内网原型，证据支持收紧）。

### CP-06 / R6 World / Execution 巨类 —— **确认（规模事实；拆分可行性待 B6 前评估）**

- 证据：`World.cs` 1553 行（单一 `public sealed class World`，无 partial），`Execution.cs` 1244 行；最近提交已抽出 `ExecutionTerminalEventProjector` 等小模块，说明抽取路线可行。
- 结论：**确认**。但结构拆分风险高，置于 R1/R2 之后，并以 golden trace 守护事件与提交顺序。

### CP-07 / R7 跨区两阶段命令 —— **非问题（正确取舍）**

- 命令先登记移动通道、后续 tick 处理，是所有跨区移动的唯一路径；语义代价（宿主需理解“已登记≠已移动”）已有 `V3CommandResult.Registered` 表达。
- 结论：**保留语义，不改造**；只补文档与示例（可在 B0 文档批落实）。

### CP-08 / R8 OrderDemand 不校验 1–9 件 —— **非问题**

- 需求构造只校验非空/正数/不可阴阳混装，1–9 属模板/展示层约束；物理上限由容量与求解裁决。
- 结论：**保留现状**；模板层如需限制由宿主/模板校验，不改 Core。

### CP-09 / R9 文档与治理状态漂移 —— **确认**

- 证据：`docs/architecture/README.md` 的 ADR-0009 四态（现行/待迁移/待重验/已封存）之外，现网 ADR 同时使用「待评审」「已决策」「已实施」「已实现，待统一评审」等自由标签（ADR-0006–0009 标待评审而代码已实现语义；ADR-0012–0015 标已决策；ADR-0016 标已实现待统一评审）。
- 结论：**确认**。拟以 **ADR-0017（提案）**引入「决策状态 + 实现状态」双轴，见同批文档。

### P-09 预览耦合（支撑 CP-06/B6）

- 证据：`V3WorldSession.cs:328-354` `PreviewOrder` 直接调用 `Execution.PrepareForStart` 并持有 `V3Solving.Execution prepared`，`CaptureOrderPreview(prepared)` 读取其内部状态。Runtime 依赖 Execution 候选对象内部形状。
- 结论：**确认**，建议随 B6 做预览结果类型化（ADR-0023），不单独抢跑。

---

## 4. 求证结论与裁剪建议

| 编号 | 问题 | 结论 | 建议去向 |
|---|---|---|---|
| CP-01 | R1 提交成本 | 确认 | ADR-0018 / B3 |
| CP-02 | R2 身份与查询 | 部分确认 | ADR-0019 / B2 |
| CP-03 | R3 投影诊断 | 确认（待故障注入） | ADR-0020 / B4 |
| CP-04 | R4 Web 阻塞 | 确认 | 宿主层设计 / B5（看包线） |
| CP-05 | R5 公开面 | 确认 | ADR-0021 / B1 |
| CP-06 | R6 巨类 | 确认 | B6（ADR-0023 之后） |
| CP-07 | R7 两阶段命令 | 非问题 | 只补文档 |
| CP-08 | R8 订单数量 | 非问题 | 不改 |
| CP-09 | R9 文档治理 | 确认 | ADR-0017（提案）/ B0 |

## 5. Gate 0 待确认项

1. **目标负载包线**：建议以“资源区 Jar 数上限、活跃执行数上限、会话时长、单次 tick 预算、256 条提交窗口是否保留”五项给出；在给出前，P-01 已足以支持 ADR-0018 的必要性（只要目标不是数百 Jar 的短会话）。
2. **R1–R9 的裁剪**：是否按上表进入 ADR（0018/0019/0020/0021/0023），R7/R8 明确不修；R4 是否现在做或只记录。
3. **治理与台账**：是否批准 ADR-0017 的双轴元数据；程序台账是留在 `.workbuddy/reviews/` 还是迁入 `v3/docs/architecture/`。

> 未进入 Gate 0 前：不写目标 ADR（0018+）、不改源码；本轮只新增了这份求证报告、台账与 ADR-0017 提案。

---

## 6. Gate 0 结果与 R1 包线内重评（2026-12-15 晚）

- **负载包线已确认**：世界中动态 Jar 数通常不超过约 **200**；世界由明确规则和事件驱动，历史原则上可由事实/命令序列推导。
- **补充实测（n=200，同一探针）**：创建后内存约 1.07 MB；`CaptureSnapshot` 中位 0.02 ms；AddJar 中位 0.05 ms；20 条提交保留约 1.07 MB（约 54 KB/条），推算 256 条窗口约 **13.7 MB/会话**。
- **重评**：R1 的线性放大仍真实（8192 Jar 时 256 条约 0.9 GB），但在已确认包线内单会话约 14 MB，且快照/提交耗时均在 0.05 ms 量级；**降级为已知运营成本，不启动 ADR-0018/B3 结构改造**。若未来需要压缩，优先方向仍是“按需历史/结构共享”，但 `V3CommitRecord.Zones` 语义变化需走 ADR-0015。
- **关于“事实可推导”**：当前公开提交记录的 `Facts` 是 Kind 字符串列表，Core 内部的类型化事实也并未承诺是完整增量日志；`ReplayDeterminismTests` 证明的是“同一命令序列 + 时钟推进可确定性重放”，不等于现有历史缓冲可零成本省略。当前保留 256 条点-时快照仍是读取时的性能缓存，而不是规则必需；在 200 Jar 包线下接受该成本。

## 7. B2 实施验收（ADR-0019）

- 测试先行：新增 `JarIdentityOwnershipTests` 先构建失败（`World.TryGetJar` 不存在），实现后 3 项通过。
- Core：`World.TryGetJar`（含已卸载工作台）与 `Zone`/`Workbench` 本地索引；Runtime 删除 Jar 镜像与字符串对账，`ExecutionId → handle` 改为 O(1) 字典。
- 回归：Debug 639 用例全通过（10.98 s），Release 639 用例全通过（11.59 s）；构建 0 警告 0 错误；公开面未变。

## 8. B0 收尾与 B5（R4）包线内评估（2026-12-15）

- **B0 收尾（纯文档）**：给 13 份既有 ADR（0001、0005–0016）头部追加「两轴注记（2026-12-15，按 ADR-0017）」，把原标签映射为决策状态 / 实现状态；原状态行、历史结论与批准状态均未改写。README 阅读规则补第 6 条说明注记口径。映射中 0006–0009、0016 为「决策状态=待评审，实现状态=已完成」（转正仍待用户）；0001/0005/0010/0011/0012/0014/0015 为「已批准/已完成」；0013 为「已批准/不适用（范围决策）」。
- **B5 / R4 重评（探针同目录临时工程 v3probe-b5，不入库）**：200 Jar、2 台默认容量工作台、Resource 容量 512。
  - 真实命令：AddJar 中位 0.070 ms（max 13.4 ms 含首次 JIT）；`PreviewOrder`（1–8 件可行）中位 0.19–0.27 ms；`StartOrder + RunUntilIdle(64)`（1 件）中位 0.78 ms（max 52 ms 首次 JIT），后续稳定在毫秒内。
  - 排队：读请求排在真实 1 件执行后中位 0.42 ms、max 3.95 ms；此前 P-06 的 402 ms 来自人工 400 ms 命令。
- **结论**：R4 在已确认包线内不构成实际风险。单 owner 串行是确定性/线程亲和契约，不应为默认场景改成并发或异步链路；`V3SessionDispatcher.InvokeAsync` 只能释放 ASP.NET 线程、不能消除读排队；只读缓存会引入新鲜度语义。故 B5 **不改造**，在 docs/07 记录操作约束（长操作拆批/移出请求线程）与 256 条提交快照的约 13.7 MB/会话内存预算；若产品形态转为远程多用户或长时间自动仿真再另开宿主 ADR。

## 9. B6 实施验收（ADR-0023，2026-12-15）

- 先加 `GoldenTraceTests`（2 项）锁定重构前基线：Scenario1 移动/交付链、Scenario2 工作台 Fill 队列 + 交付；断言提交（CommitId/Transition/ExecutionId/Version/Facts/区数/移动数）与执行事件（Sequence/Kind/ActionIndex/Stage/Cost/StepStatus/StepChecks/Description）逐字节一致，重构后原样通过。
- 测试先行：`OrderPlanPreviewTests`（3 项）先构建失败（缺 `OrderPlanPreview`），实现后通过；验证预览不建执行/不改版本与会话修订、重复预览一致、Core 规划结果只读且可创建一次执行、Runtime 投影不再接收 `Execution`、`Execution` 不再暴露预览成员。
- 实现：新增 `Core/Solving/OrderPlanPreview.cs`；`Execution` 构造接收 `ExecutionResourceBindings` 且移除预览属性；`World` 分 4 个 partial 文件（World 334 / Commands 610 / MovementChannels 218 / Transitions 431），`Execution` 分 4 个（331 / Actions 291 / Operations 431 / Observation 149）；无行为改动。
- 回归：Debug/Release 构建 0 警告 0 错误；Debug 646 全绿（11.9s）、Release 646 全绿（9.9s）；公开面 `1.0.0-preview.23` 不变。
- 未做（列为后续可选）：带 World 反向引用的协调者对象化、`MovementChannelProcessor` 执行/事实构造拆分。

## 10. B7 与 B3 实施验收（ADR-0022 / ADR-0018，2026-12-15）

- **评审通过**：用户确认“事实已经存在，评审应该通过”，ADR-0006、0007、0008、0009、0016 状态更新为「已批准」（实现状态：已完成）；其余旧标签保持不变。
- **B7（ADR-0022，前置条件单一来源）**：新增 `Domain/PhysicalRules`（`RouteBoundaryLimits` / `CanAcceptJar` / `CheckJarMove` / `HasLiquidCapacity` / `CanAcceptLiquid`）；`ModelWorld.From`、`Zone.CanAcceptJar` / `Zone.CanAcceptLiquid`、`Zone.CheckTransferJarTo`、`MovementChannelProcessor.CheckJar` 与液体批次判定接入统一原语；各阶段拒绝码与消息保持不变。测试先行：`PhysicalRuleSourceTests`（4 项）先编译失败（缺 `PhysicalRules`）后通过。
- **B3（ADR-0018，提交快照结构共享）**：Core 新增 `WorldResourceSnapshotCache`（按区版本/装配代次/工作台/队列版本复用 `ZoneResourceSnapshot`）；Runtime 新增 `V3CommitSnapshotCache`（复用未变化 `V3ZoneSnapshot`、工作台快照、按 jar 状态复用 `V3JarSnapshot` 并裁剪缓存）；`V3CommitRecord` 可观察语义不变。测试先行：`CommitSnapshotSharingTests`（4 项）先全部失败后通过。未做延迟投影（保留 B4 提交时投影失败报告语义）与字节预算淘汰（会改 `GetCommits` 契约，需 ADR-0015）。
- **内存复测**：200 Jar 起始、连续 256 次 AddJar，256 条提交保留约 **1.1 MB**（约 3.8 KB/条）；优化前同量级未共享投影约 54 KB/条。`AddJar` 中位约 0.13 ms（Release 探针）。
- **回归**：Debug/Release 构建 0 警告 0 错误；Debug 654 全绿（11.8s），Release 654 全绿（10.0s）；golden trace 逐字节一致；公开面 `1.0.0-preview.23` 不变。
