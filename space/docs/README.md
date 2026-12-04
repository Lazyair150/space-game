# Space 文档导航

> 本目录只维护 Space / Battle Runtime 侧的设计与实现文档。V3 的权威规则、接口、模型和文档不由本目录修改。

## 当前运行入口

- `space/index.html`：正式产品入口，直接使用 BattleApplication + BattleRuntime。
- `space/legacy.html`：保留旧版 `bundle.js` 入口，作为旧玩法回退与行为对照，不是正式默认入口。
- `space/battle-app.html`：Application 原型/Debug 验证页。
- `space/run.bat`：默认启动正式 `index.html`；Debug 参数仍使用单独调试入口。
- Browser CI 分别覆盖正式产品、Legacy 回退与 Application 原型入口；这些 Smoke 不等于完整 GUI/L6 或 V3 恢复验收。

## 当前文档职责

| 文档 | 职责 | 维护方式 |
|---|---|---|
| [SPACE-V3-INTEGRATION-BASELINE.md](./SPACE-V3-INTEGRATION-BASELINE.md) | 当前融合架构基线、职责边界、不变量、回归设计和验收门槛 | 维护经过整理的阶段性基线；候选和已确认内容必须分开 |
| [SPACE-V3-GATE-REVIEW.md](./SPACE-V3-GATE-REVIEW.md) | 当前持续推演工作区，记录 Gate A–E 及其跨门协调的详细分析 | 新的设计推演优先追加/修订此文档；及时修正过期状态 |
| [SPACE-V3-INTEGRATION-DESIGN.md](./SPACE-V3-INTEGRATION-DESIGN.md) | 融合设计的源头、领域概念、DEC 决策和历史演进 | 保留决策来源与设计演化；避免重复复制 Gate Review 的详细推演 |
| [SPACE-BATTLE-SCENARIO-WALKTHROUGH.md](./SPACE-BATTLE-SCENARIO-WALKTHROUGH.md) | 双舰完整战斗样例、联合时间线、异常分支和测试提取 | 架构讨论与端到端行为的共同参考场景 |
| [SPACE-BATTLE-IMPLEMENTATION-GUIDE.md](./SPACE-BATTLE-IMPLEMENTATION-GUIDE.md) | 模块职责、数据模型、实现顺序、开发循环和代码审查指导 | 未来实施主指导书；实现时按阶段推进 |
| [SPACE-BATTLE-P1-TIME-CORE.md](./SPACE-BATTLE-P1-TIME-CORE.md) | P1 逻辑时间内核骨架的实现范围、契约、测试与未覆盖项 | 实现记录；只记录已有代码与测试证据，不宣称 P1/Gate 完成 |
| [SPACE-BATTLE-P2-PULSE-K.md](./SPACE-BATTLE-P2-PULSE-K.md) | P2 固定脉冲、K、Tick 请求与 Inbox 逻辑屏障骨架 | 实现记录；只记录已有代码与测试证据，不宣称 P2/Gate 完成 |
| [SPACE-BATTLE-P3-ACTION-CORE.md](./SPACE-BATTLE-P3-ACTION-CORE.md) | P3 行动生命周期、阶段状态机与阶段事件描述 | 实现记录；只记录已有代码与测试证据，不宣称 P3/Gate 完成 |
| [SPACE-BATTLE-P4-RESOURCES.md](./SPACE-BATTLE-P4-RESOURCES.md) | P4 能力、占用、资源预留与冲突原因 | 实现记录；只记录已有代码与测试证据，不宣称 P4/Gate 完成 |
| [SPACE-BATTLE-P5-MOVEMENT.md](./SPACE-BATTLE-P5-MOVEMENT.md) | P5 移动路线、段提交与阻塞原因 | 实现记录；只记录已有代码与测试证据，不宣称 P5/Gate 完成 |
| [SPACE-BATTLE-P8-V3-ADAPTER.md](./SPACE-BATTLE-P8-V3-ADAPTER.md) | P8 V3 Adapter 请求状态、Inbox 去重、HTTP 映射 | 边界骨架；未接入战斗技能释放与 V3 Ready 结果 |
| [SPACE-BATTLE-SEMANTIC-MAPPING.md](./SPACE-BATTLE-SEMANTIC-MAPPING.md) | 战前船舶装配、能力 Profile 与 V3 形状/液性语义映射 | 骨架；未接入战斗环境与 UI |
| [SPACE-BATTLE-VERTICAL-SLICE.md](./SPACE-BATTLE-VERTICAL-SLICE.md) | 可运行的战斗垂直切片：船舶/武器/弹体/技能/终局 | 可运行垂直切片；未完整 |
| [SPACE-BATTLE-AUDIT-REMEDIATION.md](./SPACE-BATTLE-AUDIT-REMEDIATION.md) | 审计缺陷整改：因果阶段、同刻结算、技能射程、容量仲裁、门禁 | 第一批已修复；Runtime 部分集成 |
| [SPACE-BATTLE-RUNTIME-CONTRACT.md](./SPACE-BATTLE-RUNTIME-CONTRACT.md) | Timeline、Pulse/K、Combat、Action、Resources、Assembly、Movement、V3 Adapter Port 的 Runtime 集成契约 | Runtime 总线已接通；不是完整产品 |
| [SPACE-BATTLE-ACCEPTANCE-PLAN.md](./SPACE-BATTLE-ACCEPTANCE-PLAN.md) | L0–L6 测试分层、核心不变量、故障注入和验收门槛 | Runtime 与战斗系统测试计划 |
| [SPACE-PRODUCT-INTEGRATION-ROADMAP.md](./SPACE-PRODUCT-INTEGRATION-ROADMAP.md) | 从当前代码到“启动后可玩到 V3 融合版”的完整产品交付路线 | 当前产品集成主路线，按 Phase 执行 |
| [SPACE-LEGACY-FEATURE-MIGRATION-MAP.md](./SPACE-LEGACY-FEATURE-MIGRATION-MAP.md) | 原版地图、单位、技能、AI、任务、HUD、图鉴和流程迁移矩阵 | 产品连续性清单，逐项补证据与状态 |
| [SPACE-APPLICATION-INTEGRATION-CONTRACT.md](./SPACE-APPLICATION-INTEGRATION-CONTRACT.md) | index.html、Application Facade、Battle Runtime、battle.html 的职责与命令/Read Model 契约 | 正式 UI 与 Runtime 集成约束 |
| [SPACE-PLAYABLE-RELEASE-ACCEPTANCE.md](./SPACE-PLAYABLE-RELEASE-ACCEPTANCE.md) | 正式入口、原版功能、Runtime、V3、恢复和 GUI 发布阻断清单 | 交付验收清单；未验证不得打勾 |
| [SPACE-REPAIR-EXECUTION-LOG.md](./SPACE-REPAIR-EXECUTION-LOG.md) | 产品缺陷、已提交修复、真实阻断项与下一批代码修复顺序 | 当前工程修复状态事实记录 |\n| [SPACE-V3-WEB-CONTRACT-AUDIT.md](./SPACE-V3-WEB-CONTRACT-AUDIT.md) | V3 Web 当前公开 HTTP 路由、GameSession 权威和可靠 Tick 对账缺口 | 只读契约审计；V3 生产适配发布门禁 |
| [SPACE-APPLICATION-BOUNDARY-IMPLEMENTATION.md](./SPACE-APPLICATION-BOUNDARY-IMPLEMENTATION.md) | Application 命令边界、幂等、订阅、Read Model 与正式 UI 接入状态 | APP 集成实施记录 |
| [../SPACE.md](../SPACE.md) | 旧 JavaScript 原型的玩法说明、运行入口和代码结构 | 作为旧原型说明，不作为当前 V3 融合架构规范 |

