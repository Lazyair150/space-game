# ADR 索引

> 状态集：`待评审` / `已接受` / `已拒绝` / `已替代（见 ADR-XXXX）`。
> 只有 `已接受` 的 ADR 可作为实现依据。新 ADR 复制 `template.md`，编号四位递增。
> 2026-12-16：ADR-0001–0006 已由用户接受（DG1 关闭）。
> 2026-12-18：ADR-0007–0010 由交接文档迁入正式目录（P5），均为已接受；原件在 `交接文档/` 保留为历史快照，以本目录为准。
> 2026-12-18 晚：用户确认 ADR-0011（F1 行动草稿首片）为**已接受**；F1 实现与验收见 `atb-demo/docs/30`，F2/F3 扩展另立 ADR。
> 2026-12-18 晚（续）：用户“待审文件已确认确认。继续任务”后 F2 可逆机制探针完成，提出 ADR-0012（**待评审**）；仅为 F1/F2 范围选型建议，见 `atb-demo/docs/31`，接受前不得当作已决机制或已批准预算。
> 2026-12-19：用户确认“ADR-0012 表述的状态和决断是我确认的。继续任务”，ADR-0012 转**已接受**（Q15 仅在 F1/F2 探针范围选 C）。F3 进程内线协议草稿面落地，提出 ADR-0013（**待评审**），见 `atb-demo/docs/32`。
> 2026-12-19（续）：用户确认“已确认ADR-0013内容。继续任务”，ADR-0013 转**已接受**（仅 F3 进程内线协议范围，见 `atb-demo/docs/32`）；F4/Host 表现层接入等扩展仍另议。
> 2026-12-19（续）：按用户“继续任务”完成 Host 本地行动草稿实现与实测，提出 ADR-0014（当时待评审）；用户随后确认“ADR-0014.继续任务”，ADR-0014 转**已接受**（仅最小单机 Host 本地草稿表现层，见 `docs/33`），不改变 F1/F2/F3 的既已接受范围。
> 2026-12-19（续）：按用户“继续任务”仅新增 Q14 随机攻击草稿只读特征化探针（`docs/35`），提出 ADR-0015（提交时待评审）；只讨论现有 Kernel 随机攻击在单草稿步骤前缀内的根/前缀确定性与确认不重抽，不自动关闭 Q14，也不启动 F4 生产语义。
> 2026-12-19（续）：按用户“继续任务”仅新增 Q18 两层时钟草稿边界只读特征化探针（`docs/36`），提出 ADR-0016（当时待评审）；只讨论现有 Authority 单草稿/待行动阶段中内层 v3 调度与外层世界 tick 的边界。用户随后确认“确认，继续任务”，**ADR-0016 转已接受**（仅 §3 的单草稿/待行动/单 `SubmitPlan` 基线；不自动关闭 Q19/Q20，也不启动 F4 生产语义）。
> 2026-12-19（续）：用户确认“ADR-0015确认。随机范围按照推荐。继续任务，推进实际进度”，**ADR-0015 转已接受**（Q14 仅按 §3 推荐范围关闭：当前单草稿、单 `SubmitPlan` 步骤前缀、既有 Kernel 随机攻击；同根同前缀、回退/取消重开一致、确认不重抽；不批准新随机动作或 F4 生产语义，Q20 仍未定）。
> 2026-12-19（续）：按用户确认 ADR-0016 后“继续任务”，完成 **Q19 生产/供给归属只读审计**与 1 个只读 Architecture 护栏 Fact（`docs/37`），提出 ADR-0017（当时待评审）。当前 ATB 唯一生效周期生产是角色域路径，v3 核心只承接转化/内层调度，v3 Web `ResourceSupplyEngine` 没有被 ATB 引用也不是第二生产者。用户随后明确：ATB 世界 tick 的资源生产用于替代原 Web 端资源供给，资源供给并非 v3 核心，将该职责转移映射到 ATB 即其意图；**ADR-0017 转已接受**（仅 §3 范围），不自动启动 F4 或改变 Q14/Q20。
> 2026-12-19（续）：按用户“继续任务，推进实际进度”，在 ADR-0015 接受后把 Host 最小单机夹具从 1v1 扩为可运行 3v3（P0 三人类单位 vs P1 基线 AI），三份己方完整域、按公开 pending 的侧别判 AwaitingHuman、按行动者显示草稿选项/预览；新增 Host Fact 1，Host 4→5、next 195→196，`verify` 全绿。提出 **ADR-0018（待评审）**（`docs/38`）；仅 3v3 本地 PVE 夹具，不改公共契约/v3/规则，不启动 PVP 或 F4 全量。
> 2026-12-19（续）：用户补正“新模型是项目不断迭代的产物，部分功能模块不是把旧模块嵌入新模型，而是以 next 新模型为基底重建旧原型表现出的功能概念”。据此修订 `docs/40` 并提交 **ADR-0019（待评审）**：确立旧原型仅作体验/行为基准、以 next 模型重建概念的提案方向，首切片建议为 S1-a 内容运行时准入；不改变任何已接受 ADR 范围，不启动 F4，不代表 S1-a 已批准或已实施。
> 2026-12-19（续）：按“继续”先行落地 ADR-0019 的首切片 S1-a：真实 Host 启动加载并 fail-closed 校验 `next/content/base.v2.json`，`/api/meta` 增只读内容身份；不改固定 3v3 夹具/规则/Authority/v3。Host 5→7 Facts、next 196→**198**，`verify.bat --no-pause` OK（Debug/Release 198、旧原型79×2）。详见 `docs/41`。用户随后确认“已确认，继续任务”，**ADR-0019 转已接受**（方向原则、§3 概念重建方向与 §5 切片顺序）；其 S1-a 已完成，S1-b 仍须先立 ADR，现已提交 **ADR-0020（待评审）**（内容模型 2.1.0 的武器/技能/类别目录与编成数据前提），S1-c 及后续未启动。
> 2026-12-19（续）：用户确认 ADR-0020 后“已确认，继续任务”，**ADR-0020 转已接受**；S1-b 已落地并实测：`ContentPackV2` 只接受 `2.1.0`，角色增必需 `persona`，新增类别/武器/技能目录并校验引用，基础包迁移为 2.1.0（30 角色/6 类/18 武器/6 技能，新规范哈希 `7ee83f2c…`），工具输出同步计数；Characters 29→31、next 198→**200**，全量 `verify` OK，旧原型仍 79×2。详见 `docs/42`。S1-c（可选编成/权威准备与交接）、Q20、完整 F4/PvP/联机仍未启动；ADR-0018 仍待评审。

