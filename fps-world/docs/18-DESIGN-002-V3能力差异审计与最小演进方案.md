# DESIGN-002：V3 能力差异审计与最小演进方案

状态：**接手后的第二份设计门槛产物（对应 15 号 §7 DESIGN-002 / 16 号 §10 第 4 项）**
日期：2026-12-07
分支基线：`v3/event-model-contract` @ `bfbfeb5`（本轮接手时重新查询；PR #4 Draft/Open，base=`v3/workbench-instance-evolution`）
本轮真实验收基线：V3 Core 测试 **384 通过 / 0 失败**（见 §6 复现命令）
上游依据：DESIGN-001、`fps-world/docs/15`、`fps-world/docs/16`、`v3/docs/33`、`v3/docs/38`
性质：逐条对照 DESIGN-001 对象模型，判定 V3 当前**能 / 不能 / 需演进**。**无法从源码证明的一律标"未知"，不猜。**

---

## 1. 审计方法（可复核）

只读源码，不看文档结论；每条判定附 `文件:行号`。判定分四档：

- **OK**：源码已具备，Host 只要正确消费即可。
- **GAP-H**：V3 已具备，但 FPS Host 未使用（纯宿主侧工作，不动 V3）。
- **GAP-C**：V3 不具备，**必须演进 Core/Runtime** 才能实现目标。
- **UNKNOWN**：本轮无法证明，需后续专项审计。

---

## 2. 逐能力差异表

