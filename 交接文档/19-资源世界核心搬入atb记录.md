# 19 资源世界核心搬入 atb 记录（2026-12-19）

> 性质：实施记录。用户 2026-12-19 指示：“不需要去改动 v3 项目中的内容了，重点是搬运和适配 atb，注意不要被原本项目中因为 web 的模式而添加的各种辅助模块给加入，需要的是核心，而这就是必须要做的”。

## 1. 背景与目标

- web+v3 的验证任务已经完成（验证一套完整资源世界能合理运转）。
- 当前仓库结构会诱导 AI 继续使用 `v3/` 的 Web 交互模式（HTTP 宿主/控制台/供给引擎），而不是把已验证系统提取进 atb。
- 目标：v3 核心搬入 atb 本体，atb 自包含（不再依赖 `v3/` 目录）；`v3/` 一字不改，退为已验证原型与参考。

## 2. 搬入与排除

搬入（整份复制，命名空间 `JarSystem.V3` → `AtbDuel.ResourceWorld`，csproj 同步改名）：

| 来源 (`v3/`) | 落点 (`atb-demo/next/`) | 规模 |
|---|---|---|
| `src/JarSystem.V3.Contracts` | `src/AtbDuel.ResourceWorld.Contracts` | 1 `.cs` |
| `src/JarSystem.V3.Core` | `src/AtbDuel.ResourceWorld.Core` | 83 `.cs` |
| `src/JarSystem.V3.Runtime` | `src/AtbDuel.ResourceWorld.Runtime` | 8 `.cs` |
| `tests/JarSystem.V3.Tests` | `tests/AtbDuel.ResourceWorld.Tests` | 74 `.cs` / 617 Facts |

排除（因 web 模式而存在的辅助层，未搬）：

- 整个 `JarSystem.V3.Web`：`Program.cs`、`V3*Endpoints`、`WebApiContracts`、`V3SessionDispatcher`、`ResourceSupplyEngine`、`WorldSimulationRunner`、`V3HostLimits`、`wwwroot/`（控制台页面）。
- 6 个 web 相关测试文件：`ResourceSupplyEngineTests`、`SupplyHostContractTests`、`WebConsoleContractTests`、`WebHostLimitTests`、`WebLauncherContractTests`、`WebProjectionTests`。
- `V3PublicApiBoundaryTests` 保留，但去掉 Web 断言（改为只校验内嵌三层依赖方向：Contracts/Core 无引用、Runtime 仅引 Contracts+Core）。
- Runtime 的 `InternalsVisibleTo` 去掉 Web 程序集；Core 的 IVT 随改名指向 `AtbDuel.ResourceWorld.Tests`/`.Runtime`。

## 3. atb 侧接线

- `src/AtbDuel.V3Integration/AtbDuel.V3Integration.csproj`：v3 路径引用 → `..\AtbDuel.ResourceWorld.Runtime\...`；`V3DomainBackend.cs`/`V3IntegrationCompatibility.cs` 的 using 改 `AtbDuel.ResourceWorld.Contracts/.Runtime`。版本 pin 数值 `1.0.0-preview.24` 不变，现在指向内嵌 `AtbDuel.ResourceWorld.Contracts.V3ApiVersion`。
- `tests/AtbDuel.V3Compatibility.Tests`：改用内嵌 Contracts/Runtime 引用与命名空间（16 Facts 全绿）。
- `tests/AtbDuel.Architecture.Tests/DependencyDirectionTests.cs`：`Allowed` 表登记 `AtbDuel.ResourceWorld.{Contracts,Core,Runtime,Tests}`；删除外部 `JarSystem.V3.*` 放行，改为“ProjectReference 必须留在 next 根内”；slnx 必备清单增内嵌项目。原有 `Embedded_at_tick_does_not_reference_v3_web_supply_engine` 守卫保留（next 不得出现 Web 供给引擎）。
- `AtbDuel.Next.slnx` 增 4 个项目；`verify.bat` 增 ResourceWorld 测试 Debug/Release 运行（保持纯 ASCII + CRLF）。
- 未改 `v3/` 任何文件；未改 atb 任何玩法/规则/契约语义（接口转发、内容包、Authority、Kernel、Host 均未动）。

## 4. 实跑证据（本机，.NET 10.0.10 / Windows）

- `dotnet build AtbDuel.Next.slnx` Debug 与 Release：0 警告 0 错误。
- next 十个测试程序集 **821/821** 全绿：Architecture 5 · Authority 41 · Characters 31 · Contracts 2 · Host 9 · Integration 5 · Kernel 85 · ResourceWorld 617 · Scale 10 · V3Compatibility 16。
- `git status`：`v3/` 零改动；next 无任何指向 `v3/` 的 ProjectReference、无 `JarSystem` 残留（架构守卫字面量除外）。
- `python atb-demo/scripts/check-governance.py`：仍报 3 条历史失败（`docs/44-46` 未在 `docs/README.md` 索引，改动前即存在，本轮未触碰）。

## 5. 边界与未做

- 本次是**搬运 + 结构/引用适配**：atb 现自带资源世界核心并能脱离 `v3/` 编译运行；核心行为与搬运前逐项一致（617 核心测试原样通过）。
- 用户口述的下一步**玩法适配**尚未实施：角色类型 ↔ 完整 v3 世界构造同步（角色差异=世界构造差异）、订单=技能（战前配置、战中占交战锁释放）、订单执行一次行动结算（去掉宏内循环 tick 的旧形态）、行动回合分支树。这些是玩法语义改动，未擅自改动。
- `v3/` 只作参考原型，不得再被 atb 引用或修改。
