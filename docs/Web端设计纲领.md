# Web 端设计纲领 v1.1（边界已裁定）

> 适用范围：`atb-demo/next/src/AtbDuel.Host/wwwroot/`（`index.html`、`app.js`、`styles.css`）及其连接的 Host HTTP 接口。
> 上位依据：架构纲领 v1.0（四条命题、五面元模型、五类概念目录、裁定条款 L1–L9、增量 I1–I8），记录于 `.workbuddy/memory/MEMORY.md`。
> 2026-12-26 用户裁定三项边界：开放概念选择写端点；视觉统一暖色调、非密集，参照开源设计体系；不保留旧版兼容开关。详见第十节。
> 本文只定义 Web 端的目标形态与约束，不修改代码；后续每次 Web 端改动须过 W1–W9 自检。

---

## 一、定位与依据

底层已完成从"角色模板＋字段压平＋固定 3v3 对称规则"到"独立个体＋组成关系＋缺席合法＋概念策略注入＋只读投影"的转换。Web 端是用户接触系统的第一接口，若继续沿用旧版表单心智模型，用户看到的仍是旧设计：角色卡填标量、双武器下拉、对称格数、固定阶段与写死的胜负/结算。

**本纲领的核心判断**：Web 端需要一次结构性改版，而不是在旧界面上补字段。改版的合法性来自已落地的底层代码，不需要凭空发明 UI 规则。

可直接引用的底层事实源：

| 层次 | 关键文件 | 提供给 Web 的事实 |
|---|---|---|
| 概念层 | `AtbDuel.Characters/Concepts/`（14 个文件） | 角色/武器/防具/技能/模块个体、组成关系、场地/阶段图/节奏/可见性/规则/徒手/准备协议概念 |
| 内核 | `AtbDuel.Kernel/Environment/`（4 个 Layout） | 可替换的环境与策略运行态，均带 `Signature` |
| 权限与投影 | `AtbDuel.Authority/Projection/`、`Preparation/PreparationModels.cs` | `PlayerView`（按 `ViewerScope` 分级）、`PreparationView`、`OwnerUnitProjection` |
| 契约 | `AtbDuel.Contracts/Projection.cs`、`MatchSnapshot.cs` | 纯只读 sealed 数据；隐藏信息在契约层即不存在 |
| Host | `AtbDuel.Host/Program.cs`、`HostDtos.cs`、`LocalDuelLoop.cs`、`LocalDuelService.cs` | `/api/meta`、`/api/state`、`/api/preparation`、`/api/intent`、`/api/draft`、`/api/replay` 等端点；本版新增概念选择写端点 `/api/concepts`（第十节） |
| 前端现状 | `wwwroot/app.js`、`index.html`、`styles.css` | 六域结构与准备工作台已落地；概念选择、跨席位个体移交、战斗投影、视角隔离、只读回放和因果诊断均有实际入口 |

---

## 二、四条 Web 命题

对应底层四命题（实体先行 / 缺席合法 / 规则涌现 / 单一事实源）。

**W-P1 实体先行于槽位**：界面主对象是"角色个体、武器个体、防具个体、技能实例、模块实例"，槽位只是部署与安装关系。准备界面先呈现"有哪些个体"，再呈现"谁装了什么、谁站在哪里"，而不是先给三张空槽让玩家填表。

**W-P2 缺席是一等可见状态**：空武器（徒手）、空甲池、无资源域、无生产者/工作台、无订单配置，都是明确的合法形态，有专属标签与交互入口，不得表现成"待补全""未配置错误"或自动填充默认值。

**W-P3 规则由概念交互涌现**：界面呈现能力端口、状态事实、因果事件与策略选择，不把"Setup→Battle→GameOver""3v3""护甲吸收胜负判定"写死成界面剧本。换一套场地/阶段/规则概念时，界面无需改代码即可正确表达。

**W-P4 单一事实源**：页面只渲染 Host 返回的投影，不缓存权威数值、不推断隐藏信息、不在前端补规则分支。所有状态变更只能通过 Host 命令端点，由 Authority 返回结果驱动重绘。

---

## 三、界面五面元模型

与底层五面元模型同构。每个界面对象（个体或概念）都由五面＋生命周期表达，不再把多维信息压成一张扁平表单。