| ID | 目标能力（来自 DESIGN-001） | 判定 | 源码证据 | 结论 |
|---|---|---|---|---|
| A1 | 工作台实例稳定身份 | **OK** | `WorkbenchId.cs:11` `readonly record struct WorkbenchId(Guid)`；`Workbench.cs:42,110` | 直接复用 |
| A2 | 未安置实例仍存在（工作台库底座） | **OK** | `World.cs:43` `_knownWorkbenches`；`World.cs:151` `KnownWorkbenches`；`World.cs:84-90` 查重不删除；`Zone.cs:192-199` `Unbind()` 只清归属 | Core 侧完备 |
| A3 | 安置/卸下是独立提交且有事实 | **OK** | `World.cs:1036-1041`、`World.cs:1099` Attach/Detach 提交与 Fact；Runtime 已投影 `InstalledAt`（`V3WorldSession.cs:416-424`） | 直接复用 |
| A4 | **安置到玩家自选位置（多节点拓扑）** | **GAP-C** | `World.cs:57-60` 四区硬编码；`World.cs:986-987` 槽位判定写死 Main/Secondary；`World.cs:1009,1047` 仅这两区可装卸；`V3ApiContracts.cs:4-10` `enum V3Zone` 自陈"不是任意动态 Zone 身份"；`V3WorldSession.cs:106-107,122-123` 拒绝非 Main/Secondary；全库无 `I*(Slot|Zone|Topology|Route|Placement)` 接口 | 需 Core 槽位集合化 + 契约演进 |
| A5 | 订单按任意拓扑规划 | **GAP-C** | `OrderType.cs:4-8` 仅 `enum{A,B}`；`World.cs:62-63` `_routeA/_routeB` 固定；`World.cs:1486-1491` `RouteFor` switch；`Execution.cs:142-150` Main 空则 A/B 全不可行 | 路线基数被枚举锁死 |
| A6 | **Jar 个体稳定身份** | **GAP-C** | `Jar.cs:5` 注释自陈"没有稳定业务身份"；`Jar.cs:14-18` 仅 `Type`+`ExecutionId`；`WorldCommitObservation.cs:74-83` `JarResourceSnapshot` 明确不含 JarId；`ReplayDeterminismTests.cs:10` 自陈把 JarId 归一化排除 | 见 §3 GAP-JAR-ID |
| A7 | Runtime 暴露逐 Jar 身份/锁定者 | **部分 OK** | `V3ApiContracts.cs:183-187` `V3JarSnapshot(Id,IsLocked,LockedBy)`；`V3WorldSession.cs:18-19,461-468` | 形状对，但 Id 是会话内临时 Guid，不跨会话/重放 |
| A8 | Jar 锁定精确到个体 | **OK** | `Execution.cs:661-667` 对 `_locked` 逐个 stamp；`Execution.cs:601-603` 写 `stamp.Jar.ExecutionId`；区域级仅登记依赖 `Execution.cs:645-648` 且只用于拒绝 Detach（`World.cs:1125-1126`） | Core 行为正确，问题在投影丢身份 |
| A9 | 液体预留独立账（液种+数量+Execution） | **OK** | `WorldCommitObservation.cs:71-72,85-87` `LiquidStocks`/`LiquidReservationDetails` | 与 A8 分开呈现 |
| A10 | 订单只读预检 | **OK** | Runtime `PreviewOrder`（38 号 API 表 `38:61-77`；代码 `V3WorldSession.cs` 预览路径）；`V3WorldSessionTests.cs:119` 断言 Route | 满足 15:49 |
| A11 | 只有 Delivered 授权效果 | **OK（Core 侧）** | Core 执行生命周期与 Delivered 边界；FPS 需自行只在 Delivered 结算 | Host 纪律 |
| A12 | 玩家级"工作台库/技能库"管理命令 | **GAP-H + 部分 GAP-C** | FPS 仅有 `_ownedWorkbenchInstances`（`GameSession.cs:27`）启动期全量拥有（`GameSession.cs:60-70`）；Core 有 `TryGetWorkbenchZone`（`World.cs:178-194`）但只扫两槽 | 库的"列出/选中"=H；库的"安置到任意位置"=C(A4) |
| A13 | 技能拥有权/安置/快捷键三层分离 | **GAP-H** | FPS 现状 `_skillSlotAssignments` 有序 string（`GameSession.cs:22`）、硬编码 `"pulse"/"beam"`（`GameSession.cs:129`）、拥有权只是布尔（`GameSession.cs:130`） | 纯 FPS Host 建模，不入 V3 |
| A14 | FPS 经 Contracts/Runtime 而非直连 Core | **已关闭**（2026-12-07） | `FpsWorld.csproj` 现引用 Contracts + Runtime；`fps-world/*.cs` 中 `JarSystem.V3.Core` 引用数为 0；`GameSession` 只持有 `V3WorldSession`，命令/快照/提交流/执行事件全走公开面 | 已迁移；由 `--self-test` 与 HTTP 回环验证 |
| A15 | Jar 资源寻址用稳定身份 | **GAP-H（依赖 A6）** | `GameSession.cs:1063` `ResourceJarStateDto(int Index,...)`；`GameSession.cs:334-340` 用 `resourceIndex`+`ExpectedType` 字符串比对做乐观并发 | 索引漂移即误拒 |
| A16 | Presentation 不持第二份账本 | **GAP-H（部分）** | FPS 无第二份资源/锁定账本（`GameSession.cs:632-638,726-737,779-791` 即时读 `_world`）；但 `_flowFrames` 复制整份快照当历史（`GameSession.cs:747-801`，`SmokeTest.cs:212-231` 直接断言副本） | 改为按提交事实增量投影 |
| A17 | GODOT-001 Godot .NET Host Adapter | **UNKNOWN** | 仓库内无 Godot 项目/SDK（`v3/docs/33:40` 自述）；HostSample 不能替代（`16:148`） | 需项目所有者确认 Godot 工程位置或降级为非目标 |
| A18 | CORE-AUDIT-001 写入口全量审计 | **UNKNOWN（未完成）** | `v3/docs/33:46` 自述"未逐文件核完所有写入口"；本轮未做全量审计 | 需专项审计，静态抽样不算完成 |

