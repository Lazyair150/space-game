# ATB 模块边界与架构重构设计

> 状态：设计已确定，分阶段实施中。本文不是“拆文件任务清单”；每次迁移必须同时证明职责归属、依赖方向、状态所有权和行为等价。

## 1. 架构决策

ATB 采用**模块化单体（Modular Monolith）+ 领域驱动设计（DDD）+ 六边形架构（Ports and Adapters）**作为主结构，并在应用层使用明确的命令/查询分离（CQRS-lite）。

不引入微服务，不为追求架构名词增加容器、消息总线或 DI 框架，也不把所有逻辑搬进通用 Manager/Coordinator。ATB 当前是单进程游戏 Host；模块化单体能保留事务边界和调试便利，同时让领域、用例、持久化、HTTP 和浏览器展示各自独立演进。

### 1.1 依赖规则

依赖只能朝向稳定的业务抽象：

- **Domain**：表达角色个体、资源域、准备阶段、装配与规则；不依赖 HTTP、文件系统、浏览器 DOM 或具体 V3 适配器。
- **Application**：编排一个完整用例；依赖领域模型和端口，不直接操作 HTTP/DOM，也不自行拼 JSON 文件。
- **Ports**：定义持久化、资源后端、时钟/ID 等外部能力的契约。
- **Adapters**：Host HTTP、JSON 文件存储、V3 资源后端、浏览器 API 等具体实现。
- **Presentation**：只消费只读投影并发送命令；不持有第二份权威领域状态。

禁止反向依赖：Domain 不引用 Host；Authority 不引用 Host 的 JSON 存储实现；浏览器不能自行推导并写回领域事实；V3 适配器不能成为 ATB 角色/组合规则的拥有者。

### 1.2 一个状态只能有一个权威拥有者

- 角色个体身份、Profile 与组合关系由角色库存聚合持有。
- 技能/武器/护甲个体库存由库存聚合持有；角色装配仅保存引用。
- 准备阶段的部署、装配、阵位、锁定与 Revision 由 PreparationSession 聚合持有。
- 战斗运行状态由 AuthoritySession 持有。
- CharacterDomain 持有角色资源域内部模块、资源后端句柄和领域事件。
- LocalDuelLoop 只串行化 Host 命令并管理生命周期；不成为新的领域状态源。
- 前端只保存交互状态和最近一次服务端投影，不缓存可写的角色/战斗事实。

## 2. 四个膨胀单元的真实职责与目标边界

### 2.1 LocalDuelService（当前约 1,812 行）

**当前问题不是单纯行数多，而是应用编排、角色库存用例、准备流程、战斗命令、转录导入导出和回放重建共用一个可变状态对象。** 这些职责有不同的变化原因：HTTP/Host 用例变化、准备协议变化、库存 schema 变化、转录格式变化不应迫使同一类一起修改。

目标结构：

- `HostSessionCoordinator`：唯一会话状态所有者，负责会话创建/重置/切换、席位、概念选择和生命周期；由现有 LocalDuelLoop 串行调用。
- `CharacterCollectionApplicationService`：角色/武器/护甲/技能的用例编排；只通过角色库存端口提交变更。
- `PreparationApplicationService`：创建准备会话、恢复个体库存、处理准备命令、锁定与揭示。
- `BattleApplicationService`：战斗意图、草稿、AI 推进、交接和只读战斗投影。
- `TranscriptService`：导出、校验、回放、重建和导入；回放使用隔离的候选会话，只有摘要验证成功后才由会话协调器接管。
- `HostStateProjector`：把应用状态映射成 Host DTO；不执行状态变更。

约束：这些服务不得各自保存同一份可变 `_session`、`_preparation` 或库存副本。共享会话状态由一个 Session Context/聚合拥有，应用服务通过受控操作访问；跨用例操作仍在同一串行边界中完成。禁止把 LocalDuelService 改名成另一个更大的 Manager。

迁移顺序：先抽取只读投影与纯转录校验，再抽取转录重放，再拆库存/准备/战斗用例，最后把 LocalDuelService 降为兼容门面并删除重复状态。

### 2.2 PlayerCharacterCollectionStore（当前约 1,436 行）

**当前问题是单个 Store 同时承担聚合不变量、多个库存子域、schema 迁移、磁盘读写、归档保护和启动种子数据。** 角色、武器、护甲、技能的业务不变量不同；持久化格式变化也不应改变业务规则。

目标结构：

