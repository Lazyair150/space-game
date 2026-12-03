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

## 目录

```text
v3/
  docs/                         设计、思考、推进文档
  src/JarSystem.V3.Core/        领域核心（无外部包、无引擎/UI/线程/时钟）
  src/JarSystem.V3.Web/         演示前端（最小 API + wwwroot 单页）
  tests/JarSystem.V3.Tests/     xUnit v3 测试（可执行）
  Directory.Build.props         隔离根目录构建属性
  JarSystem.V3.slnx             独立解决方案
```

## 快速开始

先运行根目录 `run.bat`（构建、启动 Web、打开浏览器）；或手动：

```bat
dotnet build v3\JarSystem.V3.slnx -c Release
dotnet run --project v3\tests\JarSystem.V3.Tests\JarSystem.V3.Tests.csproj -c Release
```

xUnit v3 的测试项目本身就是可执行程序；`dotnet run` 是这里的标准测试入口。

Web 检视台：`dotnet run --project v3\\src\\JarSystem.V3.Web\\JarSystem.V3.Web.csproj -c Release`，打开 <http://127.0.0.1:5080>；它直接运行 Core，不是 JS 重写。根目录 `run.bat` 会构建、启动并打开浏览器。

## 独立性

- 核心项目不引用任何 NuGet 包，也不引用旧版本的任何项目。
- 所有容量、形状集、液性集、路线都是世界配置的一部分，不写死在世界类里。
- 失败不是硬编码事件：世界只报告“放进了多少、剩下多少”，由事务/观察者判断结果。

## 当前状态

- M0–M14 完成；66 个 xUnit v3 facts 全过；Release 构建 0 warning。
- 执行领域直接消费 `ModelPlan`（配方层已删除）；工作台 FIFO 队列（M9）、`Execution.Step()`（M10）、`WorldScheduler` 多执行接踵（M11）、逐 jar/液体事件记录与散装液预留（M12）、区单件转移替代阀门（M14）已实现；M13 监视器缓存未做。
- Web 检视台可直接运行：见上。
