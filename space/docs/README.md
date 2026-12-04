# Space 文档导航

> 本目录只维护 Space / Battle Runtime 侧的设计与实现文档。V3 的权威规则、接口、模型和文档不由本目录修改。

## 当前文档职责

| 文档 | 职责 | 维护方式 |
|---|---|---|
| [SPACE-V3-INTEGRATION-BASELINE.md](./SPACE-V3-INTEGRATION-BASELINE.md) | 当前融合架构基线、职责边界、不变量、回归设计和验收门槛 | 维护经过整理的阶段性基线；候选和已确认内容必须分开 |
| [SPACE-V3-GATE-REVIEW.md](./SPACE-V3-GATE-REVIEW.md) | 当前持续推演工作区，记录 Gate A–E 及其跨门协调的详细分析 | 新的设计推演优先追加/修订此文档；及时修正过期状态 |
| [SPACE-V3-INTEGRATION-DESIGN.md](./SPACE-V3-INTEGRATION-DESIGN.md) | 融合设计的源头、领域概念、DEC 决策和历史演进 | 保留决策来源与设计演化；避免重复复制 Gate Review 的详细推演 |
| [../SPACE.md](../SPACE.md) | 旧 JavaScript 原型的玩法说明、运行入口和代码结构 | 作为旧原型说明，不作为当前 V3 融合架构规范 |

## 阅读顺序

1. 新读者先看 [SPACE.md](../SPACE.md)，了解仓库中旧 JavaScript 原型的范围与运行方式。
2. 理解当前融合目标时，先看 [融合基线](./SPACE-V3-INTEGRATION-BASELINE.md)。
3. 需要追溯概念来源和用户决策时，看 [融合设计方案](./SPACE-V3-INTEGRATION-DESIGN.md)。
4. 需要继续当前设计推演时，看 [Gate Review](./SPACE-V3-GATE-REVIEW.md)。

## 文档治理规则

- 同一个稳定结论只保留一个主要维护位置；其他文档使用链接或简短摘要，不复制整段内容。
- Baseline 是整理后的当前基线，不替代设计决策的历史来源。
- Gate Review 是持续推演工作区，不应长期保留已明显过期的状态标题或互相冲突的候选规则。
- Design 文档保留重要 DEC、概念定义和决策演化，不再承担每一轮详细推演的唯一工作区。
- 旧原型中的资源、技能、回合和结算行为，不自动成为当前融合设计规则。
- 文档中的“已确认”“推荐”“候选”“待验证”“已实现”必须严格区分；没有代码和测试证据，不得写成已实现。
- 任何 Space 文档不得要求 V3 认识 Space 的战场、行动、BTU、组件能力或技能语义，也不得借融合便利修改 V3 的内部契约。

## 清理记录（2026-12-04）

- 移除了独立的 P0-02 BTU 临时讨论文件。它的 DEC-012 决策来源保留在融合设计文档中；当前 BTU、固定回合、系统脉冲、K 和因果调度基线以 Baseline 与 Gate Review 为准。
- 移除该文件是清除已被后续文档覆盖且包含过时 Tick 窗口候选的重复入口，不是删除 DEC-012 决策历史。
- 保留 SPACE.md，因为它仍承担旧 JavaScript 原型的运行和实现说明，并明确标注不代表当前融合架构。
