# architecture/ — 决策记录

本目录保存**决策当时的记录**：为什么这么定、当时的问题是什么、被推翻的旧结论是什么。
现行事实（"现在代码是什么样"）在 [`../01`–`../07`](../README.md) 与源码里。

## 阅读规则

1. **ADR 不是现状说明书。** 状态为「待评审」的 ADR 描述的是目标契约；代码是否已满足，以现行文档和测试为准。
2. **行号、测试数量、文件清单是决策当时的快照**，可能已随重构漂移。读到具体行号时以当前源码复核，不要直接引用。
3. **状态标签含义**（ADR-0009 定义）：

   | 状态 | 含义 |
   |---|---|
   | 现行 | 与已评审契约一致，且被当前实现遵守 |
   | 待迁移 | 仍有效但当前实现未满足 |
   | 待重验 | 疑似基于错误理解，证据已核但结论未定 |
   | 已封存 | 已被明确替代，仅保留为历史证据 |

4. **本目录不引用 V3 之外的工程。** 宿主侧（角色、技能、UI、存档）的设计归宿主工程自己；V3 只描述机器本体与接入边界。
5. 过程文档（开工指导、实施日志、审计、验收报告、清理记录）已在 2026-12-10 清理中删除，其现行内容并入 `docs/01`–`docs/07`。
6. **状态口径**：既有 ADR 头部原状态标签保留不改；各 ADR 头部追加的「两轴注记（2026-12-15）」按 [ADR-0017](adr-0017-decision-and-implementation-status.md) 将旧标签映射为「决策状态 / 实现状态」两轴，仅作索引，不重新裁定批准状态、不改历史结论。新增 ADR 直接使用两轴字段。

## 索引

| 文件 | 主题 |
|---|---|
| [adr-0001](adr-0001-post-commit-readonly-observation.md) | 提交后只读世界观察 |
| [adr-0005](adr-0005-jar-stable-identity-in-core.md) | Jar 在 Core 中的稳定身份 |
| [adr-0006](adr-0006-physical-world-contract.md) | 物理世界契约：容量、占位、可用、边界结果 |
| [adr-0007](adr-0007-process-contract.md) | 过程契约：动作、阶段、结局 |
| [adr-0008](adr-0008-projection-contract.md) | 投影契约：同一只 Jar 如何被看见 |
| [adr-0009](adr-0009-design-supersession-policy.md) | 设计继承与废止规则 |
| [adr-0010](adr-0010-observation-stream-contract.md) | 观察流公开契约 |
| [adr-0011](adr-0011-workbench-identity-in-commit-observation.md) | 提交观察中的工作台身份 |
| [adr-0012](adr-0012-fixed-four-zone-model.md) | 固定四区模型边界 |
| [adr-0013](adr-0013-persistence-scope.md) | 持久化范围（Core 不负责持久化） |
| [adr-0014](adr-0014-game-time-adaptation.md) | 游戏时间适配（宿主节流） |
| [adr-0015](adr-0015-api-version-governance.md) | API 版本治理 |
| [adr-0016](adr-0016-world-capability-catalog-and-movement-channel.md) | 世界能力目录与区域间移动通道（H1–H5 已实施，**待统一评审**，不自行转正） |
| [adr-0017](adr-0017-decision-and-implementation-status.md) | 决策状态与实现状态分离（**已批准**；新 ADR 双轴字段规则） |
| [adr-0018](adr-0018-commit-snapshot-structural-sharing.md) | 提交观察快照的结构共享（**已批准，已完成**；B3） |
| [adr-0022](adr-0022-physical-rule-single-source.md) | 物理前置条件单一来源（**已批准，已完成**；B7） |
| [adr-0019](adr-0019-single-jar-identity-ownership.md) | 单一 Jar 身份所有权与查询边界（**已批准，已完成**；B2） |
| [adr-0020](adr-0020-commit-projection-diagnostics.md) | 提交观察投影失败的宿主可见性（**已批准，已完成**；B4，不新增公开成员） |
| [adr-0021](adr-0021-core-visibility-boundary.md) | Core 公开面收紧（**已批准，已完成**；方案 A，B1） |
| [adr-0023](adr-0023-order-plan-preview-and-internal-split.md) | 订单预览只读规划结果与 World/Execution 内部职责拆分（**已批准，已完成**；B6） |
| [adr-0024](adr-0024-zone-accepted-liquids-snapshot.md) | 区快照暴露接受液性约束与 P2 宿主跟进（**已批准，已完成**；`1.0.0-preview.24`） |
| [design-note-0002](design-note-0002-commit-object-model.md) | 提交对象模型 |
| [design-note-0003](design-note-0003-multi-liquid-resource-inventory.md) | 普通 Zone 的多液种库存 |
| [design-note-0004](design-note-0004-fixed-four-zone-model.md) | 固定四位置模型与工作台身份边界 |
| [design-note-0005](design-note-0005-host-runtime-api-boundary.md) | 宿主 / Runtime / Contracts 边界 |
| [design-note-0006](design-note-0006-web-projection-followup.md) | Web 投影跟进（已实施） |
| [supersession-register](supersession-register.md) | 替代登记表：12 条候选封存条目，全部「待重验」 |
