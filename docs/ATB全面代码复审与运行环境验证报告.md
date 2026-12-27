# ATB 全面代码复审与运行环境验证报告

> 状态：进行中。本文只记录已由当前分支代码或实际 CI 证实的结论；未执行的检查不标记为通过。
> 复审分支：`atb/code-review-hardening`
> 基线分支：`zcode+1`
> 基线提交：`3d8d78f7990502ed6e44a5143232e6b7d84965d1`

## 1. 复审目标与范围

本轮针对 ATB Next（`atb-demo/next`）进行代码复审与运行验证，重点覆盖：

1. 启动路径：内容根目录、内容包定位与校验、配置读取、Host 启动、端口监听、静态资源版本。
2. 运行路径：Host 会话线程、Authority 调用、战斗推进、AI/热座模式、事务与持久化。
3. 关键交互：角色/武器/防具/技能个体库、装配、准备协议、概念替换、行动草稿、信息分级、回放与转录。
4. 工程质量：领域分层、依赖方向、职责边界、命名、异常处理、注释准确性、重复逻辑和过时文档。
5. 设计落地：逐条对照 ATB 个体/组合任务纲领与 Web 端设计纲领，记录代码类型、端点、投影、UI 和测试证据。

明确边界：不把 V3 内部项目作为本轮重构对象；ATB 对现有 ResourceWorld/V3Integration 的既有适配边界只做调用契约和故障隔离审查，不扩展 V3 功能。

## 2. 分支与基线保护

- 已从 `zcode+1` 基线提交 `3d8d78f7990502ed6e44a5143232e6b7d84965d1` 创建本分支。
- 原分支不做写入。
- 复审修复只提交到本分支；每次提交前核对本分支 HEAD，避免覆盖并行提交。

## 3. 首轮已确认问题

### CR-001：复审分支未被 ATB CI 监听

**严重度：高（验证流程缺陷）**

证据：`.github/workflows/atb-next-ci.yml` 的 push 分支过滤最初只包含 `zcode*`，并排除 `zcode-cleanup-*`。新分支 `atb/code-review-hardening` 因此不会触发 ATB Next 完整 CI。

影响：新分支的代码改动可能绕过 Debug/Release 构建、内容校验、浏览器 E2E、完整测试、性能预算及 Windows Launcher Smoke。

修复：已增加 `atb/**` 分支监听，保留原有过滤规则。

修复提交：`d4c5054016cc77fcd57113aa2277f4807b042bd8`。

验证：ATB Next CI run `52068559769` 已完成并通过。

## 4. 已核对的系统入口与初步职责图

| 层 | 关键入口 | 当前观察到的职责 |
|---|---|---|
| Contracts | `AtbDuel.Contracts` | HTTP/投影/回放等跨层数据契约 |
| Characters | `AtbDuel.Characters` | 角色、武器、防具、技能等领域概念与个体模型 |
| Kernel | `AtbDuel.Kernel` | 对局执行、行动、状态、时序、随机数与回放内核 |
| Authority | `AtbDuel.Authority` | 准备、规则校验、组合编译、行动候选、投影和事务 |
| Host | `AtbDuel.Host` | 本地 HTTP Host、内容加载、会话协调、持久化和转录 |
| Transport | `AtbDuel.Transport` | Authority 消息与传输适配 |
| V3Integration | `AtbDuel.V3Integration` | ATB 资源域与既有 ResourceWorld 边界的适配 |
| Web | `Host/wwwroot` | 按 Host/Authority 投影呈现状态并提交用户意图 |

以上是入口级职责归纳；最终报告会继续以具体类型、成员、调用链和测试证据校正，不把项目目录名称直接当作职责正确性的证明。

## 5. 当前运行验证矩阵

| 验证项 | 执行方式 | 状态 |
|---|---|---|
| Debug 构建 | ATB Next CI | 待本轮 CI 结果 |
| Release 构建 | ATB Next CI | 待本轮 CI 结果 |
| 内容包校验 | ContentTool | 待本轮 CI 结果 |
| JavaScript 语法 | Node 22 `node --check` | 待本轮 CI 结果 |
| Host 启动与元数据 | Linux CI + HTTP | 待本轮 CI 结果 |
| 战斗与行动交互 | Host HTTP 测试 / Browser E2E | 待本轮 CI 结果 |
| 准备工作台 | Browser E2E | 待本轮 CI 结果 |
| 全量常规测试 | `dotnet test` | 待本轮 CI 结果 |
| 独立性能预算 | Scale tests | 待本轮 CI 结果 |
| Windows 启动器与旧进程替换 | Windows Launcher Smoke | 待本轮 CI 结果 |
| 异常/边界/并发故障注入 | LocalDuelLoop 生命周期、Host 阶段错误 HTTP、静态资源准入、CharacterDomain 只读集合专项测试 | 部分执行：专项回归已通过；尚未做全量随机故障注入 |

## 6. 后续审查顺序

1. 先取得当前分支基线 CI 的完整结果，确认复审基线可运行。
2. 审查 Host 启动、线程生命周期、端点错误映射、存档读写和转录导入的失败路径。
3. 审查 Authority 与领域层的类职责、数据不变量、Revision/所有权边界和组合编译一致性。
4. 审查 Web 六个界面域的实际控件、空态、加载态、错误反馈、并发刷新和隐私投影。
5. 逐条对照 `docs/ATB独立个体与组合系统任务指导纲领.md` 与 `docs/Web端设计纲领.md`，更新准确的实现映射与差异。
6. 以小批次修复缺陷，每批新增针对性回归测试，并运行相应 CI。
7. 最后清理已确认冗余/过时注释，统一中文功能注释；不对不确定语义做机械批量替换。

