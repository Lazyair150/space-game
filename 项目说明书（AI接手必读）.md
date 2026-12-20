# 项目说明书（AI 接手必读）

> **最新注记（2026-12-20 续二十四，当前；玩家信息/时间/回放/故障语义）**：用户 m15043 已最终裁决 G7/G9/C1/D2/D3，本轮已实现并验收。**C1/D2**：仅己方 `PlayerView.OwnUnits[i].Domain.World` 与 `CurrentWeapon/ReserveWeapon` 增完整只读投影——武器参数、生产器/工作台/订单参数、资源区/Jar形状液性身份锁、散装液存量预留可用分账、工作台队列、执行阶段与事件；Spectator/对手仍聚合且隐藏，DTO 不泄漏内部类型或随机 V3 句柄。**C2**：每单位加可折叠 details 明细，容量哨兵显示∞；未整体重排。**G7**：仅手动 Pause/Resume（沿用既有 Authority 生命周期）与显式单步 AdvanceTick，无自动推进/倍速；暂停拒意图、tick 冻结，恢复不补跑。**G9**：`GET /api/replay` 只读信封 `atb-duel.readonly-replay.v1`（readOnly=true、初始配置含己方初始世界、当前终局投影、全部可见事件），UI dialog 查看并下载 JSON；无导入/上传/继续/时间轴。**D3**：`CommitFaulted` 进入 `AuthoritySessionStatus.Faulted` 终局隔离，拒绝意图与 Pause/Resume，草稿失效，只可关闭新局或只读回放；不恢复。新增 **ADR-0026**（已接受，实施后补记）、`docs/55`、交接30；API **0.1.0-preview.8**，内容仍2.5.0、Kernel规则/数值与仅Delivered未改；next **865/865 × Debug/Release**（Authority70、Host12），旧原型79×2、`verify.bat --no-pause` exit0；preview.8 上重跑 headless Edge：旧E1/G1/G2仍通过、明细可展开、暂停tick冻结、回放真实下载JSON验证112事件/final Paused/拥有者世界，截图 `atb-demo/docs/assets/host-s7-*.png`。未做自动时钟/回放控制或导入/故障恢复/UI整体重构；不宣称玩法全面对齐，未commit。下文旧计数/preview.7/G7等仍待裁决属历史，以本行与 `docs/55` 为准。
> **最新注记（2026-12-20 续二十三，当前；判据与玩法对齐第一轮）**：用户 m14130 接受 **方向层 → 对齐层 → 一致层** 判据：形式化只能检验既定方向下的内部自洽，不能宣称方向合理已证明；`docs/53` 措辞已修订，D4 四项表述写入。**事实纠错**：内容 2.5.0 共 **18 把武器 = Single 12 + Group 3 + Random 3**，E1 影响 6 把非单体武器，旧段 `9/24` 作废。已实现并由 `verify` 验收：E1 保持内核合法性、前端按目标模式/权威候选分支；E2 合法目标收口到 Authority 的 `AuthorityActionCandidates`（单一起源，不在 UI 另算射程）；E3 草稿新增显式 `ActorUnitId` 不再 JSON diff 猜行动者；G1 正式 Authority 路径把 `setup.Skills` 按 `SkillDefinition.Category` 传给 `KernelMatch.Create(skills:)`，并补前端 `combat.skill` 入口；G2 补 `prep.swap` 入口。契约增 ADR-0025，API **0.1.0-preview.7**、内容仍 2.5.0、技能/武器数值未改；next **861/861 × Debug/Release**（较上一基线 +9）、旧原型79×2、治理门 OK；真实 headless Edge 核对技能/目标模式/换位/显式行动者。详见 `atb-demo/docs/54-判据修订与对齐实施记录.md`、`docs/51`（已勘误）、`交接文档/29`。**G7 时间体验、G9 回放、C1/D2 玩家私有信息层、D3 `CommitFaulted` 故障后语义仍未授权，等用户单独裁决，不要动**；本轮不宣称玩法全面对齐。下文旧注记中的 852/preview.6 与 9/24 属历史。

