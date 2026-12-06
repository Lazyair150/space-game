# Design Note 0003: 角色内层 World 的多液种资源库存

- 状态：Core 普通 Zone 多液种库存、逐液种快照/预留/转移/移除、ModelState / ModelPlanner 多液种 Resource 求解已实施并通过 Core CI；Route B 双液流分配仍待实施
- 日期：2026-12-06
- 范围：普通 Zone 的 Yin/Yang 并存、液体容量、按类型查询/移除/转移/预留、提交后快照
- 非范围：Workbench 同时持有多液种、液体混合/相克、角色属性持久化、技能效果逻辑

## 1. 背景与问题

角色先天阴阳属性表示其内在生产禀赋：角色可以按各自速率持续生产阴液与阳液。阴液和阳液都是 V3 的 Liquid Resource，不是 Host 私有数值。两种液体必须能同时存在于角色的内层 Resource 区，否则一类资源的存在会阻止另一类资源进入库存，无法形成双资源排程。

当前 Core 普通 Zone 已使用 `LiquidMark -> count` 库存映射；同一区域可同时持有 Yin 与 Yang，容量按所有液体总量共享。Workbench 仍使用单一存量液种，这是有意保留的功法规格约束。

## 2. 领域决策

1. **多液种能力先落在普通 Zone。** 一个普通 Resource Zone 可以同时保存 Yin 与 Yang；它仍是同一个 V3 Zone、同一个容量边界、同一个 World Commit 入口。
2. **Workbench 暂时保持单液种。** Workbench 是功法实例，其 `StoredLiquidType` 是功法规格/当前内元类型的一部分。Main 与 Secondary 可以分别配置不同液性；不在本次扩展中允许同一个 Workbench 混存 Yin/Yang。
3. **容量按单位总量共享。** 若 Zone 的 LiquidCapacity 为 C，则所有液种库存之和不得超过 C。每种液体的数量独立计量，但不能各自获得一份完整 C 容量。
4. **预留按液种隔离。** 预留账本必须同时记录 ExecutionId 与 LiquidMark。某个执行对 Yin 的预留不能占用或释放 Yang；每种液体的可用量 = 该液种库存 - 该液种全部预留。
5. **命令必须显式携带液种。** 添加、转移、按类型移除、预留与释放都以 LiquidMark 为参数。旧的无类型移除入口只允许在库存恰好只有一种液体时使用；多液种时必须明确拒绝，不能任意扣除某种液体。
6. **旧单液种语义保持兼容。** 既有 Workbench、单液种 Zone、订单求解与测试继续保持原有结果。多液种库存的查询不能依赖一个含糊的 StoredLiquidType 字段；应提供按液种的库存、预留和可用量快照。
7. **提交观察完整表达库存。** 每次成功资源提交的快照必须记录每个 Zone 中各 LiquidMark 的数量与按类型预留。不能把多液种压扁成一个总数或一个液性，否则观察者无法复核真实世界。
8. **唯一账本仍属于 Core。** FPS Host 只保存生产率、生产累积余量和角色禀赋等输入配置；资源增减必须调用 World 命令。Host 不维护 Yin/Yang 的第二份库存。

## 3. 角色生产输入模型

角色 Host 为每一种资源类型配置独立生产通道：

| 通道 | 禀赋来源 | 产物 | 生产节奏 |
|---|---|---|---|
| 阴液 | 角色阴属性 | `LiquidMark.Yin` | 独立速率/累积余量 |
| 阳液 | 角色阳属性 | `LiquidMark.Yang` | 独立速率/累积余量 |
| 元素 Jar | 角色元素属性 | 对应 `JarType.Shape` 的空 Jar | 独立速率/累积余量 |

每个正向 Host Tick 只推进生产累积器；达到产出阈值时，Host 调用 `World.TryAddLiquid(Resource, type, count)` 或 `World.TryAddJar(Resource, jar)`。若容量不足，World 拒绝写入，Host 不得先增加自己的库存。生产累积策略必须定义满仓时是保留累积量还是丢弃超额产出，并由测试固定；它不改变 Core 库存的权威性。

阴阳禀赋与元素禀赋是角色 Host 输入，不要将阴阳属性本身转换为 Jar Shape，也不要把它们直接等同于液体库存数量。

## 4. Core API 与数据契约的实施要求

- 普通 Zone 提供按 LiquidMark 查询的存量、预留量与可用量。
- 普通 Zone 的 `CanAcceptLiquid` 与添加校验按共享总容量判断，并允许多个被接受的液种并存。
- `ModelState` 为每个区保存逐液种库存；Resource 可多液种，Workbench 区仍保持单液种配置；`ModelPlanner` 枚举可由当前路线 Workbench 接受的液体载荷。
- 新增带 LiquidMark 的移除命令；多液种状态下，旧无类型移除命令返回明确拒绝。
- 液体单件转移必须按指定 LiquidMark 检查源库存、源可用量、目标接受集合与目标共享容量。
- 预留账本的键包含 ExecutionId 与 LiquidMark；部分转移、取消、终态清理必须保留对应液种的归属。
- World Commit 后快照、Web DTO 与 FPS DTO 都要展示逐液种数量，不能只展示总数。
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
10. ModelPlanner 从多液种 Resource 中选择路线 Workbench 可接受的液种；Main 配置 Yin 的 A 路线订单选择 Yin，Yang 保留在 Resource。
2. 共享容量按所有液种总量计算；总量满时任意液种新增都被拒绝且零副作用。
3. Yin 与 Yang 可分别转移到接受相应液种的 Workbench；目标 Workbench 不接受该液种时源库存不变。
4. Yin 的预留不影响 Yang 的可用量，反向亦然。
5. 同一 Execution 对不同液种的预留可独立释放；部分转移只消费对应液种预留。
6. 多液种状态调用旧的无类型移除入口必须明确拒绝。
7. Commit Snapshot 同时包含 Yin/Yang 库存与逐液种预留；观察回调看到的是提交后状态。
8. Seal 与 WorldInvariants 检查逐液种容量和预留不变量。
9. 既有单液种 Zone、Workbench 操作、订单执行、Abort/Delivered 与全部 Core 测试保持通过。

## 7. 与角色技能构筑的连接

Core 多液种库存只解决“角色可同时拥有两类内元”。技能仍然是 Order，功法仍然是 Workbench，执行仍然由 Monitor / Scheduler / Execution 推进。订单需要哪种液体、由哪个 Workbench 消耗，必须通过现有订单需求与工作台能力表达；不能把技能效果或伤害规则写进液体库存模型。

角色每个 Main / Secondary Workbench 槽装配一个功法实例；角色最多配置四个技能 Order，其中两个归 Main 路线，两个归 Secondary 路线。两条路线争用同一个 Resource 区的 Jar、Yin 与 Yang 库存，这种竞争由 Core 的真实资源数量、预留和执行结果决定。

## 8. 完成标准

普通 Zone 的多液种库存、按液种命令与提交快照、WorldInvariants、ModelState / ModelPlanner 的逐液种 Resource 求解、FPS 双液生产速率与 HUD 已接通。Core 测试覆盖 Yin A 路线选择。**尚未完成的关键部分是 Route B 双液流分配与不同液性 Main/Secondary 功法组合的完整验证。** 文档存在、DTO 有字段或 UI 显示两个数字，都不构成完成。
