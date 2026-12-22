# ADR-0010：事实自带语义底座（G1 / 决策点 A）

- 状态：已接受（2026-12-18 评审通过；2026-12-18 P5 由交接文档 `18` 迁入正式 ADR 目录）
- 日期：2026-12-18
- 决策状态：**已批准**；实现状态：**已完成**（G1 投影语义底座已落地，通用分发替代硬编码 switch，先红后绿，见 §9）。
- 关联：`15` §6.1 决策 A（用户裁决）、`08` D4（战争信息系统非硬编码、规则涌现）、`09` 决策点 A（A1 事实自带语义）、`10` §G1（Canwu 事件自带 audience + CQRS 可重建参照）、`14` 工作线 G1、`13` 决策一/二（atb 只加约束不加规则；意图私有）、J3/J4/J5 冻结判据。
- 迁移说明（P5，2026-12-18；副本清理 2026-12-20）：本文由 `交接文档/18` 全文迁入并编号 ADR-0010；正文中的 `NN` 数字编号仍指 `交接文档/` 同名前缀文档，作为历史决策编号理解，正式版本以本文件为准。原交接副本已于 2026-12-20 经用户裁决删除（删除前逐行比对正文一致，仅差当时"待评审"状态声明，本文已更新为"已接受"）。

> 门禁说明：按 ADR-0009，本文批准前不得改源码；顺序为 评审契约 → 登记替代 → 写失败测试（先红）→ 实施 → 同步文档。
> 本决策**替代**旧结论"`08` D4 / `09` 决策点 A 对 G1 形态的开放描述"（把待裁决的 A1 候选固化为可执行的底座契约），替代关系在本文件 §3 登记，旧记录保留不删。

---

## 1. 背景

`08` D4 识别的 G1 差距是投影层的硬编码白名单（`AuthorityProjector.cs:77-280`）：

1. **21 个 case 的硬编码 `switch`**，逐一手写每个内核事件的投影；
2. **可见性散落在 case 内部**：`AddPublic`（全发）/`OwnerView`（只发拥有者）/ `break`（权威专属）没有独立规则对象；
3. **投影字段写死在 `Event(...)` 参数表**（`326-367`），加字段要改构造函数；
4. **`default` 抛 `InvalidOperationException("Unprojected kernel event")`**（`277-279`）——新增事实不改核心则运行期崩。

结论：现状是"事实类型 ↔ 投影逻辑"一一绑定的封闭白名单，满足 D3（只投已提交事实）但不满足 D4（既非规则涌现，也不能作为未来新内容接口）。用户裁决（`15` §6.1 A）选择 **A1 事实自带语义**：事件/事实自带 audience 与投影字段，投影器退化为通用分发，默认拥有者私有。

### 1.1 必须正视的三条架构约束（决定"底座"长相）

| 约束 | 代码事实 | 对设计的硬要求 |
|---|---|---|
| Kernel 零依赖 | `AtbDuel.Kernel.csproj` 无任何 `ProjectReference`；`KernelEvent` 是 internal（`KernelEvents.cs:3`） | 投影语义抽象必须放 Kernel 内部、只用 Kernel 与原语表达；**不能**让事件返回 Contracts 的 `ProjectedEvent`/`ProjectedEventKind`/`ViewerScope` |
| 可见性依赖会话上下文 | owner 解析靠 `_sides`（`AuthorityProjector.cs:305-306`），武器 id 翻译靠 `_weaponIds`（`293-303`），揭示集靠 `_revealed` | 事实只能声明"可见性策略 + owner 是谁"，具体 viewer 解析与 id 翻译仍在 Authority 投影器；这是通用分发的职责，不是把上下文塞进事件 |
| owner 增补字段 | `WeaponSwitched` 的 `OtherWeaponId`、`OrderActionResolved` 的订单详情只对 owner 可见（`174-237`） | 事实声明须支持"公共字段集 + owner 额外字段集"两层，而非单一 audience |

因此 A1 不能照字面把 Contracts 投影类型塞进事件（会破坏 Kernel 零依赖与 J1/J2）。**底座的正确形态是：在 Kernel 建立零依赖的"投影语义声明"抽象，Authority 投影器退化为读取声明的通用分发器。**