- `PlayerCollection`（聚合根）：持有角色个体、角色组合、席位库存引用；负责跨库存不变量与原子操作。
- `CharacterIndividualRepository`：角色个体身份、Profile、归属迁移。
- `EquipmentInventory`：武器/护甲实例与实例 Profile。
- `SkillInventory`：技能实例、席位库存、角色/武器安装引用及唯一持有约束。
- `PlayerCollectionDocument`：纯持久化 DTO，只描述 schema，不承载业务行为。
- `PlayerCollectionFileAdapter`：JSON 序列化、schema 升级、原子写入、备份/归档与损坏档案保护。
- `PlayerCollectionMigrator`：按 schema 版本逐级迁移，迁移结果先验证再替换正式档案。

关键事务规则：组合更新必须在一次聚合操作中验证角色、武器和技能引用；持久化写失败时不能让内存状态与磁盘状态静默分叉。先构造候选状态/文档，校验通过后原子替换文件和内存快照。跨进程文件锁另列为部署风险，不以进程内 lock 冒充跨进程一致性。

迁移顺序：抽取 document/migrator 与文件适配器（保留旧 Store API），再把三个库存子域变成独立内部组件，最后由聚合根协调原子操作。不能让三个新 Store 分别直接写同一 JSON 文件。

### 2.3 PreparationSession（当前约 1,679 行）

**它是领域聚合，不应被拆成一组能绕过它的无约束服务。** 当前聚合同时处理命令规则、视图投影、技能分配解析、装配验证和最终编译；应保留聚合根的权威状态和不变量，把纯计算移出。

目标结构：

- `PreparationSession`：只拥有准备状态、Revision、锁定状态及领域命令；所有写操作仍经聚合根。
- `PreparationViewProjector`：从不可变的 `PreparationSnapshot` 生成当前席位/拥有者/公开视图。
- `PreparationLoadoutValidator`：纯函数式校验武器、护甲、生产器、工作台和技能安装引用。
- `SkillOrderResolver`：把技能订单配置解析成规范化分配结果；不直接修改聚合状态。
- `PreparationCompiler`：将已锁定的不可变快照编译为 AuthoritySession；不读取正在变化的聚合内部集合。
- `PreparationSnapshot`：聚合在投影/编译边界输出的只读快照，防止协作者拿到内部 Dictionary/Array。

所有命令继续检查席位、Revision、锁定状态和状态迁移；编译必须一次性消费已锁定快照。投影和编译失败不得部分修改准备状态。

迁移顺序：先引入 Snapshot 并把视图构建移到 projector；再抽取纯验证/解析；最后抽取编译器。不要先把类改成 partial 以隐藏行数，也不要允许 projector/compiler 反向改写聚合。

### 2.4 浏览器 app.js（当前约 5,243 行）

**当前问题是单个脚本同时充当 API 客户端、应用状态容器、战斗视图、准备工作台、角色资源域展示、事件/回放视图和 DOM 组件库。** 这让功能边界和状态更新路径无法独立测试。

目标结构（原生 ES Modules，不新增前端框架）：

- `app.js`：组合根，装配 store、API 和页面功能；不放业务渲染细节。
- `js/core/host-api.js`：唯一 HTTP 客户端，统一 API 路径、JSON 请求和 no-store 策略。
- `core/state/app-store.js`：保存服务端投影与少量 UI 状态，提供订阅/更新；不复制领域规则。
- `features/preparation/`：准备工作台、角色个体编辑、装备/技能/资源配置。
- `features/battle/`：战斗投影、行动、回合和战斗控制。
- `features/domain/`：个体资源域、订单读数、预期资源、领域事件。
- `features/replay/`：会话转录、回放和导入导出。
- `shared/dom/` 与 `shared/format/`：可复用 DOM 构建和纯格式化函数。

页面模块通过显式参数接收 root、store 和 API，不依赖隐式全局变量。API 响应只更新 store；模块订阅后重新渲染自己负责的区域。迁移先把入口转为 `type="module"`，建立明确的 API/状态边界，再按功能簇搬迁并建立模块测试。不采用“一次拆成几十个文件”的大爆炸提交。

## 3. 本轮已落地的相关增量