| 面 | 界面表达 | 底层依据 |
|---|---|---|
| 身份 | 同时区分"模板 ID"与"个体 ID"，两者分栏显示、不互相替代；席位、单位号、对局句柄各有独立标签 | `IConceptIdentity`、`IConceptTemplate`、`CharacterInstanceId`、`WeaponInstanceId`、`SkillInstanceId` |
| 原型 | 只读模板卡（角色原型、武器面板、防具、技能定义、模块/订单定义），标明"只读模板，不是个体" | `RoleCoreDefinition`、`WeaponDefinition`、`ArmorDefinition`、`SkillDefinition`、`OrderModuleDefinition` |
| 组成 | 以关系列表呈现"该个体持有哪些装备/技能/模块"，可增删替换；空组成合法并显式显示 | `ArmorEquipment`、`WeaponEquipment`、`SkillInstallation`、`WeaponComposition`、`EquippedArmors` |
| 状态 | 显式枚举＋迁移标签，附来源、原因、revision、tick 与因果链接 | `ProjectedStateFact`、`ProjectedDomainEvent`、`CauseSequence`、`AuthoritySessionStatus` |
| 关系 | 拥有（技能库归角色）、部署（个体进席位）、阵位（单位占阵地节点）、揭示（武器公开/隐藏）分别建面板，不混为一谈 | `PreparationView.DraftSlots/RevealedSlots`、`BattlePositionSnapshot`、`HasHiddenReserve`、`RevealedWeaponIds` |

**生命周期在界面上的统一表达**：模板实例化（保留组成）→ 进入编排上下文 → 状态迁移 → 离开上下文。准备会话自身的生命周期（`PreparationView.ProtocolId`、`PreparationStage`）与对局阶段图（`MatchSnapshot.Phase` 为节点 id）在界面上必须是两个独立指示区，不得合并成一个"阶段"下拉。

---

## 四、裁定条款 W1–W9

与底层 L1–L9 一一对应，是 Web 端改动的硬性自检项。

**W1 概念归属**：界面不得把组成压平到角色卡或席位卡上。角色卡只显示角色身份与原型；装备、技能实例、模块、订单各有独立子面板并挂到具体个体 ID 下。
*依据*：`AuthorityUnitSetup` 仅保留 `Role`/`Domain.Role`、`Hp?`、`Cell`、`Weapons`、`EquippedArmors`；`CharacterSkillLibrary` 按角色持有实例；`PreparationSession._compositions[seat][characterInstanceId]`。

**W2 缺席合法**：所有"空"必须可渲染、可提交、可回显。包括空武器槽（"徒手"）、空防具组成（0 甲池 + 7 通道 10000 基线）、无资源域（"未启用资源域"）、空生产者/工作台、空订单槽。禁止用 `||` 静默回填默认武器/默认角色。
*依据*：`UnarmedDefinition`、`ArmorComposition.Evaluate`、`RoleCoreDefinition.World?`、`OwnerUnitProjection.Domain?`、`AbsenceLegalityTests`。

**W3 结构不压平**：界面层级与概念层级同构；跨层只在投影数据里出现，前端不重建第二套对象关系表。只读契约的字段即界面可展示的全部字段。
*依据*：`Contracts` 纯 sealed 数据（`PublicSurfaceTests` 断言无业务方法）、`ProjectedSkillInstance.Orders`、`ProjectedWeapon` 单一编译链。

**W4 规则不内嵌**：前端不得写死阶段枚举、胜负判据、结算方式、压紧方式、徒手打击策略、场地格数或回合脚本。阶段标签从 `MatchSnapshot.Phase` 节点 id 取并回退显示原值；策略以投影/元数据里可获得的标识呈现。概念选择器只提交"已注册概念 id"，不提交规则内容与布局结构。
*依据*：`PhaseGraphConcepts`、`RuleSetConcepts`、`VictoryConcepts`、`SettlementConcepts`、`MovementConcepts`、`UnarmedConcepts`、`MatchSnapshot.Phase: string`、`/api/concepts` 契约（第十节）。

**W5 环境可替换**：场地拓扑、阶段节点、节奏、可见性、规则集与准备协议在界面上都是"概念对象"而非界面常量。非对称阵地、自定义阶段 id、非标准节奏与不同首席编成顺序都由数据驱动；准备协议的当前授权席位、初始席位与最终确认席位从投影读取，交接跟随协议迁移，不把 P0/P1 顺序写死。
*依据*：`BattlefieldDefinition.Positions`、`BattlePositionSnapshot.AdjacentPositionIds`、`PhaseGraphLayout.Signature`、`TempoDefinition`、`VisibilityDefinition`、`RuleSetLayout.Signature`、`PreparationView.Battlefield/ActingSeat/InitialActingSeat`。