## 7. 最终报告要求

最终结论必须区分：
- 已修复并由测试/运行验证的问题；
- 已确认但暂未修复的问题；
- 仅为维护性建议、没有行为缺陷的重构项；
- 因环境或工具限制未能实际验证的风险。

不得把代码静态阅读表述为实际运行验证，也不得把已有历史 CI 结果冒充本分支当前提交的验证结果。


## 8. 第二轮代码复审发现与修复

### CR-002：Host 会话线程关闭与并发请求存在竞态

**严重度：高（生命周期与请求可靠性）**

证据：原 `LocalDuelLoop.Dispose` 在调用 `CompleteAdding` 后只等待固定 3 秒，随后无条件释放队列和启动信号；原 `Invoke` 没有与关闭过程共用生命周期锁。关闭期间可能出现两类问题：

- 请求在队列完成添加后继续入队，调用方得到非预期的队列异常；
- 已入队操作尚未排空时，队列被提前释放，后台会话线程仍可能访问已释放资源。

修复：`LocalDuelLoop` 现在通过生命周期锁串行化入队和关闭；关闭后拒绝新请求；等待所有已入队操作排空并退出会话线程后才释放队列资源；重复 Dispose 保持幂等。会话线程自身调用 Dispose 会明确拒绝，避免自我 Join 死锁。

相关提交：
- `34ef310c8cc51735562fc8cb0d20a3e947c502b8`：生命周期同步修复。
- `5d3e2df71c6e4e921365fd56449000989cc5af07`：新增并发关闭回归测试。
- `9a547f4763d87d62c1e98a6498607ee9985a1f0d`、`413c8e2c3ccbf37d9c1c8144e1a258d4f9863039`、`043afedc32901c84901cb5eb5b75705213168bd3`：依据 xUnit 分析器反馈完善测试取消令牌传递。

验证状态：生命周期回归测试已加入 Host.Tests；初次 CI 被 xUnit1051 分析器阻止（测试任务未执行），已根据日志补齐 Task.Run、WaitAsync 和等待屏障的取消令牌。完整 CI run 52069176117 已通过，覆盖 Debug/Release、两组浏览器 E2E、全量常规测试、Scale/Performance Budget 与 Windows Launcher Smoke。

## 9. 核心功能注释中文化

已对下列关键文件的功能注释和职责说明进行中文化，保留代码标识符、协议名与领域术语原文：

- `AtbDuel.Host/LocalDuelLoop.cs`
- `AtbDuel.Host/LocalDuelService.cs`
- `AtbDuel.Host/PlayerCharacterCollectionStore.cs`
- `AtbDuel.Host/HostStateSnapshotter.cs`
- `AtbDuel.Host/HostFixtureFactory.cs`
- `AtbDuel.Host/HostTranscript.cs`
- `AtbDuel.Authority/Preparation/PreparationSession.cs`
- `AtbDuel.Authority/Projection/AuthorityViewBuilder.cs`
- `AtbDuel.Characters/Domain/CharacterInstances.cs`
- `AtbDuel.Characters/Domain/CharacterDomain.cs`
- `AtbDuel.Kernel/KernelMatch.cs`
- `AtbDuel.Authority/AuthoritySession.cs`、`AuthoritySession.ActionDrafts.cs`、`AuthoritySession.PlanPreview.cs`、`AuthorityActionCandidates.cs`
- `AtbDuel.Host/HostContentRuntime.cs`、`HostApiEndpoints.cs`
- `AtbDuel.Host/wwwroot/app.js`
- `AtbDuel.Host/wwwroot/styles.css`

本轮中文化同时校正了职责边界描述：席位库存与角色装配关系分离、部署与角色组成分离、无资源域角色的合法性、热座隐私投影边界、转录数据与回放执行的职责边界。仍需继续扫描 ATB Next 其余源文件，不能据此宣称全项目注释已全部中文化。


## 10. 领域分层、职责与主要数据流复核

### 10.1 项目依赖边界（按当前 csproj 实际引用）

```text
Contracts       Kernel       Characters
    ▲              ▲             ▲
    │              │             │
 Transport         │             ├──────────────┐
    ▲              │             │              │
    └────────── Authority ────────┘              │
                   ▲                            │
                   │                            │
                  Host ──────────────────────────┘

V3Integration ──> Characters
       │
       └────────> ResourceWorld.Runtime ──> ResourceWorld.Core / Contracts
```

实际项目引用与架构测试 `DependencyDirectionTests` 的 Allowed 列表一致。当前明确边界：

- Kernel、Contracts、Characters 不引用上层项目。
- Transport 只依赖 Contracts。
- V3Integration 负责 Characters 与既有 ResourceWorld 运行时之间的适配。
- Authority 负责规则编排、准备、投影和编译，引用 Kernel、Characters、Contracts、V3Integration 与 Transport。
- Host 负责本地 HTTP/持久化/会话协调，依赖 Authority、Characters、Contracts，不直接引用 V3Integration 或 ResourceWorld。
- Web 只消费 Host 返回的 DTO/投影并提交命令，不拥有规则裁决权。

