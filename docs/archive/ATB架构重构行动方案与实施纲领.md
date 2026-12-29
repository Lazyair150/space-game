# ATB 架构重构行动方案与实施纲领

> 版本：1.0  
> 制定日期：2026-12-28  
> 适用分支：`atb/code-review-hardening`  
> 制定基线：`6d4d25883761123d50fd275d934333400340370f`  
> 文档性质：架构重构的执行纲领、阶段门槛与验收标准  
> 当前策略：暂停持久化命令幂等专项，优先完成架构边界、状态所有权和模块职责收口。

---

## 0. 执行摘要

本纲领的目标不是把现有代码机械地拆成更多文件，也不是为了追求“分层整齐”而引入抽象。目标是让 ATB 成为一个**边界清晰、状态所有权明确、战斗规则可解释、事务可验证、模块可独立演进**的模块化单体。

重构遵循以下顺序：

1. **建立真实基线与架构约束**：确认项目依赖、运行入口、状态所有者、提交边界和回放语义。
2. **收紧依赖方向**：Authority 不再选择或依赖具体 V3 适配器；由外层组合根装配。
3. **收敛 Host 会话协调**：把会话生命周期与用例编排从大型服务中分离，保留唯一状态所有者。
4. **明确角色集合聚合和归档边界**：拆开库存规则、文档迁移、文件读写和归档提交职责。
5. **整理 Preparation 聚合**：抽离纯计算和只读投影，写状态仍通过 PreparationSession。
6. **完成回放、事件和投影语义分层**：不同机制明确范围、版本和安全等级。
7. **整理 Browser 组合根和功能模块**：按变化原因拆分，不按行数或 UI 页面盲目拆分。
8. **建立可重复验证矩阵**：单元、架构、Host 集成、浏览器 E2E 和持久化故障测试各自负责不同风险。

每个实施切片必须形成一个可审查的提交，包含必要代码、测试和文档。不得把未执行测试写成通过，不得依赖 CI 完成当前操作，不得在一个切片中混入多个互不相关的重构。

## 1. 架构目标

### 1.1 目标形态

继续采用模块化单体，不拆微服务。目标依赖关系：

```text
Browser (ES Modules)
       |
     HTTP
       |
      Host  --------------------------+
       |                              |
       |                         Composition Root
       |                              |
       +------ Contracts              +---- V3Integration
       |                                     |
       +------ Authority                    ResourceWorld
       |          |
       |          +------ Kernel
       |          |
       |          +------ Characters Ports
       |
       +------ Characters
       
Transport -> Contracts

V3Integration -> Characters + ResourceWorld.Runtime
ResourceWorld.Runtime -> ResourceWorld.Core + ResourceWorld.Contracts

Kernel / Contracts / Characters / ResourceWorld.Core / ResourceWorld.Contracts
    不依赖 Host、Authority 或具体集成适配器
```

这是职责与依赖方向目标，不要求所有运行时对象都由 Host 直接创建。具体组合根可根据现有启动结构落在 Host 的 Composition/Bootstrap 层，但必须处于业务策略层之外。

### 1.2 模块职责目标

| 模块 | 应拥有的内容 | 不应拥有的内容 |
|---|---|---|
| Kernel | 战斗模拟状态、行动执行、伤害结算、战斗事实和内核回放 | HTTP、玩家档案、浏览器 UI、具体资源世界实现 |
| Contracts | 跨边界命令、请求、快照、投影、回放 DTO | 业务状态、具体引擎类型、Host 实现 |
| Characters | 角色定义/个体领域、资源域、领域端口和领域快照 | V3 类型、Host、战斗会话生命周期 |
| ResourceWorld | 资源世界自身的领域模型、求解和运行时状态 | ATB Host/UI 和战斗行动规则 |
| V3Integration | Characters 端口到 ResourceWorld 的适配 | Authority 决策、Host 会话策略 |
| Authority | 准备/战斗权威状态、规则编译、战斗会话与角色资源域协作、信息投影 | HTTP、文件读写、浏览器状态、具体 V3 默认实现选择 |
| Host | 应用用例、会话生命周期、玩家集合持久化、HTTP 和组合根 | 复制 Kernel/Characters 领域规则 |
| Browser | 交互状态、渲染、命令构造和投影消费 | 战斗权威状态、库存权威状态、隐藏信息 |

### 1.3 状态所有权目标

每种可变状态只允许一个权威写入者：

- **KernelMatch**：单场战斗的模拟事实。
- **CharacterDomain**：单角色资源域内的模块、装配、资源读数和领域版本。
- **PreparationSession**：准备阵容、槽位、部署、技能配置、锁定和 Preparation Revision。
- **AuthoritySession / AuthorityDomainStore**：战斗会话中的权威协调与角色资源域集合；具体写权限须按子域划分，避免重复持有同一事实。
- **PlayerCharacterCollectionStore**：玩家角色/装备/技能个体库存与持久化文档。
- **LocalDuelSessionCoordinator（目标概念）**：只拥有 Host 会话生命周期引用和切换状态，不复制上述领域事实。
- **Browser Store**：只持有最近服务端投影与短暂 UI 状态。

任何新字段、缓存、投影和 DTO 都必须回答：谁拥有它、谁可以写、它何时失效、能否从权威状态重建。

## 2. 重构总原则

### P0：不可破坏的架构不变量

1. 单一权威状态所有者；同一事实不得在两个聚合中各自可写。
2. 依赖向内；领域层不依赖 Host、浏览器或具体基础设施适配器。
3. 模板身份、库存个体身份、战斗 UnitId、模块实例身份和后端句柄严格区分。
4. 快照必须说明创建时点、内容版本、可变性和生命周期。
5. 命令先校验再提交；拒绝或异常不能留下部分领域变更。
6. 跨聚合/跨存储提交必须显式说明事务边界、补偿动作和失败后状态。
7. 公开、席位私有、Authority 内部信息分层；投影和回放不能绕过访问控制。
8. 随机种子、命令顺序、内容摘要、规则配置和必要的资源世界身份应足以解释战斗差异。
9. Domain Event、战斗事实、命令转录、持久化记录、Replay DTO 不得混称为“日志”。
10. 测试状态必须分级记录：已编写、静态审查、实际执行、CI 执行。
11. 文件拆分必须伴随职责边界变化；只移动代码不算架构完成。
12. 每个切片保持行为等价，除非任务明确批准改变领域语义。

### P1：实施纪律

- 优先抽取纯函数、只读解析器、投影器和编译器；其次才抽服务对象或接口。
- 接口必须代表稳定的业务边界或可替换依赖，不为每个类机械增加接口。
- 不把 partial 文件拆分当作聚合拆分。
- 不把静态 UseCase 改名成 Service 就视为应用层完成。
- 不把内存缓存当作持久化，不把 Revision 当作 CommandId。
- 不为了消除循环依赖而把领域规则搬到 Host。
- 不同时重构多个状态所有者；一次只改变一个边界。
- 保留旧行为的测试作为迁移保护，等价替换后再清理重复测试。