**W6 单一事实源与信息分级**：公开视图与拥有者视图严格分离。隐藏预备武器在对手/观战视图中只表现为"有隐藏预备"与已揭示 ID 列表，前端不得通过事件文本、顺序或 ID 推断隐藏身份；事件流序列按 viewer 连续，不用全局序号 gaps 推隐私。
*依据*：`ViewerScope`、`PlayerView`、`ProjectedEvent.CauseSequence`、`AuthorityProjector`、`OwnerUnitProjection.HasHiddenReserve/RevealedWeaponIds`。

**W7 身份正交**：模板 ID、个体 ID、席位、单位号、对局句柄在 UI 中各有独立显示位与文案。角色个体可在准备阶段移交给另一席位；移交只改变持有席位，不创建新个体，保留同一 `CharacterInstanceId`、模板、组成与技能实例。源席位由服务器按当前准备阶段推导，客户端不提交 seat/viewer 身份；已部署个体与已锁定的接收席位不可移交。
*依据*：`IConceptIdentity` 强类型体系、`PreparationSession._deployments`、`RoleInstanceId`、`UnitId`。

**W8 状态显式**：状态变化以显式迁移＋来源＋原因＋因果链接呈现，允许查看"为什么这个事实成立"，而不是只显示结果数值。
*依据*：`ProjectedStateFact`（Visibility/Source/Reason/Revision/Tick/CauseSequence）、`ProjectedDomainEvent`、`appendOntologyDetails`（状态事实按来源/成立原因/状态坐标/上游因果分栏，领域事件按发生顺序呈现；起因链接定位同视角事件）。

**W9 涌现优先**：战斗界面以"能力端口是否可用、事实如何触发、事件如何因果相连"为主线，而不是预设一套固定操作流程。命令候选由 `AuthorityActionCandidates` 给出，前端只呈现与转发。
*依据*：`AuthorityActionCandidates`、`ProjectedEventKind`、`ActionDraftProjection`、草稿端点 `/api/draft`。

---

## 五、Web 端信息架构（六个界面域）

| 域 | 内容 | 底层锚点 | 当前前端锚点 |
|---|---|---|---|
| A 概念目录（只读原型） | 角色原型、武器面板与 7 通道系数、防具与抗性、技能与三级 Effects、模块与订单 A/B 预设；明确标注"模板" | `HostMetaDto`（内容标识与计数）、`HostPreparationDto.Roles/Weapons/Armors/Skills/Orders` | `prepWeaponDefinition`(`app.js:2565`)、`prepChannelName`(`2599`)、`describeWeapon`(`824`) |
| B 个体与组成编排 | 角色个体库（按角色持有技能实例与装备组成）、武器两槽＋当前指针、防具槽、技能实例与订单、模块配置；部署与阵位独立操作 | `PreparationView.CharacterSkillLibraries`、`CharacterInstance`、`WeaponComposition`、`ArmorComposition` | `prepCharacterSkillInventory`(`1974`)、`prepSkillEquipmentEditor`(`1980`)、`prepEditorManagers`(`2153`) |
| C 环境与规则概念 | 场地节点/邻接/距离、阶段图节点与能力、节奏参数、可见性策略、规则集、准备协议；身份与签名可见，并可按已注册概念 id 单槽替换 | `AuthoritySetup` 六概念字段、`/api/concepts`、只读概念目录 | `renderConceptPanel`、概念选择器与签名/节点元数据呈现 |
| D 战斗投影与命令 | 公开棋盘（阵地节点＋占用关系）、单位公开面、Authority 行动候选、草稿推演、效果与伤害明细 | `MatchSnapshot.Positions/Units`、`AuthorityActionCandidate`、`ProjectedEvent` | `renderBattle`、`renderUnits`、`renderActions`、`renderDraft`、事件与预览渲染 |
| E 视角与信息边界 | 本方/对手/观战投影分离，明确标注"仅拥有者可见 / 公开 / 已揭示 / 隐藏预备"；私有域与公开域分栏 | `ViewerScope`、`OwnerUnitProjection`、`ProjectedStateFactVisibility` | `appendOwnDomains`、`appendProjectedDetails`、视角切换与连续事件序列断言 |
| F 回放与因果诊断 | 只读回放查看与 JSON 下载、配置摘要与签名、事实/事件因果链、准备协议与阶段图轨迹；与可导入的会话转录明确分离 | `ProjectedReplay`、`HostReplayExportDto`、`KernelCanonical` 配置摘要 v6 | `openReplayDialog`、`renderReplayDialog`、`exportReadOnlyReplay`、`appendOntologyDetails` |

---

## 六、与旧版的分界清单

这张表是"新旧区分"的验收基准；左侧表现应在改版后归零。