### 10.2 当前主数据流（根据实际入口和调用关系）

1. **启动与内容准入**：`Program` 解析 Host 内容根目录并配置 HTTP/静态资源；`HostContentRuntime.ResolvePath/Load` 定位 `content/base.v2.json`，执行解析与语义校验，计算内容哈希；缺少或无效内容时不启动带隐式默认内容的 Host。
2. **请求串行化**：HTTP 路由把请求交给 `LocalDuelLoop`；所有会话访问进入专用线程队列，避免请求线程直接访问线程亲和的资源域会话。
3. **Host 协调**：`LocalDuelService` 根据当前准备/战斗阶段、活动席位、Revision 和请求类型，调用对应 Authority 方法；Host 不接受浏览器指定的权限身份。
4. **个体持久化**：`PlayerCharacterCollectionStore` 保存角色、武器、防具、技能库存及组合引用；schema 迁移与异常档案保护在加载/保存路径执行。
5. **战前准备**：`PreparationSession` 管理席位阵容、角色装配、技能安装/订单、部署和锁定；Compile 将揭示后的准备配置一次性编译为 AuthoritySession。
6. **战斗执行**：Authority 负责行动候选、权限与规则校验；Kernel 负责确定性对局状态推进；角色资源域由 Characters/V3Integration 既有适配边界接入。
7. **投影与隐私**：Authority 投影器产生观察者范围数据；Host 的 `HostStateSnapshotter` 处理本地热座交接时的额外私有信息隔离；Web 不自行重算有效属性或行动规则。
8. **转录与回放**：`HostTranscript` 只保存已接受命令数据；Host 在隔离候选会话中预检/回放，并以最终内核摘要验证，成功后才接管实时会话。

### 10.3 重点类型职责审查

以下行数/方法数来自当前分支源码静态统计，属于维护性评估，不等于功能缺陷：

| 类型/文件 | 当前规模 | 实际职责 | 复审判断 |
|---|---:|---|---|
| `LocalDuelLoop` | 独立小类 | 线程亲和会话的串行队列与生命周期 | 生命周期竞态已修复；边界清晰 |
| `LocalDuelService` | 约 1,812 行 / 58 个方法 | Host 会话协调、准备、战斗意图、AI、概念重建、转录回放 | 已委托 Fixture、Snapshotter、Transcript；仍是偏大的应用协调器，建议后续按准备/战斗/回放用例拆分协作服务 |
| `PlayerCharacterCollectionStore` | 约 1,436 行 / 61 个方法 | 多种个体库存、组合关系、Schema 迁移、档案保护、磁盘读写 | 职责跨度过大；持久化编解码/迁移与库存聚合操作应进一步分层 |
| `PreparationSession` | 约 1,679 行 / 46 个方法 | 战前席位阵容、装配、技能订单、部署、锁定/揭示、编译 | 属于一个有明确生命周期的准备聚合，但内部职责面较宽；拆分时必须保持单一 Revision 和原子编译边界 |
| `AuthoritySession` + Drafts/PlanPreview partial | 约 1,549 行 | 权威战斗会话、行动草稿、计划预览 | 已通过 partial 分离部分用例；需要继续审查权限投影与规则执行是否存在重复编排 |
| `CharacterDomain` | 约 1,001 行 / 39 个方法 | 角色资源域的状态、操作与资源事件适配 | 需要结合领域不变量继续检查；不应为减行数拆散同一资源域事务 |
| `KernelMatch` | 约 967 行 / 25 个方法 | 确定性战斗状态与行动推进 | 核心内核保持低层依赖；本轮不做无测试保护的算法重排 |
| `Program.cs` + `HostApiEndpoints.cs` | 约 160 行 + 419 行 / 22 个 API 路由 | Program 负责启动、内容准入、静态资源哈希；HostApiEndpoints 负责 HTTP 请求形状与状态码映射 | 已完成首轮职责拆分；路由仍可按集合/准备/战斗/回放分组，但不再与启动配置混杂 |
| `wwwroot/app.js` | 约 5,243 行 | 准备工作台、战斗、事件时间线、回放、交互状态 | 前端单文件承担多个界面域；是显著维护风险，建议在不引入框架依赖的前提下拆为原生 ES modules |

### 10.4 暂不执行的高风险大规模重构

本轮优先修复已证实的行为缺陷，并建立可重复运行的验收链。对上述大型聚合直接进行机械拆分，可能改变锁、Revision、事务边界、回放顺序或 UI 共享状态。因此先建立职责证据和回归基线，再按一个边界一次拆分；不得将“拆文件”本身冒充职责分离完成。


## 11. 第三轮 Host 运行路径问题

### CR-003：战斗专用端点在准备阶段把合法阶段错误返回为 HTTP 500

**严重度：中高（错误处理与客户端状态反馈）**

证据：`/api/intent` 和 `/api/draft` 路由直接调用 `LocalDuelService.Submit/ApplyDraft`。当对局尚在准备阶段时，服务会通过 `RequireBattleSession` 抛出 `InvalidOperationException`；路由未捕获，ASP.NET 将其表现为 500。此时属于客户端请求阶段不匹配，不是 Host 内部故障。准备路由也存在相同的异常边界不一致问题。

