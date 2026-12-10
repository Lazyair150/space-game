# ADR-0008：投影契约——同一只 Jar 的槽位、移动与消耗如何被看见

- 状态：待设计（草案已写，待评审；本 ADR 不授权代码改动）
- 日期：2026-12-07
- 契约版本：不变更（本 ADR 提出 DTO 扩展方向，实施时须另走 docs/43 版本流程）
- 分支：`v3/event-model-contract`
- 关联：`architecture/adr-0005-jar-stable-identity-in-core.md`、`architecture/adr-0006-physical-world-contract.md`、`architecture/adr-0007-process-contract.md`、`fps-world/docs/15-资源工作台技能系统主次设计决策.md`、`fps-world/docs/18-DESIGN-002-V3能力差异审计与最小演进方案.md`

## 实现现状刷新（2026-12-08，合并后源码核对）

本节以下原始问题清单记录的是 2026-12-07 的诊断快照；其中“Web/FPS 尚未接入 JarId”的描述已经过时，不能再作为当前缺口。

- **Core / Runtime**：Core Jar 保持稳定身份；Runtime 派生 `V3JarId`，快照逐只投影身份；Execution 事件携带 Jar 移动、改写和交付事实。
- **Web**：当前 `JarSystem.V3.Web.csproj` 仅引用 Contracts + Runtime；`Program.cs` 通过 `V3SessionDispatcher` 串行访问 `V3WorldSession`，提供世界快照、提交记录和执行事件读取。旧 `GameSession.cs` 已从项目编译项排除，不代表当前 Web 运行路径。
- **FPS**：`FpsWorld.csproj` 仅引用 Contracts + Runtime；转移命令以 `jarId` 寻址；`game.js` 的 `reconcileJarMarbles` 以 `JarId` 维护视觉对象，快照负责对象存在与槽位，事件负责过程表现。
- **结论**：PROJ-01/02/03/04 的主要身份与宿主边界迁移已经落地。ADR-0008 保留为投影目标契约；后续评审应聚焦其不变式是否完整、快照/事件冲突时的对账边界及可验证验收，不得重复把已完成的宿主迁移列作未实施事项。

---

## 问题

用户希望资源区持续出现各种形状 Jar，并以弹珠式进入槽位、在区域间流动、被工作台处理、最终交付。这个目标要求宿主把**同一只 Jar 的轨迹**画出来，而不是在每次变化时生成一个新的视觉对象。

当前能力已经具备一半：

- Core `Jar.Id` 稳定（`Jar.cs:15-22`）；
- Runtime `V3JarId` 由 Core 身份派生（`V3WorldSession.cs:491-507`）；
- 区快照逐只带 Id（`V3WorldSession.cs:425-443`）；
- Execution 有 `JarMoves/JarChanges/LiquidMove`（`Execution.cs:31-60`）。

但在 2026-12-07 初始诊断时，宿主侧尚未接上（此处已由上方 2026-12-08 现状刷新覆盖）：

- Web DTO 的 `JarDto/JarMoveDto/JarChangeDto` 都没有 JarId（`GameSession.cs:905-931`），`ToEventDto` 只投影类型与下标（`GameSession.cs:747-786`）；
- FPS 只在 `JarProduced` 事件里生成随机弹珠特效（`game.js:744-749`），资源区按 `jar.index` 生成转移按钮（`game.js:876-881`）。

因此屏幕上出现的不是“被转移的同一只 Jar”，而是“某处又冒出一只 Jar”。

## 决策

### 1. 词汇

| 术语 | 定义 |
|---|---|
| 视觉弹珠 | 宿主侧的一个对象，必须与一个 `JarId` 一一绑定。 |
| 槽位下标 | `Zone.Jars` 在当前快照中的派生位置。它说明“在哪”，不说明“是谁”。 |
| 快照 | 提交边界上的权威“在哪里”。宿主用它补齐、删除、校正视觉对象。 |
| 事件 | 权威的“怎么动、怎么变”。宿主用它插值动画。 |
| 罐内液 | `JarType.Liquid`，跟随 Jar 身份。 |
| 散装液 | `Zone.LiquidStocks`，属于区，不属于某个槽位；用液位或粒子表达。 |

### 2. 投影不变式

1. **V1 身份一一对应**：一个会话内，一个 `JarId` 至多对应一个视觉弹珠；视觉弹珠不得凭空产生，必须来自快照中的真实 Jar。
2. **V2 下标只是位置**：槽位下标可用于动画起止点，不得作为身份、订单目标或持久化键。
3. **V3 快照定在，事件定动**：快照负责对象存在性与目标槽位；`JarMoves` 负责移动插值；`JarChanges` 负责原地改形；`LiquidMove` 负责散装液变化。
4. **V4 冲突时快照胜出**：事件引用未知 JarId、目标槽位与最新快照矛盾时，宿主先刷新快照，再播放可解释的动画。
5. **V5 交付即消耗**：交付边界移除 Jar 后，视觉弹珠播放出仓/消耗动画并删除，不进入成品库存。
6. **V6 液体不伪装成 Jar**：散装液只表现为液位、粒子或数字；只有 `JarType.Liquid` 才跟随弹珠显示。
7. **V7 宿主无第二账本**：宿主缓存的是投影，不拥有资源规则；视觉排序不得回写 Core。
8. **V8 预测与事实分标签**：计划代价显示为“预计”，事件代价显示为“实际”；不得把 `Plan.Cost` 当作实际消耗。

