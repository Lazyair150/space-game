# ADR-0016：世界能力目录与区域间移动通道

- 状态：**已批准**（H1–H5 已实现；2026-12-15 用户评审通过）。
- 日期：2026-12-10

> **两轴注记（2026-12-15，按 [ADR-0017](adr-0017-decision-and-implementation-status.md)）**：决策状态：**已批准**（2026-12-15 用户评审通过）；实现状态：**已完成**（H1–H5 已实施）。
- 关联：[ADR-0006](adr-0006-physical-world-contract.md)（物理世界契约）、[ADR-0007](adr-0007-process-contract.md)（过程契约）、[ADR-0012](adr-0012-fixed-four-zone-model.md)（固定四区）

## 背景

用户 2026-12-10 提出的判据：

> 订单执行事件是建立在物理世界上的资源调动事件；物理世界本身要明确它能够做的所有事情，各个区域概念自己能够做什么。订单求解器是获取所有信息后对订单执行事件的前置排查。工作队列设计、谁先谁后、移动是否一个个，都应该严格化。执行订单的放闸事件是在这个基本世界中进行的操作整合，它会占用世界中进行区域间资源转移的功能位，就像工作台实例的工作台队列事件注册一样——要明确世界中是谁在做，哪些概念是安排。

本 ADR 记录的实测证据（2026-12-10，探针已删除）：

两个 B 类订单（各 1 只 方/Yang → 长/Empty，主/从工作台容量充足）经 `WorldScheduler.Tick()` 推进，实际事件顺序为：

```
tick1  #1 锁定 + 资源区→主工作台区放闸      #2 锁定 + 资源区→主工作台区放闸
tick2  #1 主→从 放闸                        #2 主→从 放闸
tick3  #1 入从工作台队列(0→2)                #2 入队
tick4  泵执行 #1 的操作 → #1 消费结果         ← #1 的放闸被推迟
tick5  泵执行 #2 的操作 → #1 才放闸(从→订单区) ← #1 的放闸排在 #2 的工作台操作之后
tick6  #1 交付                              #2 放闸
tick7                                       #2 交付
```

期望顺序是 `#1.op → #1.gate → #2.op → #2.gate`。成因有三条，全部在世界/过程定义层：

1. `WorldScheduler.Tick()` **先泵全部工作台队列**（每台 `TryExecuteHead` 一次），**再**按注册顺序给每个执行一次 `Step()`；泵永远先于 step。
2. `Execution.Step()` **一次只做一件事**：要么消费一个待处理的工作台结果，要么执行一个动作，不会"消费完顺手做下一个动作"。
3. **放闸不在任何队列里**。全仓库检索 `GateQueue|TransferQueue|MovementQueue` 零命中；放闸在 `StepGate → ExecutionGateActionProcessor → ExecutionGateTransferCommitter → World.RunTransition(TransitionKind.GateOpened)` 内**同步内联**执行。

因此跨执行的放闸顺序由「tick 内泵先于 step」+「执行注册顺序」决定，**不是请求到达顺序**。这不是显式等待，是调度次序的必然交错。

## 现状盘点：世界现在能做什么、谁在做、谁在安排

### 转移种类（`TransitionKind`，19 种）

`Seal`、`BootstrapJarAdd`、`BootstrapLiquidAdd`、`JarAdd`、`JarRemove`、`LiquidAdd`、`LiquidRemove`、`JarTransfer`、`LiquidTransfer`、`WorkbenchOperation`、`ExecutionLock`、`ExecutionAbort`、`ExecutionDeliver`、`GateOpened`、`QueueExecute`、`QueueEnqueue`、`QueueResultConsume`、`AttachWorkbench`、`DetachWorkbench`。

### 业务意图（`BusinessIntentKind`，10 种）

`ExecutionLock`、`GateTransfer`、`Deliver`、`ExecutionAbort`、`QueueEnqueue`、`QueueExecute`、`QueueResultConsume`、`WorkbenchOperation`、`AttachWorkbench`、`DetachWorkbench`。

**缺口 A**：19 种转移中有 9 种（`Seal`、两个 `Bootstrap*`、`JarAdd`、`JarRemove`、`LiquidAdd`、`LiquidRemove`、`JarTransfer`、`LiquidTransfer`）**不登记业务意图**，因此不受 `World.RunTransition` 的事实契约校验覆盖。"哪些转移必须登记意图"当前没有统一规则。

