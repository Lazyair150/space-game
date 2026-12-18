# codeworld — 只读代码的世界拆解空间

这个空间**不读** `v3/docs/`、`v3/README.md`、任何交接说明、任何 ADR、任何"应该怎样"的过程指导。
它只允许一种输入：`v3/src/**` 与 `v3/tests/**` 的源码本身。

存在的理由：项目里的文字层（60+ 篇设计/审计/计划文档）会污染拆解判断——文档描述的是**作者当时的意图**，
代码描述的是**现在真实运行的世界**。两者已经分叉过多次（`QueueCancelledFact` 丢失、`TrySchedule` 迁移、
`run.bat` 编码），继续以文档为坐标系只会重复这类错误。

## 目录

| 路径 | 内容 |
|---|---|
| `RULES.md` | 构造与描述规则。**先读这个**，它决定什么算一条有效陈述 |
| `index/00-代码事实索引.md` | 机械事实：文件、行数、可见性、类型清单。零解释 |
| `worlds/W1-物理世界.md` | Zone / Workbench / Jar / 队列：库存与容量的唯一权威 |
| `worlds/W2-提交世界.md` | World 转移协调、意图账本、信封、参与者、观察者 |
| `worlds/W3-过程世界.md` | Execution 及其动作处理器、终态清理、事件流 |
| `worlds/W4-模型世界.md` | 规则空间、数量求解、液体流分配、计划物化 |
| `worlds/W5-协调世界.md` | WorldScheduler / Monitor / OrderStatus / OrderLibrary / WorldInvariants |
| `worlds/W6-宿主会话世界.md` | V3WorldSession 及投影、映射、身份索引 |
| `worlds/W7-传输与供给世界.md` | V3SessionDispatcher / 端点 / ResourceSupplyEngine / Runner |
| `hazards/00-隐患登记.md` | 从代码里挖出的隐患，按证据等级分级 |

## 使用方式

1. 读 `RULES.md` 建立判据。
2. 按 `W1 → W7` 顺序读世界文件——顺序即依赖方向（被依赖者在前）。
3. `hazards/` 里每条都带 `文件:行` 与触发条件；A 级可写测试复现，B 级给出精确触发条件，C 级标注"当前不可达"及原因。
4. 这个空间**不修改 v3 任何文件**。它是一张地图，不是施工图。

## 当前状态（2026-12-10）

**已通读的源码范围**：`v3/src/**` 全部 6 个项目（Core 72 文件、Runtime 6、Web 11、Contracts 1），包括两个最大的核心文件 `Domain/World.cs`（1209 行）与 `Solving/Execution.cs`（1128 行）的完整正文。

**已写入**：`RULES.md`、`index/00-代码事实索引.md`、`worlds/W1`–`W7`、`hazards/00-隐患登记.md`（24 条，A 级 10 / B 级 8 / C 级 6）。

**尚未覆盖**：

- `v3/tests/**` 只做了引用点搜索（用于判断"某符号是否只被测试引用"），未逐文件通读。
- `obj/` 生成物未纳入。
- 隐患登记中 B / C 级的"当前不可达"判断基于 `src/` 的调用点搜索；若宿主侧新增调用路径，需重新定级。

**编号约定**：`H-19` 因合并入 `H-11` 而空缺，避免与各世界文件中的引用错位。