## 阅读顺序

1. 新读者先看 [SPACE.md](../SPACE.md)，了解仓库中旧 JavaScript 原型的范围与运行方式。
2. 理解当前融合目标时，先看 [融合基线](./SPACE-V3-INTEGRATION-BASELINE.md)。
3. 需要追溯概念来源和用户决策时，看 [融合设计方案](./SPACE-V3-INTEGRATION-DESIGN.md)。
4. 需要继续当前设计推演时，看 [Gate Review](./SPACE-V3-GATE-REVIEW.md)。
5. 需要理解完整战斗如何运行时，看 [双舰战斗样例](./SPACE-BATTLE-SCENARIO-WALKTHROUGH.md)。
6. 未来开始编码时，以 [实施指导书](./SPACE-BATTLE-IMPLEMENTATION-GUIDE.md) 为主，并用 [验收与测试计划](./SPACE-BATTLE-ACCEPTANCE-PLAN.md) 检查每个阶段。
7. 查看 P1 时间内核已实现的范围、契约和未覆盖项，读 [P1 时间内核骨架](./SPACE-BATTLE-P1-TIME-CORE.md)。
8. 查看 P2 固定脉冲/K/Inbox 屏障的骨架边界，读 [P2 脉冲与 K](./SPACE-BATTLE-P2-PULSE-K.md)。
9. 查看 P3 行动生命周期与阶段状态机，读 [P3 行动内核](./SPACE-BATTLE-P3-ACTION-CORE.md)。
10. 查看 P4 能力/资源预留与冲突原因，读 [P4 资源与能力](./SPACE-BATTLE-P4-RESOURCES.md)。
11. 查看 P5 移动路线与段提交的骨架，读 [P5 移动](./SPACE-BATTLE-P5-MOVEMENT.md)。
12. 查看 V3 Adapter 的请求状态与 HTTP 边界，读 [P8 V3 Adapter](./SPACE-BATTLE-P8-V3-ADAPTER.md)。
13. 查看战前船舶装配与 V3 语义映射，读 [船舶装配与语义映射](./SPACE-BATTLE-SEMANTIC-MAPPING.md)。
14. 查看可运行垂直切片与浏览器入口，读 [战斗垂直切片](./SPACE-BATTLE-VERTICAL-SLICE.md)。
15. 查看本轮审计整改与未完成边界，读 [审计整改记录](./SPACE-BATTLE-AUDIT-REMEDIATION.md)。
16. 查看 Runtime 已接与未接边界，读 [Runtime 契约](./SPACE-BATTLE-RUNTIME-CONTRACT.md)。
17. 以 [产品集成路线图](./SPACE-PRODUCT-INTEGRATION-ROADMAP.md) 作为从当前状态走到正式可玩版本的主执行顺序。
18. 以 [原版功能迁移矩阵](./SPACE-LEGACY-FEATURE-MIGRATION-MAP.md) 防止旧玩法、内容和 UI 信息丢失。
19. 以 [Application 集成契约](./SPACE-APPLICATION-INTEGRATION-CONTRACT.md) 约束正式 UI 与 Runtime 的关系。
20. 以 [正式可玩版本验收清单](./SPACE-PLAYABLE-RELEASE-ACCEPTANCE.md) 判断能否交付。
21. 跟踪实际代码修复和阻断项，读 [产品修复执行记录](./SPACE-REPAIR-EXECUTION-LOG.md)。