> 2026-12-19（续）：S1-c 的完整建议设计提交 **ADR-0021**。用户随后确认 ADR-0021，**已接受并完成 S1-c**：内容 2.2.0 显式角色初始套件；Authority 独立准备会话（全目录选择、固定 P0→P1、锁定不可改、按席位暗置与翻开、公开视图不含后备）一次编译为真实 AuthoritySetup/CharacterDomain/AuthoritySession；Host 双人本地热座从编成走到真实战斗第一屏。实测与边界见 `43`，未启动连续战斗、完整动作/时间/回放、真实联机、Q20 与 F4 全量。
> 2026-12-19（续）：接缝③已落地并全量实测，新增 **ADR-0022（已接受）**：Authority 对公开 `SubmitPlan` 与 `AdvanceTick` 的域效果/周期生产采用候选角色域分叉、成功 adopt、异常全回退；Kernel tick 末观察移入提交前；草稿确认根重建增加已确认指纹守卫。Authority 42→45、next **827/827**（Debug/Release），见 `47`。不改公共 API/内容版本，不启动④⑤⑥。
> 2026-12-19（续）：用户确认验收接缝③并指示按既定顺序进入④“订单=技能（先 ADR/设计，再失败测试，再实施）”。提交 **ADR-0023**：订单在内容 2.4.0 显式绑定已有技能，战斗订单交付后按统一动作目标/效果规则结算；合法性来自行动者自己的角色订单构造。用户已确认 ADR-0023（初始绑定、仅 Delivered 生效、首版每角色唯一内嵌订单；治疗可作用合法友方含自己），已按红灯测试→实施完成：Authority 47、next **840/840**，全量 `verify` OK，见 `docs/48`。不改 v3/旧原型/6 个技能数值，不含⑤⑥全量或多订单编成。
> 2026-12-20（续）：用户对 ADR-0024 的全部裁决作最终确认并授权直接实施（m12168）；**ADR-0024 已接受并落地**。内容升 2.5.0（库/默认分离、默认主副武器内容引用、技能强度↔订单难度、单液规整）、动态人数几何、编成期三项库式整备、Authority/Contracts/Host/UI 已贯通；API `0.1.0-preview.6`，next Debug/Release 各 **852**、旧原型 79×2，真实 Host HTTP + headless Edge 跑通配置→1v2→生产→订单交付。记录见 `docs/50` 与 ADR-0024 §9；战中管理/性能/持久化/联机不做，未 commit。