修复：
- `/api/intent`、`/api/draft`、`/api/preparation` 统一把 `ArgumentException` 映射为 400，把 `InvalidOperationException` 映射为 409。
- 正常 Authority 结构化拒绝仍保持原有响应 DTO，不把业务拒绝转换成异常。
- 新增 Host HTTP 回归测试：在真实准备阶段启动 Host，分别调用战斗专用草稿与推进端点，断言返回 409。

提交：
- `ef50391e2e32b85b2576690f53b9cb4aaca577a2`：端点异常映射。
- `131800e88b5783e054e853b4bc134011f7bd02e5`：HTTP 回归测试。

验证：完整 CI run 52069452253 已通过，包含 Debug/Release、内容包校验、Node 22 脚本语法、两组浏览器 E2E、全量常规测试、Scale/Performance Budget 和 Windows Launcher Smoke。新增 HTTP 回归测试随该提交进入全量测试并通过。

### CR-004：Host 会话启动失败时释放同步原语

**严重度：低（失败路径资源清理）**

证据：`LocalDuelLoop` 的后台线程在创建 `LocalDuelService` 失败时会设置启动信号并返回，构造函数随后抛出异常；原失败分支没有释放已创建的队列与启动信号。

修复：构造函数确认启动失败后，先 Join 已退出的后台线程，再释放队列与启动信号，最后抛出包含原始异常的启动错误。

提交：`673925502661e26214436477142674b0d8aa6a0f`。

验证：完整 CI run 52069452253 已通过，Windows Host 启动与旧进程替换检查成功；后续代码 HEAD 的复验继续由 run 52069647939 执行。


## 12. 设计纲领落地对照（第一轮）

本表依据 `docs/Web端设计纲领.md` 中 W1–W9 裁定条款、对应 Host/Authority/前端入口和已有浏览器验收记录整理。它用于本轮复审的核查索引；最终仍以本复审分支当前 HEAD 的回归 CI 为准。

| 设计条款 | 代码落点/交互边界 | 第一轮判断 | 重点复核项 |
|---|---|---|---|
| W1 身份与原型/组成分层 | CharacterInstance / WeaponInstance / ArmorInstance / SkillInstance；个体库存、原型目录、准备工作台 | 已有实现与浏览器验收记录 | UI 所有编辑入口是否使用实例 ID，模板是否只作为创建来源 |
| W2 缺席态一等化 | PreparationSession 允许空武器/空装配/无资源域；Web 空态与缺席提示 | 已有实现与浏览器验收记录 | 失败/空集合是否被错误回填默认值 |
| W3 环境与规则概念面板 | HostConceptCatalog、ApplyConcepts、`POST /api/concepts`、准备会话重建 | 已有 HTTP/E2E 记录 | Revision 冲突、概念组合不兼容时是否保持实时状态不变 |
| W4 部署与阵位分离 | PreparationSession 的 Composition、Deployments、Positions 独立保存 | 已有端到端验收记录 | 清空角色装配是否误删阵位；部署引用是否稳定 |
| W5 信息分级与因果链 | AuthorityViewBuilder、AuthorityProjector、HostStateSnapshotter、事件时间线 | 已有浏览器验收记录 | 热座切换与回放导出时不得泄漏上一席位私有信息 |
| W6 视觉语言与旧版归零 | `wwwroot/styles.css` token、`app.js` 工作区与只读回放/转录分离 | 已有浏览器验收记录 | 继续保持低密度、可访问性、无旧版兼容开关 |
| W7 身份正交 | Host CharacterTransfer、席位库存与个体 ID | 已有 HTTP/E2E 记录 | 转移不改变角色/武器/技能身份，库存归属不随角色错误迁移 |
| W8 状态显式 | Authority 状态事实、来源、因果事件和诊断投影 | 已有浏览器验收记录 | 错误/未启动/拒绝原因是否可解释，不只显示布尔结果 |
| W9 涌现优先 | AuthorityActionCandidates、协议/阶段/规则概念替换 | 已有浏览器/HTTP 记录 | Web 不硬编码行动类别或规则流程，候选由 Authority 投影驱动 |

### 独立个体与组合系统纲领

`ATB独立个体与组合系统任务指导纲领.md` 第 10–16 节明确记录了角色/武器/防具/技能个体、五种 JAR 库存、有效属性来源、冻结 Unit、跨席位归属、存档迁移与 Transcript 回放的关闭证据。当前复审不重新实现这些已验收功能，而是从异常路径、身份稳定性、并发、启动/运行、前端反馈和可维护性角度做回归与压力检查。


### E2E 稳定性复核记录

- CI run `52069280596` 曾在准备工作台 E2E 的自定义阶段图选择步骤失败；同一代码行为在后续完整 CI run `52069452253` 中通过，初步判断为浏览器交互等待条件/诊断信息不足导致的间歇性测试问题，不能将单次失败直接归类为业务缺陷。
- 已修正 `HostPreparationBrowserSmoke.mjs`：在操作阶段图选择器前，除等待控件解除禁用外，还等待规则集状态已真实呈现在 UI；失败诊断改为读取实际存在的 `.prep-notice`，不再查询不存在的 `#prepNotice`。
- 修正后的复验 run `52069647939` 已完成并通过；两组浏览器 E2E 均通过。


