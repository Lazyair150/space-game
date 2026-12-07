# ADR-0005：Jar 稳定身份下沉到 Core

- 状态：已接受并实施
- 日期：2026-12-07
- 契约版本：`1.0.0-preview.3` → `1.0.0-preview.4`（按 docs/43 属 **Minor**：新增成员 + 新增可选参数，旧宿主不受影响）
- 分支：`v3/event-model-contract`
- 关联：`fps-world/docs/17-DESIGN-001-领域对象图与生命周期.md`（O2）、`fps-world/docs/18-DESIGN-002-V3能力差异审计与最小演进方案.md`（GAP-JAR-ID / M-JAR）

## 问题

`fps-world/docs/15` §3.2 与 `docs/16` §4.3/§7 阶段 D 要求：右上角 Jar 输送带必须把每一颗 Jar 与 V3 提交事实一一对应，"不能只用 Element 字符串猜测资源身份"，"不得用随机数或数组位置伪造稳定身份"。

接手审计（源码核实，非沿用文档结论）确认原状态是**两层脱节**：

1. Core 的 `Jar` 没有身份字段，其类注释自陈"不是身份、不做回放"；提交快照 `JarResourceSnapshot` 明确声明"当前 Jar 没有稳定业务身份"，同形状同液性的两只 Jar 在快照中不可区分。
2. Runtime 有 `V3JarId`，但它是 Runtime 用 `ReferenceEqualityComparer` 字典**按对象引用现场生成的 Guid**，与 Core 无关。因此同一份命令日志重放后，同一只物理 Jar 会拿到**不同**身份；既有 `ReplayDeterminismTests` 的注释也自陈把 JarId 归一化排除在等价断言之外。

结论：即使 FPS 迁移到 Runtime，也只能拿到"本会话临时身份"，做不到跨会话/重放的"同一只 Jar"。输送带会串号，逐 Jar 锁定无法追溯。

## 决策

**把 Jar 稳定身份的权威位置放在 Core，Runtime 只做 1:1 投影。**

1. 新增 `JarId(Guid)`（与既有 `WorkbenchId` 同构），`Jar` 构造时确定，此后不随所在区、形状、液性或占用状态改变。显式传入优先，未传由 Core 生成。
2. `World` 的唯一 Jar 入口（`TryAddJar`/`BootstrapAddJar`/`TryAddJarToWorkbench` 共用的私有 `AddJar`）新增**身份唯一性**校验：世界里已存在携带同一 `JarId` 的另一只 Jar 时，以 `SlotRejectionCode.DuplicateIdentity` 拒绝，且不改动账本。
3. `JarResourceSnapshot` 首位新增 `JarId` 字段，使**提交事实**能指名是哪一只 Jar 入账/被锁/被交付。
4. Runtime `V3JarId` 改为**由 `Jar.Id` 派生**，不再自造 Guid；`IsLocked`/`LockedBy` 投影形状不变。Runtime 侧同样对重复身份做防御性拒绝。
5. 宿主钉入身份的入口：`V3InitialJar` 新增可选 `Identity`（与既有 `V3WorkbenchDefinition.Identity` 同构先例一致）；Runtime 新增 `AddJar(V3ResourceAddress, V3JarType, Guid? identity, out V3JarId)` 重载。原三参 `AddJar` 签名保留。

## 为什么不选其他方案

- **只在 Runtime 保持现状（引用→Guid）**：重放后身份漂移，无法承担跨会话投影，直接违背 docs/15 §3.2。
- **在 FPS Host 自建 Jar 身份表**：制造第二份账本，违背 `docs/16` §4.1（Presentation/Host 不得持有第二份资源账本）与 docs/15 §9.3。
- **用数组下标 + 类型字符串寻址**（FPS 当前 `ResourceJarStateDto(int Index, …)` 的做法）：插入/转移即漂移，乐观并发会误拒，正是 docs/15 §6 第 9 条列出的偏差。
- **把 Element/形状语义放进身份**：Element 属 FPS Host 语义，塞进 Core 违背 docs/15 §9.3 与 docs/16 §4.1 的职责边界。

## 影响

**Core**：`Jar` 增加只读 `Id`；新增身份重复拒绝分支（既有语义不受影响——原先不存在身份概念，无从拒绝）。Core 公开面未被快照测试锁定，新增 `public readonly record struct JarId` 不触发契约重锁。
**Contracts**：`V3InitialJar` 增加可选参数（Minor）。
**Runtime**：`RegisterJar` 改为派生；新增 `AddJar` 四参重载（Minor）。
**契约重锁**：`ApiPublicSurfaceTests` 的 Runtime 方法清单与版本常量按 43 号流程显式更新（该测试失败是设计中的"有意的摩擦"，用于强制走 ADR；本次为**新增**而非放宽断言）。
**FPS Host**：暂不受影响，仍直连 Core 且继续用索引寻址。稳定身份的**消费**属于后续 H-1/H-2（FPS 迁移 Runtime + 身份映射表）。
**测试**：新增 `JarIdentityTests`（10 项）覆盖 Core 身份稳定性、快照可区分性、重复身份拒绝、Runtime 派生、种子与钉入拒绝、以及重放复现；同时以"不钉入身份则重放漂移"反向锁定钉入的必要性。全量 `384 → 394`，0 失败。

## 未解决 / 后续

- FPS Host 尚未消费这条链路（`FpsWorld.csproj` 仍只引用 Core）。
- `docs/41` 的重放恢复示例（HOST-REPLAY-SAMPLE）现可改为"宿主保存钉入身份 + 命令日志"的可复现形态，仍待实施。
- 输送带 UI 与逐 Jar 锁定投影属 IMPLEMENT 阶段，须待 H-1/H-2 完成。
