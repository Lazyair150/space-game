# JarSystem V3

一台**资源转化机器**：把原始态资源按固定规则消耗、转化为指定形态的产物。

机器本体固定——四个区（Resource / Main / Secondary / Order）、A/B 两条路线、
Fill / Drain / Reshape 三种原子操作、一只 Jar 一次操作、每个工作台一条 FIFO 队列。
可换的是参数：容量、形状集、液性集、初始资源。

## 文档

全部文档在 [`docs/`](docs/README.md)，只描述当前代码事实：

| 文档 | 内容 |
|---|---|
| [01 概念与术语](docs/01-概念与术语.md) | 世界、区、Jar、形状、液性、工作台、订单、执行、供给各自负责什么 |
| [02 架构与分层](docs/02-架构与分层.md) | 四层、依赖方向、公开面治理 |
| [03 三层契约](docs/03-三层契约.md) | 物理 / 过程 / 投影契约、提交流水线、失败语义 |
| [04 求解与执行](docs/04-求解与执行.md) | 规则空间 → 数量求解 → 路径物化 → 计划 → 执行事件 |
| [05 对外 API](docs/05-对外API.md) | `V3WorldSession` 全部成员、DTO、错误码、版本治理 |
| [06 宿主接入与语义化适配](docs/06-宿主接入与语义化适配.md) | 在自己的项目里怎么用；形状/工作台/订单能否换成自己的语义 |
| [07 运行与运维](docs/07-运行与运维.md) | `run.bat`、Web 控制台、HTTP 路由、故障排查 |

设计决策与被废止的旧结论在 [`docs/architecture/`](docs/architecture/)（ADR + 替代登记表）。
图在 [`docs/diagrams/`](docs/diagrams/)（PlantUML）。

## 目录

```text
v3/
  run.bat                       构建 + 启动 Web 控制台 + 打开浏览器
  JarSystem.V3.slnx             独立解决方案
  Directory.Build.props         隔离的构建属性（警告即错误）
  src/JarSystem.V3.Contracts/   稳定身份、DTO、命令结果、错误码、API 版本（零依赖）
  src/JarSystem.V3.Core/        领域核心（零依赖、无线程/时钟/UI）
  src/JarSystem.V3.Runtime/     会话门面、身份映射、命令与只读投影
  src/JarSystem.V3.Web/         HTTP 宿主 + wwwroot 控制台 + 供给引擎
  samples/JarSystem.V3.HostSample/  最小接入示例
  tests/JarSystem.V3.Tests/     可执行测试
  docs/                         文档
```

## 快速开始

```bat
cd v3
run.bat                 :: 构建 + 启动 Web 控制台 + 打开浏览器
run.bat --no-build      :: 复用已有 Release 输出
run.bat --no-open       :: 不打开浏览器
```

控制台地址固定 `http://127.0.0.1:5080`。

构建与测试：

```bash
cd v3
dotnet build JarSystem.V3.slnx -v q --nologo
cd tests/JarSystem.V3.Tests/bin/Debug/net10.0
dotnet JarSystem.V3.Tests.dll
```

作为库接入：

```csharp
using JarSystem.V3.Contracts;
using JarSystem.V3.Runtime;

using var world = V3WorldSession.Create(new V3WorldOptions(MainWorkbench: workbench));
world.AddJar(V3ResourceAddress.InZone(V3Zone.Resource), new V3JarType("圆", V3Liquid.Empty), out var jarId);
world.StartOrder(new V3OrderRequest(V3OrderType.A, counts), out var handle);
world.RunUntilIdle(32);
```

完整示例见 `samples/JarSystem.V3.HostSample/Program.cs`。

## 独立性

- `Contracts` 与 `Core` 不引用任何 NuGet 包，也不引用本仓库其它工程。
- `Web` 只引用 `Contracts` + `Runtime`；`Runtime` 是唯一承载 `Core` 的层。
- 失败不是硬编码事件：世界只报告"放进了多少、剩下多少"，由过程与观察者判断结果。
- 失败不回滚，资源停在半成品态；计划是预测，执行事件才是事实。
