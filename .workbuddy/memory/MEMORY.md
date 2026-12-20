# 项目长期记忆

## V3 的核心目的（用户 2026-12-07 明确陈述）
- V3 不是普通业务系统，而是一台把**原始态资源**按固定规则消耗、转化为**指定形态**的精密机器；真正的设计对象是"从乱序逐渐趋于稳定"的转化过程本身。
- 机器本体固定：四区（Resource/Main/Secondary/Order）、A/B 两条路线、Fill/Drain/Reshape 三种原子操作、一 Jar 一次操作、每工作台一条 FIFO 队列。容量、形状集、液性集、初始资源是可换参数，不是发动机结构。
- "规定过程"≠硬编码脚本：ModelPlanner 在世界状态上直接搜索动作序列，Execution 逐事件推进；计划是预测，执行是权威；阶段检查与 Gate/Workbench 复核保证每一步合法。
- 消耗的真实含义：Jar 交付即销毁、存量液被扣除、tick 是代价而非燃料；订单/形状集/路线不是燃料。
- "趋于稳定"是类型层面的收敛：订单只看类型计数向量，位置是派生下标；失败不回滚、资源停在半成品态。不是把罐子摆整齐。
- 用户强调"先系统后窗口"：UI 只能是领域状态与命令结果的投影；FPS 是 V3 的宿主，固定 Main/Secondary 选择框与弹珠盘不是架构前提。

## 资源可视化意图（用户 2026-12-07 补充）
- 用户希望资源区持续出现各种形状 Jar（生成方式可与 V3 无关），并以弹珠式进入槽位、在区域间流动、被工作台处理、最终交付；目的是让订单实现过程可被追踪和可视化。
- 该目标的正确落点是宿主投影层：外部生成必须走 `AddJar` 命令进入 Core；视觉弹珠按稳定 `JarId` 绑定，`Zone.Jars` 下标只是派生槽位，不进入订单目标。
- 动画事实源：快照给“在哪”，`JarMoves/JarChanges/LiquidMove` 给“怎么动/怎么变”；交付即播放出仓消耗。散装液用液位/粒子表达，罐内液性跟随 Jar 类型。
- 已记录但未动手的问题：终态失败与取消共用 Aborted、Web 编辑订单杀掉所有在跑执行、FPS 用数组下标当身份、模板身份运行期丢失；以及求解器 S1（锁定资源不可见但占容量）、S2（多液性资源区预留失败）、S3（阶段要求丢 Operated）、S4（OrderDemand 无 1–9 约束）。

## 物理世界隐喻（用户 2026-12-07 13:27 明确的判据）
- 世界是几个刚体物理容器：只要区域设了容量，就必然出现上限；上限导致的“挤压”是世界的正常物理响应，不是求解器缺陷。订单实现只是驱动资源流动的过程，世界本身不因订单改写规则。
- 用户 13:47 澄清：“挤压”只是其对容量边界下个体不断进入/退出所产生的涌现情况的口语化表达，类似口语词还会有很多；不要把口语词当成重要设计点或独立机制，不要围绕它建立不变式/模块/任务。真正的设计点是容量上界与结果可观测。
- 因此过程天然有变数：并发执行、外部生成/消费、时序、容量上界都会让“预测轨迹”与“实际轨迹”分叉。计划是预测，执行事件才是事实；部分转移/拒绝/等待应作为可观测的挤压结果保留。
- 判定顺序：先统计问题并按物理层/过程层/投影层/分类契约层归类，明确目标后再谈修正；不得把正常挤压当 bug 修掉，也不得把真实的语义丢失当成“世界变数”放过。
- 物理层要求区分“可用”与“占位”：锁定资源虽不可调用，但仍在槽中占容量；多液性资源区不能用单液种 API 表达。过程层要求阶段携带完整状态（含 Operated）、结局区分交付/取消/失败。投影层要求 JarId 绑定视觉对象、事件驱动动画。