### 3. 外部生成如何接入

外部系统可以持续生成 Jar，但必须通过 Runtime 的 `AddJar` 命令进入 Core：

- 普通入口：`AddJar(V3ResourceAddress, V3JarType, out V3JarId)`（`V3WorldSession.cs:137-155`）；
- 需要跨会话恢复或可复现重放时，传入钉入身份：`AddJar(..., Guid? identity, out V3JarId)`（`V3WorldSession.cs:163-180`）。

视觉层不得在收到真实快照之前提前画出一个“即将生成”的弹珠；预告可以用非实体提示，但不得绑定 `JarId`。

### 4. DTO 方向

实施时须按 docs/43 显式升级契约版本。方向如下（字段名为建议，不是本 ADR 的既有 API）：

```csharp
JarDto(Guid JarId, string Shape, V3Liquid Liquid, Guid? LockedBy)
JarMoveDto(Guid JarId, int SourceIndex, int TargetIndex)
JarChangeDto(Guid JarId, int SlotIndex, string BeforeShape, string BeforeLiquid, string AfterShape, string AfterLiquid)
```

现有 `V3JarSnapshot.Id`（`V3ApiContracts.cs:187-191`）已经证明公开契约可以携带身份；Web/FPS 只是还没消费它。

### 5. 对账算法

1. 收到快照：按 `JarId` 建立目标集合；新增缺失弹珠，删除已消失弹珠，更新每个弹珠目标槽位与锁定态。
2. 收到事件：若 `JarId` 已知，入队播放移动/改写/消耗动画；若未知，先请求或等待一次快照。
3. 同一事件批次内，按事件顺序播放；批次之间以最新快照校正。
4. 视觉对象只由宿主持有；Core 不感知动画、坐标或帧率。

### 6. 非目标

- 不规定弹珠盘的具体美术、物理参数或帧率。
- 不把 Godot/Godot Node 生命周期纳入本契约。
- 不引入宿主侧持久化；钉入身份的保存由宿主负责。
- 不改变订单目标：订单仍只看类型计数，不看排列。

## 理由

用户要的是“可追踪的订单实现过程”。可追踪的最低条件不是动画好看，而是屏幕上的对象与世界里的实体一一对应。没有 `JarId`，插入一只 Jar 就会让后面所有下标漂移，视觉轨迹看起来像随机生成，也就无法证明“这只料真的被处理并交付”。

把快照和事件的职责分开，是为了避免宿主自己重建一套世界状态。快照给事实，事件给过程；宿主只做投影。

## 后果（原始提案文本；实施状态已由下方 2026-12-10 校正）

- 以下两项是 2026-12-07 的初始实施预期，**不再代表当前未完成任务**：Web DTO 与 FPS 前端需要改造；FPS 需要从直连 Core 迁移到 Runtime。它们已在 2026-12-08 前后完成主要迁移，详见上方“实现现状刷新”。
- 仍然成立的原则：资源区持续生成的每个 Jar 必须进入 Core 账本；数组下标不能作为实体身份。

### 2026-12-10 当前后果校正

- Web 与 FPS 当前均只引用 Contracts + Runtime；FPS 已使用稳定 JarId；Web 经 V3SessionDispatcher 访问 V3WorldSession，已提供 Commit / Execution Observation 读取。
- 当前待评审问题不再是宿主迁移，而是投影不变式的完整性、快照/事件冲突对账边界，以及 Runtime Commit 投影失败时 Commit 记录/诊断的可观察性（GOV-R045，见 54 号设计包）。
- 本 ADR 仍为待评审草案；此处实现事实校正不构成对契约的批准或公开 API 修改。

## 验收标准（测试先行）

1. 在资源区中间插入一只新 Jar 后，既有视觉弹珠仍绑定原 `JarId`，不发生串号。
2. 钉入相同身份重放命令日志时，视觉绑定顺序稳定；未钉入时允许漂移，但必须能被检测。
3. `JarMove` 动画使同一视觉对象从源槽位移动到目标槽位，不新建对象。
4. `JarChange` 动画保持 `JarId` 与槽位不变，只改变形状/液性表现。
5. 交付后视觉对象播放消耗动画并删除；订单区不显示成品库存。
6. 散装液变化不产生任何 Jar 视觉对象。
7. 视觉层重排槽位不触发任何 Core 写命令。
8. UI 上计划代价与事件代价使用不同标签，不以预测值冒充事实。

## 相关决策

- [ADR-0005：Jar 稳定身份下沉到 Core](adr-0005-jar-stable-identity-in-core.md)
- [ADR-0006：物理世界契约](adr-0006-physical-world-contract.md)
- [ADR-0007：过程契约](adr-0007-process-contract.md)
- [DESIGN-002：V3 能力差异审计与最小演进方案](../../../fps-world/docs/18-DESIGN-002-V3能力差异审计与最小演进方案.md)
- [ADR-0009：设计继承与废止规则](adr-0009-design-supersession-policy.md)（本契约是目标态；旧设计去留按该规则登记）
- [解析报告：求解器与执行过程](../../../解析报告-求解器与执行过程.md)
