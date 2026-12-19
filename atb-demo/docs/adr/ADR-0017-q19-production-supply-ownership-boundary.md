# ADR-0017 Q19 生产与供给归属：角色域唯一结算周期生产，v3 核心只承接转化

- 编号：ADR-0017
- 状态：已接受（2026-12-19 用户确认；只读审计与架构护栏测试见 `37`；Q19 仅在 §3 范围成为归属基线，不自动启动 F4 生产语义）
- 日期：2026-12-19
- 相关决策项：Q19（ATB 承接原 Web 资源供给职责后的生产/供给归属）；不关闭 Q14/Q18/Q20，不启动 F4 生产语义
- 上游/依据：`29` §5–§7 Q19、`36`（ADR-0016 已接受）、`37`、ADR-0011（已接受）、ADR-0012（已接受）、ADR-0016（已接受）
- 影响面：文档（`37`、`09`、`29`、`README`、ADR 索引）；测试（`AtbDuel.Architecture.Tests/DependencyDirectionTests.cs` 新增 1 个只读架构 Fact）；生产代码、公开契约、线协议、架构白名单、v3、Host、版本号均**不改**
- 替代/被替代：无；不替代也已接受的 ADR-0011/0012/0013/0014/0016，也不修订待评审的 ADR-0015

## 1. 背景与问题

`29` §7 的 Q19 把两套都带有“产出/入账”语义的机制列为待裁决：ATB 的 `CharacterDomain` 已有生产者模块、世界 tick 末尾的生产/交付；v3 的 Web 宿主另有 `ResourceSupplyEngine`，拥有自己的供给周期、累积器、缓冲、交付账本与 Jar 身份 nonce。若把两者同时接进同一个权威，资源可能被双重发放，回退/重建也可能遗漏引擎私有状态，所以必须先查清代码里**当前真正执行哪一套**、另一套在什么边界之外，再提出范围受控的归属建议。

本 ADR 起初是只读审计后的**待评审提案**，不是新增生产机制，也未修改任何生产代码。用户于 2026-12-19 对生产归属作出明确澄清：**ATB 世界运转 tick 引起的资源生产用于替代原 Web 端的资源供给；资源供给本身不是 v3 核心，将这一职责转移映射到 ATB 即是用户意图。**据此，§3 已成为 Q19 在该范围的已接受归属基线。

## 2. 现行实现中可核实的事实

1. **ATB 当前唯一的周期生产者是角色域。** `atb-demo/next/src/AtbDuel.Characters/Domain/CharacterDomain.cs:195-223` 的 `OnWorldTickEnd(int worldTick)` 检查冻结、要求 `worldTick > _lastWorldTick`、更新 `_lastWorldTick`，再对已安装且启用的 `ProducerModuleInstance` 调用 `AdvanceProducer`，最后刷新监视读数。`:406-454` 的 `AdvanceProducer` 在自己的 `ElapsedTicks` 达到 `IntervalTicks` 时按 `BufferCapacity` 截留 `AmountPerCycle` 到 `Buffered`，随后循环调用 `_backend.AddJar(...)` 或 `_backend.AddLiquid(...)`，成功的每个单位才扣减缓冲并发 `ResourceDeliveredEvent`；后端失败时保留缓冲并发 `ProducerDeliveryBlockedEvent`。生产节律、截留和交付都由角色域模块实例及后端应答决定。
2. **角色域生产只由权威的外层世界 tick 末尾触发。** `atb-demo/next/src/AtbDuel.Authority/AuthoritySession.cs:900-920` 在推进权威 tick 后，按单位顺序枚举域、冻结已死亡/不存在的域，并对其余域各调用一次 `domain.OnWorldTickEnd(globalTick)`。这个调用点不在 v3 内层调度里，也不依赖 v3 Web 的 `SimulationCycle`。
3. **内嵌 v3 后端只做 v3 世界操作与订单内层调度。** `atb-demo/next/src/AtbDuel.V3Integration/V3DomainBackend.cs:1-3,19-45` 只使用 `AtbDuel.Characters`、`JarSystem.V3.Contracts`、`JarSystem.V3.Runtime` 并创建 `V3WorldSession`；`:82-105` 的 `AddLiquid`/`AddJar` 是角色域已经决定交付后调用的后端转账；`:199-277` 的 `ExecuteOrder` 只调用 `StartOrder`、在预算内 `AdvanceTick`、异常时 `AbortExecution`。该文件不构造供给引擎、不推进供给 cycle、不拥有供给账本/nonce。
4. **v3 Web 的供给引擎是另一宿主内的独立机制，当前不在 ATB 执行路径上。** `v3/src/JarSystem.V3.Web/ResourceSupplyEngine.cs:52-57,72-108` 自述为 host-side upstream supply simulation；自己保存 `SimulationCycle`、生产者累积器/暂停/缓冲/产量/交付统计、`_initialStock`/`_producerDelivered`/`_manualInjected` 账本、`_deliveries`、`_engineNonce = Guid.NewGuid()`。`:327-369` 的 `AdvanceSupplyCycle(session)` 自行累加并交付，`AdvanceSimulationCycle` 再调用一次 `session.AdvanceTick()`；`:389-452` 的 `Deliver` 通过 `session.AddJar(..., CreateIdentity(producer.Id, sequence, _engineNonce), ...)` / `AddLiquid` 写入 v3 世界并记账；`:478-483` 用引擎 nonce、producer id、sequence 生成 Jar Guid。v3 Web 的 `WorldSimulationRunner.cs:91-97` 与 `V3SimulationEndpoints.cs:21-56` 才调用这套供给周期；ATB 源码检索不到 `ResourceSupplyEngine`、供给 cycle 或对 `JarSystem.V3.Web` 的引用。
5. **工程边界已经阻止当前直接引用，新增护栏把 Q19 再显式化。** `atb-demo/next/src/AtbDuel.V3Integration/AtbDuel.V3Integration.csproj:2-5` 只引用 Characters 与 V3 Runtime；`atb-demo/next/tests/AtbDuel.Architecture.Tests/DependencyDirectionTests.cs:14-33` 的 ADR-0006 白名单不允许 V3Integration 引用 V3.Web，也不允许新项目未注册引用。`37` 所述新增 Fact `Embedded_at_tick_does_not_reference_v3_web_supply_engine` 进一步断言：`next` 的工程文件不引用 `JarSystem.V3.Web`，`next/src` 与 `next/tools` 的 C# 源码不出现 `ResourceSupplyEngine` 或 `JarSystem.V3.Web`；它不修改原白名单。

