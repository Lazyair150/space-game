# ATB 当前架构总览与查漏补缺

> 历史审查快照：分支 `atb/code-review-hardening`，基线 HEAD `27ab9063e56ca7bb4d7efa082367bca3a4fe6827`（2026-12-28）。
> 本文后续章节保留该次架构审查的代码事实与判断，不应被当作当前分支 HEAD、当前测试状态或实时剩余任务。
> 当前任务与验证状态以 [ATB Next 项目修复与清理总台账](ATB%20Next%20项目修复与清理总台账.md) 为准；新一轮架构审查应基于最新分支重新核对后再更新本文。

## 1. 架构结论

当前系统应继续采用**模块化单体**，不需要拆微服务。核心结构由多个有明确依赖方向的程序集组成：

- **Kernel**：最底层、内部可见的战斗模拟内核，负责确定性战斗状态、时序、行动执行、伤害结算、战斗事实和内核 Replay。
- **Contracts**：跨边界的中立请求、命令、快照、投影和 Replay DTO；不引用其他 ATB 项目。
- **Characters**：角色模板与个体模型、装备/技能概念、角色资源域、资源后端端口；不引用 Host、Kernel 或 V3 实现。
- **ResourceWorld.Contracts / Core / Runtime**：独立资源世界引擎的契约、领域/求解核心与运行时会话。
- **V3Integration**：将 Characters 后端端口适配到 ResourceWorld.Runtime；V3 类型不泄漏到 Characters、Kernel 或 Contracts。
- **Authority**：战斗与准备阶段的权威应用/领域协调层，编译配置、管理准备状态、运行 Kernel、管理角色资源域事务、投影可见结果。
- **Transport**：只依赖 Contracts 的传输消息模型。
- **Host**：HTTP、单进程会话循环、角色集合库存、JSON 档案、Host 转录和用例编排。
- **Browser**：原生 ES Modules；消费 Host 投影、发送命令、管理短暂 UI 状态，不拥有权威战斗或库存事实。

### 1.1 依赖关系（按当前项目引用）

```text
                    Browser (ES Modules)
                            |
                         HTTP API
                            |
                           Host
                     /      |       \
               Contracts  Authority  Characters
                           / |  \
                          /  |   \
                    Kernel  Characters  V3Integration
                                      /       \
                             Characters   ResourceWorld.Runtime
                                               |
                                  ResourceWorld.Core + Contracts

Transport -> Contracts
Authority -> Contracts + Kernel + Characters + V3Integration + Transport
V3Integration -> Characters + ResourceWorld.Runtime
ResourceWorld.Runtime -> ResourceWorld.Core + ResourceWorld.Contracts
Kernel / Contracts / Characters / ResourceWorld.Core / ResourceWorld.Contracts -> 无项目引用
```

说明：图中列的是程序集依赖，不代表所有运行时调用路径。尤其 Authority 当前直接引用 V3Integration，是已存在的组合/默认实现耦合，见第 8 节。

## 2. 各层职责与权威状态所有者

| 层/模块 | 当前职责 | 权威状态 |
|---|---|---|
| Kernel | 战斗时序、单位状态、行动管线、伤害包结算、战斗事件、内核回放 | 单场战斗的模拟状态 |
| Characters | 角色定义/个体 Profile、装备/技能领域概念、CharacterDomain 与后端端口 | 单角色资源域内的模块、装配、资源读数、领域事件和版本 |
| PreparationSession | 准备阶段阵容槽、部署、技能配置、Profile 注册、锁定、Revision、编译消费 | 当前准备会话 |
| AuthoritySession | Kernel 与角色资源域的协同、意图/行动权威校验、事务分叉、可见性投影 | 当前战斗会话及其角色资源域集合 |
| PlayerCharacterCollectionStore | 玩家角色个体、席位装备/技能库存、角色装配引用、归档载入与迁移 | Host 持久化角色集合 |
| LocalDuelService | 当前 Host 会话、准备/战斗切换、活动席位、概念选择、命令协调和转录导入导出 | Host 会话生命周期与当前会话引用 |
| LocalDuelLoop | 专用线程队列，串行执行 Host 命令与会话访问 | 不应拥有独立领域状态 |
| HostTranscript | 已接受 Host 操作的内存转录及导出数据 | 当前进程内转录列表，不是持久化日志 |
| Browser app-store | 最近一次 Host 投影及 UI 状态 | 仅 UI 状态和服务端投影副本，不是领域事实 |

