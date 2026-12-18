# Design Note 0003: 普通 Zone 的多液种资源库存

- 状态：Core 普通 Zone 多液种库存、逐液种快照/预留/转移/移除、ModelState / ModelPlanner 多液种 Resource 求解已实施；Route B 双液流分配仍待实施
- 日期：2026-12-06（2026-12-10 按宿主隔离要求改写）
- 范围：普通 Zone 的多液性并存、液体容量、按类型查询/移除/转移/预留、提交后快照
- 非范围：Workbench 同时持有多液种、液体混合/相克、宿主侧的角色/技能/属性语义

## 1. 背景与问题

V3 Core 的普通 Resource Zone 需要支持多种液性同区并存，以验证通用多液种资源排程。
**Core 能力不等于宿主必须让玩家同时持有多种液体**——宿主可以在自己的层上加单液种约束。

当前 Core 普通 Zone 已使用 `LiquidMark -> count` 库存映射；同一区域可同时持有 Yin 与 Yang，
容量按所有液体总量共享。Workbench 仍使用单一存量液种，这是有意保留的功法规格约束。

## 2. 领域决策

1. **多液种能力先落在普通 Zone。** 一个普通 Resource Zone 可以同时保存 Yin 与 Yang；它仍是同一个 V3 Zone、同一个容量边界、同一个 World Commit 入口。
2. **Workbench 暂时保持单液种。** Workbench 是功法实例，其 `StoredLiquidType` 是功法规格/当前内元类型的一部分。Main 与 Secondary 可以分别配置不同液性；不在本次扩展中允许同一个 Workbench 混存 Yin/Yang。
3. **容量按单位总量共享。** 若 Zone 的 LiquidCapacity 为 C，则所有液种库存之和不得超过 C。每种液体的数量独立计量，但不能各自获得一份完整 C 容量。
4. **预留按液种隔离。** 预留账本必须同时记录 ExecutionId 与 LiquidMark。某个执行对 Yin 的预留不能占用或释放 Yang；每种液体的可用量 = 该液种库存 - 该液种全部预留。
5. **命令必须显式携带液种。** 添加、转移、按类型移除、预留与释放都以 LiquidMark 为参数。旧的无类型移除入口只允许在库存恰好只有一种液体时使用；多液种时必须明确拒绝，不能任意扣除某种液体。
6. **旧单液种语义保持兼容。** 既有 Workbench、单液种 Zone、订单求解与测试继续保持原有结果。多液种库存的查询不能依赖一个含糊的 StoredLiquidType 字段；应提供按液种的库存、预留和可用量快照。
7. **提交观察完整表达库存。** 每次成功资源提交的快照必须记录每个 Zone 中各 LiquidMark 的数量与按类型预留。不能把多液种压扁成一个总数或一个液性，否则观察者无法复核真实世界。
8. **唯一账本仍属于 Core。** 宿主只保存生产率、生产累积余量等输入配置；资源增减必须调用 World 命令。Host 不维护第二份库存。

## 3. 宿主生产输入模型

宿主为每一种资源类型配置独立生产通道：

| 通道 | 产物 | 生产节奏 |
|---|---|---|
| 液性通道（每种液性一条） | `LiquidMark.Yin` / `LiquidMark.Yang` | 独立速率/累积余量 |
| Jar 通道（每种形状一条） | 对应 `JarType.Shape` 的空 Jar | 独立速率/累积余量 |

每个正向 Host Tick 只推进生产累积器；达到产出阈值时，宿主调用 `World.TryAddLiquid(Resource, type, count)`
或 `World.TryAddJar(Resource, jar)`。若容量不足，World 拒绝写入，宿主不得先增加自己的库存。
生产累积策略必须定义满仓时是保留累积量还是丢弃超额产出，并由宿主测试固定；它不改变 Core 库存的权威性。

宿主的属性/禀赋概念属于宿主层：不要把它们转换为 Jar Shape，也不要把它们直接等同于液体库存数量。

## 4. Core API 与数据契约的实施要求