### CR-005：Host 启动入口与 HTTP 路由职责混杂

**严重度：中（可维护性/分层）**

修复：将 22 个 `/api/*` 路由从 `Program.cs` 移入 `HostApiEndpoints.MapHostApiEndpoints`，Program 保留内容准入、依赖注入、静态资源版本和 Host 启动。端点映射类明确声明其职责只包括请求形状校验与 HTTP 状态映射；业务规则、席位权限、Revision 和状态变更仍由 Host 服务/Authority 裁决。

提交：`5e779abf8f08cc6fd0a26039864aba0f18bfeda2`、`66fd22ae3c7766b628939d12dbd90b47629a6c23`、`662cf2697f02bb19033142e6ce254a5660e8dd4f`。

验证：结构重构后的 CI run `52069962479` 已完成并通过，覆盖 Debug/Release、内容校验、两组浏览器 E2E、全量常规测试、Scale/Performance Budget 和 Windows Launcher Smoke。


## 13. 领域对象封装边界复核

### CR-006：CharacterDomain 的只读集合接口泄漏底层可变 List

**严重度：中（领域状态封装）**

证据：`CharacterDomain.Modules`、`AssemblyChanges`、`Events` 虽声明为 `IReadOnlyList<T>`，此前直接返回内部 `List<T>`。调用方可将其强制转换回 `List<T>` 并绕过领域方法修改模块、装配记录或事件，破坏版本号与事件账本的一致性。

修复：构造时为三个内部列表建立 `AsReadOnly()` 视图，公开属性只返回只读包装；事务分叉仍绑定各自列表视图，内部追加/清理行为不变。

测试：新增 `Public_collection_properties_are_read_only_views_not_mutable_list_leaks`，验证三个公开集合均暴露 `IList<T>.IsReadOnly == true`。

提交：`9172926ca69e8b86b8012bd47412d6528cc85631`、`8268a0416c9d42711e371eccf41d16570e308b3a`。

验证：CI run `52070168550` 已完成并通过，新增只读集合边界测试进入全量测试并通过。


## 14. 启动资源准入复核

### CR-007：缺少前端静态资源时 Host 仍可能启动为不可用页面

**严重度：中高（启动可靠性）**

证据：原 `HashFile` 在文件缺失时返回字面值 `missing`，Host 仍继续启动；`index.html` 也只在收到根路径请求时才读取。若发布包漏带 `app.js`、`styles.css` 或入口页，进程仍可能监听端口并返回看似正常的元数据，但用户实际得到空白/不完整界面。

修复：新增 `HostAssetManifest.Load`，启动时必须同时找到 `index.html`、`app.js`、`styles.css`，否则抛出包含缺失路径的 `FileNotFoundException` 并中止启动；入口页还必须包含 JS/CSS 哈希替换占位符，否则以 `InvalidDataException` 失败关闭。资源哈希在准入阶段一次计算。Program 只消费已验证的资源清单。

测试：新增 `HostAssetManifestTests`，逐项验证三种资源缺失时失败关闭，验证入口页缺少缓存哈希占位符时拒绝启动，并验证完整资源集可以生成哈希清单。

提交：`ad539998445edab1bf1786cc1a84d919a6c6256e`、`a1ff03924d2bc5ac4c7ce47092697b36fbf51a07`、`ebde6c11d34492e20cab63245a4a41e421653786`、`8e1975ed4438a4fe0973ec11820d14c304d3ffbe`。

验证：静态资源准入逻辑的构建与 Windows 启动检查已在 CI run `52070327268` 通过；最终占位符测试样例修正后的完整 CI run `52071281792` 正在执行。


### Host 静态资源测试夹具修正

- 对入口页缓存占位符增加校验后，第一次完整运行 `52070440669` 的唯一失败来自测试夹具：有效入口页样例仍使用 `<html></html>`，与新准入规则不符；生产代码的 Debug/Release 构建、内容校验、浏览器前置步骤和 Windows 启动检查均已通过。
- 已将有效样例改为包含 `__ATBDUEL_APP_HASH__` 与 `__ATBDUEL_CSS_HASH__` 的真实入口资源引用；新增复验提交 `607457e9be30ae037a4ebf48d81416e1bde3225b`，等待完整 CI。


### 概念目录与内容规则注释中文化补记

本轮继续覆盖 Characters 概念层与内容准入层：

- `WeaponConcepts`、`ArmorConcepts`、`SkillConcepts`、`ConceptModel`；
- `PhaseGraphConcepts`、`PreparationConcepts`、`RuleSetConcepts`、`TempoConcepts`、`VisibilityConcepts`、`MovementConcepts`、`BattlefieldConcepts`、`UnarmedConcepts`、`VictoryConcepts`、`SettlementConcepts`；
- `ContentDefinitions`、`ContentPackV2`、`ContentValidation`；
- `SkillEquipment`、`CharacterDomainModels`、`CharacterSkillLibrary`、角色/武器/防具个体 Profile。

术语、枚举、协议标识符和公式变量保留原文，功能解释改为中文；已对本批 XML summary 结构执行静态配对检查。测试脚本和其余低层文件仍需最终扫描，不能据此宣称仓库所有注释已经全部中文化。


### 资源准入测试样例的二次修正