**统计**：OK 7、部分 OK 1、GAP-H 5、GAP-C 3（A4/A5/A6）、UNKNOWN 2。
> 关键结论：**目标模型的三个真正硬缺口是 A4（多节点安置）、A5（任意拓扑规划）、A6（Jar 稳定身份）**。A4+A5 是同一个"拓扑层"问题的两面；A6 是独立的身份层问题。

---

## 3. GAP-JAR-ID（A6）——本轮判定为**第一优先演进项**

**为什么排第一**：DESIGN-001 §3.1 整条资源生命周期、15 号 §3 输送带契约（`15:95`"不能只用 Element 字符串猜测资源身份"）、16 号 §4.3 与验收矩阵（`16:196-205`）全部依赖它。它不依赖拓扑演进，可以独立交付，风险最低、解锁面最大。

**当前事实链**：
1. Core `Jar` 无身份字段（`Jar.cs:14-18`），注释明确"不做回放"（`Jar.cs:5`）。
2. Runtime 用 `Dictionary<Jar,V3JarId>` 按**对象引用**临时分配 Guid（`V3WorldSession.cs:19` `ReferenceEqualityComparer.Instance`，`:461-468`）。
3. 因此：同一命令日志重放 → 同一物理 Jar 得到**不同** V3JarId（`ReplayDeterminismTests.cs:10` 已把 JarId 排除在等价断言外，等于自认此事）。
4. 推论：FPS 即使用上 Runtime 的 V3JarId，也只能得到"本会话内临时身份"，做不到跨存档/重放的"同一只 Jar"。

**最小演进方案（M-JAR）**：
- Core 侧给 `Jar` 增加不可变身份（与 `WorkbenchId` 同构的 `JarId(Guid)` record struct），由**创建点**注入：显式传入优先，未传则 Core 自建；`internal set` 保持外部不可改。
- Core `JarResourceSnapshot` 增加 `JarId`（`WorldCommitObservation.cs:78-83`），使**提交事实**能指名是哪一只 Jar 入账/被锁/被消耗。
- Runtime `V3JarId` 改为**由 Core `JarId` 派生**（1:1 映射，不再自造 Guid），保持现有 `IsLocked`/`LockedBy` 投影形状不变（`V3ApiContracts.cs:183-187` 不破）。
- 新增重放测试：同一命令序列重放后，逐 Jar 的 JarId 集合与锁定归属一致（补 `ReplayDeterminismTests.cs:10` 目前主动放弃的那半）。
- **契约影响**：`ApiPublicSurfaceTests.cs:98,107` 是公开面快照锁，会立刻失败——这是**预期的重锁**，需按 43 号版本治理同步 bump 预览版本并在 38 号手册登记。
- 兼容性：`Jar` 构造函数已有单一调用面，旧调用方可通过"未传 Id 则自建"继续编译，属非破坏性扩展 + 快照记录加字段（加字段对 record 位置参数是破坏性的，故需同步所有构造点与测试）。

**不做什么**：不把 Element/形状语义塞进 Core（Element 属 FPS，`15:25`/`16:186`）；不在 FPS 给动画随机编号冒充身份（`15:96`/`15:277`）。

---

## 4. GAP-WB-TOPO（A4+A5）——**先设计后实施，禁止先造 UI**

