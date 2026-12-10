# JarSystem V3

第三代设计/实现的独立目录。它不引用 `src/JarSystem.Core`（V1/V2）的任何代码、契约、
回放资产或测试；旧的 `JarSystem.slnx` 与 `重构报告\verify.bat` 也不覆盖这里。

## 文档

- [开工指导](docs/00-开工指导.md)：设计理念、目标、阅读顺序、里程碑、不可让步规则。
- [项目清理记录](docs/48-V3项目清理记录.md)：当前清理基线、已处理项、保留项与验证边界。
- [架构治理开工指导](docs/53-V3架构治理开工指导.md)：本轮架构审查、缺陷修复、职责收敛与死代码治理总入口。
- [架构审计与风险登记](docs/54-V3架构审计与风险登记.md)：风险假设、源码证据、责任矩阵和状态。
- [架构治理任务与验收计划](docs/55-V3架构治理任务与验收计划.md)：G0–G5 任务、阶段门与验收标准。
- [架构治理实施日志](docs/56-V3架构治理实施日志.md)：每轮实施、测试和剩余风险记录。
- [全仓 C# 词法符号索引](docs/57-V3全仓CSharp词法符号索引.md)：类型/成员候选、定义位置与词法出现信息；清理判决见 54 号风险登记。
- [V3 核心上帝类治理与 run.bat 审计](docs/59-V3核心上帝类治理与run脚本审计.md)：仅覆盖 V3 Core/Runtime/Web 与启动脚本；明确排除 FPS，并记录职责拆分和后续验收。
- [设计文档](docs/01-设计文档.md)：世界拓扑、类型、工作台操作集、直接模型、执行事务、失败与涌现。
- [思考文档](docs/02-思考文档.md)：设计是怎么从“软件系统”走到“一台机器”的，哪些想法被推翻。
- [工程化推进](docs/03-工程化推进.md)：模块、里程碑、测试策略、运行方式、当前状态。
- [实现审计](docs/04-实现审计.md)：职责边界、审计发现与修正、分层与优化。
- [世界模型](docs/05-世界模型.md)：可计算模型、直接状态搜索与执行器。
- [世界基底](docs/06-世界基底.md)：状态、事件、时间、外部世界、位置、液体、事件记录。
- [订单接踵执行](docs/07-订单接踵执行.md)：工作台占用、FIFO 队列、失败路线、执行实例状态机。
- [区域转移接口](docs/08-区域转移接口.md)：区自己接收/传递，一次一件；订单“闸门”是路径上多次单件转移的一个事件。
- [求解器与执行器](docs/09-求解器与执行器.md)：求解器=纯关系、执行器=过程、事件=调用组合。
- [阶段监视器](docs/10-阶段监视器.md)：每步动作前的最小资源要求；检测而非预留。
- [概念原型](docs/11-概念原型.md)：与 Petri 网/规划/运行时验证/MES 的对照。
- [原型本地化](docs/12-原型本地化.md)：原型能改什么、不能改什么。
- [设计回顾](docs/13-设计回顾.md)：初期设计到当前实现的落地/替代/抛弃对照。
- [49-订单库](docs/49-订单库.md)：订单模板模型、三分法/形状归属/八条入库校验与九张示例；M21 实现映射。
- [事件模型规范](docs/14-事件模型规范.md)：规范词汇、基本转移/领域事件、原子性、Cost/Step/调度轮次、不变量。
- [事件模型实现审计](docs/15-事件模型实现审计.md)：对照代码与测试的 E1/E2 审计、缺口与修复记录。
- [世界状态权威与修改事务设计](docs/16-世界状态权威与修改事务设计.md)：World 命令入口、Primitive Transition、Seal 与重入。
- [领域事件与执行生命周期设计](docs/17-领域事件与执行生命周期设计.md)：三层语义、计数、生命周期与终态清理。
- [世界调度与外部变更设计](docs/18-世界调度与外部变更设计.md)：调度只协调、阻塞诊断、确定性 Trace。
- [事件观察与故障边界设计](docs/19-事件观察与故障边界设计.md)：局部事件记录、DTO 深复制、观察者隔离。
- [V3事件模型实施与验收计划](docs/20-V3事件模型实施与验收计划.md)：Phase A–G 的顺序、证据与验收口径。
- [事件模型事实基线与差异表](docs/21-事件模型事实基线与差异表.md)：Phase A 状态所有权、入口分类、生产调用点与 WSA 验收映射。
- [Primitive Transition 统一契约设计与审计](docs/22-Primitive-Transition统一契约设计与源码差异审计.md)：E2-H/E2-I/E2-J 提交边界、编号提交语义、结果模型、迁移阶段与测试矩阵；Stage 1–5 + Lock 边界已实施。
- [Web 语义运行可视化](docs/23-Web语义运行可视化.md)：世界版本、调度器结果、完整事件载荷、事件检查器与回放边界。
- [ADR-0001](docs/architecture/adr-0001-post-commit-readonly-observation.md)：提交后只读世界观察的独立设计；Stage 1 Core 内部原型已实现，公开 API 暂不发布。
- [Design Note 0001](docs/architecture/design-note-0001-post-commit-observation.md)：提交后只读观察的契约、快照完整性、异常/重入边界、Stage 1 实现与验证。
- [Audit 0002](docs/architecture/audit-0002-state-write-boundaries.md)：V3 状态写入边界清单；World 门面、Execution 公开入口、Zone/Workbench/Queue internal 写面与 P0 旁路。
- [Design Note 0003](docs/architecture/design-note-0003-multi-liquid-resource-inventory.md)：Core 普通 Resource Zone 的 Yin/Yang 并存库存、逐液种预留与提交快照；Core 已实现，FPS 角色层另有单液体槽约束。
- [Design Note 0004](docs/architecture/design-note-0004-fixed-four-zone-model.md)：固定四位置模型与 Workbench 实例身份边界。
- [Design Note 0005](docs/architecture/design-note-0005-host-runtime-api-boundary.md)：宿主 Runtime、Contracts 与稳定 API 边界。
- [V3 最终验收报告](docs/V3-Final-Acceptance-Report.md)：收尾范围、A01–A31 审计、R-01..R-08 任务、230/230 测试与 Web 闭环证据、差异与风险、阶段门结论。
- [工作台个体与区域装配演进设计](docs/24-工作台个体与区域装配演进设计.md)：Workbench 个体身份、规格属性、Main/Secondary 区域职能、装配/卸载与变化通知的设计研究；实施审计与最终约束见 25–31。

## 目录

```text
v3/
  docs/                         设计、思考、推进文档
  src/JarSystem.V3.Core/        领域核心（无外部包、无引擎/UI/线程/时钟）
  src/JarSystem.V3.Contracts/   稳定外部身份、DTO、命令结果与错误契约
  src/JarSystem.V3.Runtime/     Core 宿主门面、身份映射、命令与只读投影
  src/JarSystem.V3.Web/         Web Host（HTTP API + wwwroot 单页 + 供给模拟）
  samples/JarSystem.V3.HostSample/ Runtime 外部宿主接入示例
  tests/JarSystem.V3.Tests/     Core/Runtime/Web 集成测试（可执行）
  Directory.Build.props         隔离根目录构建属性
  JarSystem.V3.slnx             独立解决方案
```

## 快速开始

从仓库根目录运行 `v3\run.bat`（构建、启动 Web、打开浏览器）；或手动：

```bat
dotnet build v3\JarSystem.V3.slnx -c Release
dotnet run --project v3\tests\JarSystem.V3.Tests\JarSystem.V3.Tests.csproj -c Release --no-build
```

xUnit v3 的测试项目本身就是可执行程序；`dotnet run` 是这里的标准测试入口。

Web 检视台：`dotnet run --project v3\src\JarSystem.V3.Web\JarSystem.V3.Web.csproj -c Release`，打开 <http://127.0.0.1:5080>；它通过 Contracts / Runtime 门面访问 Core，不是 JS 重写。`v3\run.bat` 会构建、启动并打开浏览器。

## 独立性

- 核心项目不引用任何 NuGet 包，也不引用旧版本的任何项目。
- 四区拓扑与 A/B 路线是机器固定规则；形状集、液性集、容量和初始资源是世界配置，不写死在世界类里。
- 失败不是硬编码事件：世界只报告“放进了多少、剩下多少”，由事务/观察者判断结果。

## 当前状态

- M0–M23.2 已落地；当前分支最近一次 V3 Core CI 与 FPS World V3 Integration 均通过。测试数量以当前 CI 报告为准，不沿用历史快照数字。
- C 阶段 Phase 1（提交契约：CommitIdentity/CommitEnvelope/Fact、Gate/Lock/Deliver 的 Check→Apply 拆分、故障门）已实现，见 `docs/architecture/c-phase-implementation-log.md`；设计基线见 `design-note-0002` 与 `review-0002-c-phase-acceptance-baseline.md`。
- 执行领域直接消费 `ModelPlan`（配方层已删除）；工作台 FIFO 队列（M9）、`Execution.Step()`（M10）、`WorldScheduler` 多执行接踵（M11）、逐 jar/液体事件记录与散装液预留（M12）、监视器计划缓存（M13）、区单件转移替代阀门（M14）、阶段检查器（M15）、事件身份/不变式（M16）、按区版本与路径依赖（M17）、增量状态流（M18）、订单生命周期（M19）、后续闸门液体跨区预留（M20）已实现。
- 订单库（M21）：`OrderLibrary` 提供三分法、充液罐优先定形状、并列顺序优先、1–3/4–6/7–9 等级与八条入库校验；`/api/catalog` 与页面“订单模板”页签可查看/填入 9 张模板。
- 事件模型 E2-A..J 已落地：World 是唯一运行期命令入口，`WorldCommandResult` 提供结构化拒绝；`Seal()`/Bootstrap 入口分离并拒绝孤儿预留/未取结果；观察回调中的 World 命令与 Execution 写操作被拒绝；`Execution.StepCount/EventCount` 只做局部计数；`WorldTransitionScope`/`RunTransition` 让 Lock/Abort/Deliver/Gate 对每个 changed zone 只通知一次；`NextExecutionId` 拆为只读 `PeekNextExecutionId` 与提交时 `CommitExecutionId`，在 `Execution.Lock` 预检后取候选值、成功提交才推进（预检失败/写入异常不消耗编号、不写世界）；`WorldMonitor.TryStart` 已删除。
- 当前资源命令（Jar/Liquid Add/Remove/Transfer，包括 Workbench 身份寻址入口）统一经过 `World.RunTransition`，每次成功提交都有 CommitId 与提交后快照；旧的单区 `Execute` 写路径已移除。普通 Resource Zone 已支持多液种库存与按液种预留/转移/移除，容量按液体总量共享。拒绝原因细分仍有改进空间。
- 多液种 Resource 规则已进入 Core：普通 Resource Zone、`ModelState`、`ModelPlanner` 支持 Yin/Yang 分别计数、预留和规划；容量按液体总量共享。尚未完成的是 Route B 中不同液性 Main/Secondary 的双液流分配与组合验证，不得把这一差距描述为 Core 仍只有单液种库存。
- 提交后观察（M23.2）：`World.ObserveCommits(Action<WorldCommitRecord>)` 是公开只读 API，发布 WorldId、CommitId、Transition、ExecutionId、ChangedZones、Facts 与提交后资源快照；回调同步、异常隔离、回调期间拒绝重入写命令。它不持久化、不提供恢复/回滚，也不是 Event Sourcing。
- Web 语义可视化（M23.2）：每次成功 World Commit 都生成独立帧，World 快照取自该次提交完成后的真实状态；QueueExecute 携带对应 ExecutionId，Delivered 事件保留实际交付 Jar 类型。上一步/下一步/自动播放只移动只读观察游标，不改变 World，不倒退世界时间。边界见 `23`。
- Web 检视台可直接运行：见上。


## V3 最终交付与公开宿主 API

最终交付实现从 `v3/final-delivery` 合入当前事件模型分支；其实现边界与验收状态以 25–46 号文档及当前源代码/CI 为依据。

- [32 最终交付总计划](docs/32-V3最终交付总计划.md)
- [33 未完成工作总清单](docs/33-V3未完成工作总清单.md)
- [34 宿主接入与 API 设计](docs/34-V3宿主接入与API设计.md)
- [35 最终验收矩阵](docs/35-V3最终验收矩阵.md)
- [36 实施日志](docs/36-V3实施日志.md)
- [37 后续开发交接指南](docs/37-V3后续开发交接指南.md)
- [38 公开 API 使用手册](docs/38-V3公开API使用手册.md)
- [39–45 ADR、设计说明与最终交付验收报告]
- [25–31 V3 规则世界、动态 Workbench 装配、槽位合同与一等公民审计]
- [46 只读订单预览 API 设计](docs/46-V3只读订单预览API设计.md)：Preview 与 Start 共用启动前只读预检；定义可行性、计划摘要、液体成本字段和无副作用验收。
- [51 V3 可视化操作台重新设计](docs/51-V3可视化操作台重新设计.md)：以 Contracts / Runtime 为唯一宿主边界，重新规划世界、工作台、资源、订单预览、执行、调度、提交观察与 API 诊断工作区；明确现有接口缺口与实施阶段。
- [52 V3 资源生产与持续供给模型](docs/52-V3资源生产与持续供给模型.md)：为 Jar / Liquid 定义上游 Producer、离散生产速率、输出缓冲、交付吞吐、来源追踪与 SimulationCycle，并明确与 Runtime Scheduler 的边界。
- [47 当前开工指导](docs/47-开工指导-三层契约落实与系统修正.md)：待评审的三层契约落实计划；它不是已批准的代码改动授权。
- `src/JarSystem.V3.Contracts/`：稳定 ID、命令结果、DTO 与 API 版本。
- `src/JarSystem.V3.Runtime/`：`V3WorldSession` 会话门面、命令、快照、推进和状态通知。
- `samples/JarSystem.V3.HostSample/`：只引用 Runtime 的独立宿主示例。

注意：Godot Host Adapter 尚未实现；HostSample 证明的是 .NET Runtime 宿主接入闭环，不等于 Godot 已完成接入。Web 项目只直接引用 Contracts 与 Runtime；Core 由 Runtime 承载。Web 的 HTTP/UI/供给模拟属于宿主层，不直接依赖 Core。