| 旧版表现 | 新版目标表现 | 底层依据 |
|---|---|---|
| 角色卡内直接放双武器下拉与标量属性 | 角色个体卡 + 独立组成面板（武器/防具/技能实例），属性由原型与组成派生显示 | I1/I5/I7，`AuthorityUnitSetup` 删四标量 |
| 准备以席位槽位为主轴，技能库存按座位 | 以角色个体为主轴，技能库按角色个体，席位退为部署与阵位 | I2a/I2b，`CharacterSkillLibrary` |
| 空武器＝"未配置"或自动补默认 | 空武器＝显式"徒手"合法态；空甲＝显式"0 池 / 全通道基线" | I3/I8，`UnarmedDefinition`、`ArmorComposition.Evaluate` |
| 无资源域角色仍渲染资源编辑器或报错 | 明确显示"未启用（该角色没有资源域）"，仅显示装备/技能 | I3，`RoleCoreDefinition.World?`、`OwnerUnitProjection.Domain?` |
| 对称格数 `cellsPerSide` 推导主格/单位号 | 直接读阵地节点 `side`/`slot`/`cell` 与邻接/距离，支持 1v1 与非对称 | I4a/I8，`BattlefieldDefinition.Positions` |
| 固定阶段标签 Setup/Battle/GameOver | 阶段图节点 id 与能力标签，支持自定义节点 | I4b，`MatchSnapshot.Phase: string`、`PhaseCapability` |
| 隐藏信息靠前端分支遮掩 | 投影层即无该字段；界面只显示"有隐藏预备"与已揭示集合 | I4d，`AuthorityProjector`、`HasHiddenReserve` |
| 胜负、结算、压紧、徒手写死在流程文案里 | 作为规则策略概念呈现，随策略改变文案与行为说明 | I6/I8，`RuleSetLayout`、`VictoryCriterion` 等 |
| 准备阶段与对局阶段混用 | 准备协议节点与对局阶段图分区显示 | I8，`PreparationView.ProtocolId`、`PreparationProtocolDefinition` |
| 存档损坏后静默重置 | 只读保护提示，原文件保留，可用数据继续展示 | 本轮存档保护，`LoadWarning`、`_archivePreserved` |
| 环境与规则概念只能看默认值 | 准备界面按已注册概念 id 选择并单点替换，界面随概念重绘 | 第十节裁定 1，`/api/concepts`、`AuthoritySetup` |
| 冷蓝深色、双栏满屏表单与调试式徽章墙 | 暖色单色调、低密度单列叙事与渐进披露 | 第十节裁定 2、第七节视觉规范 |
| 保留"旧版/经典视图"切换开关 | 唯一新版形态，旧表现逐条归零，不设兼容开关 | 第十节裁定 3、第九节第 6 条 |

---

## 七、视觉语言与信息密度规范（2026-12-26 裁定）

**裁定**：统一暖色调、非密集；参照开源设计体系与公开设计原则，只取令牌纪律与排版秩序，不引入新框架或组件库。

### 参照与转译

| 参照 | 可查证的设计事实 | 本项目转译 |
|---|---|---|
| Radix Colors（MIT 开源） | 12 步色阶按用途分工（1–2 背景、3–5 交互面、6–8 边框、9 实色强调、10–12 文本）；APCA 对比度、自动暗色、自然配对（amber 强调配 sand 暖灰） | 以 `sand` 暖灰为中性底、`amber`/`brown` 为唯一强调色阶；`styles.css` 全量 CSS 变量 token 化，取消散落硬编码冷蓝与金色 |
| shadcn/ui + Radix Primitives（MIT 开源） | 低装饰、语义化组件、CSS 变量令牌驱动，不依赖渐变、发光与重阴影 | 卡片与面板只靠留白、细暖灰边框与层级对比区分；禁用霓虹渐变、发光阴影、密集徽章墙 |
| IBM Carbon（Apache-2.0 开源） | 8pt 网格、克制排版尺度、可访问性层级 | 8pt 间距体系；字号 3 档以内、正文行高 ≥ 1.6、最小可点区域 ≥ 32px |
| Dieter Rams「Good Design」十原则 / 瑞士网格（公开设计原则，非开源代码） | 少即是多、功能优先、诚实表达、秩序与留白 | 一次聚焦一个对象，细节渐进披露；状态用克制的暖色与文案如实表达，不靠装饰暗示 |

### 暖色单色调约束