## 3. 分阶段行动路线

## 阶段 A：基线核验和架构约束固化

**目标：** 在生产代码改动前，把当前项目引用、启动组合、关键对象创建路径和状态所有权核验到具体文件/类型。

**任务：**
- A1. 列出全部项目引用边，生成程序集依赖矩阵；标注禁止引用方向。
- A2. 找出 AuthoritySetup、Host Bootstrap、测试工厂中所有 CharacterDomainBackendFactory 的创建位置。
- A3. 绘制 PreparationSession → PreparationCompiler → AuthoritySetup → AuthoritySession → KernelMatch 的真实创建路径。
- A4. 绘制 PlayerCharacterCollectionStore 的加载、修改、暂存、归档写入、失败恢复路径。
- A5. 对 Kernel Replay、HostTranscript、只读 Replay、ResourceWorld 内部事件记录分别列出输入、覆盖状态、持久性、版本、重建能力。
- A6. 为每个关键聚合列出可变字段、唯一写入口、快照出口和提交点。

**验收：**
- 依赖矩阵与实际 csproj 一致。
- 每条关键运行路径均可定位到具体类/方法。
- 所有已知状态均有明确权威所有者；不确定项登记为风险，不臆测。
- 形成基线测试清单，标明当前哪些测试可运行、哪些环境阻塞。

**退出条件：** A1–A6 的事实清单完成并入档。阶段 A 不要求生产代码改动。

## 阶段 B：Authority 与具体资源适配器解耦（最高优先级）

**现状问题：** Authority 项目引用 V3Integration，AuthoritySetup 默认构造 V3DomainBackendFactory。权威应用层因而知道具体适配器。

**目标：** Authority 仅依赖 Characters 暴露的后端工厂/端口契约；具体 V3 实现由外层组合根选择并注入。

**任务切片：**
- B1. 核对 Characters 当前端口契约、AuthoritySetup 的默认工厂、所有构造调用点及测试替身。
- B2. 确认工厂契约属于哪个领域边界。优先复用 Characters 已有的 ICharacterDomainBackendFactory；若确需新增契约，先说明为何现有端口不足。
- B3. 移除 Authority 对 V3Integration 的项目引用和直接类型引用；AuthoritySetup 改为要求注入工厂，或通过不依赖具体适配器的显式配置提供工厂。
- B4. 在 Host Composition Root 中注册 V3DomainBackendFactory，并把工厂传入 Authority 创建路径。
- B5. 更新测试：Authority 单测使用 fake backend；Host/集成测试验证真实 V3 工厂已被装配。
- B6. 增加架构测试，禁止 Authority 引用 V3Integration；禁止 Kernel、Characters、Contracts 引用 Host/Integration。

**验收：**
- Authority csproj 不再引用 V3Integration。
- Authority 源码不再出现 V3DomainBackendFactory 等具体 V3 类型。
- 正常 Host 启动仍装配 V3 后端。
- fake backend 可独立测试 Authority 行为。
- 不改变 CharacterDomain 的事务、fork/adopt、资源读数和战斗结果语义。
- 构建/测试实际执行情况如实记录。

**风险控制：**
- 不得通过把 V3 类型搬到 Authority 的抽象命名空间来伪装解耦。
- 不得让 Host 直接操作 CharacterDomain 内部状态。
- 不得为了测试方便创建第二套生产状态所有者。

## 阶段 C：Host 会话协调与用例边界收敛

**现状问题：** LocalDuelService 仍协调会话、准备/战斗切换、库存、转录和回放重建；用例抽取降低了方法密度，但部分用例仍以静态模块和具体可变对象为参数。

**目标：** Host 应用流程清晰；会话生命周期有明确协调者；领域状态仍由原领域对象拥有。

**任务切片：**
- C1. 为 LocalDuelService 的每个公开方法分类：查询投影、命令用例、会话生命周期、持久化、转录、Replay/导入导出。
- C2. 建立调用图，标出哪些方法同时写 PreparationSession、Store、Transcript 或 AuthoritySession。
- C3. 将纯查询投影、DTO 映射、转录格式验证等无副作用逻辑先抽出。
- C4. 将准备/战斗切换及当前会话引用的生命周期协调抽成单一 SessionCoordinator；它只协调对象生命周期，不复制领域状态。
- C5. 将命令用例逐步收敛为显式依赖的应用服务。仅在存在真实替换点时定义窄端口，例如档案提交器、时钟、ID 生成器或后端工厂。
- C6. 将 Replay 候选重建放入隔离上下文，验证成功后再替换当前会话；失败不得破坏当前活动会话。
- C7. 保持 LocalDuelLoop 的串行化语义；任何后台任务/异步执行不得绕过命令队列修改会话。

**验收：**
- LocalDuelService 只保留必要的兼容门面或组合协调，不再同时承载所有业务流程。
- 会话生命周期只有一个明确写入者。
- 用例依赖可读、可注入、可测试，不依赖全局单例。
- Replay 导入失败时活动会话与库存不变。
- 所有 Host API 的状态码、Revision、投影和错误语义保持不变，除非另有明确变更任务。

## 阶段 D：PlayerCharacterCollectionStore 聚合和持久化边界

**现状问题：** Store 的主文件、Archive、Composition 等 partial 文件仍是一个大类型；文件拆分不代表职责拆分。

**目标：** 保留单一玩家集合聚合提交边界，同时让文档迁移、文件 I/O、库存规则和装配规则可分别验证。

**任务切片：**
- D1. 列出 Store 管理的实体：角色个体、武器个体、防具个体、技能个体、装配引用、Profile、Schema/Revision。
- D2. 标注各实体唯一 ID、所有者、生命周期、引用完整性和删除策略。
- D3. 把 JSON DTO/Document 与运行时聚合模型区分；Document 不承担领域行为。
- D4. 抽出版本化 Archive Migrator：旧格式 → 当前 Document；迁移纯化、可重复、可测试。
- D5. 抽出 File Adapter：负责字节读取、原子写入、临时文件清理和 I/O 错误，不负责领域校验。
- D6. 将库存创建/删除/转移和装配一致性规则收敛到聚合行为组件；外部不能绕过聚合写内部集合。
- D7. 保持单一 SavePendingChanges/Commit 边界；所有候选变更在一次文档提交中生效。
- D8. 为写入失败、迁移失败、损坏档案、重复 ID、悬空引用和并发修改建立测试。
- D9. 单独审查 Store 与 PreparationSession 双向协调处：哪些 Profile 注册是跨聚合事务，哪些数据应只是引用。