## 2. 决策（用户裁决 A：事实自带语义底座）

### 决策一：本批次只做投影语义底座，不改公开契约、不升版本

- 交付物全部是 `AtbDuel.Kernel` 与 `AtbDuel.Authority` 的 **internal** 类型；`AtbDuel.Contracts` 的 `ProjectedEvent` / `ProjectedEventKind` / `ViewerScope` 形态**不变**。
- 不进 `AtbDuelApi`，不升契约版本（J7 未触发，仍 `0.1.0-preview.2`）；不做 UI、不做公开投影接口。owner-only 语义沿用既有结构性保证（不构造即不公开），不新增可见性开关。
- 这一步与 G3 同为"先系统后窗口"：先把"事实如何声明自身语义"做成内核一等能力，宿主/契约暴露留待后续 ADR。

### 决策二：每个内核事件自带投影语义声明（A1 的零依赖落地）

- 在 Kernel 新增三个 internal 类型：
  - `FactAudience`：`Owner`（默认=0）/ `Public` / `AuthorityOnly` —— 事实自带可见性策略。
  - `FactKind`：与 `ProjectedEventKind` 数值一一对应（0..18），加 `Unknown=-1`（表示"不产出 viewer 事件"）—— 中性 kind，不引用 Contracts。
  - `FactDescription`：`Kind` / `Audience`（默认 `Owner`）/ `PublicFields`（公共字段集）/ `OwnerFields`（仅 owner 叠加的字段集）。字段集是 Kernel 内部中性 record，字段用原语与 Kernel 原生 id，不引用 Contracts。
- `KernelEvent` 基类提供 `virtual FactDescription Describe()` **默认实现**：`Audience=Owner`、`Kind=Unknown`、空字段集。于是**新事实不写任何投影代码也默认拥有者私有、且不会因缺声明而抛异常**（满足 T5、消除 default 崩）。
- 现有 21 个事件各自 `override Describe()`，声明自己的 kind / audience / 字段集；逐字段值必须与当前 `AuthorityProjector` 产出**完全一致**（这是迁移的验收线，不是重写语义）。

### 决策三：投影器退化为通用分发循环

- `AuthorityProjector.ProjectOne` 从 21-case `switch` 改为单一通用流程：
  ```
  desc = entry.Event.Describe()                     // 语义来自事实自身
  viewers = ResolveViewers(desc.Audience, owner, _sides)
  if desc.Kind is Unknown → 不产出 viewer 事件（AuthorityOnly 同效）
  foreach viewer: Add(viewer, ToProjectedEvent(desc, viewer) with Sequence/Revision)
  ```
- `ResolveViewers`：`Public`→全 viewer；`Owner`→仅该 owner 的玩家流（owner 由事实在描述里给出的 `UnitId` 经 `_sides` 解析）；`AuthorityOnly`→空集。`OwnerFields` 只在 owner 流叠加。
- `ToProjectedEvent` 只做机械映射（中性字段 → `ProjectedEvent`，`WeaponInstanceId` → string 用 `_weaponIds`），**不含任何按事件类型分支的判定**。
- 删除 `default` 抛异常分支；`RecordState` / `_revealed` / `WeaponId` 翻译逻辑保留不变。

### 决策四：可见性与事实来源语义冻结（J3/J4/J5）

- 只投影**已提交并记入日志**的事件（D3/J5）：`Project(entries, revision)` 入口与调用时机不变；预览、被拒意图、RNG 原始结果仍不落公开流（`RandomResolved` 声明 `AuthorityOnly`）。
- 每条 viewer 流独立连续编号，隐藏事件不占序号（`316-324` 逻辑不变），无法从空洞反推。
- 揭示单调不可逆、意图私有、双锁玩法根基全部冻结；任何测试要求放宽均视为写错期望值。
- G2 `Simulate` 与 G3 `SimulationSession` 不受影响；本次不动动作层。

## 3. 替代登记与关系