- 底色从现有冷蓝黑（`#12151d`、`#1c2230`）迁至暖炭褐（sand 暗阶），文本用暖米白，强调统一 `amber`/`brown` 一族；P0/P1 阵营在同一暖色相族内以明度与饱和度差异区分（如暖棕 / 暖琥珀），不引入冷蓝与粉红撞色。
- 语义色（成功 / 警告 / 危险）降饱和并入暖色族；危险色仅用于真正的失败与保护告警，缺席态不得使用危险色。
- 所有颜色经 CSS 变量 token 引用（`--bg`、`--surface`、`--ink`、`--accent`、`--absent`、`--owner-only` 等），不出现第二套色系。

### 非密度布局约束

- 主内容单列叙事流 + 可展开详情；同屏主要区块不超过 3 个，右侧常驻栏仅在必要时出现，不再以 1440px 双栏塞满表单。
- 卡片间距 ≥ 24px、内边距 ≥ 20px；模板 ID / 个体 ID / 签名等诊断信息默认折叠，展开后以等宽小字呈现。
- 缺席态统一视觉语法：虚线暖灰边框 + 明确短文案（"徒手""0 池 / 全通道基线""未启用资源域"），与错误态严格区分。
- 信息分级统一视觉语法：公开面为常态，拥有者私有面为独立暖色标记区，隐藏预备只显示计数与已揭示 ID 列表，不以颜色或占位符暗示隐藏身份。

**视觉验收判据**：`styles.css` 无冷蓝背景、霓虹渐变与发光阴影，颜色全部走 token；同屏无横向拥挤与徽章墙；缺席态 / 私有态 / 错误态三者视觉可区分且不混用。

---

## 八、增量序列与完成判据

按顺序推进，每步判据：**旧表现归零 + 缺席/替换用例 + 全量测试绿**。

- **W1 身份与原型/组成分层**：拆分角色个体卡、组成面板、只读原型卡；模板 ID 与个体 ID 分栏。判据：页面不再有把组成压平到角色卡的控件；跨角色技能实例不可误用。
- **W2 缺席态一等化**：徒手、空甲、无资源域、无模块、空订单均有独立视觉标记与说明。判据：所有缺席组合可完成准备并进入战斗，无静默默认值。
- **W3 环境与规则概念面板与选择端点**：场地、阶段图、节奏、可见性、规则集、准备协议各自成区，显示节点/策略标识与签名，并提供按已注册概念 id 的选择器（`/api/concepts`）。判据：单个概念替换后界面呈现随之变化，无需改 `app.js` 常量；开战后选择器只读。
- **W4 部署与阵位分离**：角色个体部署、阵地节点占用、邻接与距离分别可视化；非对称阵地可编辑。判据：1v1 与非对称 2v1 全流程通过前端操作完成。
- **W5 信息分级与因果链**：公开/私有/已揭示分区，事实与事件带来源、原因、因果链接。判据：对手/观战视图无任何隐藏武器身份字段，事件序列无 gaps 泄露。
- **W6 视觉语言与旧版归零**：按第七节完成暖色 token 与非密集重排；清除旧对称假设、旧阶段硬编码、调试式本体列表与兼容开关，统一新版术语。判据：第六节"旧版表现"逐条归零，视觉验收通过。

---

## 九、硬约束与验收

1. **前端零规则**：`app.js` 不含阶段枚举、策略判定、伤害/结算公式、场地格数常量；所有数值与可行动作来自投影。
2. **前端零隐私推断**：不根据事件顺序、序列缺口、占位文本或 ID 规律推断隐藏信息。
3. **前端零权威字段**：所有提交走 `/api/preparation`、`/api/concepts`、`/api/intent`、`/api/draft`、`/api/collection/create`、`/api/collection/transfer`、`/api/collection/transfer`；客户端不自行生成个体 ID、revision、source/target seat 或 viewer 身份。移交端点只接收 revision 与个体 ID，源席位由 Host 从当前准备阶段推导。
4. **概念替换不改前端**：场地、阶段、节奏、可见性、规则策略任一替换，前端呈现正确且无需修改 `app.js`；概念选择器只提交已注册概念 id。
5. **工程与视觉验收**：`node --check` 前端脚本、Debug/Release 构建 0 警告 0 错误、10 个测试项目全通过、`ContentTool validate` 通过、第七节视觉验收通过；规模性能预算独立运行，避免并行测试负载污染计时；涉及新端点时补 Host HTTP 与浏览器验收。
6. **无旧版兼容开关**：前端不设 feature flag、legacy 模式或"经典视图"切换；不保留 `cellsPerSide` 兼容读取、旧阶段硬编码与双套渲染分支。数据层的存档只读保护与回放配置摘要校验属正确性保障，不在此列。

---

## 十、已拍板边界裁定（2026-12-26）