## 文档治理规则

- 同一个稳定结论只保留一个主要维护位置；其他文档使用链接或简短摘要，不复制整段内容。
- Baseline 是整理后的当前基线，不替代设计决策的历史来源。
- Gate Review 是持续推演工作区，不应长期保留已明显过期的状态标题或互相冲突的候选规则。
- Design 文档保留重要 DEC、概念定义和决策演化，不再承担每一轮详细推演的唯一工作区。
- 旧原型中的资源、技能、回合和结算行为，不自动成为当前融合设计规则。
- 文档中的“已确认”“推荐”“候选”“待验证”“已实现”必须严格区分；没有代码和测试证据，不得写成已实现。
- 任何 Space 文档不得要求 V3 认识 Space 的战场、行动、BTU、组件能力或技能语义，也不得借融合便利修改 V3 的内部契约。
- 实施指导书描述的是未来工程路线；除非有代码与测试证据，不得把规划内容写成已实现。
- 战斗样例是架构验证输入，不是最终玩法数值和规则冻结文件。
- 测试计划中的 Pass 只能由实际测试报告证明，不能因文档写完而宣称通过。

## 清理记录（2026-12-04）

- 移除了独立的 P0-02 BTU 临时讨论文件。它的 DEC-012 决策来源保留在融合设计文档中；当前 BTU、固定回合、系统脉冲、K 和因果调度基线以 Baseline 与 Gate Review 为准。
- 移除该文件是清除已被后续文档覆盖且包含过时 Tick 窗口候选的重复入口，不是删除 DEC-012 决策历史。
- 保留 SPACE.md，因为它仍承担旧 JavaScript 原型的运行和实现说明，并明确标注不代表当前融合架构。