## 设计继承与废止（用户 2026-12-07 13:37 明确提示）
- 未来改动很可能导致过去 V3 设计中很多内容应被舍弃，因为过去可能是在错误理解下做了错误方向的发展。项目本身已多次自我推翻（recipe 层、Workbench 定位、Main/Secondary 定位、先系统后窗口），所以"舍弃旧结论"是延续项目方法，不是破坏连续性。
- 必须区分：舍弃的是旧结论，保留的是旧记录（带日期的自我纠错文档是重建意图的唯一证据，不得删除）。
- 已立机制：`v3/docs/architecture/adr-0009-design-supersession-policy.md`——三层契约是目标态而非现状说明；四态标签（现行/待迁移/待重验/已封存）；替代登记表（旧条目+替代者+判据+状态+证据）先于代码改动；只为公开契约的既有使用者做兼容，不为内部错误抽象做兼容层；旧测试断言替换而非删除。
- 候选封存 12 条全部标"待重验"，不得替用户提前决定是否舍弃。四份 ADR（0006–0009）状态一致为待评审，转正须同批。

## 工作纪律（项目约定）
- `space/` 目录明确排除：不读取、不修改、不重构。
- 先 ADR/设计后代码，测试先行；不得删测试或降低断言制造绿色。
- 不把 CI 历史数字当当前事实；只报告实际运行过的命令、环境、输出。
- 自动化通过不等于真实浏览器 GUI 验收，二者分别记录。
- 任何新 API / Core 状态 / 拓扑变化都要先有设计决策、契约测试与兼容策略。

## v3 核心搬入 atb（2026-12-19，用户明确要求）
- 用户要求：不改 `v3/`；把 web+v3 已验证的系统**提取/搬入 atb**，只要核心、不带因 web 模式添加的辅助模块（v3.Web 的 HTTP 宿主/控制台/供给引擎/分发器/模拟运行器），让 atb 成为完全的项目（next 不再引用 `v3/` 目录）。
- 现状：`atb-demo/next/src/AtbDuel.ResourceWorld.{Contracts,Core,Runtime}` 是搬入的 v3 核心（命名空间 `AtbDuel.ResourceWorld.*`）；核心测试在 `next/tests/AtbDuel.ResourceWorld.Tests`（617 Facts）；`AtbDuel.V3Integration`/`AtbDuel.V3Compatibility.Tests` 引用内嵌项目；架构白名单限 next 根内引用。`v3/` 仅作已验证原型/参考，不再被 atb 引用、也不要修改。实测 next 十程序集 821/821。
- 用户口述的玩法方向（尚未实施，勿当成已实现）：角色即一个完整 v3 世界构造（资源区/工作台区/订单区，角色差异=世界构造差异）；ATB 的 tick 同时驱动行动条与角色生产器；订单是技能（战前配置，战中行动释放）；行动回合是分支树；v3 原 tick 推进过程在 ATB 中不是重点（简化为回合内角色一次行动），v3 稳定系统不再被打扰。
- 截至 2026-12-19 已落地的三条接缝（其余仍待做）：① 内容 2.3.0 角色自带完整 `RoleWorldConstructDefinition`（`RoleCoreDefinition.World`；删 roleKit/池；`base.v2.json` 2.3.0；校验 `roles[i].world.*`；准备/Host 只认 `role.World`）；② 身份/重放契约：内嵌 `V3WorldOptions.WorldId`（API preview.25）、`V3DomainBackend` 用 `ResourceWorldIdentity.Derive` 派生稳定 world/workbench/jar 身份、`AuthorityUnitSetup.LifecycleFactory` 每域新建。next 824/824；仍待：③ 订单一次行动结算/去宏 tick、④ 模块↔能力↔动作（订单=技能）、⑤ 信息边界、⑥ Host 表现。

## 接缝③：时间与事务已落地（2026-12-19，ADR-0022 已接受）