### 裁定 1：Host 开放概念选择写端点

- **端点契约**：`POST /api/concepts`，请求体 `HostConceptSelectionRequest { Revision, Battlefield?, PhaseGraph?, Tempo?, Visibility?, RuleSet?, Protocol? }`。缺席字段＝保持当前概念，不表示清空；仅 Preparing 阶段可写，开战后返回 `409 Conflict`；乐观锁 `Revision` 与 `/api/preparation` 共用，写入后递增。
- **目录只读**：`/api/meta` 增只读 `concepts` 区，列出各概念的 id、名称、说明、能力标签与 `Signature`。前端只提交已注册概念 id，不接受自由布局或规则结构，避免前端成为第二规则源（W4）。
- **单点编译**：Host 经 `LocalDuelLoop`/`LocalDuelService` 更新概念选择，写入 `AuthoritySetup` 对应字段与 `PreparationSession.Create(..., protocol:)`，由既有 `*Compiler` 单点编译；任一字段单独替换不影响其他概念。
- **状态与回放**：`/api/state` 与 `/api/replay` 反映替换后的签名；配置摘要 v6 随概念变化自动重算，历史回放仍按自身摘要校验，不篡改历史。
- **验收**：Host HTTP 测试覆盖"六字段各自单点替换 + 缺席字段不变 + 开战后拒绝 + 投影与签名同步变化 + 回放摘要一致"。

### 裁定 2：统一暖色调、非密集的视觉风格

以第七节为完整规范：Radix Colors 的 `sand` + `amber`/`brown` 12 步 token 为色系骨架，shadcn/ui 的低装饰与 Carbon 的 8pt 网格为密度纪律，Rams 的少即是多为取舍原则。全站单一暖色相族、渐进披露、缺席态与错误态分离。

### 裁定 3：不保留旧版兼容开关

以第六节分界清单为归零基准、第九节第 6 条为硬约束：Web 端直接切换到新版心智模型，不提供旧版视图开关，不写双套兼容分支。

---

## 附录 A：实施状态（更新至 2026-12-26）

> 本附录记录代码与测试证据；“已落地”与“已通过独立验收”分开标注。分支 `zcode+1` 当前 ATB 代码基线为提交 `d260f753e1b5916109321fca36c611fc97c8fd6f`，后续实施以该分支为准。

| 增量 / 条款 | 当前状态 | 证据与剩余验收 |
|---|---|---|
| W1 身份与原型/组成分层 | 已落地并有浏览器验收 | 准备工作台按角色个体组织；模板 ID 与个体 ID 分栏；原型卡标注只读。由 `HostPreparationBrowserSmoke.mjs` 验证。 |
| W2 缺席态一等化 | 已落地并有浏览器验收 | `HostPreparationBrowserSmoke.mjs` 覆盖空甲基线、徒手、无资源域、空生产器/工作台、空订单的显示、编辑、持久化与合法性；空集合不静默回填默认组成。 |
| W3 环境与规则概念面板与选择端点 | 已落地并有 HTTP/浏览器验收 | 六概念槽目录、`POST /api/concepts`、签名同步、单槽替换、开战冻结与编成重放均有 Host 测试；`PreparationView.InitialActingSeat` 投影协议首席席位，浏览器 E2E 验证协议替换后的双向席位交接。 |
| W4 部署与阵位分离 | 已落地并通过端到端验收 | `HostPreparationBrowserSmoke.mjs` 完成 1v1 与非对称 2v1 的双方编成、阵位保存、锁定、公开与真实战斗编译；并验证规则/阶段替换后的行动候选。 |
| W5 信息分级与因果链 | 已落地并通过浏览器验收 | Host 浏览器 smoke 验证公开单位不含私有装备身份、拥有者私有事实与公开事实分级、viewer 事件序列连续且因果链接不越权。 |
| W6 视觉语言与旧版归零 | 已落地并通过浏览器验收 | 暖色 token、单列低密度、诊断 ID/签名与次级遥测渐进披露、旧版归零已接入；只读回放查看/JSON 下载与可导入会话转录分离，回放操作不改变公开修订号。 |

### W7–W9 横切验收

| 条款 | 当前实现 | 验收要求 |
|---|---|---|
| W7 身份正交 | 已落地并通过 HTTP/浏览器验收 | `POST /api/collection/transfer` 只接收 revision 与个体 ID；Host 从活动席位推导另一席位。未部署个体可移交，已部署个体/已锁定接收席位拒绝；模板、个体 ID 与技能实例不变，操作进入会话转录并经概念重建/转录导入验证。 |
| W8 状态显式 | 已落地并通过浏览器验收 | 状态事实以独立来源、成立原因、状态坐标与上游因果卡片呈现；实体/能力来源独立分组，领域事件按时间线呈现；起因链接只定位当前视角可见事件。 |
| W9 涌现优先 | 已落地并通过浏览器/HTTP验收 | Authority 行动候选驱动界面；不同规则集、阶段图与准备协议替换后检查候选变化，未知策略/动作保留原始标识，不回退固定流程。 |