> 更新日期：2026-12-19（最新续十六：用户确认验收③并确认 ADR-0023 后，接缝④“订单=技能”已在**先 ADR → 红灯测试 → 实施 → 全量验证**后落地：内容 2.4.0 的 12 个订单显式绑定同包已有 6 个技能；Kernel 的 `CombatOrderAction` 合法性来自行动者自身已安装/启用/生命周期内订单构造的只读投影，`Delivered` 后复用统一目标/伤害/治疗/随机规则结算，其他正常终局不生效；Authority/Contracts/Host 透传拥有者只读技能摘要并升至 API `0.1.0-preview.5`；准备/战斗/草稿 UI 显示绑定技能并支持 Single 目标。Kernel 85→**94**、Characters 31→**32**、Authority 45→**47**、Host 9→**10**，next **840/840**（10 个测试程序集），Debug/Release 各 840、旧原型各 79，`verify.bat --no-pause` exit 0；真实 Host HTTP 与 headless Edge 跑通订单草稿→确认→公开 HP 变化与事件。详见 `atb-demo/docs/48`、ADR-0023、`交接文档/23`。边界：首版每角色唯一内嵌订单，不新增独立订单选牌；不撤已确认历史；不保证持久化/并发/网络；③的装配/AdminKill 等管理命令留待以后；⑤信息边界、⑥Host 分支树与完整玩法仍未启动。下文旧段中 827/824、preview.4、内容 2.3.0 或“④未做”等均属历史；现行以本行与 `docs/48` 为准）。
> 最新注记（2026-12-19 续十七）：用户更换模型后担心上下文丢失，明确要求"UI 端至少应和原型 atb（`run.bat` / `atb-demo/src/AtbDuel.Web`）相似，以及一些细节打磨"。该要求已固化为 **`交接文档/24-UI对齐硬要求（给接手AI）.md`**（含可验收清单与硬边界），并在 `atb-demo/docs/40` 顶部加指针。它是接缝⑥「Host 分支树与全量表现」的**验收下限，不是建议**：接手 AI 动 UI 前必读该文件与 `docs/40`。用户未逐条给出"细节打磨"清单，须先向用户确认，不得自行发明。接缝①—④事实不变（见续十六、`docs/48`）；`v3/`、旧原型 `atb-demo/src` 不改，未 commit。
> 最新注记（2026-12-20 续十八）：用户提出架构体检新任务：任务A 每方各自任意上场人数（双方可不同）并核查硬编码/个体/武器/V3联动；任务B 在 ATB 自身架构实现工作台更换、生产器配置、订单区配置且真实影响运行/UI。诊断报告见 `atb-demo/docs/49`；用户随后裁决：允许多订单共享技能、订单初始 Difficulty=Skill.Value（数值迁移）、资源区只按角色 Liquid 单液。设计提案 **`atb-demo/docs/adr/ADR-0024-...md` 当前为待评审（未实施）**：内容2.5.0库与角色默认分离、动态人数几何、编成期库式整备并编译冻结（无战中管理），详见 ADR-0024；确认前不写失败测试/生产代码。已接受接缝③④及 `docs/48` 840 事实不变；未改 v3/旧原型/既有技能武器数值，未 commit。
> 最新注记（2026-12-20 续十九，**当前**）：用户 m12168 对 ADR-0024 最终裁决并授权直接实施后，架构体检 A+B 已落地并全量验证，**ADR-0024 已接受**。内容升 **2.5.0**：10 生产器/3 工作台/12 订单/6 技能独立库，角色保留 Shape/Liquid 先验与出厂默认引用（新增默认主/副武器内容引用；运行时武器仍单位持有），订单初始 Difficulty=Skill.Value、单液规则；Preparing 当前未锁席可配置三项并对等支持增删/多实例/暂停恢复/主副槽/改参/多订单共享技能/清空/恢复默认，expectedRevision 权威写入，锁定后编译冻结，无战中管理入口。每方各自 1..CellsPerSide，身份按 C 分段，Authority/Kernel/回放/Host/UI 动态几何，每单位独立 CharacterDomain/V3世界。API **`0.1.0-preview.6`**；Authority 47→**58**、Host 10→**11**、next **852/852**（Debug/Release各）、旧原型79×2；`verify.bat --no-pause` exit0；真实 Host HTTP+headless Edge 跑通 1v2 配置→生产→订单草稿→公开交付。详见 `atb-demo/docs/50`、ADR-0024 §9、`交接文档/25`、截图 `atb-demo/docs/assets/host-s5-*.png`。不改 v3/旧原型/ResourceWorld/既有技能武器数值，未 commit；不含战中管理/性能/持久化/联机。此前 840/preview.5/ADR24 待评审等均为历史。
> 最新注记（2026-12-20 续二十，**当前；玩法对齐必读**）：用户明确要求"不要再每次都由他实际游玩后逐条指出玩法差距，接手 AI 要自己去找"，并指出 next 相对旧原型仍有大量玩法缺失与逻辑设计错误。已产出 **`atb-demo/docs/51-原型玩法对齐差距自查清单.md`**（一手源码对比，只读诊断）与 `交接文档/26`（导读），并在 `atb-demo/docs/README` 与 `交接文档/README` 索引。**每次宣称"玩法对齐完成"前必须按 `docs/51` §3 动作矩阵、§4 旅程矩阵逐条自查并给四态判定+源码证据**。本轮实测结论：确凿逻辑错误 E1——next 前端对所有攻击一律传 `targetUnitId`，内核对群攻/随机武器要求目标为空否则 `TargetNotAllowed`，内容 2.5 的 9/24 把武器普攻被挡（原型按模式分支）；待核 E2/E3；功能缺失 G1 武器类别技能 `combat.skill`、G2 换位 `prep.swap`（均内核有、前端无入口）、G7 时间体验、G9 回放导出导入、G6 战斗中换座等。战中管理/持久化/联机/完整⑤⑥属有意边界，别当 bug 修。本轮只读诊断，未改生产代码/契约/内容/测试/ADR、未 commit；852/preview.6/ADR-0024 已落地的既有事实不变。
> 最新注记（2026-12-20 续二十一，**当前；信息呈现必读**）：用户进一步纠正"对齐"的含义——原型有的功能**不要求一比一复刻，而要在 next 底层架构下能实现**；且**原型"能给予玩家信息"的设计同等重要**：web+v3 的资源区产出是可视化队列，next 压成数字，玩家靠视觉读角色状态/武器参数/五行数量，"信息获取接口考验架构与底层逻辑"，并指出战斗状态栏上下拉得太长。要求结合开源设计知识再次审视。已产出 **`atb-demo/docs/52-信息呈现与功能可实现性审视（开源设计参照）.md`** 与 `交接文档/27`（导读），并索引进 `docs/README`、`交接文档/README`。核心结论：底层 `V3JarSnapshot`（Jar 形状/液性/ID/锁定）、`V3ZoneSnapshot`（可用/预留分账）、`V3ShapeDefinition`（符号/颜色）、`WeaponDefinition`（伤害/射程/模式/tick 修正）都存在，但 `AtbDuel.Contracts/Projection.cs` 的 `OwnerDomainProjection` 只给 `JarCount/JarCapacity/LiquidCapacity`、`OwnerUnitProjection` 武器只给 ID——**明细断在"底层快照→投影契约"一层，不是 UI 没画**；补信息须扩玩家私有投影、`ViewerScope.Spectator` 仍保守。状态栏因 `.side` 三卡纵向 + 每单位整段域投影而线性拉长，方向是紧凑主栏+详情展开。本轮只读审视，未改任何代码/契约/内容/测试/ADR/版本、未 commit；852/preview.6/ADR-0024 既有事实不变。接手 AI 每次宣称对齐完成前，除 `docs/51` 玩法自查外，还须按 `docs/52` §6 追 `底层→投影→DTO→UI` 信息链。
> 最新注记（2026-12-20 续二十二，**当前；规则审视必读**）：用户给出更高层判据——"一个规则程序如果合理、逻辑正确，则可用逻辑学符号解构"，要求不限于表层、审视 next 底层逻辑架构是否合理并做到逻辑化。已产出 **`atb-demo/docs/53-底层规则逻辑形式化解构与合理性审视.md`** + `交接文档/28`（导读），索引进 `docs/README`、`交接文档/README`。以 `∀/∃/→` 重写规则：I1–I9 不变量（容量/身份确定/零副作用/事实契约/事务原子/投影隐藏/重放同一）、T1–T7 转移律（Fill/Drain/Reshape/Gate/StageCheck/Fork/Commit）。结论：底层转化与事务内核**逻辑扎实**（命题精确、fail-closed 守卫在位，绝非死库）；裂缝在三处语义边界没写成命题——C3 owner 完备投影与保密投影混在 `Projection.cs`（与 docs/52 同源，应拆 `π_owner_full`/`π_public`）、C2 `Operated` 只是求解层派生标志非世界字段（需声明归属）、C5 `CommitFaulted` 是无恢复转移的吸收态（需裁决）；另有 C1 jar 身份唯一性靠序号单增的隐含约定、C4 阶段检查是观察命题 `StageCheck ⊬ δ`（**勿误改成强制拒绝**）、C6 单液是内容层收窄非 Core 公理、C7 重放一致是投影等价非状态等同。接手 AI 审视规则时按 docs/53 §4：先写命题再找守卫、区分隐藏/丢弃/不属层、查 fail 态可逆与身份唯一性、查等号成立层次。本轮只读，未改任何代码/契约/内容/测试/ADR/版本、未 commit；852/preview.6/ADR-0024 既有事实不变。
> 适用范围：`D:\game\space-game`。`fps-world/`、`codeworld/` 与本项目无关；`space/` 不存在。工作区中仍保留了从 WorkBuddy 历史备份恢复的旧原型（`atb-demo/src`、`atb-demo/run.bat`、`atb-demo/tests` 等）以及 `交接文档/` 重复稿——它们是历史/手工参考，不是当前 ATB 主干，不要按旧地图或旧结论理解现状。
> 事实源优先级：**当前源码 + 实跑结果 > `atb-demo/docs` 的现行记录 > 文件里的历史段落**。根说明书只做入口，不替代源码。
>
> 最近注记（2026-12-19 续）：在已接受 ADR-0013 之上，最小单机 Host 已完成**本地行动草稿表现层**（`atb-demo/docs/33`、ADR-0014 **已接受**，用户确认“确认：ADR-0014.继续任务”）：`/api/draft` 与页面草稿卡片经 Host 专用线程直接委托 Authority，Host 2→4、next 184；F1/F2/F3 的已接受范围不变，本适配不自动获批 F4/真实网络/Q18/Q19。随后按“继续任务”完成 **F4 前置只读六单位多域草稿探针**（`atb-demo/docs/34`，仅新增 Scale 测试 5 项、无生产改动/无新 ADR）：验证 3v3 六域非首行动者的私有草稿隔离、拒绝保留帧、回退/取消回根、确认与直接提交等价及团队投影，Scale 5→10、next 184→**189**；F4 生产语义仍未启动。下文旧句“Host 无草稿入口”、旧测试数字等指该轮之前的历史状态。
> 最近注记（2026-12-19 续二）：再按用户“继续任务”完成 **Q14 随机攻击草稿只读特征化探针**（`atb-demo/docs/35`、`atb-demo/docs/adr/ADR-0015-random-draft-root-prefix-determinism.md` 提交时待评审；**2026-12-19 用户确认后已接受**）：仅新增 `AtbDuel.Authority.Tests/RandomDraftProbeTests.cs` 2 Facts，实测现有 Authority 私有草稿在 seed=20261219 单草稿/单 `SubmitPlan` 前缀内，同根同前缀可复现、回退重编/取消重开所见相同、确认所见与直接提交全公开快照相等；seed=1..32 观察到 8 种结果（只断言大于 1 种，不主张统计公平/分布）。Authority 34→36、next 189→**191**，全量 verify exit 0；生产/契约/Transport/架构/v3/Host/版本未改。当时 **Q14 仍未决**，须用户确认 ADR-0015 后才关闭该范围；其后用户明确确认 ADR-0015 接受，Q14 按 §3 推荐范围关闭（见续六）。当时 Q18/Q19/Q20 仍未定，其后 Q18、Q19 分别经 ADR-0016、ADR-0017 §3 范围确认（见续五）；F4 生产语义仍未启动。
> 最近注记（2026-12-19 续四）：用户随后确认“确认，继续任务”，**ADR-0016 已接受**；Q18 仅其 §3 的 Authority 单所有者/单草稿/单待行动/单 `SubmitPlan` 前缀范围记为基线：内层 v3 调度只推进私有分支，外层世界 tick/读条/生产不随草稿推进，确认不额外推进或发资源，随后显式 `AdvanceTick` 才推进并结算一次生产。当时 ADR-0015 仍待评审、Q14 未决（其后用户确认接受 ADR-0015，Q14 按 §3 推荐范围关闭，见续六），更广时钟外延、Q20 与 F4 生产语义仍待定（Q19 其后经 ADR-0017 §3 范围确认，见续五）。
>
> 最近注记（2026-12-19 续三）：再按用户“继续任务”完成 **Q18 两层时钟草稿边界只读探针**（`atb-demo/docs/36`、`atb-demo/docs/adr/ADR-0016-q18-draft-two-layer-clock-boundary.md` 提交时待评审；**2026-12-19 用户确认后已接受**，仅 ADR §3 范围记为基线）：仅新增 `AtbDuel.Authority.Tests/TwoLayerClockProbeTests.cs` 3 Facts。seed47 两单位夹具实测：真实 v3 订单草稿只改变行动者私有分支的内层后端（4→10）与资源（2→1），外层 `LastWorldTick`/`Battle.WorldTick`（各2）、P1 进度（2）与公开面不变；回退/取消/重试回同控制根、重试分支相等；草稿打开时公开 `AdvanceTick`→`ActionWindowOpen` 不改帧；结束行动后显式 tick 才结算外层时间与一次生产；确认只公开分支，不额外推进或发资源。Authority 36→**39**、next 191→**194**，全量 verify exit 0；生产/契约/Transport/架构/v3/Host/版本未改。**ADR-0016 已于 2026-12-19 经用户确认接受**，Q18 仅其 §3 范围记为基线，更大外延仍待定；当时 ADR-0015 待评审、Q14 仍未决（其后用户确认 ADR-0015 接受，Q14 按 §3 推荐范围关闭，见续六）；当时 F4 生产语义与 Q19/Q20 仍未定，其后 Q19 经 ADR-0017 §3 范围确认（见续五）。
> 最近注记（2026-12-19 续五）：按用户确认 ADR-0016 后“继续任务”，完成 **Q19 生产/供给归属只读审计**（`atb-demo/docs/37`）与 1 个只读 Architecture 护栏 Fact（`AtbDuel.Architecture.Tests/DependencyDirectionTests.cs` 的 `Embedded_at_tick_does_not_reference_v3_web_supply_engine`）：当前 ATB 唯一生效周期生产路径是 `CharacterDomain.OnWorldTickEnd → AdvanceProducer → backend.AddJar/AddLiquid`，由 Authority 外层全局 tick 末尾触发；`V3DomainBackend` 只承接资源落账与订单内层调度，不构造/推进 v3 Web `ResourceSupplyEngine`。后者是 V3.Web 的独立宿主机制（自己的 `SimulationCycle`、累积器/缓冲/暂停/交付账簿和参与 Jar Guid 的随机 `_engineNonce`），只在 Web runner/端点驱动，`atb-demo/next` 未引用且 ADR-0006 白名单禁止引用。Architecture 4→**5**、next 194→**195**；`verify.bat --no-pause` exit 0 / `[verify] OK`，Debug/Release 各 195、旧原型各 79。新增 **ADR-0017（提交时待评审；2026-12-19 用户确认后已接受）**：已接受边界为当前范围 ATB 世界 tick 驱动的角色域生产唯一结算周期供给、承接并替代原 Web 端资源供给，v3 核心只承接订单转化/内层调度，Web 供给引擎不并行加入，未来吸收/替换另立 ADR；Q19 仅 §3 范围确定，不改生产/契约/Transport/v3/Host/版本，不启动 F4，当时也不改变 Q14/Q20 或已接受 ADR 范围；其后用户确认 **ADR-0015 已接受**，Q14 按 §3 推荐范围关闭（见续六）。
> 最近注记（2026-12-19 续六）：用户明确“ADR-0015确认。随机范围按照推荐。继续任务，推进实际进度”，**ADR-0015 已接受（2026-12-19 用户确认）**，Q14 仅按 ADR-0015 §3 推荐范围关闭：当前 Authority 单草稿、单 `SubmitPlan` 步骤前缀内既有 Kernel 随机攻击同根/已确认历史/步骤前缀确定，回退重编/取消重开同结果，确认不重抽且走普通 `SubmitIntent(SubmitPlan)`；新随机动作、其他范围与 Q20/F4 生产语义仍待定。`ADR-0015`、`docs/35`、索引、`09`、`29` 与本根入口已同步；未改生产/契约/Transport/架构/v3/Host/版本，未启动 F4。
> 最近注记（2026-12-19 续七）：按用户“继续任务，推进实际进度”，最小单机 `AtbDuel.Host` 已实际接入 **3v3 本地 PvE 夹具**（`atb-demo/docs/38`、ADR-0018 待评审）：P0 单位1/2/3 与 P1 单位4/5/6 各带完整角色域；页面展示三份己方域，按公开 pending 侧别开放人类操作，多单位草稿按实际打开的行动者域显示与续编。新增单机 HTTP 第二 pending 测试与 3v3 整局回放测试；Host 4→**5**、next 195→**196**；`verify.bat --no-pause` exit 0、Debug/Release 各 196、旧原型 79；无头 Edge 真实交互验证三个己方单位依次草稿确认、单位2私有域/回退/取消/续编。未改 Contracts/Authority/Kernel/Transport/Characters/V3Integration/v3/版本；不把 ADR-0018 建议范围当作已接受，更不等同 F4 全量、PvP 或真实联机。

