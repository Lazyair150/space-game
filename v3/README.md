# JarSystem V3

第三代设计/实现的独立目录。它不引用 `src/JarSystem.Core`（V1/V2）的任何代码、契约、
回放资产或测试；旧的 `JarSystem.slnx` 与 `重构报告\verify.bat` 也不覆盖这里。

## 文档

- [开工指导](docs/00-开工指导.md)：设计理念、目标、阅读顺序、里程碑、不可让步规则。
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
- [订单库](docs/14-订单库.md)：订单模板模型、三分法/形状归属/八条入库校验与六张示例；M21 实现映射。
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
- [V3 最终验收报告](docs/V3-Final-Acceptance-Report.md)：收尾范围、A01–A31 审计、R-01..R-08 任务、230/230 测试与 Web 闭环证据、差异与风险、阶段门结论。
- [工作台个体与区域装配演进设计](docs/24-工作台个体与区域装配演进设计.md)：Workbench 个体身份、规格属性、Main/Secondary 区域职能、装配/卸载与变化通知的设计研究（当前仅为讨论稿）。

## 最终交付与宿主 API 工作流

当前最终交付工作分支：`v3/final-delivery`，基线为 `v3/workbench-instance-evolution` 的 P1 提交。

- [32 最终交付总计划](docs/32-V3最终交付总计划.md)
- [33 未完成工作总清单](docs/33-V3未完成工作总清单.md)
- [34 宿主接入与 API 设计](docs/34-V3宿主接入与API设计.md)
- [35 最终验收矩阵](docs/35-V3最终验收矩阵.md)
- [36 实施日志](docs/36-V3实施日志.md)
- [37 后续开发交接指南](docs/37-V3后续开发交接指南.md)
- [38 公开 API 使用手册](docs/38-V3公开API使用手册.md)
- [Design Note 0003：宿主 Runtime 与公开 API 边界](docs/architecture/design-note-0003-host-runtime-api-boundary.md)

新增项目：
- `src/JarSystem.V3.Contracts/`：宿主稳定 ID、命令结果、DTO 和版本。
- `src/JarSystem.V3.Runtime/`：`V3WorldSession` 生命周期、命令 Facade、快照与状态变化通知。
- `samples/JarSystem.V3.HostSample/`：只引用 Runtime 的独立 .NET 宿主示例。

独立宿主示例运行命令：

```powershell
dotnet run --project v3/samples/JarSystem.V3.HostSample/JarSystem.V3.HostSample.csproj -c Release
```

## 目录

```text
v3/
  docs/                         设计、思考、推进文档
  src/JarSystem.V3.Core/        领域核心（无外部包、无引擎/UI）
  src/JarSystem.V3.Contracts/   宿主公开契约、稳定 ID 与 DTO
  src/JarSystem.V3.Runtime/     宿主运行时 Facade 与 Session 生命周期
  src/JarSystem.V3.Web/         Web 演示宿主
  samples/JarSystem.V3.HostSample/  独立 .NET 宿主示例
  tests/JarSystem.V3.Tests/     xUnit v3 测试（可执行）
  Directory.Build.props         隔离根目录构建属性
  JarSystem.V3.slnx             独立解决方案
```

## 快速开始

先运行根目录 `run.bat`（构建、启动 Web、打开浏览器）；或手动：

```bat
dotnet build v3\JarSystem.V3.slnx -c Release
dotnet run --project v3\tests\JarSystem.V3.Tests\JarSystem.V3.Tests.csproj -c Release --no-build
```

xUnit v3 的测试项目本身就是可执行程序；`dotnet run` 是这里的标准测试入口。

Web 检视台：`dotnet run --project v3\src\JarSystem.V3.Web\JarSystem.V3.Web.csproj -c Release`，打开 <http://127.0.0.1:5080>；它直接运行 Core，不是 JS 重写。根目录 `run.bat` 会构建、启动并打开浏览器。

## 独立性

- 核心项目不引用任何 NuGet 包，也不引用旧版本的任何项目。
- 所有容量、形状集、液性集、路线都是世界配置的一部分，不写死在世界类里。
- 失败不是硬编码事件：世界只报告“放进了多少、剩下多少”，由事务/观察者判断结果。

## 当前状态

- 原有 M0–M23、事件模型和 Workbench P1 是当前交付工作的领域基线；相关历史报告中的测试总数是当时的记录，不代表最终交付分支的最新测试总数。
- 最终交付工作流以 `docs/32` 至 `docs/38` 为入口；任务状态以 `docs/33`、验收证据以 `docs/35`、实际变更以 `docs/36` 为准。
- 首轮规则收敛已修复跨区域资源转移提交边界、普通拒绝消耗 CommitId、运行期订单阴阳混装三项问题。
- 已新增 Contracts / Runtime 项目与 `V3WorldSession`，提供 Session 生命周期、稳定句柄、资源命令、订单启动、显式 Scheduler 推进、快照和状态变化通知。
- 已新增只直接引用 Runtime 的独立宿主示例及 HostIdentityRegistry；最新 CI run 47642084733（验证提交 6082b009b82e01b6debb7381fa6a4f63093082b7）Release Build 为 0 warnings / 0 errors，368/368 tests，HostSample 实际运行成功（Delivered=1/1）并输出宿主业务键映射。Windows 本地运行记录 350/350 是较早的一次独立记录，详见 docs/36。
- 仍未完成：GODOT-001 Godot 宿主适配器（P1）、Web 公开 API 迁移（P2）、宿主侧命令日志重放示例和正式 1.0.0 发布审查。ReplayDeterminismTests 已验证固定命令脚本重建后的规则状态等价，但不等于已提供生产存档系统。持久化边界、tick 时间、API 版本治理与固定四位置模型由 docs/39–44 决策；当前 API 版本为 1.0.0-preview.2。Web 仍直接引用 Core。


- [Design Note 0004：V3 当前交付范围保留固定四位置模型](docs/architecture/design-note-0004-fixed-four-zone-model.md)


## 当前决策记录（2026-12-06）

- [39 Workbench 提交观察身份](docs/39-ADR-提交观察中的Workbench身份.md)
- [40 固定四位置模型边界](docs/40-ADR-固定四位置模型边界.md)
- [41 持久化范围决策](docs/41-ADR-持久化范围决策.md)
- [42 游戏时间适配](docs/42-ADR-游戏时间适配.md)
- [43 API 版本治理](docs/43-ADR-API版本治理.md)
- [44 Web 投影跟进](docs/44-设计说明-Web投影跟进.md)