- 预期资源只读预测已接入角色个体详情展示；UI 明确标记为预测，并同时展示后端版本和会话修订。
- 准备浏览器测试改为对关键状态使用 `cache: no-store`，并在成功条件中等待库存持久化的武器实例 ID，避免只看到准备投影就误判保存成功。
- Host 内容根目录改为按 `wwwroot/index.html` 搜索，不再要求发布目录中存在 `.csproj`；新增独立解析器和发布目录测试。
- PreparationSession 的编译路径已开始真实拆分：聚合负责构建已验证的单位/模块编译计划并在成功后推进协议节点与 Revision；`PreparationCompiler` 负责创建 AuthoritySession、安装模块、恢复启用状态和绑定控制器。编译器不持有准备状态；模块启用状态仍逐项保留。
- 角色库存持久化开始拆分：`PlayerCharacterCollectionFileAdapter` 与独立的持久化文档记录负责 JSON 反序列化、序列化和原子文件替换；Store 继续负责 schema 兼容、业务校验和归档保护。当前这是存储边界抽取，尚未完成角色/装备/技能库存子域拆分。
- LocalDuelService 的转录回放库存逆向还原逻辑已移入 `HostCollectionTranscriptRewinder`。它只处理转录操作的逆序补偿，不拥有实时会话，也不负责正向重放；会话协调器仍负责在隔离候选库存上调用它。
- 已补充草稿 AppendStep 缺少 step 负载时的 HTTP 回归测试，复用现有 Host 进程测试夹具；没有引入重复的进程启动夹具或宽泛的全局异常捕获。
- Host 技能计划浏览器 E2E 已通过：验证按订单渲染 owner-only 预期资源读数；准备工作台浏览器 E2E 已通过：验证组合写入后的角色/武器个体 ID 与持久化库存一致。
- 既有 HostAssetManifest、HostApiEndpoints、LocalDuelLoop 生命周期保护和 CharacterDomain 只读视图保持不变。

## 4. 错误处理边界

不照搬“把所有 InvalidOperationException 全局映射为 409”的中间件。InvalidOperationException 既可能代表客户端阶段冲突，也可能是内部不变量被破坏。只有明确的业务冲突异常映射 409；参数/契约错误映射 400；未知异常保留 500 并记录错误。当前端点级显式映射先保留，后续在用例层引入有类型的 `HostConflictException` / `HostRequestException` 后再集中映射。

## 5. 重构验收标准

每个迁移切片必须满足：

1. 行为等价：现有业务流程、转录确定性、个体归属和资源不变量不回退。
2. 状态唯一：不能出现两个组件同时拥有并可写同一份权威状态。
3. 依赖方向正确：领域层不依赖 Host/HTTP/文件系统；UI 不自行推导权威资源状态。
4. 可独立验证：每个新协作者有针对性单元测试；跨模块行为有 Host/浏览器 E2E。
5. 失败原子性：命令失败、编译失败、写盘失败不留下半提交状态。
6. 可观察性：CI 结果、迁移报告和剩余风险可追溯。

行数只作为预警，不作为通过条件。目标是职责和状态边界可解释、依赖可替换、变化可局部化；不以“所有文件小于 N 行”作为架构质量证明。

## 6. 实施顺序

1. 完成另一方案的优点吸收与回归测试。
2. 建立 PreparationSnapshot 和只读 projector，作为第一条领域拆分垂直切片。
3. 抽取角色库存的 document/migration/file adapter，锁定持久化事务边界。
4. 抽取 LocalDuelService 的 transcript replay 与只读 projection，再拆用例编排。
5. 将 app.js 逐个功能簇迁移到原生 ES Modules。
6. 每一阶段跑对应单测、Host HTTP/E2E 和完整 CI；阶段结束更新本文与复审报告。

任何阶段若发现旧代码依赖尚未被理解，不得用“先复制过去再说”的方式推进；先补调用链与行为测试。

## 7. 当前实现状态（2026-12-27）

| 单元 | 当前代码规模 | 已完成的边界切片 | 尚未完成 |
|---|---:|---|---|
| LocalDuelService | 1,681 行 | 库存转录逆向还原移入 HostCollectionTranscriptRewinder | 正向转录重放、战斗/准备/角色用例编排仍在服务中 |
| PlayerCharacterCollectionStore | 1,394 行 | JSON 文档与文件原子读写移入 PlayerCharacterCollectionFileAdapter | 角色/装备/技能库存子域拆分、schema migrator 拆分、候选状态原子提交 |
| PreparationSession | 1,642 行 | AuthoritySession 物化移入 PreparationCompiler | Snapshot、ViewProjector、LoadoutValidator、SkillOrderResolver 尚未拆出 |
| app.js | 5,224 行 | 已改为 ES Module 入口；API 路径与请求适配器移入 js/core/host-api.js；JS 模块组合哈希与 no-store 缓存策略已建立 | 应用状态、准备、战斗、资源域与回放仍在 app.js；尚未建立 app-store 与功能域模块 |