关键原则：角色个体库存与战斗单位不是同一个身份；角色装配保存库存个体引用；Authority 编译战斗时建立单场战斗快照；战斗中的护甲消耗不自动写回战前装备 Profile。

## 3. 核心运行流程

### 3.1 内容与准备

1. Host 加载并验证 ContentPackV2，提供 HostContentRuntime。
2. PlayerCharacterCollectionStore 从角色集合档案加载角色、技能、武器、防具个体与装配关系；处理兼容迁移和异常档案保护。
3. PreparationSession 创建时冻结 ContentPackV2 快照，初始化席位准备状态、库存与 Revision。
4. Host 用例把浏览器命令转为准备会话命令；PreparationSession 校验席位、Revision、阶段、槽位和领域引用。
5. PreparationViewProjector / PreparationSession.Views 输出只读准备投影；PreparationCompiler 将锁定后的准备配置编译为 AuthoritySetup / AuthoritySession。
6. 编译以准备会话快照为输入；准备会话被消费后不再作为战斗实时状态源。

### 3.2 战斗行动与伤害

伤害路径已明确为四段：

1. **攻击侧构成**：攻击者的武器/技能定义、属性来源、系数、通道面板、加成与段倍率构成目标无关的 DamagePacket。
2. **行动组织**：武器/技能行动决定目标集合、Single/Group/Random、攻击段数与顺序；Random 多段按每段刷新候选。
3. **共享结算**：DamageSettlement 仅使用 DamagePacket 与目标防御快照，计算抗性、物理/法术护甲池、溢出和逐通道结果。
4. **结果提交**：ActionContext.ApplyDamagePacket 获取目标当前防御快照，执行结算，再由 CommitDamageSettlement 更新护甲/HP，并发出 DamageDealt、UnitDied 等事实。

边界要求：
- 攻击包构成不得读取目标抗性/护甲。
- 结算器不得决定目标、阵营、随机或攻击段数。
- 每个目标/攻击段必须基于当时目标防御状态结算，不能复用已过期防御快照。
- DamageOutcomeSnapshot 是结构化事实；Detail 字符串仅为兼容展示。
- 预览不得消耗真实 RNG 或提交真实战斗状态。

### 3.3 角色资源域与资源世界

1. Authority 为每个具有资源系统的战斗单位创建独立 CharacterDomain。
2. CharacterDomain 持有模块个体、装配版本、领域事件、派生订单读数、生命周期策略和后端端口。
3. V3DomainBackend 将端口操作映射到独立 V3WorldSession；ResourceWorld 的具体类型限制在 V3Integration / ResourceWorld 项目内。
4. CharacterDomain 的 CreateFork / AdoptFork 与 AuthorityDomainStore 的事务分叉用于候选执行、预览或失败回滚；分叉提交由领域拥有者完成。
5. Authority 仅将资源域私有细节投影给拥有者；公开/观战投影不应泄露对手资源明细。

### 3.4 投影、事件与回放

系统内存在多个不同用途的事件/回放机制，不能混为一谈：