| 旧条目 | 旧结论 | 替代者 | 判据 | 状态 |
|---|---|---|---|---|
| `08` D4 | G1 差距"非硬编码/规则涌现/未来接口"只有方向、无形态 | 本 ADR 决策二/三 | 用户裁决 A1（`15` §6.1）+ 三条架构约束 | 待评审 |
| `09` 决策点 A | A1/A2/A3 三候选待裁决 | 本 ADR 选 A1，否决 A2/A3（见 §4） | 用户裁决 A | 待评审 |
| `15` §4 P4a | "事实投影单一来源、可见性/投影语义抽象"为目标态 | 本 ADR 给出具体抽象与迁移验收线 | 本 ADR 批准后落地 | 待评审 |

- 不替代、不改动：`12`/`13` 的 v3 归属与订单执行语义、G2(`16`)/G3(`17`) 成果、J1–J7 判据、SUP 注册表条目。
- 本决策是"把待裁决候选固化为契约"，不是推翻既有正确结论；旧记录保留。

## 4. 备选方案与否决理由

| 方案 | 描述 | 否决理由 |
|---|---|---|
| A2 外部策略表（`Dictionary<类型,策略>`） | switch 改查表，改动最小 | 策略仍集中在投影器；新事实要注册，不算真正"事实自带语义"；用户裁决 A1。 |
| A3 保留 switch + default 扩展钩子 | 最省事 | 病根未除，新事实仍要碰核心；运行期 default 崩仍在。 |
| 让内核事件直接返回 Contracts 的 `ProjectedEvent` | 字面照搬 A1 | Kernel 零依赖被破坏（`Kernel.csproj` 无引用）；J1/J2 与 V3C 差分测试前提被推翻。 |
| 把 `_sides`/`_weaponIds` 上下文塞进事件描述 | 让事件完全自足 | 可见性判定依赖会话装配，事件本身无权持有；会造成身份/揭示语义分散。 |
| 保留旧 switch 兼容未迁移事件 + 新通用路径并存 | 减少一次性迁移 | 两套投影逻辑并存正是 G1 病根；违反单一来源。 |

## 5. 后果

### 5.1 正面
- 新增事实**只声明 `Describe()`**（甚至可依赖默认实现），不改投影器主体即可被正确投影；消除了"新事实要改核心"的开闭违反。
- 可见性策略从散落 case 收敛为事实自带的一等声明；默认拥有者私有由基类默认实现保证，不靠约定。
- 21 个事件的语义声明成为可检索的单一来源；投影器不再有 21-case 与 default 崩。
- 为 D5"新内容可靠路径"提供落点：新事实按声明接入，投影自动生效。

### 5.2 需要接受的代价
- 一次性迁移 21 个事件的 `Describe()`，工作量集中但机械；逐字段必须与现状一致（有回归测试保护）。
- `FactKind` 与 `ProjectedEventKind` 数值一一对应，是一处需同步的映射；加公开 kind 时须同时更新两侧（本批次不加）。
- 可见性 viewer 解析与 id 翻译仍在 Authority（上下文所在），"自带语义"是"自带策略声明"而非"自带完整投影"。

### 5.3 兼容与风控
- 不改 `AtbDuel.Contracts` 形态 → **不升契约版本**（J7 不触发），仍 `0.1.0-preview.2`；v3 pin `1.0.0-preview.24` 不动。
- `PublicSurfaceTests` / `ContractMirrorTests` 无需同步（公开面未动）。
- 回归风险点：`ProjectionTests`（逐 viewer 隔离、揭示单调、重放一致）、`Hidden_configuration_is_indistinguishable`、`FutureResourceProjectionContractTests`、九程序集全量——必须实跑无回归；不得为绿降断言。
- 若迁移导致任何逐字段投影变化，判为迁移错误，改实现而非改测试期望（现状产出是权威）。

## 6. 失败测试清单（批准后先红）

> 全部放 `AtbDuel.Kernel.Tests`，用反射访问尚不存在的投影语义抽象（同 G3 / V 线先红范式：编译通过、断言红在缺失契约，非 setup/编译错误）。行为级不改由既有 `ProjectionTests` + 全量回归守护。