### 基本操作（`PrimitiveOpKind`，6 种）

`AssignExecutionId`、`ExecutionStamp`、`LiquidReserve`、`JarTransfer`、`ReservedLiquidTransfer`、`JarDeliver`。

**缺口 B**：工作台操作（`Zone.ApplyCheckedWorkbenchOperation`）不经 `PrimitiveOp`，不在基本操作清单内。放闸展开只产生 `JarTransfer` + `ReservedLiquidTransfer` 两种。

### 谁在做 / 谁在安排

| 角色 | 现在承担什么 |
|---|---|
| `Zone` | Check/Apply 族：加/删 Jar、加液、预留液、跨区转移 Jar、跨区转移液、转移预留液、交付、工作台操作、装配/拆卸 |
| `Workbench` + `WorkbenchOperationQueue` | **能力位持有者**：每台一条 FIFO（`Enqueue` / `TryExecuteHead` / `TryTakeResult` / `CancelExecutionDetailed`） |
| `World` | 唯一状态所有者；`RunTransition`（8 阶段提交管线）、`ExecuteWorkbenchQueueHead`、`CaptureResourceSnapshot` |
| `WorldScheduler` | **安排者**：泵工作台队列 → 逐执行 `Step()`；只推进，不做业务判断 |
| `Execution` | **驱动者**：读计划动作，直接调用放闸 / 入队 / 交付 |
| 宿主 | 直接命令（`AddJar` / `TransferJar` / `TransferLiquid` / `RemoveLiquid` …），不经任何通道 |

**缺口 C**：跨区移动有三条互不相干的路径，粒度与顺序规则各不相同：

| 路径 | 粒度 | 顺序 | 阻塞语义 |
|---|---|---|---|
| 放闸（执行内联） | 一次提交整批，可部分放行 | 无队列，由 tick 轮转决定 | 目标区满 → `Rejected(Capacity)` → `ActionSkipped` → `Failed`，`canRetry: false` |
| 宿主 `TryTransferJar` | 一次一只，同步 | 调用线程顺序 | 立即拒绝 |
| 工作台操作 | 一次一只（队首） | 工作台 FIFO | 排队等待，可恢复 |

**缺口 D**：同一台机器上两种资源竞争用两套语义——工作台队列满 → 等待；区容量满 → 立即失败。

**缺口 E**：部分放闸破坏有序承诺。`CommitExpanders.ExpandGate` 只在 `accepted == 0` 时拒绝；目标区只放得下一部分时 `partial = true`，`StepGate` 仍返回 true 推进游标，订单继续走，直到下游放闸因源区 jar 不足才 `Skipped → Failed`。失败点与真实原因（容量）分离。

**缺口 F**：放闸可动用公共未预留液体（`availableLiquid = 本执行预留 + 全区 AvailableLiquidCountFor`），先到先得、无排队，另一执行之后可能因此失败。

## 设计

### A1 世界能力目录（World Capability Catalog）

把"世界能做的事"收敛成一张可枚举、可查询的表。任何驱动者（订单执行、宿主命令、未来的其它驱动者）**只能从这张表取得操作**，不得直接调用 `Zone` 的 Check/Apply 族。

每条能力声明：

| 字段 | 含义 |
|---|---|
| `CapabilityId` | 稳定标识，与 `TransitionKind` 一一对应（19 条全部入表） |
| `Owner` | **谁在做**：区 / 工作台实例 / 世界 |
| `Precondition` | 对应的 Check 族；只读，零写入 |
| `Atomicity` | 原子（单次提交）或可部分（当前仅放闸） |
| `Granularity` | 一只 / 一批 |
| `Channel` | 是否需要占用能力位；占用哪一条 |
| `ArrangedBy` | **谁在安排**：调度器 / 宿主 |
| `IntentKind` | 必须登记的业务意图（补齐缺口 A，19 条全部登记） |

`PrimitiveOpKind` 补齐工作台操作对应的基本操作（补齐缺口 B）。

### A2 区域间移动通道（Movement Channel）

世界为**每条区边界**提供一条 FIFO 移动通道：`Resource→Main`、`Main→Secondary`、`Main→Order`、`Secondary→Order`。与"每工作台一条 FIFO"同构；不同边界互不争用。**已决策（D1）。**