- **Kernel events / ReplayLog**：战斗内核接受的命令与战斗事实，用于确定性重建战斗。
- **Authority projection**：按 Viewer/信息分类规则构建只读视图；不是可写状态，也不是完整隐藏状态日志。
- **HostTranscript**：准备/库存/战斗 Host 操作的内存记录和可导出会话转录；当前不是持久化事件存储。
- **ResourceWorld commit/event records**：资源世界引擎内部的命令提交、观察与资源转移事实，服务于资源引擎自己的确定性语义。
- **Read-only replay export**：对外的只读回放/摘要 DTO，必须继续经过信息分级和投影。

重建流程应先在隔离候选会话中重放并验证最终摘要，再接管当前会话；不能让未验证的回放部分状态覆盖实时会话。

## 4. 当前已经形成的架构能力

### 4.1 战斗数值内核
- DamagePacketComposer 与 DamageSettlement 分离攻击侧构成和目标侧防御结算。
- 武器与技能保留各自领域身份，共享攻击属性与结算内核。
- 多段攻击、Random 目标刷新、Group 目标语义、前排遮挡、护甲池溢出等规则已集中到行动/结算路径。
- 逐通道 DamageOutcomeSnapshot 已成为结构化事件载荷。
- 固定点数运算、边界检查、跨通道聚合舍入与内容上限有专门约束。

### 4.2 领域身份和快照
- 角色模板、角色个体、战斗 UnitId、武器/护甲/技能个体身份彼此区分。
- 角色基础防御与装备贡献分开，ArmorComposition 重新合成完整防御。
- PreparationSession 创建时冻结内容包；Authority / Kernel 创建边界冻结会影响战斗的输入集合。
- 武器、角色、防具个体 Profile 与部分投影使用防御性复制和只读包装。

### 4.3 资源域隔离
- CharacterDomain 对外只暴露中立接口与快照，不泄漏 V3 引擎类型。
- 每个角色拥有独立资源域；资源转移是两个领域之间的显式宏事件。
- 预览/候选事务使用 fork；提交由 CharacterDomain/AuthorityDomainStore 执行。
- 资源读数与预期资源预测分开，预测带版本令牌，不被误写成已经提交的资源事实。

### 4.4 Host 与前端
- LocalDuelLoop 通过专用线程队列串行访问 Host 会话。
- HTTP 路由通过 LocalDuelLoop 进入 Host，不直接操作领域对象。
- 已抽出角色、装备、准备、战斗等若干静态用例模块和转录重放模块。
- JSON 持久化字节读写已移入 PlayerCharacterCollectionFileAdapter；角色集合档案采用临时文件加原子替换。
- 浏览器入口已改为 ES Module；API 客户端、Store、DOM、格式化、准备命令、准备视图、战斗、领域、回放等功能已有独立模块。

## 5. 当前实现与目标设计之间的差距

下表中的“未完成”指结构目标尚未达到，不等于现有功能不能工作。