- 普通 Zone 提供按 LiquidMark 查询的存量、预留量与可用量。
- 普通 Zone 的 `CanAcceptLiquid` 与添加校验按共享总容量判断，并允许多个被接受的液种并存。
- `ModelState` 为每个区保存逐液种库存；Resource 可多液种，Workbench 区仍保持单液种配置；`ModelPlanner` 枚举可由当前路线 Workbench 接受的液体载荷。
- 新增带 LiquidMark 的移除命令；多液种状态下，旧无类型移除命令返回明确拒绝。
- 液体单件转移必须按指定 LiquidMark 检查源库存、源可用量、目标接受集合与目标共享容量。
- 预留账本的键包含 ExecutionId 与 LiquidMark；部分转移、取消、终态清理必须保留对应液种的归属。
- World Commit 后快照与宿主 DTO 都要展示逐液种数量，不能只展示总数。
- WorldInvariants 与 Seal 校验逐液种库存、逐液种预留、总容量和接受集合。

## 5. 不变量

对任一普通 Zone：

`0 <= sum(liquid stock) <= LiquidCapacity`

对任一液种 T：

`0 <= Reserved(T) <= Stock(T)`

`Available(T) = Stock(T) - Reserved(T)`

对任一执行 E 与液种 T：

`Reserved(E,T) >= 0`

转移 T 液体只能减少源区 T 并增加目标区 T；不得改变其他液种。所有成功写入仍经过 World.RunTransition，成功提交后只发布一次受影响 Zone，并捕获该提交的完整资源快照。

## 6. 必须增加的测试

1. 同一 Resource Zone 可同时加入 Yin 与 Yang，数量分别正确。
2. 共享容量按所有液种总量计算；总量满时任意液种新增都被拒绝且零副作用。
3. Yin 与 Yang 可分别转移到接受相应液种的 Workbench；目标 Workbench 不接受该液种时源库存不变。
4. Yin 的预留不影响 Yang 的可用量，反向亦然。
5. 同一 Execution 对不同液种的预留可独立释放；部分转移只消费对应液种预留。
6. 多液种状态调用旧的无类型移除入口必须明确拒绝。
7. Commit Snapshot 同时包含 Yin/Yang 库存与逐液种预留；观察回调看到的是提交后状态。
8. Seal 与 WorldInvariants 检查逐液种容量和预留不变量。
9. 既有单液种 Zone、Workbench 操作、订单执行、Abort/Delivered 与全部 Core 测试保持通过。
10. ModelPlanner 从多液种 Resource 中选择路线 Workbench 可接受的液种；Main 配置 Yin 的 A 路线订单选择 Yin，Yang 保留在 Resource。

## 7. 与订单、工作台的连接

Core 多液种库存只解决"同一区可同时持有多种液性"。订单需要哪种液体、由哪个 Workbench 消耗，
必须通过现有订单需求与工作台能力表达；**不得把宿主的效果规则写进液体库存模型**。

两条路线争用同一个 Resource 区的 Jar 与各液性库存，这种竞争由 Core 的真实资源数量、预留和执行结果决定。

## 8. 完成标准

普通 Zone 的多液种库存、按液种命令与提交快照、WorldInvariants、ModelState / ModelPlanner 的逐液种 Resource 求解已实施。
**尚未完成的关键部分是 Route B 双液流分配与不同液性 Main/Secondary 组合的完整验证。**
文档存在、DTO 有字段或 UI 显示两个数字，都不构成完成。

## 9. 宿主侧单液种约束（2026-12-07 记录）

本设计的 Core 领域决策保持不变：普通 Resource Zone 可以同时持有 Yin 与 Yang，容量共享、预留按液种隔离，
ModelState / ModelPlanner 必须保留多液种能力。该能力服务于通用 V3 规则世界，不要求宿主照搬双液槽。

宿主若要求"同一时刻只持有一种液性"，那是宿主层规则：宿主只向 Resource Zone 添加选定液种，
并在检测到其他液种非零库存时拒绝继续生产/切换。Core 多液种测试覆盖通用规则，宿主集成测试覆盖宿主规则；二者不能互相替代。

宿主的角色/元素语义属于宿主层：V3 只保证普通 `Resource` 区能同时持有多种液性并按液种分账，不规定宿主如何命名或生产它们。