> 最近注记（2026-12-19 续八）：用户确认“已确认，继续任务”，**ADR-0019 已接受**（方向原则、§3 旧原型概念以 next 新模型重建、§5 切片顺序）；此前 S1-a 已先行落地：Host 启动读取 `next/content/base.v2.json` 并由 `HostContentRuntime` fail-closed 校验，`/api/meta` 增只读 `content` 身份，Host 5→**7**、next 196→**198**，全量 `verify.bat --no-pause` exit 0（Debug/Release 各 198、旧原型各 79），见 `docs/41`。固定 3v3 夹具/角色数值/战斗规则/Authority/v3 未变。
> 最近注记（2026-12-19 续九）：用户确认 **ADR-0020 已接受** 后“已确认，继续任务”，S1-b 内容模型 v2.1 已落地并实测：`ContentPackV2` 只接受 `2.1.0`（拒绝 2.0.0），角色增必需 persona、新增武器类别/武器/技能目录与引用校验，基础包迁移为 2.1.0（30 角色/6 类/18 武器/6 技能，规范哈希 `7ee83f2c…`）；Characters 29→**31**、next 198→**200**，全量 `verify.bat --no-pause` exit 0（旧原型各 79），见 `docs/42`。Host 仅补 persona 构造参数，固定六人夹具/战斗行为/Authority/v3 未改；技能效果、动态编成、S1-c、Q20、完整 F4/PvP/联机仍未启动；ADR-0018 仍待评审。
> 最近注记（2026-12-19 续十/十二）：用户于 2026-12-19 确认 **ADR-0021 已接受** 后，S1-c 已落地并实测：`ContentPackV2` 只接受 `2.2.0`（不再兼容 2.1.0），新增 30 条 `RoleKitDefinition`（角色→生产器/工作台/订单同包引用），规范内容哈希 `46e82965…`；新增 Authority 独立 `PreparationSession`（PreparingPlayer0/1→Revealed→Consumed、按席草稿隔离、预期修订/锁后不可改/三席齐全才可锁、一次编译真实六域）；Host 预热态 `preparation`、`/api/preparation` 写入口与按当前合法席位读取，`play.bat` 默认走双人本地热座编成→交接遮罩→公开翻开（无后备）→P0确认→BeginBattle 真实战斗第一屏，旧固定 3v3 PvE 仅保留为测试支撑（不是默认/回退）；API preview.3→**preview.4**，Authority 38→**41**、Host 7→**9**、next 200→**204**，`verify.bat --no-pause` 全绿（Debug/Release 各 204、旧原型各 79），Host 9 Facts 与真实无头 Edge 五屏冒烟通过；见 `docs/43`。范围仅到真实战斗第一屏：不包含连续换座、完整动作/技能、时控/回放、AI 编成、真实联机、Q20 或完整 F4，ADR-0018 仍待评审。
> 最近注记（2026-12-19 续十三）：按用户指示，**v3 核心已搬入 atb 本体**：`atb-demo/next/src/AtbDuel.ResourceWorld.{Contracts,Core,Runtime}`（由 v3 的 Contracts/Core/Runtime 整份复制并把 `JarSystem.V3` 命名空间改为 `AtbDuel.ResourceWorld`），核心测试搬为 `atb-demo/next/tests/AtbDuel.ResourceWorld.Tests`（617 Facts）；**不带** `JarSystem.V3.Web`（HTTP 宿主/控制台/供给引擎/分发器/模拟运行器/wwwroot）与 6 个 web 相关测试。`AtbDuel.V3Integration`、`AtbDuel.V3Compatibility.Tests` 现引用 atb 内嵌项目，`next` 解决方案的 csproj 不再引用 `v3/` 目录；`AtbDuel.Next.slnx` 与 `verify.bat` 已加入新项目/测试。实测：next 构建 0 警告 0 错误、Debug 十个测试程序集 **821/821**（原 204 未变 + ResourceWorld 617）；`v3/` 零改动；`v3 pin 1.0.0-preview.24` 现在是内嵌 Contracts 里的 `V3ApiVersion`（`AtbDuel.ResourceWorld.Contracts`），atb 已自包含。`v3/` 仅作已验证原型/参考，不得再作为运行时或被引用；`docs/44-46` 仍是既有未索引状态，治理门仍报 3 条历史失败。以后“v3 核心”对应的源码路径是上面的 `AtbDuel.ResourceWorld.*`，不再是 `v3/src`。
> 最近注记（2026-12-19 续十四）：用户要求按接缝分析做到底层，已落地两条地基：**① 内容 2.3.0 角色自带完整世界构造**——`RoleWorldConstructDefinition(Shape, Liquid, ResourceZoneInitialCapacity, Producer, Workbench, Order)` 内置在 `RoleCoreDefinition.World`，删 `RoleKitDefinition` 与内容包级 `Producers/Workbenches/Orders/RoleKits` 池及 `DefaultProducerFactory`，`base.v2.json` 迁移为 2.3.0（30 角色自带构造；实际引用 10 生产器/3 工作台/12 订单，规范哈希 `7da662ca…`），校验路径 `roles[i].world.*`，准备/宿主/配平只认 `role.World`；**② 身份与重放契约**——内嵌 `V3WorldOptions` 增可选 `WorldId`（`V3ApiVersion` preview.24→**preview.25**，`SupportedV3ApiVersion` 同步），`V3DomainBackend` 用 `ResourceWorldIdentity.Derive` 派生稳定 world/workbench/jar 身份，`AuthorityUnitSetup.Lifecycle`→`LifecycleFactory`（每域新建、分支不共享）。实测：Debug/Release 0/0，next 十程序集 **824/824**（Authority 42、V3Compatibility 18 各 +1/+2），`ContentTool validate` OK，`v3/` 零改动；`docs/44-46` 未索引仍是既有治理失败。**未做（下一刀）**：③ 时间/事务（订单一次行动结算、去宏 tick 外露）、④ 模块↔能力↔动作（订单=技能）、⑤ 信息边界（v3 内流只走拥有者私有投影）、⑥ Host 表现；详见 `交接文档/20`。
> 最新注记（2026-12-19 续十五）：用户授权“接着开始让所有内容一块推进，打开失败回滚，tick 和订单行动统一”，**ADR-0022 已接受并落地**（authority 公开提交/推进的域级事务；Kernel tick 末观察提交前；V3 日志/热备分叉；已确认历史指纹守卫）。改动集中在 Authority/Characters/V3Integration/Kernel 测试与内部实现，不改 `v3/`、ResourceWorld 核心、Host、公共 API 或内容版本；新增3个事务/故障注入 Facts，Authority 42→45、next 824→**827**，Debug/Release 各827、旧原型各79，`verify.bat --no-pause` exit0；`docs/47` 与 ADR-0022、`docs/09`、`docs/29`、`docs/40`、`docs/41`、docs索引、`交接文档/22` 已同步。终局业务结果仍作为正常提交，只有异常/校验拒绝回退；已确认公开历史仍不可撤。未包含管理类装配/AdminKill 事务化、持久化/并发/网络，也未启动④订单=技能、⑤信息边界、⑥Host 分支表现与完整玩法。