**验收：**
- Document、Migrator、File Adapter 和库存聚合职责清晰。
- 同一库存个体不会同时被多个装配拥有（若规则要求唯一占用）。
- 悬空引用和重复身份在加载或提交边界被拒绝/修复，策略明确。
- 写入失败不产生部分提交；旧归档保持可读。
- 不通过引入第二份内存库存镜像制造同步问题。

**范围限制：** 本阶段不实现持久化 Command Receipt / HTTP 原结果重放；命令幂等仍为独立可靠性专项。

## 阶段 E：PreparationSession 聚合职责收敛

**现状问题：** PreparationSession 是合理的准备期聚合根，但承载较多命令、状态、验证、投影和编译协调。

**目标：** 保留 PreparationSession 唯一写入口，抽离纯计算和只读职责。

**任务切片：**
- E1. 列出全部可变状态、Revision 推进点、命令入口和 checkpoint 覆盖范围。
- E2. 将纯输入解析与规范化抽成 Resolver/Normalizer。
- E3. 将规则检查抽成 Validator；Validator 只读，不提交状态。
- E4. 将 View/DTO 构造抽成 Projector；不得暴露可变集合或后端句柄。
- E5. 将战斗配置编译抽成 Compiler；输入是明确快照，输出是不可变编译结果。
- E6. 保留聚合根负责命令校验、状态修改、Revision、锁定/消费和事件记录。
- E7. 审查 checkpoint 是否覆盖全部可回滚状态；新增字段必须同步纳入 checkpoint 或证明无需回滚。
- E8. 对每条命令验证：成功时 Revision 变化规则、拒绝时无状态变化、异常时回滚完整。

**验收：**
- 任何准备写操作仍经 PreparationSession。
- Resolver/Validator/Projector/Compiler 无副作用或副作用明确受控。
- 同一输入快照重复编译产生等价输出。
- 过期 Revision 被拒绝，拒绝命令不改变领域状态。
- checkpoint/restore 对新增状态完整。

## 阶段 F：Replay、Transcript、Domain Event 与投影语义

**目标：** 为不同机制建立严格术语和生命周期，防止错误地把某一种日志当成另一种日志。

**必须建立的分类表：**

| 机制 | 记录对象 | 是否权威 | 持久性 | 主要用途 |
|---|---|---|---|---|
| Kernel Replay | 内核命令/输入及确定性战斗重建所需数据 | 对战斗重建而言是输入来源，需结合版本与内容 | 以实际实现为准 | 战斗重建与诊断 |
| Kernel Events | 已发生的战斗事实 | 事实记录，不直接替代当前状态 | 以实际实现为准 | UI、统计、调试 |
| HostTranscript | Host 层操作序列 | 当前实现为进程内转录，不是玩家档案审计日志 | 当前非持久化日志 | 会话导入导出/重建辅助 |
| Read-only Replay DTO | 对外展示的回放投影 | 否 | 可随导出持久化 | 只读展示 |
| ResourceWorld Events/Commit Records | 资源世界内部操作事实 | 由 ResourceWorld 自身定义 | 以实际实现为准 | 资源求解、因果诊断 |

**任务切片：**
- F1. 逐个核对记录格式、命令覆盖范围、状态覆盖范围、版本字段、内容摘要和随机种子。
- F2. 明确哪些状态属于 Replay 初始条件，哪些必须由命令重建。
- F3. 明确 HostTranscript 中库存命令是重放操作还是初始档案前提；不可混合。
- F4. 对导出内容执行 Viewer 信息分级，隐藏信息不能因 Replay/诊断导出而泄漏。
- F5. 对不兼容版本、未知命令、缺失内容、校验失败定义明确拒绝策略。
- F6. 建立隔离重放测试：成功重放、非法命令、版本不兼容、中途失败、最终摘要不一致。
- F7. 保持命令收据/持久化幂等不在本阶段实现，除非未来专项重新批准。

**验收：**
- 每一种记录机制都有明确名称、数据范围、持久性、版本策略和消费方。
- Replay 不会把只读投影误当成完整领域状态。
- 不会因导出而泄露对手私有资源。
- 失败重放不会污染活动会话。

## 阶段 G：Browser 模块与组合根整理

**目标：** app.js 成为启动/依赖装配/少量跨功能协调入口；各 Feature 按变化原因组织。

**目标职责分组（具体命名以实际代码为准）：**
- Core：API、Store、DOM、格式化、公共状态订阅。
- Preparation：准备编辑器、个体库面板、阵位/槽位视图、准备命令。
- Battle：战斗命令编排、战斗展示/渲染、单位状态视图。
- Domain：角色/装备/资源域投影和细节展示。
- Replay：只读回放、会话转录、因果导航。
- App composition：模块初始化、依赖注入、路由/事件装配。

**任务切片：**
- G1. 为 app.js 每个函数标注所属职责和依赖。
- G2. 先迁移准备编辑器与个体库面板；保持数据契约不变。
- G3. 拆分战斗命令编排与战斗 DOM 渲染。
- G4. 将剩余跨域 UI 状态明确归属；避免 Store 变成所有领域状态的万能容器。
- G5. Replay 只能通过窄接口调用 Domain/Battle，不直接修改其内部状态。
- G6. 每个 Feature 增加独立单测或 DOM 行为测试；保留全流程 E2E。
- G7. 删除迁移后重复函数、死代码和旧全局入口。

**验收：**
- app.js 主要负责启动、依赖注入和跨模块装配。
- 每个 Feature 的输入/输出和可写状态边界清晰。
- 无隐式全局变量或循环依赖。
- 准备、战斗、回放、领域视图的既有行为与权限规则不回退。

## 阶段 H：架构验证与质量门禁

**目标：** 将架构规则从文档变成可自动检查的约束。

**测试层次：**

1. **Architecture Tests**：程序集引用方向、禁止具体适配器泄漏、公共 API/依赖边界。
2. **Kernel Unit Tests**：伤害包构成、目标防御结算、护甲溢出、多段/随机目标、固定点数与确定性。
3. **Characters Tests**：身份唯一性、资源域 fork/adopt、领域版本、模块生命周期与后端隔离。
4. **Authority Tests**：准备编译、权限投影、事务回滚、资源域隔离和战斗协调。
5. **Host Tests**：HTTP 契约、Revision、库存归档、错误恢复、Replay 候选重建。
6. **Browser Tests**：模块行为、命令请求、投影渲染、Viewer 信息隔离和关键 E2E。
7. **Integration Tests**：真实 V3 后端装配、资源世界与角色领域的端到端交互。