> **实施补充（H2）**：D4 要求宿主跨区命令也走通道、不留后门，因此实现覆盖全部 **12 条有向边界**（四区两两组合），而不是只建四条订单路线边界。通道与世界四区一一对应，边界身份由区身份决定（`World.TryResolveMovementBoundary`）。

放闸改为**登记—排队—由世界执行—交回结果**：

1. `Execution` 提交一次放闸登记（载荷 = jar 多重集 + 液性/份数），得到通道内的稳定位次。
2. 调度器按通道 FIFO 顺序处理登记项（每 tick 每通道至多一项），由**世界**执行移动。
3. 结果交回执行；执行据此推进游标。

`Execution` 不再内联执行转移；它只申请能力、交回结果。

### A3 宏观登记与微观个体移动（已决策 D2 / D5）

一次放闸登记在宏观上是**一个事件**，微观上是**载荷内逐个体、按确定顺序的移动序列**。每个个体移动都有自己的前置条件：

| 个体移动的前置条件 | 判定 |
|---|---|
| 源区含该 jar | `Zone.Jars.Contains` |
| 该 jar 归属本执行 | `jar.ExecutionId == executionId`（`CheckTransferJarTo`） |
| **目标区能容纳该个体** | `CanAcceptJar` / `CanAcceptLiquid`（目标区槽位非空、未重复、容量未满） |

**前置条件不满足 → 该个体不移动，记录原因；放闸事件仍然发生**，事件如实记录 `Requested / Moved / Remaining`。这与既有语义一致（`ExecutionTests.PartialGateTransferIsRecordedAndOnlyFinalDeliveryRejectsTheOrder`：部分放闸只记 `GateOpened / StepStatus=Partial`，执行不失败，最终由交付验收 `DeliveryJarCount` 裁决）。

液体的移动保持整批语义（既有断言 `PartialJarGateMovesWholeReservedLiquidBatchAndReleasesUnusedRemainderAtFailure`、`PartialJarGateKeepsRequestedLiquidBatchWhole`），不拆成逐份。

**个体移动顺序必须是显式契约。** 当前载荷是 `Dictionary<ModelJar,int>`，`ExecutionGateActionProcessor` 按字典枚举顺序取 `requested`，`ExpandGate` 再 `requested.Take(accepted)`——顺序依赖字典枚举，不是声明式契约。重放确定性要求把它改为稳定排序（建议：类型编号 → 液性 → 源区内槽位序）。

### A4 零移动也消耗登记项（已决策 Q1）

**登记项不阻塞、不等待。** 一次登记被通道处理后即消耗，无论移动了多少个体：

- 全部个体前置条件满足 → 全部移动。
- 部分满足 → 部分移动，事件记 `Partial`（`Requested / Moved / Remaining`）。
- **一个都移不动 → 事件仍然发生，`Moved = 0`，登记项消耗。**

订单继续推进游标，最终由交付验收（`DeliveryJarCount`）裁决——与既有 `PartialGateTransferIsRecordedAndOnlyFinalDeliveryRejectsTheOrder` 的语义一致。

由此得到一个重要简化：**通道不需要等待态、不需要死锁判定、不需要调度器阻塞报告**。调度器对通道只负责"按登记顺序处理队首登记项"。工作台队列仍然保留等待语义（那是工作台自己的 FIFO 能力位，与通道无关）。

### A5 未移动个体不自动重试（已决策 Q3）

登记项消耗后，未移动的个体**不重新申请放闸**。订单继续走下一步，最终由交付验收裁决。执行不需要"补放闸"动作，求解器阶段模型不变。

### A6 宿主命令同样走通道（已决策 D4 / Q2）

宿主的 `TransferJar` / `TransferLiquid` 与订单放闸登记进**同一批通道**，按登记顺序执行。世界只有一条移动路径，不存在绕过通道的后门。

返回语义：`V3WorldSession` 立即返回**「已登记 + 通道位次」**，实际移动在后续 tick 发生，结果经观察流（`GetCommits` / `GetExecutionEvents`）与快照可见。这会改变公开契约形状，需要版本推进与 `ApiPublicSurfaceTests` 快照更新。



## 对求解器的影响