## 战斗系统指导文档（2026-12-04）

- 新增双舰完整战斗样例，作为 Gate A–C 与四类行动的联合验证场景。
- 新增战斗系统实施指导书，定义模块职责、关键数据、实施阶段、开发循环和代码审查要求。
- 新增验收与测试计划，定义 L0–L6 测试分层、核心不变量、故障注入和 Gate 验收。
- 三份文件均为未来实施指导与测试设计，不代表功能已经实现。
- 首版建议对影响战斗逻辑的 V3 Tick 采用逻辑时间屏障：等待结果对账期间墙钟可等待，但 BTU 不前进；该建议只约束 Space Runtime，不修改 V3。


## 产品级融合交付文档（2026-12-04）

- 新增产品集成路线图，明确从现有 Runtime 总线到正式可玩 V3 融合产品的 Phase 0–9 工作。
- 新增原版功能迁移矩阵，防止地图、单位、技能、AI、任务、图鉴、HUD 和玩家流程在重构中丢失。
- 新增 Application 集成契约，规定 index.html 为正式入口、battle.html 为调试入口，UI 通过命令和只读 Read Model 与 Runtime 协作。
- 新增正式可玩版本验收清单，要求真实 V3 闭环、恢复能力、原版功能连续性和 GUI 端到端证据。
- 这些文件是完整实施指导与发布门槛，不代表代码已完成；当前最大的产品缺口仍是把 Runtime 接回原版正式入口。


### APP-02 地形模型

- [Terrain Domain 实施记录](./SPACE-APPLICATION-BOUNDARY-IMPLEMENTATION.md#9-app-02terrain-domain-第一批实现)：记录六种原版地形语义、TerrainBoard 和 DTO 映射边界。

本地启动：双击 `space\\run.bat`，默认进入正式入口 `index.html`；使用 `space\\run.bat --debug` 打开 `battle.html` 调试入口。


V3 Web 公开接口审计：参阅 [SPACE-V3-WEB-CONTRACT-AUDIT.md](./SPACE-V3-WEB-CONTRACT-AUDIT.md)。该文档只记录 Space 侧依赖与阻断，不修改 `v3/`。


Application/Runtime 独立验证入口（不替换正式旧入口）：

- 在项目目录执行 `run.bat --app`，或 `npm run start:app`。
- 页面为 `battle-app.html`，验证 Legacy Scenario → BattleApplication → Runtime → Read Model → Canvas 的移动、敌方移动与 Telegraph 切片。
- 这是迁移验证页面，不是最终完整游戏；正式入口仍为 `index.html`，在所有旧玩法迁移和验收完成前不切换。


### 最新实施状态（2026-12-04）

- BattleApplication 原型已具备玩家移动/技能、敌方移动/Telegraph 的先计划后统一结算切片。
- Timeline 具有终局屏障；地形回复只在后续 RoundStart 边界执行。
- 浏览器 Smoke 对 WEGO 计划/统一结算流程进行验证。
- 正式可玩版本仍以 `SPACE-PLAYABLE-RELEASE-ACCEPTANCE.md` 为准；不能把原型入口或 CI 通过等同于完整 V3 融合可玩。