| 优先级 | 区域 | 当前实际状态 | 差距/风险 | 建议方向 |
|---|---|---|---|---|
| P1 | Authority → V3Integration | AuthoritySetup 默认引用 V3DomainBackendFactory；Authority 项目直接引用 V3Integration | 应用/权威层与具体资源引擎适配器耦合，替换后端需要触及 Authority 组合模型 | 把默认后端工厂下沉到 Host/组合根；Authority 只接收 Characters 端口 |
| P1 | Host 会话协调 | LocalDuelService 仍约 1,189 行；拥有会话、准备、库存、转录、回放导入导出等引用和流程 | 已抽用例但仍以静态函数接收多个可变对象；状态协调和回放重建仍集中 | 先抽纯投影/转录验证，再抽候选重建与 SessionCoordinator；禁止复制权威状态 |
| P1 | 角色集合存储 | Store 主文件约 620 行，Archive 约 478 行，Composition 约 283 行 | 仍为同一 partial Store；库存规则、schema 兼容、归档保护、持久化和多个子库存边界未完全分离 | 先把 Document/Migrator/FileAdapter 与聚合行为分开，再建立 PlayerCollection 聚合与内部库存组件 |
| P1 | 准备聚合 | PreparationSession 主文件约 1,047 行，另有 Checkpoints / Views 等文件与 Compiler/Validator 协作者 | 命令状态、协议、验证、投影、编译职责仍较密集；不能继续用 partial 仅隐藏复杂度 | 保留 PreparationSession 唯一写入口，逐步抽纯验证、解析、快照和编译 |
| P2 | Browser 入口 | app.js 约 2,663 行；app-store 约 32 行；preparation.js 约 764 行；domain.js 约 903 行 | 已模块化但仍有大量视图和跨域协调留在入口；部分 Feature 仍是大模块 | 继续按变化原因拆分准备编辑器/角色库、战斗命令/渲染、领域细节；app.js 只保留组合根 |
| P2 | Host 用例层 | LocalDuel*UseCases 是静态用例，依赖具体 PreparationSession、Store、Transcript 和回调 | 缺少明确应用端口，难以独立测试事务编排与替换存储实现 | 在真实变化需求出现时抽窄端口，不为接口而接口 |
| P2 | 持久化边界 | 单 JSON 档案原子替换；Host 写操作有 checkpoint/暂存/回滚切片 | 跨进程并发、进程崩溃恢复、请求响应不确定性仍未解决 | 当前幂等协议暂停；先保证架构主线稳定，后续作为独立可靠性任务 |
| P2 | 回放边界 | Kernel Replay、HostTranscript、只读 Replay、ResourceWorld 内部记录并存 | 生命周期、版本策略和覆盖范围容易被误认为同一套完整日志 | 为每种回放明确输入范围、状态覆盖范围、版本兼容和安全等级 |
| P3 | 内容与领域 | ContentPackV2、概念定义、规则策略、角色/装备个体模型并存 | 内容定义、运行时 Profile、持久化 Profile 的变换路径需要持续审计 | 建立从内容定义到个体 Profile、准备快照、战斗种子的映射表 |
| P3 | 验证环境 | 多项目、多层单测与浏览器测试存在 | 当前执行环境无法运行 .NET 测试，源码新增覆盖不能替代实际执行 | 恢复可用 .NET SDK 后先跑分层测试，再跑集成与浏览器 E2E |

## 6. 需要长期遵守的架构不变量

1. **单一权威所有者**：一个可变领域事实只能有一个可写拥有者；投影、缓存和 DTO 不得反向成为权威状态。
2. **依赖向内**：Kernel/Contracts/Characters 不依赖 Host 或具体引擎；适配器实现端口，组合根负责选择实现。
3. **身份正交**：模板 ID、个体 ID、战斗 UnitId、模块 ID、后端句柄不可互相替代。
4. **快照边界明确**：准备锁定、战斗创建、预览分叉、持久化提交都必须说明快照时间点及其可变性。
5. **候选先验证后提交**：拒绝或异常不能留下库存、Authority、资源域、Revision、转录中的部分状态。
6. **跨层提交有回滚策略**：内存聚合与单文件档案提交的先后顺序必须显式；不能依赖“异常通常不会发生”。
7. **投影按受众分级**：公开、席位私有、Authority 内部数据分层；回放和诊断不能绕过信息分类。
8. **确定性可重建**：随机种子、内容摘要、命令顺序、规则配置和资源世界身份必须足以解释重放差异。
9. **事件不是状态**：领域事件、事实日志、命令转录和只读回放各自有明确语义；不能互相冒充。
10. **测试证据分级**：已编写、已静态检查、已本地执行、CI 已执行是不同状态，必须准确记录。

## 7. 查漏补缺清单（建议顺序）

### 第一阶段：架构边界收口
- [x] Authority 移除对 V3Integration 的默认实现依赖，改由 Host 组合根注入后端工厂。
- [ ] 给各类 Replay 写出范围表：输入命令、持久状态、隐藏数据、兼容版本、重建入口。
- [ ] 确认 HostTranscript 中哪些库存操作属于会话重放范围，哪些是初始档案前提；不把它当作玩家库存审计日志。
- [ ] 为 CharacterDomain、PreparationSession、AuthoritySession、PlayerCharacterCollectionStore 画出状态所有权和提交边界图。