## 0. 三十秒速览

项目由两条共同构成游戏的主干组成：

1. **`v3/`（JarSystem V3）** —— 资源转化机器与已验证的运转逻辑：四区/形状/液性/工作台/订单求解/执行/调度/快照提交/只读观察。当前固定版本 `1.0.0-preview.24`，测试 **672/672**。它不是 ATB 要保留的独立 HTTP 服务；ATB 要承接的是它的规则与运转方式。除明确 ADR 评审外不改 `v3/`。
2. **`atb-demo/next/`** —— ATB 正式重建线，也是游戏载体与权威主干：回合/读条、整备+交战锁、动作管线、角色域与内嵌 ResourceWorld、单一权威/投影/回放、进程内传输层、Host 与 S1-c 双人热座准备/编成期库式整备，以及已落地的接缝③域级异常回滚、接缝④订单=技能。当前 next **852/852**（10 个测试程序集，Debug/Release 全量均过；旧原型79×2），`AtbDuelApi.Version = 0.1.0-preview.6`，内容包 **2.5.0**（规范 hash `beff0cc9ad2dcb82958116ada881e68f67474e862441420254447248bf396d26`），内嵌 `V3ApiVersion` preview.25；`v3/` 仅作参考且零改动，仍不撤已确认公开行动、不提供持久化/并发/网络保证。

**方向（`docs/29`）**：ATB 自身先有稳固架构，再把 v3+Web 呈现的运转逻辑吸收为角色域/权威主干的内生能力；不再走“独立 v3 服务 + HTTP 通信 + 前端外壳”的路线。一回合内，第一步应真实执行并影响第二步，可回退到此前准备点甚至回合开始重选，**确认前是草稿，确认后才成为公开事实**。详见 `atb-demo/docs/29`。

**最新进展（2026-12-19）**：方向与承载逻辑见 `docs/29`：ATB 自身保持稳定权威/契约/规则内核，v3 是进程内嵌的规则机器，v3+Web 的“真实执行—可回退—确认才成事实”运转方式映射到 Authority 的行动草稿；不是“独立 v3 服务 + HTTP 通信”。**F1**（`docs/30`、ADR-0011 **已接受**）已落地 `AuthoritySession` 的所有者私有可回退行动草稿；**F2**（`docs/31`）探针已完成，用户于 2026-12-19 确认 **ADR-0012 已接受**（仅在 F1/F2 范围选 C 确认根重建；A/B 未实现未证明）。**F3** 进程内线协议草稿面已实现并全量实测（`docs/32`，ADR-0013 已于 2026-12-19 获用户确认**已接受**，仅进程内线协议范围）：`AtbDuel.Transport` 新增 `DraftMessages.cs` 与 `Draft` 消息信封，`AuthorityTransportGateway` 按已认证连接绑定转发 Open/AppendStep/Rollback/Cancel/Confirm/View，确认仍走普通 `SubmitIntent(SubmitPlan)`；`AtbDuelApi.Version` preview.2→**preview.3**。随后在最小 Host 上完成**本地行动草稿表现层**（`docs/33`，ADR-0014 **已接受**，2026-12-19 用户确认）：新增 `/api/draft` 与页面草稿卡片，经专用线程直接调用 Authority，Host 保持只依赖 Contracts/Authority/Characters；Host 测试 2→4、next 182→184，全量质量门通过。**再随后**按“继续任务”完成只读 **F4 前置六单位多域草稿探针**（`docs/34`，无生产/契约/版本改动）：在六个完整角色域上验证确定性三对三的单草稿隔离、回退/取消回根、确认与直接提交等价及团队投影，Scale 5→10、next 184→**189**；这是前置证据，不是 F4 立项/验收。**其后**又完成只读 **Q14 随机攻击草稿探针**（`docs/35`、ADR-0015 提交时待评审、**用户随后确认后已接受**）：仅新增 Authority 测试 2 项，记录随机攻击草稿同根/同前缀、回退/取消重开、确认所见与直接提交的确定性，并观察到 32 个种子的 8 种结果（非分布证明）；Authority 34→36、next 189→**191**，全量 quality gate exit 0；当时 **Q14 仍未决**（其后用户确认 ADR-0015，按 §3 推荐范围关闭，见续六）、F4 生产语义仍未启动。**随后**按“继续任务”完成只读 **Q18 两层时钟草稿边界探针**（`docs/36`，ADR-0016 提交时待评审、**2026-12-19 用户确认后已接受**，仅 §3 范围记为基线）：真实 v3 订单草稿只推进私有内层后端/资源（后端 4→10、罐 2→1），两外层 tick（2）、P1 读条进度（2）与公开不变；回退/取消/重试回同控制根且重试相等；草稿打开时公开 `AdvanceTick` 被拒且不改帧；结束行动后显式 tick 才结算外层时间与一次生产；确认只公开分支、不额外推进或发资源。Authority 36→**39**、next 191→**194**（该轮历史计数），全量质量门 exit 0；**ADR-0016 已接受，Q18 仅其 §3 范围记为基线**，更大外延仍待定，F4 生产语义仍未启动。**最新**按用户确认 ADR-0016 后“继续任务”完成 **Q19 生产供给归属只读审计**（`docs/37`、新增 1 个 Architecture 护栏 Fact、ADR-0017 提交时待评审、用户随后确认**已接受**）：现行周期生产唯一路径是角色域，V3.Web 供给引擎未被 ATB 引用/驱动、白名单禁止直接引入；已接受边界：当前范围 ATB 世界 tick 驱动的角色域生产承接并替代原 Web 端资源供给，角色域唯一结算、v3 只承接转化/内层调度、Web 供给引擎不并行，未来吸收另立 ADR。Architecture 4→**5**、next 194→**195**，全量 exit 0；**Q19 仅在 ADR-0017 §3 范围确定**，不改生产/契约/Transport/v3/Host/版本，不启动 F4。