- 后续 CI `52070732080` 发现第一次修正把带哈希占位符的入口页写进了“应拒绝缺少占位符”的测试，而“有效资源集”仍使用无占位符样例，导致两个测试反向失败。
- 已按测试名称分别修正：拒绝用例使用无占位符 HTML；成功用例使用带 `__ATBDUEL_APP_HASH__` / `__ATBDUEL_CSS_HASH__` 的 HTML。修复提交 `147cb9c94f93beb557e368a595d7746422a69747` 已由完整 CI run `52071281792` 验证通过。


## 15. 阶段性复审结论与剩余风险

### 分支交付状态

- 复审分支：`atb/code-review-hardening`。
- 基线：`zcode+1`，提交 `3d8d78f7990502ed6e44a5143232e6b7d84965d1`。
- 复审代码改动已整理为单一审查提交：`8eca92f89361bc6d15fd952262ed0433e5bdf9db`；复审报告作为独立文档提交保存在同一分支。
- 当前分支相对 `zcode+1` 只向前增加复审提交，未落后；原 `zcode+1` 未被修改。代码差异涉及 52 个文件。
- 完整代码树 CI run `52071281792` 已通过。代码 squash 提交 CI run `52071613060` 正在排队；当前 HEAD 额外只包含复审报告文档更新。

### 已修复并有针对性回归的缺陷

1. CI 分支过滤遗漏复审分支：已增加 `atb/**` 监听。
2. Host 会话线程关闭/请求入队竞态：加入生命周期锁、排空队列、幂等关闭和并发回归测试。
3. 准备阶段误调用战斗专用端点返回 HTTP 500：改为 400/409 语义，并加入真实 Host HTTP 测试。
4. Host 启动失败时同步原语未释放：增加线程 Join 与资源清理。
5. Program 启动配置和 22 个 API 路由混杂：拆为 `Program` 与 `HostApiEndpoints`。
6. CharacterDomain 的只读集合暴露底层可变 List：改用只读包装并增加封装测试。
7. 缺失 HTML/JS/CSS 或缓存哈希占位符时 Host 仍可能启动：改为静态资源启动准入，并覆盖缺失资源、占位符和成功清单测试。
8. 准备工作台 E2E 的阶段图选择等待条件和错误诊断不足：等待 UI 已呈现最新规则集状态，并读取真实提示元素。

### 仍需关注的风险（本轮不宣称已关闭）

- **大聚合维护成本**：`LocalDuelService`、`PlayerCharacterCollectionStore`、`PreparationSession` 仍然偏大。已确认职责跨度和后续拆分方向，但没有在缺少更细粒度事务测试的情况下进行大规模机械拆分。
- **前端模块化**：`app.js` 仍是约 5.2k 行的单文件，包含准备、战斗、时间线和回放多个界面域。当前 E2E 通过，但后续应按状态所有权拆为原生 ES modules，并保持无框架依赖。
- **中文注释覆盖**：Host、Authority、Kernel、Characters 核心领域/概念/内容规则和主要 Web 功能注释已中文化；测试脚本及其余低层文件仍需继续扫描，不能声称整个仓库每一条功能注释都已完成中文化。
- **关闭等待策略**：`LocalDuelLoop.Dispose` 现在优先保证不释放仍被后台线程使用的资源，因此等待队列排空时没有固定超时。若某个同步业务操作永久阻塞，Host 关闭也可能等待；后续可评估取消/超时协议，但不能在未定义事务中断语义前强制中止。
- **多进程持久化**：当前启动器按固定本地端口管理单个 Host；本轮没有验证多个独立 Host 进程同时写入同一玩家库存文件的跨进程锁定语义。若未来支持多实例，需要加入文件锁或存储级并发控制。
- **V3/ResourceWorld 内部**：按本项目既定范围，只审查 ATB 适配边界，不改动 V3 内部规则，也不把它纳入本轮完成率。

### 最终判断

本轮已完成一轮有实际代码修复、针对性测试、浏览器 E2E 和 Windows 启动器模拟的 ATB Next 复审。已证实的高优先级 Host 生命周期、启动准入、错误状态映射和领域集合封装问题已修复；核心设计纲领的主要实体、交互和数据流有代码落点与测试证据。整体工程仍存在大类/大前端文件的维护性风险，以及剩余注释扫描工作，因此结论为：**关键运行缺陷第一轮已修复并通过代码树 CI；全仓库维护性重构尚未全部结束。**


## 16. 第二轮：吸收另一方案并开始架构边界重构（2026-12-27）

> 本节更新并补充第 15 节的历史状态。当前架构实施计划详见《ATB模块边界与架构重构设计.md》。

### 已吸收的有效改动

1. **预期资源展示**：从 owner 私有的 domain.readouts[].expectedResource 逐订单渲染预测；不是错误地读取不存在的 domain.expectedResource。界面把当前库存快照与订单未来液性增量分开呈现，并明确预测不是已提交事实。
2. **浏览器持久化验证**：准备工作台 E2E 使用 no-store 获取 /api/state，并等待角色组合中的 currentWeaponInstanceId 持久化后才判定成功。
3. **发布目录内容根定位**：新增 HostContentRootResolver，以 wwwroot/index.html 为发现依据，不要求发布目录包含 .csproj；新增发布目录测试。
4. **错误输入回归**：增加 AppendStep 缺少 step 负载的真实 Host HTTP 测试。按当前 HostDraftRejectCode 语义，结构化拒绝码是 MalformedStep；没有为了复制另一方案的预期而改变现有业务契约。
5. **HTTP 异常策略**：没有照搬全局捕获所有 InvalidOperationException 并映射 409 的中间件，避免把服务器内部不变量错误伪装成客户端冲突。保留端点显式业务映射，并补齐缺少负载的结构化拒绝测试。
6. **中文注释**：新增的架构边界、编译器、持久化适配器与转录回退逻辑均用中文说明职责与状态所有权；不扩展到 V3/ResourceWorld 内部。