### 第二阶段：聚合和用例拆分
- [ ] 将 LocalDuelService 缩减为会话协调器；候选回放在隔离上下文中构建。
- [ ] 将 PlayerCharacterCollectionStore 的 schema/migration、持久化和库存聚合行为拆分；同一档案仍只由一个聚合提交。
- [ ] 将 PreparationSession 的纯计算抽离为 Snapshot/Projector/Validator/Resolver/Compiler，写操作仍经聚合根。
- [ ] 将 Host 静态用例模块演进为窄应用服务/端口，只有在确有可替换依赖时引入接口。

### 第三阶段：前端与可验证性
- [ ] 将 app.js 进一步压缩为组合根，迁出角色个体编辑器、战斗编排与跨域 UI 状态。
- [ ] 对每个 Feature 建立边界测试，避免只测试入口整体。
- [ ] 恢复 .NET SDK 执行环境，按 Kernel → Characters → Authority → Host → Integration/Browser 的顺序执行测试。
- [ ] 对持久化故障、回放失败、进程重启和并发命令建立端到端验证矩阵。

## 8. 本次盘点的审查边界

- 已读取当前分支的项目引用、核心伤害结算、Authority/Preparation、CharacterDomain 端口与 V3 适配器、Host 协调器/用例/库存存储/转录、Contracts 投影/Replay，以及浏览器模块入口。
- 这是架构层面的静态盘点，不等于逐行复审全部业务文件；上表结构性债务是从当前代码直接确认的，不代表每项都已经导致用户可见故障。
- 未修改生产代码；未运行 .NET build/test；未触发或等待 CI。


## 9. 执行纲领

架构重构后续操作以 `ATB架构重构行动方案与实施纲领.md` 为执行顺序和验收标准。当前下一步为阶段 A（基线核验 A1–A3），之后优先进入阶段 B（Authority 与 V3Integration 解耦）。每个切片必须先刷新 HEAD、确认单一边界、补测试、复核差异、更新文档并单次提交。持久化命令幂等专项暂缓。

## 10. 首轮架构边界实施校准（2026-12-28）

上一版第7节的 Authority/V3Integration 缺口现已完成第一轮代码收口，以下结论以本轮修改后的源码为准：

- AtbDuel.Authority.csproj 只引用 Contracts、Kernel、Characters、Transport，不再引用 V3Integration。
- AuthoritySetup.BackendFactory 是 ICharacterDomainBackendFactory?，由外层组合根提供；AuthorityUnitSetup.BackendFactory 只允许显式的单单位覆盖。Authority 对资源域创建缺少工厂时明确拒绝，不再隐式选择 V3 默认工厂。
- Host 项目引用 V3Integration；Program.cs 是生产应用具体适配器选择点，将 V3DomainBackendFactory.Default 注册为 ICharacterDomainBackendFactory 并传给 LocalDuelLoop。LocalDuelService、PreparationSession、PreparationCompiler 不选择具体 V3 类型。
- Authority 测试、Scale 测试和 Host 生命周期测试显式装配工厂；Authority 注入测试覆盖工厂确实由 AuthoritySetup 传递到 CharacterDomain 创建边界。
- 架构测试的允许依赖矩阵已调整，并增加 Authority 不得引用/选择 V3 适配器、Host 必须装配真实 V3 后端的约束。

### 当前依赖关系

Host → Authority → Characters Ports
Host → V3Integration → Characters + ResourceWorld.Runtime

Authority -X→ V3Integration
Kernel / Contracts / Characters -X→ Host / V3Integration

### 尚未完成的基线核验