**验收：**
- 每条架构不变量至少有一项自动化验证，或明确记录无法自动化的原因。
- 每个重构切片运行其受影响项目测试；具备 SDK 时运行相关集成测试。
- 最终阶段执行全量测试；如果环境不具备，明确列出未执行项，不能以 CI 或静态检查代替。
- 关键路径有故障注入测试，而不只验证成功路径。

## 4. 优先级和依赖顺序

| 顺序 | 阶段 | 优先级 | 依赖 | 交付物 |
|---|---|---|---|---|
| 1 | A 基线核验 | P0 | 无 | 依赖矩阵、状态所有权图、记录语义表 |
| 2 | B Authority 解耦 | P1 | A | 移除具体适配器依赖的代码切片与架构测试 |
| 3 | C Host 会话协调 | P1 | A、B | 会话协调器和清晰用例边界 |
| 4 | D 玩家集合 Store | P1 | A、C 中相关提交边界确认 | 聚合/文档/迁移/文件适配器分离 |
| 5 | E PreparationSession | P1 | A、C | 聚合根与纯计算协作者边界 |
| 6 | F Replay/Transcript 语义 | P1 | A、C、D、E 的状态范围确认 | Replay 范围规范和重放测试 |
| 7 | G Browser 模块 | P2 | API/投影契约稳定 | 组合根与 Feature 边界 |
| 8 | H 质量门禁 | 持续执行，最终收口 | A–G 分阶段增加 | 自动架构测试和全量验证记录 |

注意：H 不是只在最后做；每一阶段都必须增加相应测试，最后统一验证。

## 5. 每个实施切片的标准流程

每轮操作严格按以下流程：

1. **刷新基线**：获取分支最新 HEAD、相关文件和既有执行记录。
2. **确认单一问题**：说明本轮要改变的边界、现状证据和非目标。
3. **画出变更前后依赖/状态流**：确认没有引入第二个状态所有者。
4. **先定义验收测试**：覆盖成功、拒绝、异常、回滚和必要的兼容路径。
5. **最小化实现**：只改本轮边界相关代码；不顺便格式化或重命名无关模块。
6. **执行可用验证**：运行实际可执行的测试；无 SDK/环境时明确报告未运行。
7. **复核差异**：检查项目引用、公开 API、调用点、序列化契约和文档。
8. **更新架构总览/审查档案/执行记录**：记录已完成、部分完成和遗留风险。
9. **单一提交**：每个完整逻辑切片一个提交，代码、测试和文档同提交。
10. **回读验证**：确认分支 HEAD、提交父节点和文件列表；不等待 CI。

## 6. 交付与完成判据

整个架构重构不能用“文件行数下降”或“接口数量增加”作为完成标准。最终必须满足：

- 依赖图与目标依赖方向一致，禁止引用由架构测试保护。
- 每个可变领域事实只有一个权威所有者。
- Kernel、Characters、Authority、Host 和 Browser 的职责及数据契约可独立解释。
- Host 会话切换、库存提交、Preparation 编译和 Replay 重建的失败路径可验证。
- 伤害结算保持攻击包构成、目标防御结算、结果提交的清晰分段。
- 内容定义、个体 Profile、准备快照和战斗输入之间的变换链清晰。
- Replay、Transcript、Domain Event 和 Projection 的语义不混淆。
- Viewer 信息分级在正常查询、回放、诊断和导出路径一致。
- Browser 组合根不承载领域业务规则。
- 自动化测试覆盖架构约束和关键故障路径；实际执行证据完整。
- 文档与代码一致，历史状态不会误导后续实施者。

## 7. 当前明确暂缓的事项

以下内容不进入当前主线：

- 持久化 Command Receipt、CommandId 和 HTTP 响应丢失后的原结果重放。
- 多进程/跨机器并发写入和分布式锁。
- 微服务化、消息总线化或数据库替换。
- 与当前架构缺口无关的大规模命名、格式化和文件搬迁。
- 未经需求验证的通用插件系统、事件框架、Repository/UoW 泛化。

暂缓不等于问题不存在；这些项目保留在风险清单，待架构主线稳定后独立评估。

## 8. 当前立即执行的下一步

**下一轮从阶段 A 的 A1–A3 开始，随后进入阶段 B。**

具体操作：
1. 重新读取当前 csproj 和 Architecture Tests，形成依赖矩阵。
2. 找出所有 AuthoritySetup、CharacterDomainBackendFactory 创建点和测试装配点。
3. 找出 PreparationCompiler 到 AuthoritySession 的真实创建链。
4. 以最小代码切片实施 Authority/V3Integration 解耦。
5. 在同一逻辑切片中加入禁止依赖的架构测试，并更新本纲领状态。

如果核验发现当前项目引用与本纲领目标有差异，先修订事实基线，再改代码；不允许为了满足文档而强行移动类型或制造不必要的抽象。

## 9. 执行状态记录

| 项目 | 状态 |
|---|---|
| 架构盘点 | 已完成静态盘点，详见《ATB当前架构总览与查漏补缺.md》 |
| 行动方案 | 本文已制定 |
| 生产代码实施 | 尚未开始本纲领阶段 A/B |
| .NET 测试 | 当前环境无可用 SDK，尚未运行 |
| CI | 不等待、不依赖 CI 作为本地操作前提 |
| 幂等专项 | 暂缓 |

后续每完成一个阶段或发现纲领需要调整，必须更新本节并保留变更依据。

## 10. 首轮实施记录：A1–A3 基线核验与 B 阶段适配器解耦（2026-12-28）

本节覆盖 A1–A3 的已核实事实，并记录优先级最高的 B 阶段实现。A4–A6 尚未完成，因此阶段 A 整体仍未验收通过。

### A1. 当前项目依赖矩阵

以下为本轮读取的全部 atb-demo/next 项目引用。箭头左侧项目引用右侧项目；空表示无项目引用。

**生产项目**

| 项目 | 当前引用 |
|---|---|
| AtbDuel.Kernel | 无 |
| AtbDuel.Contracts | 无 |
| AtbDuel.Characters | 无 |
| AtbDuel.ResourceWorld.Contracts | 无 |
| AtbDuel.ResourceWorld.Core | 无 |
| AtbDuel.ResourceWorld.Runtime | ResourceWorld.Contracts、ResourceWorld.Core |
| AtbDuel.V3Integration | Characters、ResourceWorld.Runtime |
| AtbDuel.Transport | Contracts |
| AtbDuel.Authority（本轮后） | Contracts、Kernel、Characters、Transport |
| AtbDuel.Host（本轮后） | Contracts、Authority、Characters、V3Integration |

**测试与工具项目**

