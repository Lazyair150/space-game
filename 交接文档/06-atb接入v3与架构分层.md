# 06 atb 如何接入 v3、自身架构，以及自定义规则 vs 稳定底层

> 依据：`atb-demo/docs/07`（审计）、`26`/`27`/`28`、`docs/adr/ADR-0001..0006`；
> 代码实测：`next/src/AtbDuel.V3Integration/{V3DomainBackend,V3IntegrationCompatibility}.cs`、`next/src/AtbDuel.Characters/Ports/ICharacterDomainBackend.cs`、`Domain/CharacterDomain.cs`、`next/tests/AtbDuel.Architecture.Tests/DependencyDirectionTests.cs`。
> 本文是接手者二次整理，不是主干事实源；结论只覆盖当前代码，不替未决玩法拍板。

## 1. 一句话关系

v3 是**通用资源转化机器**（固定四区 + A/B 路线 + 三种原子操作），atb-demo 是**用这台机器的对战系统**：每个角色域内嵌一个私有 v3 世界壳，v3 只负责"把资源按规则转成订单产物"，ATB 负责"什么时候、由谁、花一次行动去让它转，以及转完之后对战斗意味着什么"。

两者不是父子项目，也不是同一系统的两层，而是**机器 + 外部命令方/只读投影消费者**的关系。

## 2. atb 如何接入 v3（代码可核的接入口）

### 2.1 唯一接入口：端口 + 适配器

```
AtbDuel.Characters  ICharacterDomainBackend（端口，8 个方法，全后端中立类型）
        ▲ 实现
        │
AtbDuel.V3Integration  V3DomainBackend（唯一生产侧实现，v3 类型全关在此工程内）
        │ 引用 JarSystem.V3.Contracts + Runtime
        ▼
v3  V3WorldSession（唯一门面，Core 全 internal，外部看不到 Core）
```

`ICharacterDomainBackend.cs:52-69` 的 8 个方法就是 atb 对 v3 的**全部需求面**：
`CaptureResource` / `AddLiquid` / `AddJar` / `InstallWorkbench` / `RemoveWorkbench` / `PreviewOrder` / `ExecuteOrder` / `BackendId`。
没有一个是 v3 类型——`BackendModuleHandle` 是 Guid、`OrderMacroOutcome` 是 atb 自己的枚举、`ResourceView` 是 atb 自己的记录。**v3 的名字、形状、液性、区、订单类型全部在适配器里翻译**（`V3DomainBackend.cs:322-353`）。

一个可替换实现的证据：`CharacterDomain.Create` 接收 `ICharacterDomainBackendFactory`（`CharacterDomain.cs:65-75`），测试可用内存后端顶替 v3。接入口是**设计出来的port，不是直接调 v3**。

### 2.2 参数映射（atb 侧决定"喂给机器什么"）

`V3DomainBackend.cs:19-43` 构造函数把 atb 的内容定义翻译成 `V3WorldOptions`：
- 形状目录 `ShapeCatalog` ← `spec.Shapes`（atb 的 5 形状 + 名字/符号/颜色）
- 初始液性/数量、资源区容量、可接收液性 ← `CharacterDomainSetup`
- `MainWorkbench` / `SecondaryWorkbench` / `InitialJars` 传 `null`：工作台由后续 `InstallWorkbench` 动态安装，不是世界初始参数

工作台安装 `InstallWorkbench`（107-155）：slot 映射 `Main→V3Zone.Main` / `Secondary→V3Zone.Secondary`；先查占用（v3 创建工作台是不可回滚的世界变更，不能留下孤儿——114-116 的注释就是这个理由）；再 `CreateWorkbench` → `AttachWorkbench`，句柄由 atb 自造。

订单 `BuildOrderRequest`（306-320）：`OrderModuleDefinition.Requirements` 聚合成 `V3OrderRequest(type, counts)`，A/B 类型直接映射 `V3OrderType.A/B`。**这里可见一个关键约束：atb 只能表达 v3 已有的 A/B 两路线和可配形状集，不能从宿主侧发明新路线。**

### 2.3 时钟边界（最容易接错的地方）

`ExecuteOrder`（192-292）是唯一的"执行"入口：
- `StartOrder` → 循环 `AdvanceTick()`（每个 = 一个 v3 调度轮），有预算上限 `maxSchedulerTicks`
- `Blocked` 视为非终态，`LimitReached` 也在预算耗尽时产生
- 非终局一律 `AbortExecution(...)` 清理锁/预留/队列（247-266），**已提交的物理变化不回滚**
- 结果映射成 atb 自己的 `OrderMacroOutcome`（7 种，含 `Blocked` / `LimitReached` / `Cancelled`）

