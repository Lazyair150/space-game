# V3 文档

V3 是一台**资源转化机器**：把原始态资源按固定规则消耗、转化为指定形态的产物。
本文档目录只描述**当前代码事实**。设计决策的历史与依据在 [`architecture/`](architecture/)。

## 读什么

| 文档 | 内容 |
|---|---|
| [01 概念与术语](01-概念与术语.md) | 世界、区、槽位、Jar、形状、液性、工作台、订单、执行、供给——各自负责什么 |
| [02 架构与分层](02-架构与分层.md) | Contracts / Core / Runtime / Web 四层、依赖方向、公开面治理 |
| [03 三层契约](03-三层契约.md) | 物理契约、过程契约、投影契约；提交流水线；失败语义 |
| [04 求解与执行](04-求解与执行.md) | 规则空间 → 数量求解 → 路径物化 → 计划 → 执行事件 |
| [05 对外 API](05-对外API.md) | `V3WorldSession` 全部成员、DTO、错误码、版本治理 |
| [06 宿主接入与语义化适配](06-宿主接入与语义化适配.md) | 如何在自己的项目里用 V3；形状/工作台/订单能否换成自己的语义 |
| [07 运行与运维](07-运行与运维.md) | `run.bat`、Web 控制台、端口、故障排查 |

图在 [`diagrams/`](diagrams/)（PlantUML）。

## 快速开始

```bash
cd v3
run.bat                    # 构建 + 启动 Web 控制台 + 打开浏览器
run.bat --no-build         # 复用已有 Release 输出
run.bat --no-open          # 不打开浏览器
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

## 文档纪律

- 本目录的每一句话都必须能在 `src/` 或 `tests/` 里找到对应事实。**不写"计划""建议""将来"**。
- 设计取舍与被废止的旧结论只记在 `architecture/` 的 ADR 与 `supersession-register.md`。
- 公开面变更必须同步 `tests/JarSystem.V3.Tests/ApiPublicSurfaceTests.cs` 的快照，并按 [ADR-0015](architecture/adr-0015-api-version-governance.md) 走版本流程。