A1–A3 已完成；A4（PlayerCharacterCollectionStore 提交/恢复链）、A5（Replay/Transcript/Domain Event/ResourceWorld 记录语义）、A6（关键聚合状态所有权、写入口和提交点）仍未完成。不要将阶段 A 整体标记为完成。

本轮本地没有 .NET SDK（dotnet --info 返回 dotnet: command not found），未实际运行构建或测试，也未等待 CI。测试代码和架构门禁已添加，但执行状态仍是“未运行”。

## 11. A4–A6 基线核验结论（2026-12-28）

- **A4 库存聚合：** PlayerCharacterCollectionStore 协调角色身份、角色装配、席位技能、武器、防具子库存；子库存各自拥有唯一运行时状态，Store 负责跨库存引用验证和完整档案序列化。当前 schema 11，支持 schema 4–10 迁移。单项更新由子库存回滚，跨层创建/装配用例以 PreparationSession.Checkpoint + SavePendingChanges 形成单次档案提交。
- **A4 缺陷修复：** 原先 _archivePreserved 检查不完整，部分 persist:false 暂存写入口可以改变内存，而 Save 静默跳过受保护档案。现增加统一 EnsureArchiveEditable，在所有业务写入口和 SavePendingChanges 前拒绝，抛 HostConflictException；直接 Create 的持久化失败也恢复内存记录。ArchiveProtectionTests 扩展覆盖暂存创建、统一提交和删除入口。
- **A5 回放语义：** Kernel ReplayLog 是含隐藏初始配置/命令的内部权威重建输入；Authority ProjectedReplay 是经过每个 ViewerScope 独立过滤的只读观战投影；HostTranscript 是完整 Host 已接受命令转录，用于隔离候选会话重建和 digest 验证；ResourceWorld ExecutionEvent 是单次执行观察流；World CommitEnvelope/Record 是有界成功提交账目，CommitFaultRecord 是需要恢复的故障诊断。它们不是同一种日志。
- **A6 状态所有权：** 已在行动纲领第11节列出 LocalDuelService、库存 Store/子库存、PreparationSession、AuthoritySession、KernelMatch、AuthorityDomainStore、AuthorityProjector、World、Execution 的权威状态与提交/快照边界。
- **阶段 A：** A1–A6 均已核验；阶段 A 基线验收完成。B 阶段适配器解耦已实施。
- **验证：** 当前环境无 .NET SDK，本轮 build/test 未实际运行；未等待 CI。测试代码已扩展，执行状态仍为“未运行”。
- **下一阶段：** 阶段 C，Host 会话协调与用例边界收敛。

## 12. 阶段 C 首个切片状态（2026-12-28）

- LocalDuelService.ExportReadOnlyReplay 已收敛为锁内获取活动 Authority 会话和 HostSessionState，再委托 HostReadOnlyReplayExporter 组装只读投影及 DTO。
- 删除服务类中重复的 ViewerScope 解析、阶段/准备轨迹和 DTO 组装实现；投影仍唯一来自 AuthoritySession.ExportProjectedReplay(viewer)，不接触 Kernel 内部 ReplayLog 或 HostTranscript 私有载荷。
- 此改动只移动纯组装职责，不移动 _gate、活动会话、概念、库存或转录所有权；属于行为等价的 Host 边界收敛。
- 阶段 C 尚未完成；下一步继续审查 Reset/AdoptSessionFrom/ImportTranscript 与候选会话生命周期，不提前引入重复状态的 SessionCoordinator。

### 候选会话接管顺序补充

AdoptSessionFrom 现在先对已验证候选执行 ResumePersistence，成功后才 Dispose 当前活动会话并替换引用。受保护档案或文件写入失败时，旧活动会话仍保持可用，避免接管失败造成活动会话被提前释放。

## 13. Host 转录回放单一解释器（2026-12-28）