以上行数是当前提交时的文件规模，不是质量指标。已经完成的拆分均保留原有公共入口和权威状态所有者；尚未完成的部分不能因为新增协作者文件而视为已解决。

### 7.1 已验证提交

- PreparationCompiler、资源预测 UI、库存持久化 E2E 与 Host 内容根目录解析：7f5d64b818ad7e99667b0719160e0e5c53dac90c，CI run 52075090508 已通过。
- PlayerCharacterCollectionFileAdapter：d93750e364ea9bcd7f9c1bb9af3df1005ec760ac，CI run 52075248216 已通过。
- HostCollectionTranscriptRewinder：代码构建与浏览器前置阶段在后续 CI 中已通过；最终完整测试仍以最新 HEAD 的 CI 结果为准。
### 7.2 前端原生模块化第一切片（2026-12-27）

已在主分支开始真实迁移，不再停留于设计阶段：

- `wwwroot/index.html` 使用原生 `<script type="module">` 加载 `/app.js`；Host 启动准入拒绝退回 classic script 的入口。
- 新增 `wwwroot/js/core/host-api.js`，导出冻结的 `API` 路径表、`requestJson` 与 `fetchReadOnlyReplay`。入口 `app.js` 通过显式 import 使用这些能力，移除了原先内嵌的 API 路径表和请求函数。
- `HostAssetManifest` 的 JavaScript 哈希改为对 `wwwroot` 下全部 `.js` 文件按相对路径排序后计算组合 SHA-256。导入模块发生变化时，入口资源标识也会变化；不再存在“只改子模块但入口 app.js 哈希不变”的失效窗口。
- Host 静态文件中间件对 `.js` 资源发送 `Cache-Control: no-store`。ES Module 的静态 import 不继承入口脚本的 query 参数，因此不能只依赖入口 URL 的版本查询串。
- 新增回归测试：classic script 入口拒绝、有效 module 入口接受、任一导入模块内容变化会改变 JavaScript 组合哈希。
- 模块内部状态不再作为普通全局变量供 E2E 读取。新增仅由 `ATBDUEL_HOST_TEST_HOOKS=1` 显式启用的 `window.__ATB_TEST_HOOKS__`；两组浏览器 E2E 使用该受控接口，正常启动和 Windows Launcher Smoke 不启用它。
- 当前 `app.js` 仍包含应用状态、准备、战斗、资源域、事件和回放渲染；本切片只建立模块化运行基础并抽出 HTTP 适配器，不代表各功能域已解耦。

下一切片优先建立 `app-store.js`，把服务端投影和 UI 交互状态明确分开；随后迁移只读格式化/DOM 公共函数，再按 preparation、battle、domain、replay 功能簇拆分。每次拆分必须通过模块语法检查、全量 Host 测试和两组浏览器 E2E。

本切片 CI 验收：run `52080066521` 全部通过，包含 Debug/Release、内容包校验、Node 22 语法、两组浏览器 E2E、1,075 项全量测试、10 项性能预算和 Windows Launcher Smoke。

## 8. zcode+1 同任务方案对照与吸收记录（2026-12-27）

对照分支：`zcode+1`，该分支是另一 AI 对同一 ATB 架构整合任务的独立实现，不是本分支的上游，也不应直接覆盖本分支。

### 8.1 吸收的有效成果

- 对方已把浏览器入口压缩为约 268 行的组合入口，并将准备、战斗、领域、回放按职责拆分；准备进一步分为命令、编辑器、面板，战斗分为回放、编排、渲染。这证明按变化原因拆分功能簇比只建立四个大功能文件更有效。
- 对方的 `docs/Web端设计纲领.md` 将 Web 验收落到 W1–W9：实体先于槽位、缺席合法、结构不压平、规则不内嵌、环境可替换、信息分级、身份正交、状态显式、涌现优先。该纲领还明确要求只读快照与可导入会话转录分离、因果导航不得越过 viewer 可见范围。
- 对方的浏览器模块拆分形成了清晰的职责参考：`core`、`domain`、`prepare-commands`、`prepare-editor`、`prepare-panels`、`battle-replay`、`battle-composer`、`battle-render`。本分支采用相同的职责边界作为拆分目标。
- 对方在 Web 端 E2E 中覆盖了概念单槽替换、协议双向交接、1v1/非对称 2v1、空组成、个体迁移、公开/私有投影与因果导航；这些用例应作为本分支功能迁移后的回归基准，而不是只验证文件拆分成功。