| 项 | 影响 |
|---|---|
| `Matches` 的容量判定 | 仍按「规划开始时占用 + 上游进入」；通道排队不改变资源量，判定式不变 |
| 可行性边界 | 明确声明：**可行性只判资源与容量**（D6）。通道顺序与个体前置条件属于执行期的物理结果，由事件如实记录 |
| Partial 分支 | 保留（D5）。`ModelStateTransitions.ApplyGate` 的整批建模仍是预测口径；预测与实际可以分叉，实际以事件为准 |
| 个体顺序 | 求解器预测不需要个体顺序；执行期必须用稳定排序保证重放确定性 |
| 代价口径 | 等待占用 tick。tick 是代价而非燃料，因此等待计入 **tick 代价**，不计入资源代价；`PredictedCost` 的资源口径不变 |
| 阶段检查 | 阶段要求仍按类型计数向量；通道排队与个体未移动不产生新的阶段语义，最终裁决仍是交付验收 |


## 迁移与测试

实施分批，**每批测试先行**；既有依赖"放闸立即执行 / 部分放行 / 容量拒绝即失败"的断言**替换而非删除**。

契约测试清单（一期）：

1. 同一通道两条登记按**登记顺序**处理，与 tick 轮转、执行注册顺序无关。
2. 不同通道互不阻塞。
3. 登记项内个体移动按**稳定顺序**逐个进行（重放两次得到相同顺序与相同移动集合）。
4. 个体前置条件逐项可观察：目标区容纳失败、归属不符、源区缺失各有独立检查码。
5. 部分移动时事件如实记录 `Requested / Moved / Remaining`，且执行**不因放闸失败**（既有 `PartialGateTransferIsRecordedAndOnlyFinalDeliveryRejectsTheOrder` 的语义必须继续成立）。
6. 液体保持整批语义（既有 `PartialJarGateMovesWholeReservedLiquidBatchAndReleasesUnusedRemainderAtFailure`、`PartialJarGateKeepsRequestedLiquidBatchWhole` 继续成立）。
7. 中止取消排队登记，不留孤儿项。
8. 失败/中止后资源守恒 + `WorldInvariants.Check` 为空。
9. 宿主跨区命令与订单放闸按**同一通道的登记顺序**执行（不得插队，也不得被插队）。
10. 调度器 `BlockReasons` 能指出通道阻塞与归属执行（若 Q1 选等待）。
11. 重放确定性：同一命令序列产生相同世界状态与相同通道顺序。
12. 能力目录覆盖全部 19 种 `TransitionKind`，且每种都登记业务意图（补齐缺口 A）。

公开契约：`V3ApiVersion` 推进；`ApiPublicSurfaceTests` 快照更新；新增通道观察入口（排队位次、通道阻塞原因）需先有设计决策。

## 决策记录

### 已决策（用户 2026-12-10）

| 编号 | 决策 | 结论 |
|---|---|---|
| D1 | 通道粒度 | **每条区边界一条 FIFO**（`Resource→Main`、`Main→Secondary`、`Main→Order`、`Secondary→Order`；实施按 D4 扩到全部 12 条有向边界） |
| D2 | 移动粒度 | **宏观一次登记整批，微观逐个体按确定顺序移动**；每个个体移动独立判定前置条件 |
| D4 | 宿主跨区命令 | **全部走通道**，世界只有一条移动路径，不留后门 |
| D5 | 部分放闸 | **保留**。个体前置条件不满足 → 该个体不移动，事件仍发生并如实记录；放闸事件不因个体未移动而失败 |
| D6 | 求解器 | 一期**不新增**通道可达性判定；文档明确"可行性只判资源与容量" |
| Q1 | 零移动 | **消耗登记项**，事件发生且 `Moved=0`；通道不阻塞、无等待态、无死锁 |
| Q2 | 宿主返回 | 立即返回**「已登记 + 通道位次」**，实际移动在后续 tick 发生 |
| Q3 | 未移动个体 | **不自动重新申请**；订单继续推进，最终由交付验收裁决 |
| D7 | 处理提交的转移种类 | **跟随登记来源**：放闸登记用 `GateOpened`，宿主登记用 `MovementProcessed`；两者共用同一段处理逻辑，同一次提交同时落下通道级事实 `MovementProcessed`（H3 实施时补充） |
| D8 | 放闸的登记级前置条件 | **只保留"路线边界当前仍成立"**（区可解析、工作台仍装配在期望位置、源目构成世界的一条有向边界）；载荷是否齐备、液体是否够用降级为登记时的可观察读数，不阻止登记（H3 实施时补充） |
| D9 | 宿主登记结果 | **不缓存**（用户 2026-12-10 选择）。处理提交落下 `MovementProcessed` 与实际移动的领域事实，宿主从 `GetCommits` / 快照读取；通道只给订单放闸登记保存结果（H4 实施时补充） |
| D10 | 宿主命令的登记级前置条件 | **结构性错误在登记前拒绝**（区归属、同一区、空槽、jar 被占用、源区不含该 jar、液种为空、源区无可用液）；会随并发变化的容量/槽位条件留给处理阶段逐个体判定，事件不因零移动而失败（H4 实施时补充） |
| D11 | 观察流的通道位次 | **结构化暴露，不塞进事实字符串**：`V3CommitRecord.MovementRegistrations` 列出登记号、边界、来源、执行编号、位次与载荷；新增 `V3MovementRegistration` DTO 并推进 `1.0.0-preview.23`（H5 实施时补充） |