- LocalDuelService 的准备重建、回放库存起点恢复、完整转录逐项执行，现统一委托 LocalDuelTranscriptReplayer。
- LocalDuelService 通过私有嵌套 ReplayTarget 实现内部 IHostReplayTarget 端口；该适配器只代理服务已有状态和用例，不保存第二份会话、库存或概念状态，也不扩大公开 API。
- 删除旧服务中的第二套逐项 replay switch 和角色/武器/护甲/技能/准备命令重放辅助函数；服务文件约从 1143 行降至 679 行。
- 统一解释器修正护甲删除时注销 PreparationSession ArmorProfile，并拒绝同 ID 不同定义的重复护甲创建。
- 现有 ConceptSelectionHttpTests 覆盖概念切换重建与 Transcript 导入/摘要往返；TranscriptReplayerTests 覆盖畸形转录索引错误和私有 ReplayTarget 封装边界。因无 .NET SDK，本轮未运行测试。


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


## 17. 基础内容包游戏性数据盘点（2026-12-28）

- 基础内容包 7 个武器类别均未配置类别默认段数/段倍率；22 把武器全部显式填写 HitCount。类别默认继承能力已存在，但内容未启用。
- 基础内容包无 S/A/B/C/D/E 映射表，22 把武器均使用显式系数、未引用等级。
- 基础内容包 22 个技能定义共 66 个等级（54 伤害、12 治疗）；所有等级均未配置物理/法术攻击来源、等级、属性系数、HitCount 或段倍率。当前技能效果仍是固定数值 Effects。
- 因此在已批准的 T0–T8 范围内，明确待落地的基础内容数据有 4 项：等级平衡表/引用、技能属性来源、技能多段序列、武器类别默认连招值。它们与通用代码能力是否已实现分开统计。
- 本轮对 Single/Group/Weapon Random/Skill Random 的逐段时序做了静态复核，未确认新的生产逻辑缺陷。测试未实际运行，当前环境无 .NET SDK。


## 18. 临时战斗数值 Demo 已接入基础内容包

- 人工可读的调参表：`docs/ATB临时战斗数值Demo表.md`。
- 内容包版本为 2.12.1，schema 仍为 2.12.0；所有临时数值都由内容 JSON 提供，不增加内核硬编码。
- 六档攻击等级系数为 S/A/B/C/D/E = 900/800/700/600/500/400 基点。武器 22/22 使用等级引用；技能 54 个伤害等级全部显式声明 Physical 来源和等级，12 个治疗等级保持固定治疗。
- 7/7 武器类别配置默认段数和段倍率；16/22 武器继承类别默认，其他保留显式覆盖。
- 8 个技能定义（24 个等级实例）使用两段或三段倍率；Group 技能仍为单段。Random 的 MaxTargets 与 HitCount 分别表示每段目标槽数和攻击段数。
- 这些数据是用于对局演示与后续调参的临时模型，不是最终平衡结论。测试代码已补充，但因环境无 .NET SDK 未实际运行。


## 19. 战斗语义与架构边界裁定（2026-12-29，代码审查修复落地）

依据源码静态审查清单，先统一玩法语义与底层契约，再同步代码、内容、UI 与验证。以下均为已确认并落入实现的规则，不再由调用方隐式推断。

### 19.1 阻挡者与目标阵营正交（P0）

- `AffectedSide` 只决定谁承受效果；`BlockerRule` 只决定射线是否沿途截断，二者独立。
- `BlockerRule.None` 允许越过前排；`BlockerRule.FirstUnit` 沿已声明邻接射线遇到**首个活着的占位单位**即截断，不论其阵营、不论是否冻结。
- 尸体（`Dead`）不挡刀，延续 `die` 占位不挡刀、回合末统一清理的裁定；施法者自身格不阻挡自己的射线。
- 冻结单位仍阻挡射线，但不可作为目标承受效果；首个阻挡者若不可受影响，其后目标也不可达。
- `ActionTargeting.HasBlockingUnitBetween` 与 `TargetingResolver.ResolveOccupants` 共用同一语义；投影/内容/前端把 `FirstEligible` 更名为 `FirstUnit`，文案为「首个占位单位阻拦」。