- 用户授权按方案实施“失败回滚，tick 和订单行动统一”；ADR-0022 已接受。实现未改 `v3/`、ResourceWorld 核心、Host、公共 API 或内容版本。
- Authority 公开 `SubmitPlan`/`AdvanceTick` 用 CharacterDomain 级候选分叉暂存：成功 adopt 回同一 live 域对象，异常整体回退并原抛；`IForkableCharacterDomainBackend` 可选扩展（默认 RetainAfterFork=false），`IForkableOrderLifecyclePolicy.CreateFork` + Stateless 实现；V3 分叉经确定性身份/操作日志 replay 与退役热备，`V3DomainBackend` 的确定性日志不含随机/墙钟。`KernelMatch.AdvanceTick` 的 tick-end observer 移入 `Run` 的提交前阶段。`RebuildConfirmedState` 加已确认指纹守卫。
- 正常终局业务结果仍提交（Failed/Aborted/Blocked/LimitReached/Cancelled 是业务结果，不是异常）；已确认行动仍不可撤。R3IntegrationTests 保留历史测试名但更新语义并加注释；新增3个故障注入/守卫 Facts。
- 实跑：Authority 42→**45**、next 824→**827**，Debug/Release 各 827、旧原型各79，`verify.bat --no-pause` exit 0。文档：`docs/47`、ADR-0022、`交接文档/22`、docs索引/09/29/40/41/42/43；治理门 `docs/README.md` 的47链接同步。此前 docs44-46 历史未索引失败已由 docs README 的链接补入。
- 严格边界：Assembly/AdminKill 等管理命令未事务化；不提供持久化/并发/网络；④订单=技能、⑤信息边界、⑥Host分支树/表现与完整玩法未启动。下一步仍按交接21/22的顺序。
## 接缝④：订单即技能已落地（2026-12-19，ADR-0023 已接受）

- 用户确认验收③并授权按既定顺序进入④（先 ADR/设计，再失败测试，再实施），随后确认 ADR-0023：12 个订单→现有 6 技能的初始绑定、仅 Delivered 生效且其他终局正常提交不生效、首版每角色唯一内嵌订单（不新增独立订单牌选择器；合法友方含自己可治疗）。③的管理/AdminKill 接受命令保持事务外，用户同意暂留以后，不阻塞④。
- 实现：内容 `base.v2.json`/ContentPackV2 只收 2.4.0，OrderModuleDefinition.SkillId 必填并校验同包引用、同一定义 ID 一致；Kernel 新中性 OrderSkillSpec，CombatOrderAction 授权改由行动者自身安装/启用/生命周期订单的合法预览与拥有者投影提供，移除全局 combat.order 依赖；Delivered 复用统一 Single/Group/Random/Heal 规则/伤害/治疗/RNG，其它终局无效果；Delivered 缺错绑定由③事务回滚。Authority/Contracts 透传拥有者只读技能摘要，API preview.5；Host 准备/战斗/草稿 UI 展示技能与 Single 合法目标。
- 计数：Kernel 94、Characters 32、Authority 47、Host 10，next **840/840**（Debug/Release 各 840、旧原型各 79），内容 hash `2c96d4def3bde851f5f5849dc1878426496856bfc16d87b8e6eab33e8ccd192f`；全量 `verify.bat --no-pause` exit0，真实 headless Edge 订单草稿到公开 HP 变化/事件。
- 文档：`atb-demo/docs/48`、ADR-0023、`交接文档/23`、docs/09/29/40/41/42/43/47/README、adr README、根说明书、docs/assets/host-s4-*.png。边界：多订单牌/数值调优/完整一局/⑤信息边界/⑥Host分支树与全量表现/真实网络持久化未启动；不撤已确认历史，不修改 v3/旧原型，不 commit。
## 架构体检 A+B：任意上场人数与库式整备已落地（2026-12-20，ADR-0024 已接受并落地）