| 项目 | 当前引用 |
|---|---|
| AtbDuel.Architecture.Tests | Kernel、Contracts |
| AtbDuel.Contracts.Tests | Contracts |
| AtbDuel.Kernel.Tests | Kernel、Contracts |
| AtbDuel.Characters.Tests | Characters、V3Integration |
| AtbDuel.Integration.Tests | Kernel、Characters、V3Integration |
| AtbDuel.Authority.Tests（本轮后） | Authority、Transport、Contracts、Characters、V3Integration |
| AtbDuel.Scale.Tests（本轮后） | Authority、Contracts、Characters、V3Integration |
| AtbDuel.V3Compatibility.Tests | Characters、V3Integration、ResourceWorld.Contracts、ResourceWorld.Runtime |
| AtbDuel.ResourceWorld.Tests | ResourceWorld.Core、ResourceWorld.Contracts、ResourceWorld.Runtime |
| AtbDuel.Host.Tests | Host、Contracts |
| AtbDuel.ContentTool | Characters |

依赖方向约束：Kernel、Contracts、Characters、ResourceWorld.Contracts/Core 不引用 Host、Authority 或具体集成适配器；Authority 不引用 Host 或 V3Integration；V3Integration 只作为外层适配器；Host 作为应用组合层可以引用并装配 V3Integration。

### A2. 后端工厂创建与装配位置

- 具体实现 V3DomainBackendFactory 定义于 AtbDuel.V3Integration/V3DomainBackend.cs；Default 是该适配器自身的共享实例。
- 生产应用选择具体适配器的位置现在只有 Host 启动组合根 AtbDuel.Host/Program.cs：注册 ICharacterDomainBackendFactory 实例，并传给 LocalDuelLoop。
- LocalDuelLoop 将工厂传给 LocalDuelService；实时准备创建、概念切换重建和 Transcript 隔离重建继续使用同一注入工厂。
- 固定夹具通过 HostFixtureFactory.BuildSession(..., backendFactory) 将工厂写入 AuthoritySetup。
- Authority 测试夹具和 Scale 测试夹具显式装配 V3 工厂；新增注入测试使用抛出型 fake factory 验证 Authority 确实调用外部传入的工厂。
- AuthorityUnitSetup.BackendFactory 仅保留可选的单单位覆盖；通常由 AuthoritySetup.BackendFactory 统一提供。Authority 不再选择具体适配器。

### A3. Preparation 到 Kernel 的真实创建链

常规准备流程：

Host Program DI Composition Root
→ LocalDuelLoop(ICharacterDomainBackendFactory)
→ LocalDuelService
→ CreatePreparation()
→ PreparationSession.Create(..., backendFactory)
→ PreparationSession.Compile()
→ 构造 AuthoritySetup（携带 BackendFactory）与 AuthorityUnitSetup
→ PreparationCompiler.Compile(setup, modulePlans)
→ AuthoritySession.Create(setup)
→ AuthoritySession 构造 CharacterDomain.Create(domain, injectedFactory, lifecycle)
→ 编译 UnitSeed
→ KernelMatch.Create(...)

PreparationCompiler 只负责把已验证准备配置物化为 AuthoritySession，不选择具体后端。Kernel 只接收编译后的 UnitSeed 与规则/策略，不接触 CharacterDomainBackendFactory 或 V3 类型。

固定夹具路径为 LocalDuelService → HostFixtureFactory.BuildSession → AuthoritySession.Create → CharacterDomain.Create → KernelMatch.Create。Transcript 候选重建通过新的 LocalDuelService 复用相同工厂，不会从 Authority 内部重新选择默认实现。

### B 阶段：Authority 与 V3Integration 解耦

**已实施：**

1. 删除 AtbDuel.Authority.csproj 对 AtbDuel.V3Integration.csproj 的项目引用。
2. 删除 AuthoritySetup 对 V3DomainBackendFactory 的 using 和默认构造；将中立的 ICharacterDomainBackendFactory 作为 AuthoritySetup 注入属性，并允许单位级显式覆盖。
3. AuthoritySession 创建 CharacterDomain 时只使用单位覆盖或 AuthoritySetup 注入的接口；缺少工厂且单位含资源域时明确拒绝，不再静默选择默认适配器。
4. PreparationSession 接收工厂并将其放入编译得到的 AuthoritySetup；PreparationCompiler 不引入具体适配器依赖。
5. Host 项目增加 V3Integration 引用；Program 作为组合根注册 V3 工厂。LocalDuelLoop、LocalDuelService 和 HostFixtureFactory 只接收 Characters 端口，不直接构造 V3 工厂。
6. 更新测试夹具显式提供工厂；新增 Authority 注入测试；架构测试禁止 Authority 引用 V3Integration，并检查 Host 启动组合根装配真实 V3 工厂。
7. 未更改 CharacterDomain fork/adopt、资源读取、模块安装、事务或 Kernel 战斗规则语义。

**验收静态结果：** Authority 项目依赖矩阵中已无 V3Integration；具体适配器选择集中在 Host Program；Authority 的运行时创建路径只依赖 Characters 端口。

**尚未完成：** A4 PlayerCharacterCollectionStore 状态/提交路径、A5 Replay/Transcript/Event 分类、A6 聚合状态所有权表仍待核验。阶段 A 不得标记整体完成。

**验证限制：** 本地环境执行 dotnet --info 返回 dotnet: command not found。因此本轮没有实际运行 .NET build/test；测试仅已写入，不能标记为通过。未触发或等待 CI。

### 下一步

以一个整体审查切片完成 A4–A6：归档候选与磁盘提交/失败恢复、各类回放记录的范围和权威性、关键聚合写入口与快照/提交点。随后进入阶段 C。持久化 Command Receipt 仍暂缓。

## 11. A4–A6 基线核验与档案保护修复（2026-12-28）

本轮完成 A4–A6 核验，并修复档案保护边界中的静默内存写入缺陷。阶段 A（A1–A6）现在具备完整的源码事实基线；B 阶段已在上一轮完成。

### A4. PlayerCharacterCollectionStore 的所有权与持久化链

**状态所有权**

- PlayerCharacterInventory：角色个体身份、席位归属、本体 Profile。
- PlayerCharacterCompositionStore：角色装配关系及对席位库存个体的引用。
- PlayerSkillInventory：按席位持有的技能个体，以及武器技能安装索引。
- PlayerWeaponInventory：按席位持有的武器个体与 Profile。
- PlayerArmorInventory：按席位持有的防具个体与 Profile。
- PlayerCharacterCollectionStore：协调跨库存引用、校验、档案组装、加载/迁移和提交；它不再复制一套平行库存镜像。
- PlayerCharacterCollectionFileAdapter：只负责 JSON 档案读取和临时文件写入/替换；不承载领域规则或迁移逻辑。

**加载和恢复**

