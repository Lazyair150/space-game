# V3 模块边界与“仅核心业务”独立运转审计

- 日期：2026-12-15
- 性质：只读源码/项目引用核对，不改代码。
- 问题：未来若只需要 V3 的核心业务，能否脱离当前部分模块独立运转？哪些模块是产品核心，哪些只是构建/验证/演示辅助？

## 1. 程序集依赖矩阵（以 csproj 为准）

| 程序集 | 引用的 V3 程序集 | 被谁引用 | 角色 |
|---|---|---|---|
| `JarSystem.V3.Contracts` | 无（零依赖） | Runtime、Web、Tests | 对外数据语言与 DTO / 枚举；稳定契约面（52 公开类型） |
| `JarSystem.V3.Core` | 无（零依赖） | Runtime、Tests | 世界本体、提交、订单求解与执行（94 个公开类型，待 B1 讨论收紧） |
| `JarSystem.V3.Runtime` | Contracts、Core | Web、HostSample、Tests | 会话门面与投影：唯一公开类型 `V3WorldSession`，翻译公开句柄/快照/事件 |
| `JarSystem.V3.Web` | Contracts、Runtime | Tests | 演示宿主：ASP.NET HTTP（38 条路由）+ 控制台静态页 + 演示供给/仿真器 |
| `samples/JarSystem.V3.HostSample` | Runtime（传递获得 Contracts） | 无 | 最小接入示例，不参与运行 |
| `tests/JarSystem.V3.Tests` | Core、Contracts、Runtime、Web | 无 | 验证框架，不参与运行 |

反向核对：Core / Contracts / Runtime 的 csproj 与源码均不引用 Web、samples、tests；Runtime 也无对 Web 的引用（只有 IVT 给 Web/Tests）。

## 2. 分类：哪些是核心业务，哪些是辅助

### 必须的核心运行链

- **Core**：V3 本体（四区、容量/占位、移动通道、规则求解、执行状态机、提交管线）。零依赖，可直接运行。
- **Contracts**：宿主与 V3 之间唯一数据语言。只有外部宿主通过 Runtime 接入时才需要；直接用 Core 时不需要。
- **Runtime**：唯一的稳定宿主门面（`V3WorldSession`）。它不包含领域规则，但当前承担线程约束、命令结果映射、快照/事件投影与公开句柄翻译，是产品化接入的必需层。

**最小业务运行集 = Core + Runtime + Contracts**（取决于交付边界，见第 4 节）。

### 宿主演示与验证辅助（非核心）

| 模块 | 性质 | 证据 |
|---|---|---|
| `JarSystem.V3.Web` 全部 | 演示宿主/控制台，可替换或直接不部署 | 3126 行（其中 `app.js` 1211、`ResourceSupplyEngine` 510、`V3SessionDispatcher` 246、`WorldSimulationRunner` 127 等），只依赖 Contracts/Runtime |
| `ResourceSupplyEngine` | Web 示例的资源供给模拟（滚动生成/消耗），不是 Core 规则 | 仅 Web 及 `ResourceSupplyEngineTests` 使用 |
| `WorldSimulationRunner` | Web 的后台连续 tick 宿主循环 | `Program.cs` 注册为 HostedService，Core/Runtime 不感知 |
| `wwwroot/*`、`WebApiContracts`、各 Endpoints | 浏览器控制台与 HTTP 适配 | 不参与领域逻辑 |
| `samples/JarSystem.V3.HostSample` | 接入示例 | csproj 只引用 Runtime；其 `HostIdentityRegistry` 仅示例宿主自己的映射 |
| `tests/JarSystem.V3.Tests` | 验证框架 | 独立测试工程，生产程序集不依赖它 |

### 编译进生产程序集、但带验证/示例性质的部分

- **Core 内的 `ModelFeasibilityMatcher.cs`（412 行）**：旧的逐副本匹配器。生产路径（`Execution` / `Monitor` → `ModelPlanner.FindBestMatchingPath`）走数量求解器；Matcher 只被 `ModelPlanner` 的两个 internal Legacy 方法和差分测试引用，作为独立差分基准保留（docs/02“只在测试中使用的生产代码”）。
- **Core 内的 `OrderLibrary.cs`（434 行）**：9 个示例订单模板，供测试/求解器压力回归；宿主应定义自己的订单。
- 这两类不是“产品必须业务”，但当前**编译在 Core 程序集内**，且被现有差分测试依赖，不能直接删除；若要“只带核心业务”的极小 Core，可把它们迁到独立测试支持程序集/可选包，测试改引用即可。它们目前也贡献了 Core 的公开类型数。

## 3. 分场景的“脱离”结论

1. **只去掉 Web / 控制台 / samples / tests**：完全可以。Core、Contracts、Runtime 均不引用它们；换成自己的宿主（或 `HostSample` 模式）即可运行。这是当前架构已经满足的隔离。
2. **连 Runtime 也去掉，只用 Core**：技术上可以，Core 零依赖、没有外部引用；现有 Core 测试直接构造 `World` + `WorldScheduler` 即证明其可独立运行。但代价是宿主直接依赖 Core 的 94 个公开类型，失去 `V3WorldSession` 提供的公开 DTO、版本治理、线程/重入约束与投影一致性。
3. **只留 Contracts+Runtime？**：不行，Runtime 依赖 Core 的领域状态与求解器，Core 是业务本体。
4. **只留 Core+Contracts？**：Core 不引用 Contracts；如果不需要 Runtime 的会话门面，Contracts 只是宿主自己的数据语言选择，非必需。

## 4. 对 B1（ADR-0021 Core 公开面收紧）的含义

现计划 B1 把 Core 的全部类型改为 `internal`，只保留 Runtime 为对外入口。这会把上面的第 2 种场景（宿主直接引用 Core 独立运行）**关闭**：外部程序集只能经 Runtime 使用 V3。

因此 B1 前需确认产品交付边界：

- 若产品形态是“以 V3 引擎通过 Runtime 嵌入宿主（Web/游戏/服务）”→ 批准 ADR-0021 的默认方案 A（Core internal，编译期强制边界），不影响“去掉 Web 只留核心业务”。
- 若未来明确需要“发布一个无 Runtime 的 Core 独立库/进程内引擎”→ 应选方案 B（保留经治理的 Core 公开面，把 R5 的治理范围扩展到 Core），不能按 A 一刀切 internal。