- Authority/Host 测试口径：Authority 20 → 25（F1）→ 29（F2）→ 34（F3 +5）→ 36（Q14 +2）→ 39（Q18 +3）→ **41**（S1-c +2）；Host 2 → 4 → 5 → 7（S1-a）→ 8（S1-b）→ **10**（S1-c +2）；Scale 4 → 5 → **10**；Architecture 4 → **5**；Characters 29 → **31**；Integration 5、Contracts 2、Kernel 85、V3Compat 16 均未变；next 196 → 198 → 200 → **204**（Debug/Release 各 204，9 个程序集）；旧原型各 79；`verify.bat --no-pause` **exit 0 / `[verify] OK`**，见 `docs/43` §5。
- F3 当轮未改 `v3/`（冻结 pin，此前基线 672/672）、Kernel、Characters、V3Integration、Host、`AtbDuel.Contracts.Projection`；Host 本地草稿当轮只改 Host 源码/wwwroot/测试/文档，未改 Contracts/Transport/Kernel/v3，`AtbDuelApi.Version` 仍 preview.3；F4 前置探针仅新增 `AtbDuel.Scale.Tests/MultiUnitDraftProbeTests.cs`/测试夹具与文档；Q14 探针仅新增 `AtbDuel.Authority.Tests/RandomDraftProbeTests.cs`/文档，Q18 探针仅新增 `AtbDuel.Authority.Tests/TwoLayerClockProbeTests.cs`/文档，Q19 审计仅新增 `AtbDuel.Architecture.Tests/DependencyDirectionTests.cs` 1 Fact 与文档，均未改任何生产项目或版本。**F4 生产语义未启动**（只完成只读前置探针 `docs/34`）；**Q14 按 ADR-0015 §3 推荐范围确认（2026-12-19 用户确认接受，`docs/35`），其他扩展仍待定**、**Q18 仅 ADR-0016 §3 范围记为基线、更大外延仍待定**（ADR-0016 已接受，`docs/36`）；**Q19 仅在 ADR-0017 §3 范围确定**（用户 2026-12-19 确认接受，`docs/37`）；Host 的草稿是本地表现层，不是 F3 线协议消费方或真实网络。
- ADR-0011 至 ADR-0017、ADR-0019、ADR-0020、ADR-0021 均已接受（分别限其 §3 范围）；**ADR-0018 仍待评审**（仅 Host 3v3 本地 PvE 夹具历史建议，非 F4 全量立项）。S1-a 内容运行时准入（`41`）与 S1-b 内容模型 2.1（`42`）已落地；**S1-c 内容 2.2、Authority 准备交接与 Host 双人本地热座开局（`43`、ADR-0021 §7）已落地并全量实测**，next 204、旧原型 79×2。S1-c 仅覆盖一次双人热座准备与真实战斗第一屏，不包含连续换座、完整动作/技能、时控/回放、AI 编成、真实联机、Q20 或完整 F4；Q14/Q18/Q19 更大外延与其他未决项仍待定。
- R5 延后不归档，DG5（数值/配平）暂缓；真实联机未做；未提交 git（没有用户指令不要 commit/push）。

## 1. 当前目录地图

| 路径 | 是什么 | 现状 / 怎么对待 |
|---|---|---|
| `v3/` | V3 资源机器（Core/Runtime/Web/docs/ADR/tests） | 冻结基座，API `1.0.0-preview.24`，672/672；不是 ATB 的通信后端 |
| `v3/src/.../V3WorldSession.cs` | v3 唯一门面（预览/执行/推进/快照/提交/事件） | 无公开 Restore/Fork/Rollback/Clone；不可随意加 |
| `atb-demo/next/src/AtbDuel.Kernel/` | 规则内核（回合/读条/动作管线/`KernelMatch`/`SimulationSession`/`Facts`） | 不含 v3 世界；`SimulationSession` 只是 root-only MatchState 只读/回滚底座 |
| `atb-demo/next/src/AtbDuel.Contracts/` | 公开契约/意图/投影 DTO | 版本 `0.1.0-preview.3`（F3 只改 `AtbDuelApi.Version` 与版本镜像）；未改 `Projection` 领域 DTO |
| `atb-demo/next/src/AtbDuel.Transport/` | 进程内消息信封/客户端-服务端消息、协议版本；F3 草稿线协议 | `TransportMessages.cs` 增加 `ClientMessageKind.Draft`/`ServerMessageKind.Draft` 与可选 `DraftRequest`/`DraftResponse`；新增 `DraftMessages.cs`；仍只在 `InMemoryTransportHub` 进程内，不是网络协议 |
| `atb-demo/next/src/AtbDuel.Characters/` | 角色核心/模块实例/角色域/内容模型/读数 | 公开面与私有域分离 |
| `atb-demo/next/src/AtbDuel.V3Integration/` | v3 到 ATB 的适配/嵌入后端 | 锁定 v3 pin；无公开回滚/克隆 |
| `atb-demo/next/src/AtbDuel.Authority/` | 唯一权威：`AuthoritySession`、草稿 partial、投影、回放、AI、遥测、传输网关 | **F1 落点**：`AuthoritySession.ActionDrafts.cs`、`ActionDrafts.cs`；**F3**：`Transport/AuthorityTransportGateway.cs` 按认证连接绑定转发 Draft 消息并映射拒绝，Authority **39** 测试（含 Q14 只读探针 2 项、Q18 只读探针 3 项） |
| `atb-demo/next/src/AtbDuel.Host/` | 最小 Web 单机宿主（端口 5188，3v3 夹具） | 消费公开投影/意图，并已有本地 `/api/draft` 与行动草稿卡片（`33`，ADR-0014 已接受）；经专用线程直接调用 Authority，不消费 F3 线协议；单机 P0 侧单位1/2/3、无真实联机；已实际接入 3v3 单机 PvE（`38`，ADR-0018 待评审） |
| `atb-demo/next/tests/` | 9 个测试程序集 | Architecture **5** / Authority **39** / Characters 29 / Contracts 2 / Host **5** / Integration 5 / Kernel 85 / Scale **10** / V3Compatibility 16 = **196**（Debug/Release 均过；Scale 有 F4 前置 5 项，Authority 有 Q14 探针 2 项与 Q18 探针 3 项，Architecture 有 Q19 只读护栏 1 项；Host 有 3v3 第二 pending 夹具测试 1 项与 3v3 整局测试，`docs/34`/`35`/`36`/`37`/`38`） |
| `atb-demo/docs/` | ATB 现行事实源（00–37 + adr） | 先读 `README.md` 索引；核心 `29`、`30`、`31`、`32`、`33`、`34`、`35`、`36`、`37`、`09`、ADR-0011/0012/0013/0014/0015/0016/0017（均已接受） |
| `atb-demo/scripts/check-governance.py` | 文档/ADR/台账/基线哈希治理门 | 文档同步后须通过 |
| `atb-demo/verify.bat` | 全量质量门入口 | 本机 MSBuild 并行会静默失败，构建须加 `-m:1`；必要时分步跑 |
| `.workbuddy/memory/`、`.workbuddy/reviews/` | 历史工作日志/v3 架构评审证据 | 只作历史，不等于现行状态 |
| `atb-demo/src/`、`atb-demo/tests/`、`atb-demo/run.bat` | 旧 M0–M5 原型（79 测试）及旧入口 | 历史参考文件仍在，但**不是 next 主线**；不要用来理解当前 Authority/草稿 |
| `交接文档/` | 早期接手整理 00–18 + README | 历史/AI 交接快照，不参与治理门；现行结论看 `docs/09/29/30` 与 ADR |