**硬约束清单（改这里才能演进，来自源码定位）**：
- 拓扑源：`OrderType.cs:4-8`（路线基数）、`World.cs:62-63`、`World.cs:1486-1491`、`World.cs:54-75` 构造签名、`Zone.cs:104` `IsWorkbenchSlot` bool 需升级为带身份
- 区引用：`World.cs:895-898` `ZoneIndexOf`、`:1472-1474` `Owns`、`:1468-1470` `AnyZoneContains`、`:1549-1574` `ZoneOf`、`:661/:755/:1384/:1402` 固定数组、`:110-112` `QueueName`、`:154-171` `InstalledWorkbenches`、`:178-194` `TryGetWorkbenchZone`
- 求解/执行：`ModelState.cs:13-17` `ZoneCount=4` 定长数组（**改宽会影响 `Key()` 序列化 → 冲击 ModelParity/回放确定性**）、`ModelWorld.cs:25-27,35,42-48,50,102-107`、`ModelPlanner.cs:54-73,265-272`、`Execution.cs:142-150,645-648,822,1402-1405,1476-1483`、`Monitor.cs:183-186,223-231`
- 契约/Runtime：`V3ApiContracts.cs:4-10`、`:94-99`、`:102-107`、`:189-215`（`InstalledAt` 单槽可空→多安置）、`V3WorldSession.cs:106-107,122-123,733,416-424,631-678,510-519`
- 测试锁：`WorldTopologyTests.cs:13-31`、`V3ContractBoundaryTests.cs`、`ApiPublicSurfaceTests.cs:98,107`、`SlotModelTests.cs:50-96`、`WebProjectionTests.cs:19`、`V3WorldSessionTests.cs:26`（`Assert.Equal(4, Zones.Count)`）——四区引用密度最高的是 `WorldSlotCommandTests.cs`(49)、`V3WorldSessionTests.cs`(46)、`CommitContractTests.cs`(46)、`ExecutionTests.cs`(44)、`ConstructionEmptySlotTests.cs`(39)

**分阶段最小方案**：
- **M-TOPO-0（纯审计，不动代码）**：把上表逐项变成"必须改动点 + 影响的公开面 + 会破的测试"矩阵，产出 ADR。已具备的有利条件：`Zone.cs:58-98` 构造已接受任意 name/capacity/acceptedLiquids；`WorkbenchId` 与槽位解耦（`Workbench.cs:110`、`Zone.cs:115`）；`_knownWorkbenches` 已支持任意数量实例——**实例身份层已就绪，缺口集中在槽位集合与路线层**。
- **M-TOPO-1（ADR + 契约测试先行）**：定义"安置节点(PlacementNode)"最小语义。若只做"玩家可从拥有库中选择实例安置到既有节点"，则 Main/Secondary 可作为**首批节点**存在（显式标为适配层，`15:137`），**不需要**先把 Zone 集合化——这样 A12 的"库→安置"玩家体验可先交付，而 A4/A5 的通用拓扑留待 M-TOPO-2。
- **M-TOPO-2（真正的 Zone 集合化 + 路线数据驱动）**：`ZoneCount` 变宽 + 回放确定性重新锚定 + `Key()` 版本化，属 Major 级演进（43 号要求 ADR + `[Obsolete]` 并行）。

**明确不做**：不假装 V3 已支持任意拓扑（`15:135`）；不在 FPS 造无限槽位（`15:160`）；不为拓扑演进顺手删断言（`16:212`）。

---

## 5. GAP-HOST（A13/A14/A15/A16）——**不动 V3，纯 FPS 侧**

按依赖顺序：
1. **H-1 迁移 Runtime**：**已完成**（2026-12-07）。`FpsWorld.csproj` 引用 Contracts + Runtime；`GameSession` 停止持有 `World`/`WorldScheduler`，改用 `V3WorldSession`。迁移中发现并解决了 Runtime 的"单线程归属"约束：Web 每请求一个线程，故 `GameSession` 用单线程工作队列把所有入口编组到归属线程（否则 `AdvanceTick` 抛 `WrongThread`）。
2. **H-2 身份映射表**：**已完成**。`ResourceJarStateDto`/`FlowJarSnapshotDto` 携带 JarId；转移以 `jarId` 寻址，类型字符串只做乐观校验；工作台实例以 `V3WorkbenchId` 为身份。
3. **H-3 拥有权与安置建模**：把 `_ownsBeamSkillStone` 布尔（`GameSession.cs:130`）升级为 SkillStone 拥有权集合；`_skillSlotAssignments`（`GameSession.cs:22`）拆成 SkillPlacement + InputBinding 两层（O9/O10）。
4. **H-4 投影去副本**：**已改为提交事实增量投影**。`_flowFrames` 由 `GetCommits` 驱动，每帧对应一条真实提交；SmokeTest 的断言依据改为公开提交记录（`CommitId`/`Zones`/`DeliveredJars`），`V3:Locked` 的占用与预留从提交快照读取，未放宽断言。剩余：Web 侧仍直连 Core（A14 只要求 FPS）。