1. **T-G1-1 语义声明存在**：21 个具体 `KernelEvent` 类型均可 `Describe()`，返回含 `Kind`/`Audience`/字段集的只读描述；反射探测 `KernelEvent.Describe` 与 `FactDescription` 存在。
2. **T-G1-2 默认拥有者私有**：一个只声明 kind、不声明 audience 的事实（用 `AssemblyChanged`），其描述 `Audience == Owner`；新事实不写可见性代码即默认私有。
3. **T-G1-3 可见性分类正确**：`RandomResolved`=`AuthorityOnly`；`RoundStarted`/`DamageDealt`/`UnitDied` 等=`Public`；`WeaponSwitched`/`OrderActionResolved`=`Public` 且带 `OwnerFields`。
4. **T-G1-4 新事实免改核心**：定义一个不重写 `Describe()` 的测试 `KernelEvent` 子类，其 `Describe()` 走基类默认（Owner / Unknown），喂入投影器不抛 `Unprojected kernel event`，且不破坏各 viewer 序号连续性。
5. **T-G1-5 owner 增补字段隔离**：`WeaponSwitched` 的 `OwnerFields` 含 reserve 武器 id、`OrderActionResolved` 的 `OwnerFields` 含订单详情；公共字段集不含这些——声明层即完成隔离，与投影器无关。
6. **T-G1-6 单一来源**：`AuthorityProjector.ProjectOne` 不再按具体事件类型分支（反射检查其不再含对 21 个事件类型的 `switch` 分支依赖；以"新增事实投影不抛异常 + 逐 viewer 序号连续"作为行为证据）。

## 7. 实施步骤（批准后）

1. Kernel 新增 `FactAudience` / `FactKind` / `FactDescription`（含字段集 record）；`KernelEvent` 加 `virtual Describe()` 默认 Owner/Unknown。
2. 21 个事件各自 `override Describe()`，逐字段对齐当前投影产出（`RandomResolved` 声明 AuthorityOnly；`WeaponSwitched`/`OrderActionResolved` 声明 owner 增补字段）。
3. `AuthorityProjector.ProjectOne` 改为通用分发：`ResolveViewers` + `ToProjectedEvent` + 叠加 `OwnerFields`；删除 switch 与 default 抛异常；保留 `RecordState`/揭示集/id 翻译。
4. 写 T-G1-1..6 失败测试先红；实施转绿。
5. 跑 Kernel 全量 + next 九程序集回归 + `ProjectionTests` 逐字段断言，确认 G2/G3 与黄金/属性基线无回归。
6. 本文记实施结果；`15` §6.3 与 `交接文档/README.md` 同步；正式 `supersession-register` 与主干 ADR 目录迁移由用户定，本批不污染。

## 8. 评审记录

**2026-12-18 技术评审：通过，状态改「已批准」。**（依据用户本次"G1 也按这个思路建 ADR，先出底座的决策。然后落实"的预授权；评审前逐条核对了 `AuthorityProjector` / `KernelEvents` / 测试可见性 / 契约引用的代码事实。）

| 评审项 | 结论 |
|---|---|
| ① A1 与 Kernel 零依赖冲突如何解 | 通过。抽象放 Kernel internal、用中性类型；事件只声明策略，viewer 解析与 id 翻译留在 Authority。不引用 Contracts，J1/J2/V3C 前提不动。 |
| ② 是否真"事实自带语义" | 通过（有条件）。语义声明（kind/audience/字段集）随事件定义；投影器不再按类型分支。viewer 解析依赖会话上下文是必要边界，写进 §5.2 明示，不算回退到 A2。 |
| ③ 默认私有与 default 崩 | 通过。`KernelEvent.Describe()` 默认 Owner/Unknown，新事实免声明即私有、不抛异常；删除运行期 default 抛异常。 |
| ④ owner 增补字段不丢 | 通过。`FactDescription.OwnerFields` 两层字段集，投影器仅在 owner 流叠加，逐字段与现状对齐由回归测试守。 |
| ⑤ 公开面与版本 | 通过。Contracts 形态不动，不升版本，v3 pin 不动；`PublicSurfaceTests`/`ContractMirrorTests` 无需改。 |
| ⑥ 玩法根基与回归 | 通过（附条件）。J3/J4/J5 冻结；`ProjectionTests` 逐字段隔离、揭示单调、重放一致 + 九程序集须转绿后实跑确认，不得降断言。 |