已删除/不再作为入口：`fps-world/`、`codeworld/` 已移除（git status 显示为已删除）；旧 `/api` 式独立 v3 服务与通信壳不是 ATB 主链。**`AtbDuel.Transport` 现在存在于 next 主链**（进程内消息信封 + F3 草稿线协议，`docs/32`），不要把“旧传输通道/独立服务”的清理误读成删除该程序集。旧原型与 `交接文档/` 即使还在磁盘上，也不是现行实现/决策入口。

## 2. 现行主干：从权威到内嵌 v3

1. **唯一权威 `AuthoritySession`**：接受意图（`SubmitIntent`）→ `SubmitPlan` → 动作管线 → 角色域/`V3DomainBackend` → 公开投影/事件/回放摘要。公开视图、事件、digest 只能从已接受状态产生。
2. **内嵌 v3**：`AtbDuel.V3Integration.V3DomainBackend` 在 ATB 进程内构建 `V3WorldSession`；订单等动作经 `ICharacterDomainBackend`/订单端口执行；不是 HTTP 调用，也没有外部 v3 服务端。
3. **可回退草稿（F1 已实现并获接受；F2 根重建探针见 `docs/31`；F3 进程内线协议见 `docs/32`，ADR-0013 已接受）**：
   - `AuthoritySession.OpenActionDraft(seat)` 只允许当前待行动且已绑定控制器的所有者打开；同刻一个草稿，公开投影/事件不可见。
   - `TryAppendActionDraftStep(seat, draftId, step)` 在全新候选会话上重放已确认 `_history`，再经普通 `SubmitPlan` 真实执行步骤；成功者可被下一步读取。
   - `RollbackActionDraft(seat, draftId, depth)` 重建并只执行前 `depth` 步；`CancelActionDraft` 释放；`GetActionDraftView` 仅所有者可查。
   - `ConfirmActionDraft` 构造普通 `SubmitPlan` 走 `SubmitIntent`；接受时公开修订 +1、事件公开、草稿清空；被拒（如 `StaleRevision`）保留草稿。
   - 草稿是**一个待行动单位一次 plan 内的步骤前缀**（可多步，如 `prep.switch` + `combat.attack`），不是跨回合多意图事务；随机草稿的现行行为已有只读 Q14 试针（`35`）：seed=20261219 单草稿/单 `SubmitPlan` 前缀内同根同前缀可复现、回退重编/取消重开所见相同、确认所见与直接提交全公开快照相等，seed=1..32 观察到 8 种结果（非分布证明）；ADR-0015 已接受并只把其中一部分确定为 Q14 基线（仅 §3 推荐范围），Q14 该范围关闭、其他扩展仍待定。并发/超时、Q18 更大外延、供给归属（Q17–Q19 扩展）等仍待定；Q18 仅 ADR-0016 §3 范围已接受。确认会在公开权威上重演草稿步骤，当前只覆盖纯内嵌、无外部副作用的动作。F2 探针（`31`）已实测 v3 订单草稿确认与直接订单在全公开面等价、回退/取消无残留、拒绝保留帧；根重建在 6 单位 240 tick 历史下受 5000 ms 保护带约束（数值仅单次 Debug 样本）。
   - **F3 线协议**：`DraftRequest` 支持 `Open/AppendStep/Rollback/Cancel/Confirm/View`；请求者只能经自己认证的连接操作，观战者被拒；对手/观战收不到草稿推送，公开投影/事件不变；确认走普通 `IntentAck`（成功 `Accepted=true, Ack.Accepted=true, Draft=null`；规则拒绝保留草稿）。同 token 新连接可凭草稿 id 恢复私有 View（断线不取消，旧连接失效）；公开命令/确认成功后旧草稿 View 等均 `DraftNotOpen`。线协议拒绝码与 `ActionReject` 结构化返回；F3 当轮无 HTTP/UI/真实网络。
   - **Host 本地草稿表现层（`33`，ADR-0014 已接受）**：Host 新增 `POST /api/draft`（Open/AppendStep/Rollback/Cancel/Confirm/View）和页面草稿卡片；`LocalDuelLoop.ApplyDraft` 把调用排入专用线程，`LocalDuelService` 固定绑定单机 Player0 并直接调用 `AuthoritySession` 的公开草稿方法（不在 Host 复制规则、不改 Authority/Transport）。`HostStateDto.Draft` 仅附当前所有者的 `GetActionDraftView`；公开视图/事件/HP 在确认前不变，规则拒绝保留上一帧；Confirm 成功才 `DriveAi`，取消/Reset/成功普通公开意图清本地 draftId；页面刷新由 `/api/state` 恢复，提供回退/续编/确认/取消及分支内私有预览。Host 不引用 Transport：ADR-0006 白名单禁止 Host 依赖 Transport，试加会被 Architecture.Tests 拒绝；若以后改走 F3 线协议须另案改边界。
4. **`v3/` 实际规则入口**：`V3WorldSession`（Create/CreateWorkbench/AttachWorkbench/PreviewOrder/StartOrder/AbortExecution/AdvanceTick/CaptureSnapshot/GetCommits/GetExecutionEvents）；v3 Web 只是参考宿主与只读观察，不是 ATB 集成边界。

## 3. 最近已清理的混乱与不要重复的错误

- 把 v3+Web 独立宿主、HTTP API、演示供给层当作 ATB 必须保留的通信边界 → 错误；ATB 应直接内嵌其运转逻辑。
- 继续用 `ActionPipeline.PreviewPlan`/`SimulationSession` 当作“真实执行、可回退”的全部状态 → 不够：前者只读，后者仅 MatchState，不含角色域/v3 订单真实结果。
- v3 `AbortExecution` 只清未终态执行，不是回滚；`CaptureSnapshot` 只读；不要拿它们冒充可逆。
- 把 v3 的“未来资源预览/契约探针”或旧 F1 草稿描述当现状 → 以 `AuthoritySession.ActionDrafts.cs`、ADR-0011、`docs/30` 为准。
- 按旧原型 `atb-demo/run.bat`/`atb-demo/src` 理解 ATB 或跑其 79 测试 → 旧原型文件是恢复的历史参考，不属于当前 next 主干，别把它的行为当现状。
- 凭文档里的旧测试数/旧工作区 `M/??` 决定下一步 → 先实跑、先读 `git status` 与 `docs/09`、`30`。

## 4. 文档阅读顺序

1. 本文件 §0–§2。
2. `atb-demo/docs/29-ATB承载V3运行逻辑与行动内可回退意图任务档案.md`（方向、v3+Web 映射、F0–F4 路线、Q13–Q21、错误方向清单；§4–§8 保留初稿语言，状态看顶部注记）。
3. `atb-demo/docs/30-F1行动草稿首片落地记录.md` → `atb-demo/docs/adr/ADR-0011-authority-private-reversible-action-draft.md`（已接受）→ `atb-demo/docs/31-F2可逆机制探针与选型记录.md` → `ADR-0012-f2-confirmed-root-rebuild-probe-selection.md`（已接受，仅 F1/F2 范围选 C）→ `atb-demo/docs/32-F3行动草稿线协议落地记录.md` → `ADR-0013-f3-wire-action-draft-surface.md`（已接受，仅进程内线协议范围）→ `atb-demo/docs/33-Host本地行动草稿表现层候选记录.md` → `ADR-0014-host-local-action-draft-candidate.md`（已接受，仅最小单机 Host 本地表现层）→ `atb-demo/docs/34-F4前置三对三多域草稿隔离与确认等价探针记录.md`（F4 前置只读测试，非立项/验收）→ `atb-demo/docs/35-Q14随机草稿根与前缀确定性探针与ADR-0015提案.md` → `ADR-0015-random-draft-root-prefix-determinism.md`（已接受，2026-12-19 用户确认，仅 §3 推荐范围）→ `atb-demo/docs/36-Q18两层时钟草稿边界只读探针与ADR-0016提案.md` → `ADR-0016-q18-draft-two-layer-clock-boundary.md`（已接受，仅 §3 范围成为基线）→ `atb-demo/docs/37-Q19生产供给归属只读审计与ADR-0017提案.md` → `ADR-0017-q19-production-supply-ownership-boundary.md`（已接受，Q19 仅 §3 范围确定）→ `atb-demo/docs/38-3v3单机宿主实际接入与多单位草稿记录.md` 与 `ADR-0018-host-3v3-local-pve-fixture.md`（Host 3v3 本地 PvE，ADR-0018 待评审）。
4. `atb-demo/docs/09-决策台账.md` §4–§7（ADR 索引/工作包/变更记录）与 `atb-demo/docs/README.md` 索引。
5. 需要沿革/历史判断再看 `docs/27`、`docs/28`、`docs/24–26`；里面旧测试数（135/144/167）是历史阶段数，不停留为现状。
6. 源码顺序：`AtbDuel.Kernel`（规则与推演）→ `AtbDuel.Contracts` → `AtbDuel.Characters` → `AtbDuel.V3Integration` → `AtbDuel.Authority`（先 `AuthoritySession.cs`，再 `ActionDrafts.cs`/partial；F3 看 `Transport/AuthorityTransportGateway.cs` 与 `AtbDuel.Transport/DraftMessages.cs`）→ `AtbDuel.Host`。