### 已落地的架构拆分

- PreparationSession：新增 PreparationCompiler。准备聚合负责构建已验证的编译计划，并仅在编译成功后推进协议节点与 Revision；编译器负责创建 AuthoritySession、安装 producer/workbench/order 模块、恢复 Enabled 状态并绑定控制器。
- PlayerCharacterCollectionStore：新增 PlayerCharacterCollectionFileAdapter 和独立持久化文档记录，抽离 JSON 序列化、反序列化与原子文件替换。Store 仍拥有 schema 迁移、数据校验和归档保护；库存子域拆分尚未完成。
- LocalDuelService：新增 HostCollectionTranscriptRewinder，把转录回放前的库存逆向还原从会话服务中抽出。它只操作隔离候选库存，不拥有实时会话、不执行正向重放。
- app.js：按订单修正预期资源投影展示，但尚未完成 ES Modules 拆分。

### 当前大类规模与剩余工作

| 文件 | 当前行数 | 状态 |
|---|---:|---|
| LocalDuelService.cs | 1,681 | 已拆出库存转录逆向还原；正向转录重放与用例编排仍待拆分 |
| PlayerCharacterCollectionStore.cs | 1,394 | 已拆出文件适配器；角色/装备/技能库存子域和 schema migrator 仍待拆分 |
| PreparationSession.cs | 1,642 | 已拆出 AuthoritySession 编译；Snapshot、ViewProjector、Validator、SkillOrderResolver 仍待拆分 |
| app.js | 5,276 | 仍是单文件；API、状态、准备、战斗、资源域和回放模块化尚未开始 |

### 验证状态

- CI run 52075090508：PreparationCompiler、预期资源逐订单展示、内容根解析、浏览器 E2E、全量测试及性能预算均通过。
- CI run 52075248216：PlayerCharacterCollectionFileAdapter、Debug/Release、浏览器 E2E、全量测试及性能预算均通过。
- CI run 52075465833：加入 HostCollectionTranscriptRewinder 后，Debug/Release、两组浏览器 E2E、全量测试及性能预算均通过。
- 最新错误输入测试的首次断言把 MalformedStep 错判为 MalformedRequest；已根据现有协议修正测试预期，没有改动生产行为。修正后的最新 CI run 52075933978 正在执行。

### 当前结论

另一方案的有效产品与测试增量已按 ATB 真实数据结构吸收，而不是逐行复制。架构重构已从三个具体边界开始，但四个大型单元远未全部解决；尤其 app.js 的模块化、角色库存聚合拆分、PreparationSession 的只读快照投影、LocalDuelService 的正向重放/用例分离仍是后续工作。当前不得将这轮描述为“四个上帝类已经解决”。

## 17. 架构整合实施记录：原生 ES Modules 第一切片（2026-12-27）

本节将另一方案的前端文件职责划分吸收为迁移参考，但不复制其“多个普通 script + 共享全局作用域”的运行方式，也不把文件拆分等同于模块边界完成。

### 已提交的代码变更

- `atb-demo/next/src/AtbDuel.Host/wwwroot/index.html`：入口改为 `<script type="module">`，正式建立原生 ES Module 加载语义。
- 新增 `wwwroot/js/core/host-api.js`：导出 API 路径常量、`requestJson` 和 `fetchReadOnlyReplay`；`app.js` 通过显式 import 使用，移除内嵌 API 路径表及请求函数。
- `HostAssetManifest`：应用 JavaScript 哈希现在按相对路径排序并组合 `wwwroot` 下所有 `.js` 文件路径与内容。导入模块变化会使整体 JS 哈希变化，避免单独模块更新而入口 app.js 哈希不变。
- `Program.cs`：对 JavaScript 静态资源设置 `Cache-Control: no-store`，避免浏览器复用旧的导入模块；入口脚本的版本 query 不会自动传递给 ES Module 的静态 import。
- `HostAssetManifestTests`：新增 classic script 入口拒绝、模块内容变化影响组合哈希等回归测试，并更新成功入口样例。

### 架构判断

该切片完成了模块加载机制、API 适配器边界和模块缓存失效策略；没有完成 app 状态、Preparation、Battle、Domain、Replay 功能域拆分。`app.js` 仍是大型组合与 UI 文件，不能宣称前端 God File 已解决。

### CI

- 完整 CI run `52077896551` 已由最新代码提交触发；本报告更新时状态为执行中。其最终结果需在 Actions 完成后补录，不能将进行中的检查标记为通过。

### 下一步