### 8.2 不直接照搬的部分

- `zcode+1` 使用多个 classic script 共享全局词法环境；本分支已建立原生 ES Modules、显式 import/export、依赖注入与模块组合哈希。保留 ES Modules，不退回全局脚本，也不以复制其文件内容替代本分支当前行为。
- 其模块化结果可作为职责划分和测试覆盖参考，但本分支的后续迁移必须保留当前 Authority 投影契约、Host API、个体库存与组合持久化实现；只迁移职责和等价行为，不回退领域功能。
- 对方文档报告的 CI 通过记录只证明其对应提交，不自动证明本分支通过。每次吸收都必须由本分支 HEAD 的 CI 重新验证。

### 8.3 本分支已实际吸收的代码切片

- 保持 `core/app-store.js`、`core/dom.js`、`core/format.js`、`core/host-api.js` 四个稳定基础模块。
- `preparation.js` 已承接准备视图、概念面板、原型目录、阵位拓扑与编辑状态辅助；表单构建和准备序列化辅助也已迁入。
- 新增 `preparation-commands.js`，承接准备槽位写入、技能订单配置、技能实例创建/删除/转移；命令通过显式注入读取投影、更新 Store 和发起 Host 请求。
- `replay.js` 已承接只读回放与会话转录，并开始承接跨领域因果事件定位；因果导航通过注入的 Domain 筛选重置和 Battle 工作区接口完成，不反向拥有领域状态。
- `battle.js`、`domain.js` 继续分别承接战斗展示与领域投影；保留 app.js 作为组合根和少量跨域协调入口。
- 最新迁移后 `app.js` 约 2,809 行。此数字只记录规模变化，不作为完成判据；准备编辑器/个体库面板、战斗编排命令和剩余应用状态仍需继续迁出。

### 8.4 下一步实施顺序

1. 将准备编辑器与个体库面板分别迁入独立模块，避免 `preparation.js` 再次成为大一体文件。
2. 将战斗编排、命令提交与战斗 DOM 渲染分开；跨域因果定位继续由 Replay 调用 Domain/Battle 的窄接口。
3. 把 app.js 中剩余准备/战斗/回放函数按职责迁出，只保留组合根、启动流程、Store/API 装配和必要的跨域协调。
4. 为每个新模块补独立测试；保持现有 Host HTTP、两组浏览器 E2E、全量 .NET 测试和性能预算。
5. 修复并重新验证当前分支已有的 Host 编译失败；不把其他分支 CI 的通过记录计入本分支验收。


## 9. 当前分支实现状态校准（2026-12-28）

本节以当前分支实际代码为准，校准第7节原有状态表。原表保留为历史阶段记录，不再作为最新实现状态。

- `LocalDuelService` 当前约 1,189 行；已抽出 `LocalDuelCharacterUseCases`、`LocalDuelEquipmentUseCases`、`LocalDuelPreparationUseCases`、`LocalDuelBattleUseCases` 与 `LocalDuelTranscriptReplayer`，但会话、准备/战斗引用、库存 Store、HostTranscript 和候选重建协调仍由 LocalDuelService 持有。静态用例抽取不等于独立应用服务和状态边界完成。
- `PlayerCharacterCollectionStore` 当前拆为主文件（约620行）、Archive（约478行）、Composition（约283行）等 partial 文件；这改善了文件定位，但仍是同一 Store 类型，schema 迁移、归档保护和多个库存子域尚未成为独立组件。
- `PreparationSession` 主文件约1,047行，并已有 Checkpoints、Views、PreparationCompiler、Validator 等协作者。聚合仍持有准备状态、Revision、命令和锁定/消费语义；后续拆分必须保留唯一写入口。
- 浏览器入口 `app.js` 当前约2,663行；已有 app-store、host-api、dom、format，以及 preparation、preparation-commands、battle、domain、replay 等 ES Module。模块化已真实发生，但入口和若干 Feature 仍较大，不能标记为前端拆分完成。
- Authority 项目当前直接引用 V3Integration，且 AuthoritySetup 默认工厂为 V3DomainBackendFactory。该结构可运行，但与“适配器在外层、权威层只依赖端口”的目标仍有依赖倒置缺口。
- 本分支当前架构的完整差距与优先顺序以 `ATB当前架构总览与查漏补缺.md` 为准。