结论：**当前运行时并不存在两套生产者同时发资源的“双结算”；ATB 现行只有角色域出产路径，Web 供给引擎只在 v3 Web 宿主内、未被 ATB 引用。** 风险来自未经裁决就把 Web 引擎的周期/缓冲/账本/nonce 并入或并行运行。本 ADR 因此固定当前归属，而不是宣称两套状态已经统一。

## 3. 已接受决策基线

1. **适用范围。** 仅覆盖当前 Authority 的单机嵌入 v3 运行：已接受 F1/F2/F3 行动草稿与投影、ADR-0016 的 §3 时钟基线、现有 `ProducerModuleDefinition`/`ProducerModuleInstance` 模块及其外层世界 tick 末尾结算；不定义 F4 的多轮生产、实时/后台周期、多人并发、数值配平或新的资源种类。
2. **周期生产/供给的唯一结算权威是 ATB 角色域。** 生产者的安装/启用状态、间隔、每周期产量、缓冲上限、阻塞和逐单位交付由角色域模块实例与其后端应答决定；每发生一次被权威接受的外层世界 tick，仅在 `OnWorldTickEnd` 结算一次。内嵌 v3 仅作为资源状态的后端，不是第二个供给周期所有者。
3. **v3 核心承接转化与订单调度，不独立出产周期资源。** 订单/工作台/装配在 v3 中的真实求解与执行可以消耗、转移或产生规则结果（属于已接受的 `combat.order` 行动/转化语义）；执行期间的 v3 `AdvanceTick` 是内层调度，不调用 ATB 的 `OnWorldTickEnd`、不追加外层世界 tick，也不按 v3 调度次数重复结算角色域生产。此条不扩大或重开 ADR-0016 已接受的时钟边界。
4. **`JarSystem.V3.Web/ResourceSupplyEngine` 不成为 ATB 的第二条生效供给路径。** 在另行 ADR 接受前，ATB 的 `src`/`tools` 不引用、不托管、不同时运行该引擎；其 `SimulationCycle`、默认生产者/速率、暂停/速率修改、来源账本、交付记录、随机 `_engineNonce` 生成的 Jar 身份均不自动成为 ATB 当前规则或回放输入。若未来要吸收其中玩法语义，必须另立提案/探针，明确单一权威、确定性身份与重建、重置/回退状态范围、外层 tick 与 v3 调度的关系、默认值和持久化账本后再实施。
5. **不允许“两套都保留且各自结算”。** 任何把 Web 供给引擎接入 ATB 的实现都不得与角色域生产并行发放；合并/迁移时，必须明确替换点与旧路径停用，不得把一个引擎的周期当成另一个引擎的免费 tick。
6. **不改数值与不抢跑。** 本决定不改变当前生产配平、订单产出、角色/装备规则、序列化、版本号或公开面；也不决定 Q14、Q20、F4 的多步/多项生产语义。
7. **接受记录与治理口径。** 用户于 2026-12-19 在提交后明确生产归属意图，确认上述内容成为 Q19 在当前范围的基线：ATB 世界 tick 的资源生产承接并替代原 Web 端的资源供给，资源供给不属于 v3 核心。若未来调整该职责归属，应另立或修订 ADR；不能把只读审计/架构测试通过本身当作规则批准。