### 19.2 一维线性战场拓扑（P1）

- 当前版本明确只支持一维线性战场：构造 `BattlefieldLayout` 时校验每格在同一方向上至多一个邻接节点，分叉/环形拓扑被拒绝。
- `Step`、`Ray`、`TraceLine` 只走已声明邻接表，不再因 Cell 编号连续就跨越未连通的拓扑边。
- `BattlefieldLayout.Linear` 默认在两侧中线声明连接边，使跨侧移动、中线射线与邻接拓扑一致。
- 未来支持分叉、环形或多方向战场时，必须引入显式方向/路径/射线策略，不能继续扩展 Cell 差值逻辑。

### 19.3 锚点模式显式化（P1）

- `PatternAnchorMode` 仅由内容字段 `centerAnchored` 决定；`IsCenterAnchored` / `EffectiveCenterAnchored` 不再从 `Width > 1`、`Affected == Both`、`!RequiresOccupant` 隐式推导。
- 内容包 `base.v2.json` 中需要中心格锚定的武器与技能等级已显式声明 `centerAnchored: true`；准备界面、战斗界面与模式语义文案同步按显式字段渲染。

### 19.4 伤害、治疗与结构化结果

- 统一属性系数规则（武器与技能共用 `DamagePacketComposer.ComposeAttack`）：`D = B + A × C / 10000`，系数是攻击力贡献而非面板缩放；面板为 0 时属性不产生伤害。当前仅支持 Physical/Magic 二选一，不支持混合属性。
- 多通道结算：相同通道先合并计算一次抗性舍入，再按最大余数法分配回原始组件；护甲按内容作者声明的面板组件顺序依次消耗，事件与回放保留原始面板顺序。
- 混合包提交顺序：先伤害、再死亡标记、最后治疗；死亡是终态，致死伤害阻止同一包的治疗复活。`ApplyDamagePacket` 的 `healingTarget` 由调用方显式传入（默认伤害目标），吸血等场景可指向攻击者，不再仅凭伤害目标推导治疗对象。
- `DamageDealt` 的 `Outcomes` 是精确数值协议；`Detail` 仅为兼容摘要，Web 事件日志优先使用 `formatDamageOutcomes(event.damageOutcomes)`，仅在结构化数据缺席时回退。

### 19.5 个体验证、事务与前端验证

- `CharacterInstance.Validate` 负责结构完整性与战斗计算安全包络（HP/攻/防/抗性上限、资源域库存结构与容量）；`CharacterInstanceProfile.Validate` 负责模板引用、类别目录与 JAR 形状目录等上下文规则，两层不互相替代。
- `TransferResourcesTo` 明确为允许部分提交的宏事件（ADR-0029）：`NotEligible` 状态不变；`Completed` 发布双方转移事件并刷新读数；`Faulted` 保留已完成子步骤、不发布完成事件、双方以 `resource-transfer-faulted` 进入不可恢复冻结终态。
- 预览与正式分叉共用 `CreateForkCore` 重建逻辑，差异仅在是否复用事务备用实例；随机预览仅表达候选集合，不消耗随机数、不预测实际命中与后续状态。
- Windows 启动器与 CI 不再以入口 `app.js` 字符串匹配证明功能存在：改为核对 HTML 入口、组合根导入链、服务端实际提供的模块，以及浏览器 E2E 的真实 DOM 与交互。

### 19.6 回归验证

- Debug 与 Release 构建 0 警告 0 错误；10 个 .NET 测试项目全通过；Node 模块测试 42/42；两套浏览器 E2E 全通过；`ContentTool validate content/base.v2.json` 通过（contentVersion=2.12.0，version=2.13.0）；`verify-host.ps1` 运行期身份与模块导入链校验通过。