> H-1 与 M-JAR 有交叠：M-JAR 先落 Core，H-2 才有稳定 Id 可映射。故 **M-JAR 先于 H-2**。

---

## 6. 本轮真实验收基线（可复现）

- 环境：Windows 10 Pro，`.NET SDK 10.0.302`（`dotnet --list-sdks`）
- 构建：`dotnet build v3/JarSystem.V3.slnx -c Release` → 0 警告 0 错误
- 测试（本轮实际通过数）：直接运行 `v3/tests/JarSystem.V3.Tests/bin/Release/net10.0/JarSystem.V3.Tests.exe` → **Total: 384, Failed: 0, Skipped: 0**
- CI：GitHub Actions run `47750246442`（`V3 Core CI`，head `bfbfeb5`）各步骤含 `Test` 全 success；`FPS World V3 Integration` 同 head 亦 success（均经公开 API 只读查询核实）
- PR #4：`open` / `draft: true` / `mergeable_state: clean`，head `v3/event-model-contract@bfbfeb5`，base `v3/workbench-instance-evolution@4773259`

**⚠️ 本地与 CI 的测试入口差异（真实存在，记录以免后人误判）**：
- `dotnet test` 在 SDK 10 下由 Microsoft.Testing.Platform 4.0.1 主动禁用旧 VSTest 通道（targets 第 355 行 Error），其新通道开关 `TestingPlatformDotnetTestSupport` 是包内 Import 条件（targets 第 369 行），本机命令行传参未能生效；
- 在 `v3/` 目录内跑 `dotnet test` 时，新通道能启动但报告"运行了零个测试 / 退出码 5"，而**同一条命令在 CI 上为 success**——差异未在本轮定位清楚。
- 结论：本轮以"直接运行测试程序 + CI 步骤结论"双证据记 384 绿；**该入口差异列为 ENV-001 待办**，不得据此声称本机可用标准 `dotnet test` 复现 CI。

---

## 7. 本轮判定与下一步唯一任务

**能力结论**：目标模型不需要推倒 V3。实例身份、逐 Jar 锁定、液体预留、只读预检、Delivered 边界都已在 Core 正确实现；真正的硬缺口只有**拓扑层（A4/A5）**与**Jar 身份层（A6）**，其余是宿主侧未接入（GAP-H）。

**实施顺序（依赖决定，不可打乱）**：
```
M-JAR(A6, Core+Runtime+重放测试) → H-1/H-2(Host 接入 Runtime 与身份映射)
   → M-TOPO-0/1(安置节点 ADR + 玩家工作台库体验) → H-3/H-4(技能三层/去副本)
   → M-TOPO-2(Zone 集合化, Major 级) → 输送带与库 UI(IMPLEMENT-002)
```

**下一项唯一明确任务**：实施 **M-JAR** —— 在 Core 引入 `JarId`、补入 `JarResourceSnapshot`、让 Runtime `V3JarId` 由 Core `JarId` 派生，并新增"重放后逐 Jar 身份一致"的测试；同步按 43 号治理更新公开面快照与 38 号手册，并把结论写回 `v3/docs/33/35/36/37`。

**UNKNOWN 需项目所有者拍板**：A17 Godot Adapter（`v3/docs/33:40` 称仓库无 Godot 工程，而 RELEASE-001 因它被阻断 `v3/docs/33:45`）——是补 Godot 工程、还是正式降级为非目标并解除 release gate，属范围决策，不由接手者单方面改判（`16:148` 明确不得用 HostSample 代替）。