## 4. 替代方案与取舍

- **A. 只保留审计记录，不立明确边界。** 当前代码确实未接 Web 引擎，但 Q19 在台账仍待定；后续 F4 很容易把 Web 的演示供给当作现成玩法照搬，造成隐含双周期/双账本。因此不选。
- **B. 把 `ResourceSupplyEngine` 作为第二供给引擎直接引入并和角色域生产者并存。** 两套周期（外层世界 tick 与 Web `SimulationCycle`）、两套累积器/缓冲/账本各自推进，可能重复发放或因 tick 内部推进/回退而不同步；随机 Guid nonce 也不适合 ATB 的确定性根重建。现在否决。
- **C. 立即用 v3 Web 供给引擎替换角色域现有生产者。** 需要把 Host-side、带 Web 依赖和随机身份的机制重新归位，且会改变生产归属、默认产量/节律、重置与身份契约；超过本次只读审计和 Q19 边界确认范围，也未经用户接受。现在否决；有需要时另立 ADR 与探针。
- **D. 同时停用角色域生产器只让 v3 内层 `AdvanceTick` 触发生产。** 会把内层调度次数变成免费资源周期，违背 ADR-0016 §3 已接受的“内层调度不触发外层生产”，并且要重写现有模块契约。现在否决。
- **采用决定（已接受）：** 在当前范围明确 ATB 世界 tick 驱动的角色域生产为唯一供给结算，承接并替代原 Web 端资源供给职责；保留 v3 核心订单/转化职责，Web 供给引擎仅作为未接入的参考机制；任何合并另立 ADR。这样既描述现状，也给后续重构明确边界。

## 5. 未证明、未决定与边界

- 本 ADR 依据的是**源码审计 + 一个只读架构依赖护栏 Fact**，没有新增行为探针或性能测量；既有 Q18 行为测试只支撑已接受时钟边界，不替代 Q19 的完整生产/重建验证。
- 审计覆盖当前 `atb-demo/next` 的 `src`/`tools` 与相关 v3 Web 源码；不证明 v3 Web 外其他目录/产物/运行时加载方式绝无供给引擎，也不证明未来插件或外部进程。
- 不关闭 Q14、Q20、Q18 更大外延，不启动 F4；不决定多生产者并行/优先级、跨角色域供给、实时后台供给、玩家交易/市场、供给 UI、随机身份策略、网络同步、存档迁移、性能预算或最终数值。
- 架构 Fact 只保护 `JarSystem.V3.Web`/`ResourceSupplyEngine` 不被 `next/src`、`next/tools` 引用或涉及，不冻结未引用的未来新供给类型；新增此类机制仍需新 ADR/边界更新。

## 6. 影响、验证与接受判据

- **影响/迁移**：无生产迁移，无契约/版本变化，不做 `v3` 改动；接受后仅将 Q19 的该范围在 `09`/`29`/索引/根入口同步为已接受边界，并保留 `37` 证据。
- **验证证据**：`AtbDuel.Architecture.Tests/DependencyDirectionTests.cs` 新增 `Embedded_at_tick_does_not_reference_v3_web_supply_engine`（Architecture 4→5 Facts，该类 Debug 5/5）；`atb-demo/verify.bat --no-pause` exit 0、`[verify] OK`；Debug/Release next 各 195、旧原型各 79、governance OK。详见 `37` §4。
- **接受判据与记录**：提交时判据为用户阅读本 ADR 与 `37` 后明确确认其 §3 的 Q19 范围。用户于 2026-12-19 进一步明确生产归属意图：“ATB 世界运转的 tick 引起的资源生产即用于替代原 Web 端的资源供给，本身资源供给并不是 v3 的核心内容，所以将这个职责转移映射到 ATB 中即是我的意图。”据此本 ADR 由待评审转为**已接受**；Q19 仅在该范围记为确定，Q14/Q20、F4 生产语义及更大外延仍另议。