### 工程验收记录

- 最新完整通过的 ATB CI（提交 `9b786b262acd99452dc938798f2d94f81707b141`）：[`windows-launcher-smoke` 与 `build-and-test` 全部成功](https://github.com/Lazyair150/space-game/actions/runs/51956882581)，包含 Debug/Release 构建、内容包校验、两组浏览器 E2E、ATB 全量测试与独立性能预算。
- 提交 `fa21bac975bf546d8cd1bf9f6d09e74272fc7de8` 增加技能实例身份仅在拥有者事件投影中可见的回归断言，CI [51957148187](https://github.com/Lazyair150/space-game/actions/runs/51957148187) 已通过。
- 最新代码基线 `8b404b9d70b4707e7e81f86e6e552190bcd7e4e` 补齐订单执行未启动/失败原因的拥有者事件投影，并在战斗事件时间线以“执行原因”显示常见诊断；CI [51957651751](https://github.com/Lazyair150/space-game/actions/runs/51957651751) 已全绿，包含 Debug/Release、内容包校验、两组浏览器 E2E、ATB 全量测试、独立性能预算与 Windows Launcher Smoke。
- `HostBrowserSmoke.mjs` 覆盖战斗投影、行动候选、工作区切换、只读回放 API/UI/下载与非变更性；并验证公开观战切换在操作完成后可用、视角隐私、连续序号与状态事实因果链接定位。
- `HostPreparationBrowserSmoke.mjs` 覆盖准备工作台、概念替换、标准/玩家二先行协议的双向交接与最终确认、个体/原型身份、徒手、技能与阵位分离。
- 此前列出的 E2E 缺口已关闭：空组成组合、1v1/非对称 2v1 全流程、跨席位个体迁移、规则策略替换后的行动候选变化均已纳入专门浏览器 E2E，并在上述 CI 中通过。

---

## 十一、开放设计研究与前端增强（2026-12-26）

### 研究原则

本项目保持原生 HTML/CSS/JavaScript 与 Host 投影架构，不因参考开源组件库而引入 React、Tailwind 或运行时组件依赖。研究重点是复用成熟的交互原则、信息层级和可访问性模式，再按 ATB 的概念模型转译。

| 开源/公开参考 | 本次提取的原则 | ATB 转译方式 |
|---|---|---|
| [Vercel Web Interface Guidelines](https://github.com/vercel-labs/web-interface-guidelines)（MIT） | 键盘可操作、可见焦点、适配触控的目标尺寸、尊重缩放与减少动态效果 | 原生控件保持键盘能力；新增控件有可见焦点；窄屏触控控件高度提升至 44px；因果定位尊重 prefers-reduced-motion。 |
| [W3C ARIA Authoring Practices：Keyboard Interface](https://www.w3.org/WAI/ARIA/apg/practices/keyboard-interface/) | 焦点与选中状态分离；焦点移动应可预测；复合控件必须实现对应键盘模式 | 时间线使用原生 search/select/checkbox；事件行可程序化聚焦；因果跳转在筛选后仍能恢复来源事件。 |
| [CMS Design System / USWDS](https://design.cms.gov/) | 语义化设计系统、可访问性、响应式布局、统一颜色/排版/布局基础 | 沿用现有 CSS 语义令牌，不增加局部硬编码颜色；时间线工具栏在窄屏重排。 |
| [Gameface UI Navigation](https://gameface-ui.coherent-labs.com/components/utility/navigation/) | 游戏界面导航应理解当前操作上下文，操作焦点应随工作区与输入方式变化 | 保留 ATB 的战斗/个体/遥测/事件/回放工作区；把时间线检索作为战斗诊断工作流，而非通用后台数据表。 |
| [Radix Colors](https://github.com/radix-ui/colors)、[shadcn/ui](https://github.com/shadcn-ui/ui)、[Carbon Design System](https://github.com/carbon-design-system/carbon) | 语义色阶、令牌纪律、克制组件装饰、稳定间距与状态表达 | 延续第七节既定暖色 sand/amber/brown 与 8pt 间距；不复制品牌视觉，不新增第二套色彩系统。 |

### 本轮已实施：战斗事件与因果时间线

**UI 更新**
- 时间线增加独立工具栏：关键词搜索、事件类别选择、跟随最新开关。
- 事件卡改为语义化 article 结构，标题、序号、修订/回合/Tick 元信息分层。
- 搜索框与筛选器采用原生表单控件，具备可访问名称；事件列表具备可聚焦区域标签。
- 窄屏下搜索框独占一行，筛选器和跟随开关并列；触控高度 44px。
- 统一焦点指示，并支持减少动态效果偏好。

**实际功能**
- 关键词检索覆盖当前视角可见的完整事件集合；默认时间线仍只渲染最近 200 条，避免长对局造成过大 DOM。
- 事件类别可筛选为“战斗与行动 / 订单与模块 / 阶段与系统”；分类只影响呈现，不参与规则判断。
- “跟随最新”只在 Host 状态更新时滚动；用户搜索、筛选或阅读历史时保留滚动位置。
- 从状态事实/领域事件点击因果链接时，如果源事件被搜索或类别筛选隐藏，前端自动清除局部筛选、恢复源事件；并自动切换到事件工作区，再将键盘焦点与滚动位置定位到源事件。
- 时间线搜索不改变 Host 状态、不发送命令、不改变 revision；事件内容仍严格来自当前 viewer 的投影，不从隐藏信息推断内容。
- 只读原型目录新增名称/属性/模板 ID 关键词检索与类别筛选；结果数实时反馈，跨类别无结果时明确提示。筛选只改变目录展示，不修改模板或个体。

**验证要求**
- 浏览器 E2E 验证关键词命中、无结果空状态、类别过滤、关闭/恢复跟随，以及筛选状态下的因果源事件恢复；准备工作台 E2E 另验证原型目录 ID 检索、类别筛选、空结果与恢复全部模板。
- 前端脚本语法、Host 浏览器 E2E、准备工作台浏览器 E2E、ATB 全量测试与 Windows Launcher Smoke 必须全部通过。
- 时间线功能已由 CI 51958997058 全部通过（Debug/Release、两组浏览器 E2E、ATB 全量测试、独立性能预算与 Windows Launcher Smoke）。
- 本轮最新代码基线：d260f753e1b5916109321fca36c611fc97c8fd6f；增加了因果导航自动切换事件工作区与焦点恢复，并修正原型目录跨类别空结果测试。全量 CI [51959465391](https://github.com/Lazyair150/space-game/actions/runs/51959465391) 已全部通过：Debug/Release、内容包、Host 技能工作流 E2E、准备工作台 E2E（含原型搜索筛选与空结果）、ATB 全量测试、独立性能预算及 Windows Launcher Smoke。

### 后续升级方向

后续 UI 与功能继续以“先识别当前任务，再提供恰当工具”的方式推进：
1. **准备工作台**：原型目录与个体库增加搜索/筛选、空态说明和当前编辑对象的身份上下文；不把模板与个体混为一类。
2. **部署与阵位**：让候选阵地、占用、邻接与不可用原因更易比较；仍由 Host 投影提供合法候选，不在前端重算规则。
3. **战斗行动**：强化候选动作的目标、资源代价、预览结果与拒绝原因之间的关联；保留 Authority 为唯一裁决源。
4. **回放与诊断**：逐步提供按事件类型/单位/修订坐标的检索和可复现的因果浏览；只读快照与可导入会话转录继续严格分离。


---

## 十二、独立个体与组合系统改造任务（2026-12-26）

Web 端后续不再把角色个体作为唯一编辑中心。角色、武器、防具、技能等均按独立实例管理；模板目录、个体仓库、个体编辑器、装配关系、部署关系与组合后有效状态必须分层。角色本体属性包括阴阳、五行/JAR、资源容量、允许武器类型与行动读条参数等；角色选择后，武器候选必须服从角色武器类型约束，并由 Authority 再次校验。武器个体可独立装配技能个体，技能个体可独立配置订单；角色可装配武器、防具和技能个体。组合属性须区分本体值、装配修正及最终有效值，战斗开始时冻结组合快照。

本任务的完整问题定义、已确认结论、当前代码初审事实、目标架构、阶段 0–7 实施顺序及验收标准，统一以 [ATB 独立个体与组合系统任务指导纲领](ATB独立个体与组合系统任务指导纲领.md) 为准。执行从阶段 0 完整审计与差异矩阵开始，后续先领域模型和持久化，再 Authority/组合计算、Host 投影/API、仓库与编辑器 UI、装配工作台、战斗与回放全链路。不得只做 UI 表层修改。V3 不在范围内。