## 10. 架构重构执行顺序（纲领）

本设计文档中的目标结构和历史方案，统一以《ATB架构重构行动方案与实施纲领.md》作为当前执行计划。该纲领定义阶段 A–H、模块职责、状态所有权、架构不变量、每阶段验收和暂缓事项。若目标设计与当前源码不一致，应先核验并更新事实基线，不可直接按图搬迁代码。

## 11. Authority 后端适配器边界实施状态（2026-12-28）

Authority 对具体资源引擎的依赖已从项目引用与默认构造两处同时移除：

- AuthoritySetup 通过 ICharacterDomainBackendFactory 接收后端工厂；单位级工厂仅作为明确覆盖。缺少工厂而单位又声明资源域时，创建过程立即拒绝。
- PreparationSession 持有本次会话所注入的工厂，并将其放入最终编译配置；PreparationCompiler 不负责适配器选择。
- AuthoritySession 只通过 Characters 的工厂端口创建 CharacterDomain。KernelMatch 仍只接收 UnitSeed 与规则策略。
- 生产 Host Program.cs 是 V3 工厂唯一选择点；LocalDuelLoop/LocalDuelService/HostFixtureFactory 只传递端口。
- Architecture Tests 约束 Authority 不得引用 V3Integration，并验证 Host 组合根装配 V3 工厂。

这不是把 V3 类型搬进新的 Authority 抽象命名空间，也没有改变资源域事务、fork/adopt 或战斗规则。当前实现解决的是依赖方向，不代表 A4–A6 的状态/持久化/回放基线核验已完成。

## 12. 库存、回放和聚合状态边界的源码核验（2026-12-28）

A4–A6 的源码事实与状态所有权矩阵以《ATB架构重构行动方案与实施纲领.md》第11节为准。这里记录模块边界结论：

- Host 库存聚合不是一个平铺的仓库：角色身份、装配关系、席位技能、武器、防具由不同子库存持有；PlayerCharacterCollectionStore 是跨库存协调和持久化边界，FileAdapter 只做字节读写和文件替换。
- 档案保护必须在业务写入口处拒绝。Save 对受保护档案的跳过行为仅用于防止启动/迁移覆盖损坏原档案，不能被调用方误当作成功提交。已通过 EnsureArchiveEditable 将受保护状态转成明确 HostConflictException。
- HostTranscript 是 Host 命令转录，不是观战事件流；Kernel ReplayLog 是内部权威重建输入；ProjectedReplay 是按观察者分类的公开投影。ResourceWorld ExecutionEvent 与 World CommitEnvelope 分别表示执行过程观察和世界原子提交事实。
- KernelMatch、PreparationSession、AuthorityDomainStore、World 各自拥有独立的权威状态和提交边界；Host 只负责协调，不直接维护这些领域状态的镜像。
- 阶段 A 已完成。后续阶段 C 应先收敛 LocalDuelService 的会话生命周期与用例依赖，不以 partial 文件数量或代码行数作为拆分目标。

## 13. 阶段 C：只读回放导出委托边界（2026-12-28）

LocalDuelService 不再直接组装只读回放 DTO。它在服务锁内取得活动 AuthoritySession、概念、HostTranscript、内容和当前 HostSessionState，委托 HostReadOnlyReplayExporter 生成导出。

Exporter 只负责 ViewerScope 解析、阶段/准备轨迹和投影 DTO 组装；不持有服务锁、不保存活动状态、不写库存、不执行回放。AuthorityProjector 仍是事件可见性分类的唯一来源。该边界没有改变导出契约或信息分类。

## 14. Host Transcript 单一回放边界（2026-12-28）

HostTranscriptOperation 的解释规则只属于 LocalDuelTranscriptReplayer。准备概念切换重建与完整转录导入是两种不同的应用流程，但共享同一操作解释器和库存回退逻辑。

LocalDuelService 继续拥有会话锁、当前会话引用、库存、概念和转录生命周期。私有 ReplayTarget 将这些现有能力以 IHostReplayTarget 端口暴露给 Replayer；它只是临时适配器，不是新的状态所有者。回放期间所有 Host 命令仍经过服务的公开用例入口及其锁保护。

该边界避免两套 replay switch 漂移，同时保持候选准备/库存隔离和摘要验证后才接管的原有流程。