- 当前档案 schema 为 11，兼容迁移 schema 4–10。
- Load 先重建各子库存，再验证角色、装配、技能、武器、防具之间的身份和引用完整性，执行必要的旧格式迁移与技能库存协调。
- JSON 无法读取、schema 不支持、实体无效或跨库存引用冲突时，设置 LoadWarning 并保留原档案；当前进程可以建立初始内存库存，但写入被禁止，不覆盖原始档案。
- 成功迁移且未触发保护时，迁移结果通过同一档案保存路径落盘。

**提交和失败恢复**

- Save 将角色、席位技能库存、装配、武器、防具序列化为同一个完整 PersistedDocument。
- FileAdapter 先写同目录唯一临时文件，再以覆盖移动替换目标档案；临时文件在 finally 中清理。
- 单项库存更新由所属子库存保留前态并在 Save 失败时恢复；跨域用例（角色/装备创建、装配保存、技能删除等）由 Host 用例捕获 PreparationSession.Checkpoint，在一个档案替换点提交，失败时同时恢复库存与 Authority 准备状态。
- CreateCharacter、CreateWeaponInstance、CreateArmorInstance 的 Host 正常路径均先 persist:false 暂存，再注册 Authority，最后 SavePendingChanges；转录只在提交成功后追加。
- SavePendingChanges 是暂存式多域修改的显式持久化提交点。Save 在无持久化路径或隔离副本模式下跳过写盘是有意行为；档案保护状态则必须拒绝写入，不能与隔离副本的静默写入模式混淆。

**本轮发现并修复**

原有 _archivePreserved 只在部分入口检查；角色创建（包括 persist:false 暂存）、席位转移、装配保存/清除和统一提交入口等缺少一致的前置拒绝。由于 Save 对受保护档案静默返回，可能造成内存状态改变而磁盘档案不变。

修复：集中增加 EnsureArchiveEditable()，在所有业务写入口和 SavePendingChanges 触碰内存前执行；受保护档案统一抛出 HostConflictException（HTTP 409 业务冲突）。保留 RemoveUncommittedCharacter、RestoreArmorInventory 等失败回滚/清理入口的必要可用性。直接持久化的 Create 也增加写盘失败后的内存回滚。扩展 ArchiveProtectionTests 覆盖 persist:false 暂存创建、SavePendingChanges、武器/防具删除等路径。

**边界说明：** 临时文件替换提供单文件替换边界；当前实现没有显式 fsync/目录同步协议，不把它描述为抵御任意断电的强持久性保证。当前也没有跨进程并发写锁；多进程并发仍属于暂缓事项。

### A5. Replay、Transcript、投影事件与资源提交记录的语义

| 记录类型 | 权威范围 | 内容/用途 | 持久性与限制 |
|---|---|---|---|
| Kernel ReplayLog | KernelMatch | 初始 UnitSeed/技能、规则集身份、已接受 Kernel 命令、配置摘要和最终摘要；用于确定性重建 | 内部权威回放数据，含未公开装备等隐藏事实，不得直接作为客户端投影 |
| Authority ProjectedReplay | AuthorityProjector | 按 ViewerScope 生成初始视图、事件流、最终视图 | 通过 FactAudience 与字段声明过滤；AuthorityOnly 不外发，Owner 只发所属玩家，Public 发给全部观察者；每个观察者独立连续编号，隐藏事件不造成序号缺口 |
| HostTranscript | HostTranscript | Host 已接受的准备、库存、概念选择、交接和战斗意图操作；用于导出/导入后重建 Host 会话 | 全量操作载荷可能包含角色/装备 Profile、技能个体等私有信息；不是只读观战投影，也不等同于 Kernel ReplayLog；当前保存在会话内存，按需导出 |
| ResourceWorld ExecutionEvent | ExecutionEventStream | 单次 Execution 的过程观察、步骤检查和状态展示 | 每次 Execution 自己编号；SchemaVersion 当前为 10；观察者异常被记录而不改变事件发布结果；不是持久化事件源，也不是世界提交账本 |
| ResourceWorld CommitEnvelope / WorldCommitRecord | World | 一次成功 Primitive Transition 的提交身份、事实、变更区/队列/通道和提交后版本 | World 内部追加账目；最多保留最近 256 个 envelope，并另存 Last；不是完整无限事件历史，不提供回滚/恢复 |
| ResourceWorld CommitFaultRecord | World | 提交在 Validate/Apply/Publish 等阶段发生故障的诊断与进度 | 与成功提交分开记录；RequiresRecovery=true，World 进入 faulted 状态并拒绝普通后续提交，不承诺自动回滚 |

HostTranscript 导入流程在新的 LocalDuelService/库存副本中预检：从当前库存重建转录起点，逐条重放已接受操作，经 Authority 正常命令路径验证，最终比较 Kernel digest；只有成功后才 ResumePersistence 并接管活动会话。失败候选不会替换活动会话或活动转录。

HostReadOnlyReplayExporter 只调用 AuthoritySession.ExportProjectedReplay(viewer)，并附加规则/准备协议上下文；它不导出 Kernel ReplayLog，也不把 HostTranscript 操作载荷混入观战输出。HostTranscriptDto 是导入/导出完整命令转录，应按有权限的会话工件处理，不能误当作公开回放 DTO。

ResourceWorld 的 CommitId 是 WorldIncarnationId 内的提交编号，WorldVersion 是提交后的世界版本，不是时间戳；WorldResourceSnapshot 是提交后当前状态快照，不支持按全局事件序号查询历史。ExecutionEvent.Sequence 是单次 Execution 内的观察序号。三者不能混用。

### A6. 关键聚合状态所有权、写入口和提交点

| 聚合/组件 | 唯一权威可变状态 | 主要写入口/提交边界 | 快照/观察出口 |
|---|---|---|---|
| LocalDuelService | 活动 Authority/Preparation 会话引用、概念、活动席位、Host 生命周期协调 | 服务聚合锁内的 Host 用例；候选会话验证后 AdoptSessionFrom | HostStateSnapshotter、只读回放导出 |
| PlayerCharacterCollectionStore 及子库存 | 角色、装配、技能、武器、防具库存及其引用 | 子库存命令；跨库存用例以 Save/SavePendingChanges 做单档案提交 | Host DTO、PersistedDocument |
| PreparationSession | 准备编成、部署、阵位、技能库存视图、角色/装备 Profile 注册、锁定/协议节点、Preparation Revision | Preparation 命令；多层 Host 命令使用同会话 Checkpoint/RestoreCheckpoint | PreparationSession.Views 投影；Compile 生成 AuthoritySetup |
| AuthoritySession | 权威协调、生命周期、公开 Revision、初始/隔离视图、域和投影的协调关系 | Authority 命令；Kernel 命令与 AuthorityDomainStore 的 fork/commit 边界 | ViewerScope 视图、ProjectedEvent、ProjectedReplay |
| KernelMatch | MatchState、确定性 RNG、已接受命令、Kernel 事件、Kernel Revision | Run：克隆 MatchState/RNG → 命令执行 → beforeCommit → 替换状态并追加事件 | State、Events、ReplayLog/摘要 |
| AuthorityDomainStore | 确认态 CharacterDomain 集合与累计 GlobalTick；活动命令期间另有 staged fork 集合 | BeginTransaction 创建全量 fork；CommitTransaction 先验证完整集合再 AdoptFork；失败 AbortTransaction | ConfirmedDomains/ActiveDomains 只读字典视图 |
| AuthorityProjector | 各 ViewerScope 投影事件流、已揭示武器身份和 Kernel→Viewer 序号映射 | 由 Authority 在 Kernel 提交后按事实声明投影 | 每个 Viewer 独立事件流、EventsAfter、ProjectedReplay |
| World | Zone/Workbench/MovementChannel 资源状态、版本、提交账本、故障状态 | RunTransition：验证 → 资源修改 → 事实契约/参与者 Validate → Apply → Publish → 落账 → 通知 | WorldCommitRecord/CommitEnvelope、CommitFaultRecord、WorldResourceSnapshot |
| Execution | 单次执行的阶段、待处理动作、锁/预留协作状态和步骤检查 | Execution 自身推进；资源实际变化通过 World.RunTransition | ExecutionEventStream（单次执行观察流） |