1. 建立独立 `app-store.js`，明确服务端只读投影与 UI 交互状态的所有权，并通过订阅/更新接口连接功能模块。
2. 将纯格式化与 DOM 公共能力迁入 shared 模块，避免复制另一方案的全局脚本依赖。
3. 按 Preparation、Battle、Domain、Replay 功能簇逐步迁移，模块通过显式参数接收 root、store 和 API。
4. 继续推进 PreparationSnapshot/Projector、库存聚合子域和 LocalDuelService 用例协作者；不因前端工作而搁置后三个大型单元。
### 17.1 资源身份契约兼容性修正

第一版组合哈希实现把既有 `appJsSha256` 字段从“app.js 文件哈希”改成了“全部 JavaScript 模块哈希”，破坏了 Windows `verify-host.ps1` 与 `HostBrowserSmoke.mjs` 对该字段的既有语义。该问题由 CI 实际发现，未通过删除校验绕过。

已修正为两个明确字段：

- `appJsSha256`：继续表示单个入口 `app.js` 的 SHA-256，供既有文件内容完整性校验使用。
- `appModulesSha256`：表示所有 JavaScript 文件（相对路径 + 文件内容）的组合 SHA-256；入口 HTML 的缓存版本键与此字段比较。

同步更新 `HostBrowserSmoke.mjs` 与 `verify-host.ps1`：HTML 入口版本键比较 `appModulesSha256`，下载的 app.js 字节仍比较 `appJsSha256`。这保留了原有运行身份校验语义，同时新增模块级缓存身份。

CI 中先后发现并修正：

- run `52077896551`：旧 Smoke 仍把组合哈希当作 app.js 文件哈希，导致浏览器与 Windows 运行身份检查失败。
- run `52078027026`：测试夹具字符串转义错误导致编译失败，且旧浏览器/Windows 校验仍按单文件哈希比较入口 URL。
- run `52078231453`：构建已通过；剩余浏览器 E2E 与 Windows Smoke 失败原因均为入口 URL 仍与旧 appJsSha256 字段比较。
- run `52078399667`：已在拆分双哈希字段并更新浏览器与 Windows 校验后触发；本报告更新时仍在执行，最终结论以该 run 完成状态为准。

上述失败均已按真实错误原因修复；run `52078399667` 尚未完成，因此不能将本切片标记为 CI 全绿。
### 17.2 模块作用域与测试契约迁移

原前端 E2E 直接从浏览器全局作用域访问 `state`、`battleUi`、`renderActionPanel` 和 `prepNewOrderId`。改为 ES Module 后，这些标识符按预期成为模块私有；若为了让旧测试通过而重新将它们全部挂到 `window`，会重新引入全局耦合。

已建立显式测试边界：

- 页面通过 `__ATBDUEL_TEST_HOOKS__` 占位符接收开关；Host 仅在显式设置 `ATBDUEL_HOST_TEST_HOOKS=1` 时将其替换为 true。
- 两组浏览器 E2E 工作流显式设置该环境变量；正常启动与 Windows Launcher Smoke 不设置，因此生产运行不会暴露测试接口。
- `app.js` 仅在测试开关开启时定义 `window.__ATB_TEST_HOOKS__`，提供测试所需的有限状态读取、战斗渲染触发和订单 ID 测试函数；业务代码本身仍使用模块私有变量。
- `HostBrowserSmoke.mjs` 与 `HostPreparationBrowserSmoke.mjs` 已改为通过该接口访问模块内状态/函数。Preparation 测试的 Host 不使用 fixture mode，因此测试开关与 fixture mode 分离。
- `HostHttpTests` 已把 API 路径断言从 app.js 移至实际的 `/js/core/host-api.js` 资源，验证真实模块边界，而不是要求入口重新包含已迁出的代码。

### 17.3 最新验证状态

- run `52078792922`：Windows Launcher Smoke 通过；浏览器测试曾因测试脚本中一次机械替换误改了 `/api/state` 路径而失败，已恢复路径与空态文案。
- run `52078968883`：Windows Launcher Smoke 和 skill-plan E2E 通过；Preparation E2E 揭示 `prepNewOrderId` 与概念状态仍以 classic script 全局变量方式访问，已迁移到显式测试接口。
- run `52079253719`：Windows Launcher Smoke、两组浏览器 E2E 均通过；全量测试只剩一个 HostHttpTests 断言仍要求 `/api/intent` 位于 app.js，已迁移至 host-api 模块测试。
- run `52079767482`：Windows Launcher Smoke、两组浏览器 E2E 均通过；全量测试又发现一条 `/api/concepts` 断言未迁移，已一并移动到 host-api 模块断言。
- run `52080066521`：上述最后一条测试断言修正后触发，已完整通过。Debug/Release、内容包、Node 22 语法、两组浏览器 E2E、Host/全量测试（1,075/1,075）、Scale/Performance Budget（10/10）和 Windows Launcher Smoke 全部通过。

因此，当前已由 CI 实际确认的部分包括 Debug/Release 构建、内容包校验、两组浏览器 E2E 和 Windows Launcher Smoke；全量测试仍以 `52080066521` 最终结果为准，不能提前标记全绿。

### 17.4 本轮架构切片验收结论

CI run `52080066521` 已完成并全绿：https://github.com/Lazyair150/space-game/actions/runs/52080066521 。本轮模块入口、API 适配器、资源组合哈希、测试作用域隔离和既有启动器运行身份契约均有实际代码与自动化验证。前端剩余大块仍未拆分，后续继续以状态所有权为界迁移，而不是把另一方案的全局脚本文件拆分直接当作最终架构。