**评审期确认的代码事实**：`AuthorityProjector.ProjectOne` 现为 21-case switch，`default` 抛异常；owner 解析靠 `_sides`、武器 id 翻译靠 `_weaponIds`、揭示集 `_revealed` 单调更新；`Kernel.csproj` 零 `ProjectReference`、`KernelEvent` 为 internal 且仅对 Authority/Kernel.Tests/Integration.Tests 有 IVT。故"事件直接返回 Contracts 类型"不可行，本 ADR 的中性声明抽象是先红要探的缺失契约本身。

**生效条件**：本文件状态"已批准"，可作为改动依据；仍放 `交接文档/`，迁入正式 ADR 目录时机由用户定。下一步：写失败测试（先红）。

## 9. 实施结果（2026-12-18）

### 9.1 先红（实施前）

`FactSemanticsContractTests.cs` 6 个测试通过反射访问尚不存在的 `KernelEvent.Describe` / `FactDescription` / `FactAudience` / `FactFields`，编译通过（next 解决方案 0 警告/0 错误），直跑内核 dll 得 **85 total / 6 failed**：T-G1-1..6 全部红在 "missing KernelEvent.Describe (G1 fact-semantics base)" 或 "missing FactDescription (G1)"，即缺失契约本身，非 setup/编译错误。

### 9.2 实施

产品源码三处改动，全部 internal，不进公开契约：

1. `AtbDuel.Kernel/Facts/FactSemantics.cs`（新增）：`FactAudience`（Owner 默认/Public/AuthorityOnly）、`FactKind`（与 `ProjectedEventKind` 0..18 一一对应，Unknown=-1）、`FactFields`（中性字段集，WeaponInstanceId 保留为 Kernel 原生 id）、`FactDescription`（Kind/Audience/Owner/Public/OwnerExtra）。零 `ProjectReference`，不引用 Contracts。
2. `AtbDuel.Kernel/Events/KernelEvents.cs`：`KernelEvent` 基类加 `virtual Describe()`（默认 Owner/Unknown → 新事实免声明即私有、不产事件）；20 个具体事件各自 `override Describe()`，逐字段对齐旧投影产出（`RandomResolved` 声明 AuthorityOnly；`WeaponSwitched`/`OrderActionResolved` 声明 owner 增补字段；`AssemblyChanged` 声明 Owner）。
3. `AtbDuel.Authority/Projection/AuthorityProjector.cs`：`ProjectOne` 从 20-case switch + default 抛异常改为通用分发（按 `desc.Audience` 决定 viewer 集、`Merge` 叠加 owner 字段、`Translate` 机械映射 id）；删除 `AddPublic` / `Event(...)` 两个写死字段表的辅助方法与 default 抛异常分支；保留 `RecordState` / 揭示集 / `WeaponId` 翻译。

### 9.3 实跑证据（Windows/.NET 10.0.10, Debug）

- `AtbDuel.Next.slnx` 全解决方案构建 **0 警告 / 0 错误**（删除辅助方法后二次构建同样 0/0）。
- Kernel **85/85**（原 79 + 6 个 G1 测试；含黄金/属性回归无回归）。
- next 九程序集全绿 **167/167**：架构 4 + 权威 20 + 角色 29 + 契约 2 + Host 2 + 集成 5 + 内核 85 + 规模 4 + v3 兼容 16。
- 行为等价的关键证据：`ProjectionTests`（逐 viewer 隔离、揭示单调不可逆、重放一致、隐藏配置不可区分）在通用分发下 20/20 全绿，证明逐字段投影与旧 switch 完全一致；`FutureResourceProjectionContractTests` 同批通过。

### 9.4 边界确认

- 未改 `AtbDuel.Contracts` 形态 → **不升契约版本**（J7 未触发），仍 `0.1.0-preview.2`；v3 pin `1.0.0-preview.24` 未变。
- 新增/改动类型全为 internal（Kernel 与 Authority），`PublicSurfaceTests` / `ContractMirrorTests` 无需同步，公开面未动。
- 玩法根基 J3 双锁、J4 意图私有、J5 公开信息=既定事实变化均冻结未动；`RandomResolved` 不落公开流、隐藏事件不占序号、揭示单调均保持。
- G2 `Simulate` / G3 `SimulationSession` 未受影响；未改正式 ADR 目录与主干决策台账，迁移由用户定。