**关键提交点和版本边界**

- Preparation Revision 是准备聚合的乐观并发令牌，不是 CommandId，也不提供响应丢失后的结果重放。
- Kernel Revision 在已接受命令的 Run 提交时推进；命令拒绝不改变状态、Revision 或事件日志。
- Authority PublicRevision 属于对外权威视图版本，不与 Kernel Revision 或 Preparation Revision 等同。
- CharacterDomain fork/adopt 由 AuthorityDomainStore 管理；KernelMatch 的命令状态由 KernelMatch 自己克隆提交。二者通过 Authority 的命令边界协调，不由 Host 直接写入内部状态。
- World CommitId、WorldVersion、ExecutionEvent.Sequence 分别属于 World 提交身份、World 状态版本、单次 Execution 观察序号。
- 快照只代表其明确捕获时点；Host DTO、Preparation View、ProjectedReplay、WorldResourceSnapshot 均不是可写回的第二份权威状态。

### 阶段 A 验收

- [x] A1 项目依赖矩阵核验。
- [x] A2 后端工厂创建与组合根核验。
- [x] A3 Preparation 到 Kernel 的真实创建链核验。
- [x] A4 库存聚合、归档提交和失败恢复核验；修复档案保护静默写入缺口。
- [x] A5 Replay/Transcript/Projection/ExecutionEvent/World Commit 语义分类。
- [x] A6 关键聚合状态所有权、写入口、快照和提交点。

**阶段 A 已完成基线验收。** B 阶段 Authority/V3Integration 解耦已实施。下一步进入阶段 C：Host 会话协调与用例边界收敛。按纲领先做调用图与职责归类，再以一个有明确边界的切片提取查询投影/DTO/格式验证或会话生命周期协调；不为拆文件而拆文件。

**验证限制：** 本地没有 .NET SDK（dotnet --info 返回 dotnet: command not found）。本轮测试已补充但未实际运行，不标记为通过；未等待 CI。

## 12. 阶段 C 首个切片：只读回放导出边界收敛（2026-12-28）

阶段 A 已验收后开始 C。先选取已有独立组件但尚未被调用的纯投影/DTO 组装边界，避免先引入新的会话状态所有者。

- LocalDuelService.ExportReadOnlyReplay 之前在服务类内部重复实现 Viewer 解析、阶段轨迹/准备协议轨迹组装、概念描述映射和 HostReplayExportDto 构造。
- HostReadOnlyReplayExporter 已承担相同的纯导出职责，并通过 AuthoritySession.ExportProjectedReplay(viewer) 获取经过 AuthorityProjector 过滤的观察者投影。
- 本轮将 LocalDuelService 的方法收敛为：在服务锁内解析活动战斗会话并构造当前 HostSessionState，然后委托 HostReadOnlyReplayExporter.Export。
- 不移动 _gate，不把会话或库存状态交给 exporter，不改变 ViewerScope 解析、投影字段、API/内容版本或回放 DTO 格式。
- 该切片消除了两份并行的只读回放组装逻辑，明确 Host 服务负责串行化和提供状态，Exporter 负责纯投影/DTO 组装。

**阶段 C 后续方向：** 继续梳理 LocalDuelService 中 Reset/AdoptSessionFrom/ImportTranscript/CreatePreparation 等会话生命周期职责，以及重复的 Transcript 重建逻辑；只有能明确证明不复制权威状态、并且有完整调用边界时才提取 SessionCoordinator。不要为缩短文件或制造接口而拆分。

### A4/阶段 C 交界的候选会话接管保护补充

档案保护统一拒绝也覆盖回放候选的 ResumePersistence。为保证候选写盘失败不破坏活动会话，LocalDuelService.AdoptSessionFrom 已调整为先让已验证候选库存恢复持久化并成功保存，再释放旧活动 AuthoritySession 并替换引用。候选持久化失败时，旧会话仍保持活动，不会留下“旧会话已 Dispose、候选未接管”的半完成状态。此顺序属于会话接管提交边界，不改变转录验证和 digest 规则。

## 13. 阶段 C 第二个切片：统一 Host 转录回放解释器（2026-12-28）

### 发现

LocalDuelService 同时维护两套转录解释代码：

1. ApplyConcepts 后的 Preparation 重建：遍历 concept.select、库存变更和 prep 命令，手工更新候选 PreparationSession/隔离库存。
2. ImportTranscript：遍历同一 HostTranscriptOperation 类型，手工执行库存、概念、准备、handoff 和 intent 操作。

LocalDuelTranscriptReplayer 已经实现这两条路径，但 LocalDuelService 仍保留一套近乎重复的 switch 和辅助函数。两套解释器的语义已经出现漂移：例如完整转录回放中的角色 Profile 更新，旧服务实现没有检查 HostWriteResponse.Accepted；装备删除路径的 Preparation Profile 注销行为也不一致。

### 实施

- LocalDuelService 不再实现准备重建的逐项回放循环和回放辅助函数，RebuildPreparation 只委托 LocalDuelTranscriptReplayer.RebuildPreparation。
- RestoreStartingCollectionState 委托同一 Replayer，避免在 Host 服务重复实现“库存回退→重建准备→恢复席位技能库存”。
- ImportTranscript 的逐项回放委托 LocalDuelTranscriptReplayer.ReplayTranscriptOperation。
- 新增私有嵌套 ReplayTarget 适配器，将 LocalDuelService 的当前概念、库存、准备会话、Authority 会话和 Host 命令入口映射到 IHostReplayTarget。该接口保持 internal，不扩大 LocalDuelService 的公开 API；适配器不复制任何会话或库存状态。
- 修复统一解释器的装备删除语义：从库存移除护甲时同步注销 PreparationSession 中对应 ArmorProfile。
- 完整转录导入遇到同 ID、不同定义的护甲创建时明确拒绝，不再把冲突当成已存在实体而静默接受。
- 回放拒绝错误文案统一标记为 replay。