- 用户最终裁决见 `atb-demo/docs/49` 与 ADR-0024：角色是独立 v3 世界模板（Shape/Liquid 内禀），生产器/工作台/订单/技能为顶层库，角色 Defaults 预填含新增默认主/副武器引用（运行时武器仍由单位持有）；单液约束、Strength=Skill.Value，准备阶段当前未锁席经 expectedRevision 配置三项，锁后编译冻结，0 个配置允许；每方 1..CellsPerSide，按固定容量分段分配身份，每单位独立 CharacterDomain/V3WorldSession。
- 实施：内容 2.5.0 顶层 10 生产器/3 工作台/12 订单/6 技能，规则集 cellsPerSide，配置拷贝经权威编译安装真实模块（稳定顺序）；生产器多实例/暂停、工作台主副槽及形状/容量编辑、订单多张/共享技能/需求编辑。Kernel 几何/时刻/回放动态派生；Authority 每席上场数与完整整备命令、编译/冻结/单液与难度映射校验；Host API preview.6 及 UI 编成与整备编辑、默认/覆盖/恢复、草稿订单；修 P1 开战后仍 LocalHuman 的问题。
- 验证：新增/调整 `RosterLoadoutTests`、`HostPreparationHttpTests`、内容/内核/契约/架构/兼容等测试；内容 hash `beff0cc9ad2dcb82958116ada881e68f67474e862441420254447248bf396d26`；next **852/852 Debug/Release**（Architecture5, Contracts2, Kernel94, Characters32, Integration5, Authority58, Scale10, V3Compatibility18, ResourceWorld617, Host11），旧原型79×2；最终干净 `verify.bat --no-pause` exit0 `[verify] OK`。首轮最终门曾因自己启动的 Host PID17784 锁 DLL 失败，终止后重跑全绿；已清理任务 Host/Edge。
- 真实 Host HTTP + headless Edge：1v2，P0 上场1角色并自定义生产器、工作台改参、订单换技能、删旧订、加多张共享技能；P1 覆盖默认，留两单位后再清空另一单位整备；交接/揭示/开战；生产读数、订单可行、草稿、公开订单交付（jar 2, cost4, 实际伤害4）与事件均成立；截图 `docs/assets/host-s5-*.png`。注意这只是真实浏览器冒烟，自动测试覆盖其余人数组合与 C=4。
- 文档：`docs/50`、ADR-0024 §9、docs/README、adr/README、docs/09、根说明书、`交接文档/25`与README、docs/49状态注记。未 commit；不改 v3/旧原型/既有技能武器数值；不含战中管理、性能压力、持久化、真实联机和未授权⑤⑥后续。管理类 Assembly/AdminKill 仍事务外待后续。

## 判据修订与玩法对齐第一轮已落地（2026-12-20 下午；用户 m14130）
- 判据：方向层→对齐层→一致层，顺序不可颠倒；形式化只检验既定方向下内部自洽，不证明方向正确。docs/53 已撤回“可形式化=合理/逻辑扎实/合理性已证”，A1/D4 已写入。
- 事实：武器 18 把（Single12/Group3/Random3），E1 影响 6 把非单体；docs/51 与旧记忆的 9/24 为笔误，已勘误。
- 实现（先红灯后绿）：E1 HostActionDto.TargetMode + 权威候选，UI 对 Group/Random 不传目标、Single 传具体；E2 合法目标由 AuthorityActionCandidates 统一给出，UI 不再自算射程，无合法目标禁用并说明；E3 ActionDrafts/ActorUnitId 显式身份替代 JSON diff，权威仍复验；G1 AuthoritySession 把 setup.Skills 按 Category 转 SkillProfile 传 KernelMatch.Create，正式路径主动技能接通并补 UI（订单仍只 Delivered 生效；同类多技能字典单键未扩展）；G2 候选暴露 prep.swap 并补 UI。
- 契约：ADR-0025（已接受）；AtbDuelApi preview.6→preview.7；内容 2.5.0 未改、数值未改。验证：verify --no-pause exit0，next 861/861×Debug/Release（+9；Authority67 Host11 Kernel94 Characters32 ResourceWorld617 Integration5 Scale10 V3Compat18 Arch5 Contracts2），旧原型79×2、治理门 OK；headless Edge 16屏确认技能/射程/显式行动者/换位，截图临时目录 atb-s6-*。
- 文档：atb-demo/docs/54（完整落地记录）、51勘误、53修订、ADR-0025、交接文档/29、docs/README/adr README/docs09/handoff README/根必读/记忆索引已同步。仍未 commit。方向层未授权仍等用户：G7 时间体验、G9 回放导出导入、C1/D2 玩家私有信息层、D3 CommitFaulted 故障语义；不得宣称玩法全面对齐，不得替用户拍板。