| 编号 | 标题 | 状态 | 日期 | 关联 |
|---|---|---|---|---|
| [ADR-0001](ADR-0001-unified-world-tick-and-dual-clocks.md) | 统一全局世界 tick 与双时钟 | 已接受 | 2026-12-16 | Q7、07 §5、08 §2 |
| [ADR-0002](ADR-0002-roles-domains-modules-assembly-ownership.md) | 角色核心、角色域、模块实例与装配关系的所有权 | 已接受 | 2026-12-16 | Q1、Q2、Q8、07 §4–§6 |
| [ADR-0003](ADR-0003-assembly-change-is-config-not-action.md) | 装配关系变化是配置变更事实，不是行动 | 已接受 | 2026-12-16 | Q4、Q6、07 §5/§7 |
| [ADR-0004](ADR-0004-fact-taxonomy-and-anti-hardcoding.md) | 事实四分类与反硬编码红线 | 已接受 | 2026-12-16 | 07 §6、08 §4 |
| [ADR-0005](ADR-0005-contract-versioning-and-prototype-freeze.md) | 契约版本治理与原型冻结 | 已接受 | 2026-12-16 | Q12、07 §9 |
| [ADR-0006](ADR-0006-engineering-boundaries-and-dependency-direction.md) | 重建工程边界与依赖方向 | 已接受 | 2026-12-16 | 07 §7、08 §5 |
| [ADR-0007](ADR-0007-v3-world-ownership-and-order-execution.md) | v3 世界归属与订单执行语义（atb 接入边界） | 已接受 | 2026-12-18 | 交接文档 `12`/`13`；V 线未来预览 |
| [ADR-0008](ADR-0008-unified-action-simulation.md) | 动作推演单一来源（G2） | 已接受 | 2026-12-18 | 交接文档 `15`/`16`；决策 B |
| [ADR-0009](ADR-0009-interactive-simulation-kernel-base.md) | 交互推演内核底座（G3） | 已接受 | 2026-12-18 | 交接文档 `15`/`17`；决策 C |
| [ADR-0010](ADR-0010-fact-carried-semantics.md) | 事实自带语义底座（G1） | 已接受 | 2026-12-18 | 交接文档 `15`/`18`；决策 A |
| [ADR-0011](ADR-0011-authority-private-reversible-action-draft.md) | 行动内可回退草稿的权威私有边界（F1 首片） | **已接受** | 2026-12-18 | `29` §5 F1/F3；`30`；Q13/Q16/Q17/Q21（F1 范围） |
| [ADR-0012](ADR-0012-f2-confirmed-root-rebuild-probe-selection.md) | F2 可逆机制探针结论：F1 范围内选用确认根重建 | **已接受（2026-12-19 用户确认）** | 2026-12-18 | `29` §5 F2；`31`；Q15（F1/F2 探针范围） |
| [ADR-0013](ADR-0013-f3-wire-action-draft-surface.md) | F3 行动草稿的进程内线协议公开面（Owner 私有、确认走普通意图） | **已接受（2026-12-19 用户确认）** | 2026-12-19 | `29` §5 F3；`32`；Q16/Q17（进程内线协议范围） |
| [ADR-0014](ADR-0014-host-local-action-draft-candidate.md) | Host 本地行动草稿表现层的最小适配 | **已接受（2026-12-19 用户确认）** | 2026-12-19 | `29` §5；`33`；依赖边界见 ADR-0006；单机 Host 本地草稿，不是 F3 线协议消费方 |
| [ADR-0015](ADR-0015-random-draft-root-prefix-determinism.md) | 随机草稿的根与前缀确定性：确认不重抽（Q14） | **已接受（2026-12-19 用户确认）** | 2026-12-19 | Q14（仅 §3 推荐范围）；`29` §5；`34` §6；`35`；仅只读探针与现有行为基线，生产未改 |
| [ADR-0016](ADR-0016-q18-draft-two-layer-clock-boundary.md) | Q18 两层时钟的草稿边界：内层调度推进私有、外层世界 tick 显式推进 | **已接受（2026-12-19 用户确认）** | 2026-12-19 | Q18（仅 §3 的 Authority 单草稿/待行动/单 `SubmitPlan` 范围）；`29` §7；`34` §6；`36`；只读探针、生产未改 |
| [ADR-0017](ADR-0017-q19-production-supply-ownership-boundary.md) | Q19 生产与供给归属：ATB 世界 tick 驱动的角色域生产承接原 Web 供给；v3 核心只承接转化 | **已接受（2026-12-19 用户确认）** | 2026-12-19 | Q19（仅 §3 范围）；`29` §7；`37`；只读审计与 Architecture 护栏，生产未改 |
| [ADR-0018](ADR-0018-host-3v3-local-pve-fixture.md) | Host 本地单机夹具扩为 3v3：六单位、三份己方私有域、按待行动单位驱动 | **待评审** | 2026-12-19 | `29` §5；`34`；`38`；仅本地 PVE 夹具，不改变 Authority/Contracts/v3 |
| [ADR-0019](ADR-0019-next-model-experience-reconstruction-direction.md) | 以 next 新模型为基底重建旧原型体验：方向原则、概念重建映射与切片顺序 | **已接受（2026-12-19 用户确认方向、§3 与 §5）** | 2026-12-19 | `39`、`40`、`41`、`42`；不替代 ADR-0001–0018；S1-a 已完成，S1-b 经 ADR-0020 已落地，S1-c 未启动 |
| [ADR-0020](ADR-0020-next-content-v2.1-role-weapon-skill-catalog.md) | S1-b 内容模型 v2.1：角色/类别/武器/技能目录与编成数据前提 | **已接受（2026-12-19 用户确认；`42` 已落地）** | 2026-12-19 | `40`、`41`、`42`；ADR-0019 §5 S1-b；只做内容层升版与基础数据迁移，不改 Kernel/Authority/v3/Host 行为 |
| [ADR-0021](ADR-0021-s1c-content-driven-roster-and-authoritative-preparation.md) | S1-c 内容驱动编成与权威准备/交接边界 | **已接受（2026-12-19 用户确认；`43` 已落地）** | 2026-12-19 | `40`、`42`、`43`；ADR-0019 §5 S1-c；内容 2.2 角色初始套件 + Authority 独立准备会话 + Host 双人本地热座开局到真实战斗第一屏；不含连续热座战斗/完整动作/时间/回放 |
| [ADR-0022](ADR-0022-transactional-order-and-tick-event-boundary.md) | 订单执行与 tick 末事件的权威事务边界（接缝③） | **已接受（2026-12-19 用户授权实施定稿；`47` 已落地：域级分叉/adopt、异常整体回退、tick 观察提交前、历史指纹守卫）** | 2026-12-19 | `47`；`21` §目标态/五条主权；Authority 42→45、next 824→**827**；不改已确认历史不可撤与公共 API；不含④⑤⑥ |
| [ADR-0023](ADR-0023-order-as-skill-content-bound-effect-and-role-granted-authority.md) | 订单即技能：内容绑定的战斗效果、角色自带订单的合法性与交付后结算（接缝④） | **已接受（2026-12-19 用户确认；`48` 已落地）** | 2026-12-19 | `交接文档/21` §④；`docs/44` P0-4；`docs/46` §6；`docs/48`；内容 2.4.0 + Kernel/Authority/Contracts/Host 最小接入；Kernel 85→94、Authority 45→47、Host 9→10、next **840/840**；不含⑤⑥全量、多订单牌或数值调优 |
| [ADR-0024](ADR-0024-arbitrary-roster-size-and-library-loadout-in-preparation.md) | 任意上场人数与库式整备：内容 2.5.0、动态几何、单液规则与编成期冻结的三项配置 | **已接受并落地（2026-12-20 用户最终裁决；`docs/50`）** | 2026-12-20 | 用户 m12168 最终裁决、`docs/49` 诊断；10生产器/3工作台/12订单/6技能独立库、角色默认引用、每方 1..CellsPerSide、三项配置仅在 Preparing 可编辑并冻结编译、单液/难度迁移；API `preview.6`，next **852**、旧原型79×2；真实 Host+Edge 1v2；不改 v3/旧原型/既有技能武器数值 |
| [ADR-0025](ADR-0025-authoritative-action-candidate-projection.md) | 权威行动候选与显式行动者投影（E1/E2/E3/G1/G2 接线） | **已接受并落地（2026-12-20 用户 m14130 确认；`docs/54`）** | 2026-12-20 | `docs/51`–`54`；`HostActionDto.ActorUnitId`/`TargetMode`、`AuthorityActionCandidates`、显式草稿 ActorUnitId、合法目标由权威候选给前端；API `preview.7`，next **861/861** × Debug/Release、旧原型79×2；不改内核合法性/仅 Delivered/既有数值，G7/G9/C1/D2/D3仍待裁决 |
| [ADR-0026](ADR-0026-owner-full-projection-manual-time-readonly-replay-and-fault-quarantine.md) | 拥有者完备投影、表现层手动单步、只读回放与故障终局隔离 | **已接受并落地（2026-12-20 用户 m15043 裁决；同日按用户纠正撤回 G7 越权 Pause/Resume 控制面；`docs/55`）** | 2026-12-20 | `docs/51`–`55`；玩家私有明细（武器/资源账本/队列/执行）仅 Owner；G7 仅手动提示+既有 AdvanceTick，无 `/api/control`/暂停恢复 UI/新规则状态，历史 Authority Pause/Resume 保留不暴露；`/api/replay` 只读信封；`AuthoritySessionStatus.Faulted` 终局隔离；API `preview.8`、next **864/864**×Debug/Release；不做自动时钟/回放导入/故障恢复 |
| [ADR-0027](ADR-0027-state-facts-battle-registry-and-source-registration.md) | 状态事实本体、战斗登记簿、来源 push 与拥有者投影 | **已接受（2026-12-20，用户批准 docs/57）** | 2026-12-20 | docs/56、57；W0–W6；API preview.9 |
| [ADR-0028](ADR-0028-authoritative-boundary-and-cross-domain-commit.md) | 权威边界收口：独立配置锁、跨领域提交异常终态与装配管理原语归类（G1） | **已接受并落地（2026-12-20 用户批准 D1–D4；`docs/61`）** | 2026-12-20 | `docs/59`、`docs/60`、`docs/61`、`交接文档/35`；CharacterDomain独立ConfigurationLocked、Authority接受后异常Quarantine/事件快照、AssemblyChange仅Setup；不含G2/G3/G4、未改v3/契约版本 |
| [ADR-0029](ADR-0029-resource-transfer-attached-to-prep-swap.md) | 合法相邻友方换位的附随资源转移：四阶段 FIFO、同液 Fill、异液择优改形、owner-private 因果事件与故障冻结 | **已接受并实施（2026-12-21 用户逐条确认规则并授权施工；待用户验收）** | 2026-12-21 | `交接文档/37`；Core/Runtime双域脚本、Kernel可选换位副作用端口、Authority staged域同管道与预览；API preview.12、next 919×2；不改v3/旧原型/内容数值，不新增独立动作/订单/按钮 |
| [ADR-0030](ADR-0030-default-empty-jar-and-loose-liquid-production.md) | 默认整备同时带空罐与散装液生产器：内容 2.6.0、EmptyJar 输出与双默认兼容 | **已接受并落地（2026-12-21 用户确认；next 923×2、旧 79×2，真实 Edge 已验收）** | 2026-12-21 | 用户 m21771；`docs/50`；ADR-0021/0024/0029；既有 10 条 Jar 模板升级 EmptyJar，新增 10 条 Liquid，30 角色默认双生产器；交接38 |

| [ADR-0031](ADR-0031-skill-instance-owned-order-plans-and-unified-skill-execution.md) | 技能实例拥有订单方案与统一技能执行 | **已接受并实施（2026-12-22）** | 2026-12-22 | 角色/武器实例拥有技能、多方案/强度档、Delivered 门控、玩家与 AI 共用权威候选；skill-domain-rework |
| [ADR-0032](ADR-0032-unified-domain-semantics-and-extension-boundaries.md) | 领域语义统一契约与扩展边界 | **已接受（2026-12-22）** | 2026-12-22 | 六层语义分类、事实单写入所有者、内容深层快照、效果扩展契约；不引入 Manager/ECS |
| [ADR-0033](ADR-0033-intent-root-operation-correlation.md) | 多步骤 Intent 根 OperationId 与事件因果关联 | **已接受并实施（2026-12-22）** | 2026-12-22 | seat-scoped Intent ID → OperationId → Kernel LoggedEvent；CauseEventId 保留直接因果；回放与摘要一致；不改变公开投影与领域所有权 |