## 5. 关键代码入口

- v3：`v3/src/JarSystem.V3.Runtime/V3WorldSession.cs`；`v3/docs/01–07` 为说明；Web：`v3/src/JarSystem.V3.Web/V3SessionDispatcher.cs`、`WorldSimulationRunner.cs`、`ResourceSupplyEngine.cs`（参考）。
- ATB 内核：`atb-demo/next/src/AtbDuel.Kernel/Actions/ActionPipeline.cs`（`Simulate`/`CheckStructure`/`CheckSubmission`/`PreviewPlan`/`SimulateTrace`/`Execute`）；`Kernel/KernelMatch.cs`；`Kernel/Simulation/SimulationSession.cs`。
- 事实语义：`Kernel/Facts/FactSemantics.cs`、`Kernel/Events/KernelEvents.cs`、`Authority/AuthorityProjector.cs`。
- 权威：`Authority/AuthoritySession.cs`（`_history`、`OnPublicCommandAccepted`、`InvalidateActionDraft` 钩子）；**新增** `Authority/AuthoritySession.ActionDrafts.cs`、`Authority/ActionDrafts.cs`。
- 嵌入：`Characters/Ports/ICharacterDomainBackend.cs`、`Characters/CharacterDomain.cs`、`V3Integration/V3DomainBackend.cs`。
- F3 进程内线协议：`atb-demo/next/src/AtbDuel.Transport/TransportMessages.cs`（`Draft` 信封）、新 `DraftMessages.cs`（`DraftRequest`/`DraftResponse`/`DraftProjection`）、`Authority/Transport/AuthorityTransportGateway.cs`（`OnMessage` 分派、`HandleDraft`、`ConfirmDraft`、映射）；测试 `AtbDuel.Authority.Tests/ActionDraftTransportTests.cs`。
- Host：`atb-demo/next/src/AtbDuel.Host/`（`/api/meta|state|new|intent|draft`；本地草稿 DTO/ApplyDraft 在 `LocalDuelService.cs`，专用线程入口在 `LocalDuelLoop.cs`，页面在 `wwwroot/`；实现说明见 `33`/ADR-0014；3v3 单机 PvE 夹具实际接入见 `38`，ADR-0018 待评审）。
- F4 前置只读探针：`atb-demo/next/tests/AtbDuel.Scale.Tests/MultiUnitDraftProbeTests.cs`（465 行、5 Facts，六单位/六完整角色域/两座位各自三单位、单草稿隔离/回退/取消/确认与直接提交等价；仅测试夹具，不是生产功能；说明/边界见 `34`）。
- Q14 前置只读探针：`atb-demo/next/tests/AtbDuel.Authority.Tests/RandomDraftProbeTests.cs`（173 行、2 Facts，随机攻击草稿的根/前缀复现、回退重编/取消重开、确认所见与直接提交一致及 32 种子观察；仅测试夹具，不改生产/随机规则；结论/未证明见 `35`）。
- Q18 前置只读探针：`atb-demo/next/tests/AtbDuel.Authority.Tests/TwoLayerClockProbeTests.cs`（约 240 行、3 Facts，seed47 两层时钟草稿边界、拒绝不改帧、回退/取消/重试、确认与显式 tick；仅测试夹具，不改生产时钟/调度；结论/未证明见 `36`）。
- Q19 只读归属护栏：`atb-demo/next/tests/AtbDuel.Architecture.Tests/DependencyDirectionTests.cs` 新增 1 Fact（next 不引用 V3.Web，src/tools 不出现 `ResourceSupplyEngine`/`JarSystem.V3.Web`；不改原白名单）；审计证据、已接受边界与未证明范围见 `37`/ADR-0017（已接受，仅 §3 范围）。
- Host 3v3 单机 PvE：`atb-demo/next/src/AtbDuel.Host/LocalDuelService.cs` 的六单位完整角色域夹具、`wwwroot/app.js` 三份己方域/按行动者草稿/按 pending 侧别操作、`AtbDuel.Host.Tests/HostHttpTests.cs` 的 3v3 整局与第二 pending 测试；实际证据/未评审边界见 `38`/ADR-0018（待评审）。

## 6. 当前未决/风险

> **现状修正（2026-12-19 续十二）**：下方第1/2条中“Host 固定单机 1v1/next 196/仅有 docs34–37”等均为历史。现行：next **204**（Architecture 5、Authority 41、Characters 31、Host 9、Scale 10、Contracts 2、Kernel 85、Integration 5、V3Compat 16）；Host 已有内容运行时准入（`docs/41`）、固定夹具降为测试支撑、API preview.4 与双人热座准备（`docs/43`）；docs39–docs43 已存在；ADR-0019、ADR-0020、ADR-0021 均已接受并落地 S1-a/S1-b/S1-c；ADR-0018 仍待评审；连续热座换座、完整动作/技能、时控/回放、Q20、完整 F4/PvP/联机仍未启动。

1. **Q13–Q21** 是 `29` 提出的待定项：ADR-0011 已接受 F1 范围（Q13/Q16/Q17/Q21 的 F1 部分）；**ADR-0012 已接受**，Q15 仅在 F1/F2 范围选 C 确认根重建；**ADR-0013 已接受**（2026-12-19），Q16/Q17 的进程内线协议范围有证据（`docs/32`）；**ADR-0014 已接受**（2026-12-19），Q16/Q17 的固定单机 Host 本地表现层范围有证据（`docs/33`）；**ADR-0015、ADR-0016 与 ADR-0017 均已接受**，Q14 仅按 ADR-0015 §3 推荐范围关闭，Q18 仅 ADR-0016 §3 范围记为基线、更大外延仍待定，Q19 经只读审计并由用户确认后仅在 ADR-0017 §3 范围记为基线；真实网络、多座位、超时/并发扩展、幂等回执等仍待定；Q20、Q14 超出 §3 的范围与 Q18 的更大范围仍未定；Host 已实际接入单机 3v3（`38`，ADR-0018 待评审），但不改变这些未决范围。
2. **ADR-0011/0012/0013/0014/0015/0016/0017 均已接受（ADR-0015 仅 §3 推荐范围关闭 Q14）；F4 生产语义未启动，仅有只读前置探针 `docs/34`、Q14 探针 `docs/35`、Q18 探针 `docs/36` 与 Q19 只读审计 `docs/37`**：F3 仅覆盖进程内线协议；Host 已有本地草稿表现层（`/api/draft` + 页面，直调 Authority），它不消费 F3 线协议，已接受范围仅固定单机 P0 的本地表现层，未新增跨座席/网络/更大规则边界。F4 前置探针只新增 Scale 测试 5 项，验证既有确定性 Authority 单草稿在六单位/六个完整角色域下（双方各三单位、同座位团队投影）的隔离、拒绝保留帧、回退/取消回根、确认等于直接提交，不改生产代码/契约/v3/Host；**不证明** 3v3 完整玩法/生产规则/UI、真实联机、多草稿/跨回合、时窗/两层时钟、供给归属、账户/房间/持久化或 F4 性能预算。Q14 探针只新增 Authority 测试 2 项：P0 一单位对 P1 三单位、随机武器 3 命中×2 伤害，seed=20261219 记录现行确定性路径；seed=1..32 只观察到 8 种结果，**不证明**概率分布/统计公平/全部随机动作与状态/性能，更不等于六单位随机或 Q18/Q19/Q20/F4 决定。F2 等价性限 Authority 全公开可观察面（非 v3 私有内部字段逐项比较），性能只测 seed2468 6 单位 240 tick 历史 Debug 单次。Q18 探针只新增 Authority 测试 3 项：seed47 两单位夹具记录内层 v3 调度与外层 tick 的现行边界，不证明六单位、随机、长历史、性能或 Q18 全部规则；ADR-0016 已接受，但仅其 §3 范围成为基线，更大外延仍待定。Q19 审计只新增 Architecture 只读 Fact 1 个，实查现行 ATB 周期生产唯一路径是角色域，V3.Web 供给引擎未被 ATB 引用且白名单阻止直接引用；**不证明**非 next 宿主/动态加载/外部进程不会另起生产者，也未解决 Web 供给语义的提取/归位、性能/重建/账本对照或任何 F4 生产规则；ADR-0017 已接受，明确 ATB 世界 tick 的资源生产承接并替代原 Web 资源供给职责，资源供给不是 v3 核心；但仅 §3 范围成为基线，生产尚未改动。F4/真实网络/更广时钟/新的供给机制等须另立工作项或 ADR；不要自行扩大到未确认范围。
> **现状修正（2026-12-19 续七）**：上述第 2 条中“Host 固定单机 P0 1v1”与“F4 前置探针不证明 3v3 UI”为续七前状态；现行最小 Host 已实际接入 3v3 本地 PvE（`38`、ADR-0018 待评审），能实际跑三个己方单位轮替、三份己方域和多单位草稿，但仍不等于 F4 全量立项、PvP、联机或 Q20。
3. **SUP-002 等**：不要擅自封存或改 v3 架构状态；见 v3 `supersession-register.md` 与 `docs/27`/`28`。
4. **R5 延后、DG5 暂缓**：数值/配平/收益映射不写死；R5 工作包记录 `24`/`25` 不作为发布承诺。
5. **真实联机未做**：无 WebSocket/账号/房间/匹配/持久化托管；按 `docs/27` “单机完善后再多人”。
6. **工作区未提交**；不要擅自 commit/push，也不要回退已被用户确认清理的旧东西。
7. **文档漂移**：`docs/27`/`28` 的历史测试数、旧根说明、`.workbuddy` 日志只作历史；以本文件、`docs/30`、`docs/09` 和源码/实跑为准。