D5 的依据（用户原文）：订单执行事件是物理世界的一次调度，物理世界本来就会出现"部分因缺乏前提条件而无法执行"的事件；**各种事件执行前的前提条件的设计应该重视**——这正是 A1 能力目录要把 `Precondition` 列为一级字段的原因。

D5 / D8 在 H3 落地后的可观察后果：放闸不再因载荷或液体不足而整条拒绝；后续闸门按**实际到达**的载荷移动；订单最终仍由交付验收裁决，工作台操作可以使用目标区已有的公共液完成。对应实现见 `src/JarSystem.V3.Core/Domain/MovementChannelProcessor.cs:47-196` 与 `src/JarSystem.V3.Core/Solving/ExecutionGateActionProcessor.cs:69-160`。

### 待确认（阻塞实施）

无。七个决策点全部已定。

## 实施批次（测试先行，每批可独立验证）

| 批次 | 内容 | 风险 | 状态 |
|---|---|---|---|
| H1 | **能力目录与意图补齐**：`WorldCapabilityCatalog` 覆盖全部 `TransitionKind`，每条声明 Owner / Precondition / Atomicity / Granularity / Channel / ArrangedBy / IntentKind；为此前不登记意图的 9 种转移补登记业务意图（缺口 A）；把工作台操作纳入基本操作清单（缺口 B） | 中——补登记意图会让事实契约校验覆盖到 9 种此前不受检的转移，可能暴露真实缺口 | **已完成** |
| H2 | **移动通道骨架**：世界新增边界通道与登记项；调度器按登记顺序处理；通道不阻塞 | 中——新增 Core 状态与拓扑概念 | **已完成**（12 条有向边界；尚无驱动者登记） |
| H3 | **放闸改走通道**：`Execution` 由内联执行改为登记 + 交回结果；个体移动改为稳定排序 + 逐个体前置条件判定；保留 Partial 与"事件不失败"语义 | 高——触及执行主路径与重放确定性 | **已完成**（放闸三步：登记 / 处理 / 取回；内联提交器与 `ExpandGate` 已删除） |
| H4 | **宿主命令改走通道**：`TransferJar` / `TransferLiquid` 返回"已登记 + 位次"；公开契约与版本推进；Web 端点与前端跟进 | 高——公开 API 行为改变 | **已完成**（登记 + 处理两步；结果不缓存；`V3ApiVersion` 推进到 `1.0.0-preview.22`） |
| H5 | **文档与投影跟进**：`docs/01`–`07` 同步；PlantUML 补移动通道图；观察流暴露通道位次 | 低 | **已完成**（`MovementRegistrations` 结构化 DTO；`V3ApiVersion` 推进到 `1.0.0-preview.23`） |

每批完成后必须跑 `dotnet build`（Debug + Release）与全量测试；既有断言**替换而非删除**。

## 状态说明

本 ADR 状态为**已实现，待统一评审**：H1–H5 已全部实施，但 ADR 转正须与其它 ADR 同批评审，本 ADR 不替用户决定；实现事实以 `src/`、`tests/` 与 `docs/01`–`07` 为准，本目录不引用 V3 之外的工程文件。

ADR-0006/0007/0008/0009 仍为「待评审」，`supersession-register` 的 12 条仍为「待重验」；本 ADR 不改变它们的任何状态，也不替用户决定是否封存。