### 结果和行为边界

LocalDuelService 从 1143 行收敛至约 679 行，删除了约 25 KB 的重复回放实现。现在只有 LocalDuelTranscriptReplayer 解释 HostTranscriptOperation；Host 服务仍拥有锁、活动会话、库存和转录生命周期，并通过 ReplayTarget 提供受控访问。

现有 ConceptSelectionHttpTests 已覆盖概念切换后重放已接受准备命令，以及战斗转录导出/导入后摘要一致的端到端路径；TranscriptReplayerTests 覆盖畸形操作的索引错误，以及回放端口仅由私有适配器实现的封装边界。未新增平行测试框架。

**验证限制：** 当前环境无 .NET SDK，以上测试未实际运行，不标记为通过；未等待 CI。静态检查确认 LocalDuelService 不再含有逐项回放辅助函数，准备重建、起点恢复和完整转录导入均委托同一 Replayer；两个源码文件括号计数平衡。


## 14. 阶段 C 第三个切片：Reset 候选会话事务化与接管顺序修正（2026-12-28）

### 发现

- `LocalDuelService.Reset` 原先先清零活动服务的 intent counter、seed、concepts、AI note、draft 和 active seat，再构建新 AuthoritySession/PreparationSession。
- Fixture 构建、后端工厂创建、AI 驱动或最终 Snapshot 任一步失败，都可能使旧会话引用仍在、但 Host 元数据已部分切换到新一轮；转录 BeginReplay/EndReplay 也缺少异常安全的 finally。
- `AdoptSessionFrom` 已先验证候选库存持久化，但原先在替换活动引用之前 Dispose 旧 AuthoritySession。将释放移至候选引用接管之后，避免释放动作发生在提交点之前。

### 实施

- 增加私有候选构造路径：复用当前只读的 PlayerCharacterCollectionStore，不重新打开/初始化第二份持久化档案；候选拥有独立 gate、HostTranscript 和会话引用。
- 候选构造期间在自己的 Transcript 上 BeginReplay，并在 finally 中 EndReplay；Fixture AI 初始化不会污染活动转录。候选构造异常时释放候选 AuthoritySession，不触碰活动服务字段。
- Reset 在候选会话/准备状态完全构建后先生成候选 HostState 快照，再一次性接管 session、preparation、seed、concepts、intent counter、seat、draft 和 AI note，最后清空活动转录并释放旧 session。
- AdoptSessionFrom 保留 ResumePersistence 作为提交前失败点；成功后先替换并 detach 候选引用，再 Dispose 旧 session。
- 新增故障注入测试：固定夹具初始构建成功后，让候选重置的后端工厂创建失败；断言 Reset 抛错且前后 HostState 序列化内容完全一致。

### 验证与边界

- 静态核对候选构造路径不创建新的 PlayerCharacterCollectionStore、不触碰活动 Transcript；Reset 的所有可能抛错的构建和 Snapshot 工作均位于活动字段替换之前。
- 测试代码已添加，但当前执行环境无 .NET SDK，未实际运行 build/test；未等待 CI。
- 本切片不引入独立 SessionCoordinator，也不改变 Reset 默认 seed、fixture/non-fixture 的库存保留语义。


## 15. 战斗核心输入边界：单位防御、攻击属性与行动时间目标（2026-12-28）

### 发现

- `KernelMatch.Create` 原先只拒绝负护甲、非正抗性，没有复用 `TargetDefenseState` 的上限约束。超过 1,000,000 的护甲或抗性可进入有效对局，但第一次命中目标时会在构造防御快照处抛出异常，导致战斗命令无法完成。
- 单位负物攻/法攻可以通过对局初始化，直到对应武器实际组成伤害包才抛出异常。
- BaseTick、当前武器速度修正没有统一检查；非正或溢出的有效 TickTarget 可进入对局。备用武器在 `prep.switch` 后会影响下一轮 TickTarget，因此也必须在初始化时验证。

### 实施

- Kernel 对局入口统一拒绝护甲超出 0..1,000,000、通道抗性超出 1..1,000,000、负物攻/法攻。
- BaseTick 必须为正；当前武器（或无武器时的种子修正）与备用武器各自的 BaseTick + TickModifier 使用 checked 运算，且结果必须为正。
- 初始化后的 UnitState.TickTarget 复用已验证结果，避免重复执行未检查的整数加法。
- 新增 Kernel 测试覆盖超上限护甲/抗性、负攻击属性、非正 BaseTick、非正当前武器速度目标、加法溢出及非法备用武器速度目标。

### 验证与边界

- 这些边界与 `TargetDefenseState` 的现有合法范围保持一致；合法负武器速度修正仍允许，只要求最终 TickTarget 为正。
- 本轮没有改变伤害公式、抗性公式、行动排序或回合推进规则，只把原本会在战斗执行中失败的输入提前拒绝。
- 测试已添加但未实际运行：当前环境无 .NET SDK；未等待 CI。


## 16. ATB 高速进度与预计行动时间的整数溢出（2026-12-28）

### 发现

- `TempoTickProgressPolicy.Advance` 先用 int 计算 `Progress + ProgressPerTick`，再调用 `Math.Min`。当两者之和超过 int 上限时，中间结果先溢出为负数，`Math.Min` 无法挽救，单位进度会倒退，可能破坏行动顺序甚至令该单位无法就绪。
- `ProjectedReadyTick` 用 int 计算向上取整表达式 `TickTarget + ProgressPerTick - 1`。当目标和进度倍率较大时同样溢出，ComputeHorizon 可能返回负数或错误的预计行动时间。
- 这两个问题都能在合法正数参数下触发，不依赖非法单位配置。

### 实施

- 进度累加先提升到 long，再与 TickTarget 取最小值，最后安全转换回 int。
- 预计行动时间的向上取整中间值改用 long，结果仍返回 int；正 TickTarget 和正 ProgressPerTick 下，最终商不会超过 int 上限。
- 新增 TimingKernelTests：覆盖接近 int.MaxValue 的目标在第二次高速推进时不倒退，以及目标/倍率均为 int.MaxValue 时预计行动 Tick 为 1。

### 验证与边界

- 不改变速度倍率、行动目标、就绪判定或同 Tick 决胜规则，只修正中间算术的数值宽度。
- 测试代码已添加，但当前环境无 .NET SDK，未实际运行 build/test；未等待 CI。