> **现状修正（2026-12-19 续十六）**：上文 §6 中“next 827、Authority 47、内容 2.3.0、API preview.4”以及③以后事项为历史快照。现行：接缝④“订单=技能”已按用户确认的 ADR-0023 落地（先写红灯测试再实施），内容 **2.4.0**、API `0.1.0-preview.5`，next **840/840**（Architecture 5 · Authority 47 · Characters 32 · Contracts 2 · Host 10 · Integration 5 · Kernel 94 · ResourceWorld 617 · Scale 10 · V3Compatibility 18），Debug/Release 各 840、旧原型各 79。首版只让 12 个订单显式绑定已有 6 个技能、合法目标由角色自身订单构造与只读投影决定、仅 `Delivered` 施加统一目标/伤害/治疗/随机效果；非交付终局正常提交但无效果，异常/不变量问题仍走③回滚。`docs/48` / ADR-0023 / `交接文档/23` 是落地证据。仍不含多订单选牌/数值调优/完整一局、⑤信息边界、⑥Host 分支树与表现全量或真实联机；③的管理/AdminKill 装配命令保持现状并留待以后。
> **现状修正（2026-12-20 续十九，当前）**：上文 840、preview.5、内容 2.4.0、每角色唯一内嵌订单及“ADR-0024 待评审”均为历史。现行 ADR-0024 已接受并落地：内容 **2.5.0**（独立库、默认引用、单液、难度=Skill.Value），API `0.1.0-preview.6`，每方 1..CellsPerSide 动态几何，Preparing 未锁席的三项库式整备后冻结编译；next **852/852**（Architecture 5 · Authority **58** · Characters 32 · Contracts 2 · Host **11** · Integration 5 · Kernel 94 · ResourceWorld 617 · Scale 10 · V3Compatibility 18），Debug/Release各852、旧原型79×2。权威证据 `docs/50`、ADR-0024 §9、`交接文档/25`；本次真实 Host+Edge 证据覆盖完整 1v2（其余人数组合/C=4自动测试）。不改 v3、ResourceWorld、旧原型、既有技能武器数值；无战中管理、不保证持久化/并发/网络/大规模性能，未 commit。

## 7. 快速命令卡（本环境实测口径）

```powershell
# next 构建（必须 -m:1；并行 MSBuild 在本机会静默失败）
dotnet build D:\game\space-game\atb-demo\next\AtbDuel.Next.slnx -m:1 --no-restore --nologo

# 测试：.NET 10 xUnit v3 测试程序集可直接执行；不要依赖 dotnet test
$dir = 'D:\game\space-game\atb-demo\next\tests'
Get-ChildItem $dir -Directory | ForEach-Object {
  $dll = Get-ChildItem (Join-Path $_.FullName 'bin\Debug\net10.0') -Filter '*Tests.dll' | Select-Object -First 1
  if ($dll) { & dotnet $dll.FullName; "exit=$LASTEXITCODE" }
}
# 最近一次全量结果（docs/42）：next Debug/Release 各 200/200（Architecture 5、Authority 39、Characters 31、Host 7、Scale 10）、旧原型各 79/79、verify exit 0

# 治理门（在 atb-demo 目录）
cd D:\game\space-game\atb-demo
python scripts\check-governance.py

# 当前可玩的 3v3 Host（5188）：双击 atb-demo\play.bat，或在本目录运行
cd D:\game\space-game\atb-demo
.\play.bat
# 等价的源码运行方式（PowerShell/CMD；浏览器手动打开 http://127.0.0.1:5188/）
cd D:\game\space-game\atb-demo\next
dotnet run --project src\AtbDuel.Host\AtbDuel.Host.csproj
# 注意：atb-demo\run.bat 是冻结的旧 M0-M5 原型入口（5180），没有 next 的订单/草稿/3v3 Host。
```

版本锚点：`AtbDuelApi.Version = "0.1.0-preview.4"`；内容包 `2.2.0`；`V3IntegrationCompatibility.SupportedV3ApiVersion = "1.0.0-preview.24"`。

## 8. 接手后的第一批动作

1. 先读 §0–§2、`docs/29` 顶部与目标、`docs/30`–`38`（F1/F2/F3/Host/Draft Probe；其中 ADR-0018 仍待评审）、`docs/41`（S1-a）、`docs/42` 与 ADR-0020（S1-b）、**`docs/43` 与 ADR-0021（S1-c 已接受并落地）**；现行默认入口是 `play.bat` 的双人热座准备→真实战斗第一屏；不要从旧根说明或旧日志推断现状。
2. 确认当前理解：ATB 是游戏与权威主干，v3 是内嵌规则机器；F1/F2/F3 进程内线协议均已获接受并全量验证；Host 本地草稿表现层已实现并通过质量门，ADR-0014 已于 2026-12-19 经用户确认接受；其后完成 F4 前置六单位多域只读探针（`docs/34`，Scale 5→10）、Q14 随机攻击草稿只读探针（`docs/35`）、Q18 两层时钟草稿边界只读探针（`docs/36`，Authority 36→39）与 Q19 生产供给归属只读审计（`docs/37`，Architecture 4→5、next 195）。这些只证明现有代码的特定路径/归属事实，不是 F4 立项/验收，也不等于真实网络或可逆机制全项目定案；Q14、Q18、Q19 其后分别经 ADR-0015、ADR-0016、ADR-0017 §3 范围确认（ADR-0015 已于 2026-12-19 经用户确认接受，仅 §3 推荐范围关闭 Q14；ADR-0017 的 ATB 世界 tick 驱动角色域生产承接并替代原 Web 供给职责，仅 §3 范围；均不改生产/不启动 F4）；Q20、更大外延与 F4 生产语义仍待定；其后 Host 3v3 本地 PvE 已实际接入（`docs/38`、ADR-0018 待评审）：Host 5、next 196，全量验证通过；仍不等于 F4 全量/PvP/真实联机。
3. 查 `git -c core.quotepath=false status --short` 与 `docs/09` §4–§7，实跑构建/测试/治理门后再改。
4. 新改动前先定位层（v3 核心/契约/ATB 内核/Authority/Host），触及结构/契约先补 ADR 并获用户确认；失败测试先行、不删旧断言、不擅自改 v3 pin；文档同步后重跑治理门。
5. 不要碰：`v3/`（未经评审）、真实联机、数值配平、SUP 状态、git 历史。用户的直接意图（ATB + v3+Web 运转方式，而非服务通信）优先于旧文档里的建议。

---

*本说明书只做接线与现状快照；具体契约、规则、编号以各主干现行文档与源码为准。*