对照 `docs/07` §5.2 的时序骨架：`ActionWindow` 期间外层 `WorldTick` 冻结，订单宏只推进内部 v3 调度 tick；`WorldTick` 只驱动生产累积与监视刷新。**ATB 世界 tick 是经济时钟，v3 调度 tick 是行动内部的微步**——这是 ADR-0001 的硬边界，接反了会把宏过程误当世界时间。

`CharacterDomain.cs:196` 的注释直接写明："领域从不自己 tick，权威按稳定顺序每个世界 tick 调用一次"。

### 2.4 升级门禁（为什么接得稳）

`V3IntegrationCompatibility.cs:12` 硬编码 `SupportedV3ApiVersion = "1.0.0-preview.24"`，`V3DomainBackend` 构造第一行就 `EnsureCurrentRuntimeCompatible()`（24 行）。v3 任何版本升级不评审就接不上——失败是响亮的抛错，不是静默行为漂移。配套 `AtbDuel.V3Compatibility.Tests` 14 项直接差分（适配层 vs 直接用 `V3WorldSession`）。

## 3. atb 自身的架构（重建线 `next/`）

| 工程 | 职责 | 对 v3 的关系 |
|---|---|---|
| `AtbDuel.Kernel` | 零工程引用、零公开类型；时间轴/行动效果管线/确定性回放/能力门控 | **完全不引用 v3** |
| `AtbDuel.Contracts` | 版本化公开 DTO/意图/投影/回放（`0.1.0-preview.1`） | 不引用 v3 |
| `AtbDuel.Characters` | 角色核心/角色域/模块实例/装配/订单宏/内容模型 v2 | 只依赖 `ICharacterDomainBackend` 端口，不引用 v3 |
| `AtbDuel.V3Integration` | 唯一生产侧 v3 适配 + 版本 pin | **唯一引用 v3 的工程** |
| `AtbDuel.Transport` | 协议信封 + 进程内 Hub | 不引用 v3 |
| `AtbDuel.Authority` | 唯一意图入口 `AuthoritySession`、控制器/AI、单点投影、遥测 | 不引用 v3 |
| `AtbDuel.Host` | 最小单机表现宿主（Host-1） | 不引用 Kernel/V3Integration/Transport |

依赖方向由 `DependencyDirectionTests.cs` 的实测白名单强制；`Kernel_exposes_no_public_types` 与 `Kernel_and_contracts_do_not_reference_characters_or_v3` 均为真。**v3 被关在最内层的一个适配工程里，外面三层（内核、权威、宿主）都不知道它存在。**

## 4. 多少是自定义规则设计，多少是稳定系统底层必需

这是接手时最该分清的一刀。我按"删掉它，系统还剩什么"来判：

### 4.1 稳定系统底层架构的必需（不是 atb 发明的，是任何接入 v3 的对战/宿主都必须有的）

| 必需项 | 为什么是必需 | 证据 |
|---|---|---|
| 外部生成走命令进 Core（`AddJar`/`AddLiquid`），不直接改槽 | v3 的物理规则与身份由 Core 唯一持有；绕过就破坏单一事实源 | v3 ADR-0006/0022；`V3DomainBackend.cs:82-105` |
| 稳定 `JarId` + 区/工作台身份寻址，不用数组下标 | 插罐后下标漂移会让命令与视觉串号 | v3 ADR-0019/0008；SUP-005 缺口已在 v3 侧闭合 |
| 计划是预测、执行事件才是事实；失败不回滚 | v3 的求解/执行分离语义；宿主必须接受半成品态 | v3 ADR-0007；`ExecuteOrder` 非终局 `AbortExecution` 后保留已提交变化 |
| 锁/预留占位可见，但不可调用 | 物理层的"可用"与"占位"是两件事 | v3 ADR-0006 P4；28 §2.3 已钉住未暴露 |
| 容量上界与结果可观测 | 有限容量的挤压是物理世界的正常响应，不是 bug | v3 三层契约 + 用户 12-07 判据 |
| 端口隔离 + 版本 pin + 直接差分 | 否则 v3 语义漂移会静默改变宿主行为 | `ICharacterDomainBackend` + `V3IntegrationCompatibility` + 14 项差分 |
| 双时钟分离（经济 tick vs 订单宏 tick） | 宏过程不是世界时间；接反会让行动窗口推进世界 | atb ADR-0001；`ExecuteOrder` 有界循环 |
| 单一权威 + 单点投影 + 信息分类 | 任何多玩家/观战系统都必须有，否则公平性无解 | atb ADR-0004；`AuthoritySession`/`AuthorityProjector` |
| 确定性回放/种子 RNG/命令日志 | 可重放、可审计、可测试 | `Kernel` 68 用例 + golden trace |

**这些不是"atb 的玩法设计"，是接入这台机器的物理代价与工程地板。** 换一个宿主（哪怕是 FPS）照样要付。

### 4.2 atb 的自定义规则设计结果（可换、属于玩法层，不是底层必需）

| 设计结果 | 性质 | 证据 |
|---|---|---|
| 木火土金水 5 形状只是语义标签 | 命名/文化包装，不延伸出克制关系 | `07` Q1（2026-12-16 用户答复）；形状集可配见 SUP-002 |
| 角色单形/单液只约束默认生产器 | 角色个性化差异，不约束工作台改形 | `07` Q2 已明确；`CharacterDomainSetup` |
| 1–9 件是模板展示分类 | **用户 12-18 裁决**：不是物理硬约束 | SUP-011 封存；`OrderDemand` 不校验总件数 |
| 模板 Id/Tier/Tags/Intent 不进运行期需求 | **用户 12-18 裁决**：刻意配置与运行分离 | SUP-010 封存 |
| 阴/阳液性（Empty/Yin/Yang）三值 | atb 内容层对 v3 液性集的一种取值；v3 只要求液性集可配 | `ToV3Liquid` 映射；v3 `V3Liquid` 枚举 |
| 攻击/技能/订单同占一次交战行动 | **ATB 外层协议**，不是 v3 规则；v3 不知道"行动" | `07` §1 核心结论；`ActionWindow` 时序 |
| 装配变化是配置变更、不占行动/锁 | atb 的玩法决定，v3 对公开/专属、战前/战中无本质区别 | atb ADR-0003；`07` §5.1-8 |
| 死亡/离场冻结角色域 | 外层对私有世界的生命周期策略，v3 不改写 | `CharacterDomain.cs:374` `Freeze` |
| 订单宏 outcome 7 种（含 Blocked/LimitReached/Cancelled） | atb 对 v3 四种终态 + 预算/阻塞的**再分类** | `OrderMacroOutcome` vs `V3ExecutionState` |
| 行动锁、读条、回合、HP、BaseTick、武器修正 | ATB 对战世界自己的状态，v3 完全不知道 | `AtbDuel.Kernel`；`07` §4.3 |
| 信息可见性/揭示玩法（Q3/Q11） | 玩家决策空间设计，尚未定案 | `07` Q3/Q11 待定；DG5 之外 |
| 数值/收益/难度/配平 | 玩法数值，用户已明确延后 | DG5 暂缓；R5 延后 |

### 4.3 一刀切的分界判据

> **v3 决定"资源怎么变成产物"；atb 决定"何时、由谁、花什么代价去让资源变产物，以及产物对胜负意味着什么"。**

- 落在 v3 Core 里的（四区、A/B、三种操作、一 Jar 一次操作、FIFO、容量上界、终局语义）＝**机器本体**，不是 atb 的规则。
- 落在 `V3WorldOptions` / `ShapeCatalog` / 工作台定义里的（容量、形状集、液性集、初始资源）＝**可换参数**，atb 按内容包填值，属于配置而非规则。
- 落在 `ICharacterDomainBackend` 之外的（行动、回合、HP、装配、投影、AI、敌方、胜负）＝**atb 自定义规则**，可以换一套玩法而不动 v3。

### 4.4 一个必须注意的偏差风险

当前兼容矩阵（`28` §2.3）显示：v3 的**锁/预留占位观察**、**两步转移**已在适配层钉住但角色域未暴露；`RemoveJar`/`RemoveLiquid`、细粒度执行事件无消费者未接。这些不是"缺口要补齐"，而是"有消费者时再补"——按 `04` 的兼容规则，不为完整性补无消费者 API。

真正需要警惕的是**把 atb 的策略写进 v3 Core，或把 v3 的物理规则在适配层重写一遍**。前者会被 atb ADR-0004（事实四分类，禁止硬编码涌现）与 v3 ADR-0022（物理规则单一来源）退回；后者会让差分测试失去意义（两边实现同一套"伪规则"就测不出真差异）。

## 5. 接手时的操作顺序

1. 先读 `00` → `02`（本目录）建立全局逻辑，再回 `atb-demo/docs/07` 与 v3 `docs/03-三层契约.md`。
2. 任何 v3 升级：先评审 → 改 `V3IntegrationCompatibility` pin → 重跑两轮 14 项差分 + Host 测试。**不要直接升包。**
3. 新增玩法规则：先问"这是 v3 的物理语义，还是 atb 的外层协议？"——前者改 v3 并走封存/ADR 流程；后者留在 Kernel/Characters，不碰 V3Integration。
4. 新增消费者需要观察 v3 内部事实时：扩 `ICharacterDomainBackend` 端口（后端中立类型），在 `V3DomainBackend` 里翻译；不要泄漏 v3 类型出去。
5. 未决玩法（Q3/Q11 可见性、DG5 数值）不在本轮拍板；SUP-002 的拓扑澄清未闭合前，不改固定四区/A-B 枚举。
