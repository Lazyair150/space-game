# V3 Web 宿主与控制台审查（2026-12-15）

范围：`v3/run.bat`、`v3/src/JarSystem.V3.Web/**`（C# 宿主 + `wwwroot` 控制台）。
审查方式：静态通读 + 实际启动 `run.bat --no-build --no-open --no-pause` + HTTP 全链路回归 + 无头 Edge 逐页截图与运行时异常收集。未改任何源码。

---

## 1. 结论摘要

| 问题 | 结论 |
|---|---|
| 本次 B1–B7 更新是否牵连 Web？ | **没有功能性牵连**。Web 只引用 `Contracts + Runtime`；本轮没有修改 Web 源码；Core internal 化、身份、快照共享、诊断、规则单一来源在 Web 侧均按原契约工作。Web 相关 39 个测试方法包含在 654 全绿中。 |
| 内部逻辑设计是否合理？ | **整体架构合理**：38 条路由按能力分组、全部经 `V3SessionDispatcher` 单 owner 线程、宿主供给与 Core 分离、重建世界先备好后切换。但存在 **4 个逻辑/状态缺陷** 与若干可维护性/边界问题（见 §3）。 |
| 是否完全展示内核特性？ | **没有完全展示**。绝大多数 Runtime 能力有 UI/API，但显式身份、初始 Jars/初始液配置、区接受液性观测、完整 ExecutionEvent 页面等缺失或只在配置文件里部分存在（见 §4）。 |
| 运转和展示是否合乎认知、兼具美观？ | **视觉整体合格且稳定**（深色控制台、信息层级清楚、1024/390 无横向溢出），但有几处明显认知负担：订单区显示 `2147483647` 容量、`Sealed · Healthy` 术语、总览重复两套四区卡片、提交页名不副实且分页永远显示旧记录（见 §5）。 |

---

## 2. 本次更新对 Web 宿主的影响（实测）

### 依赖与构建事实

- `JarSystem.V3.Web.csproj` 只引用 `Contracts`、`Runtime`，不引用 `Core`；B1 将 Core 类型全部 `internal` 后，Web 编译与运行不受影响。
- 本轮 B3/B7 改变了 Runtime/Core 内部实现与提交投影缓存方式，但公开 DTO/路由未变（API 仍为 `1.0.0-preview.23`）。
- 测试基线：Debug/Release 654 用例全绿（其中 `WebProjectionTests` 11、`SupplyHostContractTests` 4、`WebLauncherContractTests` 5、`ResourceSupplyEngineTests` 19，共 39 个 Web/宿主相关测试方法）。

### 实际运转验证

1. 以 `v3` 为目录执行 `run.bat --no-build --no-open --no-pause`：退出码 0；页面 `/`、`/app.js`、`/api/meta` 均返回 200。
2. HTTP 全链路：
   - `POST /api/workbenches`（带主/从工作台）、`POST /api/workbenches/attach`、`POST /api/resources/jars`（显式 GUID 身份）、`POST /api/resources/liquids`；
   - `POST /api/orders/preview` → `POST /api/orders/start` → `POST /api/scheduler/run-until-idle` → 执行到达 `Delivered`；
   - `GET /api/observations/executions` 返回 4 条事件；`GET /api/commits` 提交链完整（JarAdd → ExecutionLock → MovementRegistered → GateOpened → MovementResultConsume → ExecutionDeliver）；
   - `GET /api/diagnostics` 返回 `observerErrors: []`；供给周期与模拟周期正常推进；
   - `DELETE /api/resources/jars`（返回 200 accepted）、Jar 转移登记返回 `movementRegistrationId=1, movementChannelPosition=0`，tick 后进入 Main；降载 Secondary 后 B 类预览正确返回不可行；不存在句柄 GET/abort 均返回 404。
3. 无头 Edge 走查 8 个视图与启动/暂停按钮：无 JS 异常；启动后 4 周期内 WorldVersion 递增、状态切为「世界运行中」，暂停后切回「自动运行已暂停」。

结论：**本次更新未把 Web 宿主跑坏**。Web 当前工作区里已存在的未提交差异是此前宿主层的启动/能力列表修正，不是本轮 B1–B7 引入。

---

## 3. 内部逻辑设计评价

### 3.1 合理之处

- **入口很薄**：`Program.cs` 只有监听、JSON 配置、静态资源、5 组端点映射；无业务规则泄漏到控制器。
- **线程模型一致**：所有请求通过 `V3SessionDispatcher` 排队到 session owner 线程；`RecreateWorld` 先在旁路构造替代 Session/Supply，再一次性发布并释放旧 Session，失败只销毁候选；有并发与故障测试兜底。
- **宿主供给与 Core 边界清楚**：`ResourceSupplyEngine` 不持有 Core 对象，只通过 Runtime 的公开命令 `AddJar/AddLiquid` 交付；生产周期与 Scheduler Tick 顺序明确（供给优先，再 tick）。
- **可组合**：`V3SessionDispatcher` 公开接受 `V3WorldOptions + sessionFactory`，外部宿主可注入自己的世界配置，不会被迫用演示配置。
- **运维入口扎实**：`run.bat` 纯 ASCII、固定工作目录、端口占用打印 PID、页面与 app.js 双重就绪探测，并有 `WebLauncherContractTests` 锁定。

### 3.2 确认的缺陷（按严重度）

| 级别 | 问题 | 证据 | 影响 | 建议修正 |
|---|---|---|---|---|
| **高** | **提交页分页永远看不到最新记录** | `app.js:1196` 固定 `afterCommitId=0&maxCount=64`；`V3WorldSession.GetCommits` 按 CommitId 升序取前 N 条（`V3WorldSession.cs:481-491`）。提交缓冲保留最近 256 条后，返回的是窗口里最旧的 64 条。 | 运行一段时间后 Commit 页落后约 192–255 条且「刷新」无效，与观察用途直接冲突。 | 前端取 `lastCommitId` 后请求尾部区间，或一次拉 256 条再截取最新 64 条；API 可增加 `fromEnd` 查询参数（不动公开契约）。 |
| **高** | **配置文件导出可能把当前库存写成初始库存** | `app.js:1084-1085`：`initialResourceLiquidType: state.worldOptions?.initialResourceLiquidType \|\| resource.storedLiquidType`、`Count: state.worldOptions?.initialResourceLiquidCount ?? resource.storedLiquidCount`；`state.worldOptions` 在首次打开默认演示世界时为空（`readStoredWorldOptions` 返回 null）。 | 违背“只保存配置，不保存当前库存”的承诺：默认演示世界中操作后保存配置，资源区初始液量会变成本局当前库存。 | 初始值由宿主记住（页面加载时从服务端配置/重建响应取一次并持久化）；无法确定时导出 `Empty/0` 或拒绝导出并提示。setup 表单也应补初始液量字段。 |
| **高** | **B4 新增的观察诊断在控制台不会刷新** | `loadDiagnostics()`（`app.js:74`）只由初始 `loadMeta()` 调用一次（`app.js:67-72`、`1203`）；切换视图 `showView`（`53-59`）不调用它，顶栏「刷新快照」也只调 `loadWorld()`（`1199`）。 | 页面打开后若发生提交投影失败并写入 `ObserverErrors`，API 页仍显示旧的 0 errors，必须手动刷新页面才能看到；等于控制台没有真正展示本次 B4 的能力。 | 进入 API 视图、每次刷新/命令失败后或随轮询刷新 `/api/diagnostics`；错误出现时在顶栏给非阻塞提示。 |
| **中** | **localStorage 订单状态与服务器世界脱节** | 世界 ID 变化时只清理 `worldOptions`（`app.js:102`、`1018`），不清 `orderInstances[].executionHandle`；仓库卡片仍显示旧句柄（`app.js:718`）。 | 服务重启或别处重建世界后，订单卡会展示已不存在的 Execution 句柄，误导用户；多标签页时更明显。 | 世界 ID 变化时清空全部 `executionHandle`；或渲染前校验句柄是否存在于当前快照。订单定义可保留，运行态句柄不可保留。 |
| **中** | **宿主资源类型用显示字符串拼接，前端逆解析** | `ResourceSupplyEngine.cs:456-466` 生成 `"Jar · {shape} / {liquid}"`；`app.js:354-360` 反向 `split(" · ")/split(" / ")` 取形状回填表单。形状目录名称由用户自定义，可包含分隔符。 | 形状改名或名称含分隔符时生产器卡片回填错乱；来源账本键也有歧义风险。 | 生产器快照直接带结构化字段（kind/shape/liquid 枚举）；账本键可使用类型 ID 或 `JarType` 结构，不由展示文本反推。 |
| **中** | **订单区 `int.MaxValue` 容量直接暴露给用户** | Core `Order = new Zone("订单区", acceptedLiquids: empty)` 用默认 `jarCapacity/liquidCapacity = int.MaxValue`（`World.cs:66`、`Zone.cs:82-83`）；快照原样投影（`V3ApiContracts.cs:222-235`）；UI 显示数字（`app.js:140`、`144-151`）。 | 卡片与流动视图出现 `Jar Capacity 2147483647` / `Liquid 2147483647`，被误读为真实容量。 | 前端把 `int.MaxValue` 显示为「无上限 / —」；若要长期表达，可考虑给快照增加显式无界标记（需 ADR-0015）。 |
| **中** | **区接受液性不可从快照观测** | `V3ZoneSnapshot` 无 `AcceptedLiquids`；`app.js:1083` 导出配置时用 `state.worldOptions?.resourceAcceptedLiquids \|\| ["Yin","Yang"]` 猜默认值；setup 页「当前资源区约束」也不显示接受液性。 | 自定义接受液性后刷新页面/重启，控制台既不能展示真实约束，导出配置还可能写错。 | 短期把接受液性纳入宿主保存的配置；长期在 `V3ZoneSnapshot` 增字段（走公开契约 Minor 版本）。 |
| **中** | **批量端点可长时间独占 owner 线程** | `/api/simulation/cycles/{count}` 允许 1–1000（`V3SimulationEndpoints.cs:28`）；`/api/scheduler/run-until-idle` 允许 1–100000（`V3ExecutionEndpoints.cs:156`）；`/api/orders/preview-batch` 未限制订单条数（`V3ExecutionEndpoints.cs:20`）。 | 在 200 Jar 包线内日常小批量没问题，但单次超大请求会把读接口一起阻塞。 | UI 限制并提示单批上限；服务端给 batch 数量与单次 tick 总量设置上界或分块。 |
| **低** | **状态标签术语易误解** | Overview 健康标签显示 `Sealed · Healthy`（`app.js:112`）。`IsSealed` 实际含义是“启动装配阶段已封存，Bootstrap 写入口关闭”（`World.cs:216-235`、`V3WorldSession.cs:84`），世界仍可正常执行命令。 | 用户以为世界被冻结不能再操作。 | 改为「已启动 · 健康」并在提示中说明 bootstrap 已封存。 |
| **低** | **暂停不保证正在执行的那一轮已结束** | `WorldSimulationRunner.Stop()` 只把 `_running=false`（`WorldSimulationRunner.cs:54-60`），而循环可能在 `InvokeSupply` 中或刚通过检查（`91`）。 | 返回「已暂停」后可能还会多完成一个周期。 | 如需严格暂停，Stop 返回前等待当前周期完成（加锁/令牌），或文档明确“当前周期可能完成”。 |
| **低** | **Dispatcher 与演示供给耦合** | `V3SessionDispatcher` 总是创建 `ResourceSupplyEngine` 并通过 `InvokeSupply` 暴露（`V3SessionDispatcher.cs:42-47,70-71,124-130`）；`V3SessionDispatcher` 是 Web 公开类型。 | 作为演示宿主合理；若外部宿主想复用调度器但不用演示供给，会被迫接受额外依赖与概念。 | 若要复用，把“Dispatcher（会话串行化 + 重建发布）”与“DemoSupplyHost（供给引擎）”拆成两层/组合。 |
| **低** | **前端可维护性偏差** | `styles.css` 237 行中多行长达 10KB（最大 10672 字符，压缩式写法）；`app.js` 单文件 1211 行、最大单行 1005 字符，状态/渲染/事件混在一个全局 `state`；`renderSupply` 等拼接 HTML 长行。 | 后续改 UI 易出错、diff 可读性差。 | 后续不引入框架也可先格式化拆函数/分文件；非当前功能阻塞。 |

### 3.3 合理但需知晓的边界

- **控制台不订阅 `StateChanged`**：HTTP 场景下选择 750ms 轮询 runner + 操作后主动拉快照，行为正确、延迟可接受；若未来要求实时推送，需要宿主侧 SSE/WebSocket，不属于当前缺陷。
- **`V3SessionDispatcher` 阻塞请求线程**：在 200 Jar 包线实测毫秒级，维持单 owner 确定性优先是合理的；仅需限制超大批量入口。

---

## 4. 内核特性展示覆盖矩阵

| 能力 | API | 控制台 UI | 说明 |
|---|---|---|---|
| 世界快照 / 诊断 / 重建 | 完整 | 完整 | 但诊断不会自动刷新（§3.2）；重建只暴露部分 options |
| 工作台创建/装配/卸载 | 完整 | 完整 | UI 无 `Identity` 输入；已占槽位仍可选择后报 409，可优化 |
| Jar 添加/移除/转移 | 完整 | 完整 | **UI 无显式 `JarId/Guid identity` 输入**；API 支持 |
| 液体添加/移除（含按液性）/转移 | 完整 | 完整 | 覆盖良好 |
| 订单预览 / 批量预览 / 启动 / 中止 | 完整 | 完整 | 批量预览用于监视器；A/B 装配在宿主层 |
| 执行快照 / 事件流 | 完整 | 大部分 | 总览时间线与执行页可看；**Commit/Event 页实际只显示 Commit** |
| Scheduler tick / ticks / RunUntilIdle | 完整 | 完整 | — |
| Commit 观察 | 完整 | 有分页缺陷 | 见 §3.2 |
| 供给生产器/缓冲/背压/来源账本/周期 | 完整 | 完整（含暂停、删、改配置） | `rate` 专用路由未用，改用 PUT 全量更新（文档已说明） |
| `V3WorldOptions.InitialJars`、初始资源液 | API 可接收 | **未暴露** | setup 表单固定 `initialResourceLiquidType=Empty/Count=0`、无 initialJars；默认演示配置才有 6 阴液 |
| 区接受液性约束展示 | 快照缺字段 | **不可观测** | 只能依赖本地 `worldOptions` |
| 配置文件导入/导出 | 宿主层 | 有缺陷 | 初始液回退当前库存（§3.2） |

**结论**：控制台覆盖了日常演示主链路，但 `docs/07` “控制台通过上表驱动 V3 的全部公开能力”的表述过强；准确说法应是“覆盖主要交互能力，显式身份与部分世界启动选项由配置文件/API 承担”。

---

## 5. 运转与展示评估（含美观）

### 做得好的

- 深色控制台配色统一（青/蓝/绿状态与阴/阳液徽标辨识清楚），字体层级、卡片圆角、状态 pill 一致性较好。
- 四区资源流动视图用 `→` 工序方向连接，Jar 身份、锁定状态、可用/预留液量一屏可见，直观贴合 V3 语义。
- 各页均有解释性副标题，明确区分 `WorldVersion / SessionRevision / SchedulerTick / CommitId / ExecutionHandle / StepCount`，这是很好的认知设计。
- 1440 宽下布局稳定；1024 与 390 宽实测 `scrollWidth <= innerWidth`，无横向溢出；窄屏侧栏转为横向滚动导航。
- 执行活动卡片、订单监视器（带可行性/新鲜度/Reason）、执行回放时间线体现了“计划是预测、事实是执行事件”的核心模型。

### 影响认知/观感的问题

1. **`2147483647` 出现在订单区两张视图**（总览区卡与流动视图），是当前最显眼的视觉/认知噪点；并且导出快照 JSON 里也会出现。
2. **总览页过长且重复**：固定四区卡片与四区流动视图相邻展示同一批数据（0 Jar 时尤其冗余），随后又叠执行活动、订单仓库、监视器、事件时间线、Workbench 卡片；首屏到订单操作区之间距离大。可合并两套四区视图，或把订单工作区上移/折叠次要区块。
3. **`Sealed · Healthy`** 与“世界运行中”并列时语义冲突感强。
4. **1024 宽度顶栏拥挤**：`World/Version/Session Rev/Scheduler Tick` 与右上按钮换行挤在 70px 内（截图可见），按钮文字「刷新快照」被拆行；可给 900–1150 区间加紧凑样式或隐藏次要元信息。
5. **API 页文本标签使用英文能力名**（`world.recreate` 等）对开发宿主合理，但普通操作者认知成本较高；至少诊断面板可见刷新应补齐。
6. **提交页名不副实**：标题与介绍写“Commit 与 Execution Event”，页面只有 Commit 列表；同时分页缺陷让人看不到最近提交。
7. 小问题：`/favicon.ico` 404（有一次浏览器日志出现 404）；未提供 favicon 无功能影响，可补一个内联/静态图标消除噪声。

---

## 6. 建议修复顺序

**P0（逻辑正确性，改动小）**
1. 修复提交页分页，展示最新记录并支持滚动/加载更多（`app.js:1196`）。
2. 修复配置文件导出把当前库存当初始库存（`app.js:1084-1085`），并同步补全 setup 表单的初始液量字段或固定导出真实 options。
3. 修复诊断面板不刷新（进入 API 页/手动刷新/周期刷新时拉取 `/api/diagnostics`）。
4. 世界 ID 变化时清理 `orderInstances[].executionHandle`。

**P1（认知与覆盖）**
5. 订单区容量显示为「无上限」；`Sealed · Healthy` 改为更直观文案。
6. 生产器快照结构化字段，移除形状文本逆解析（宿主层，不动 Core 契约）。
7. 总览合并/折叠重复四区视图；补 Execution Event 页面或重命名 Commit 页；未占槽位选择提示。
8. 批量入口上限与 UI 提示；考虑把 `V3SessionDispatcher` 与 `ResourceSupplyEngine` 拆分给外部宿主复用。

**P2（按需/契约变更）**
9. `V3ZoneSnapshot` 增加接受液性字段（需 ADR-0015 Minor 版本）；`InitialJars`/初始液 options 是否要在 UI 暴露由产品决定。
10. `styles.css` / `app.js` 可读性整理（可选）。

每一项修复都建议继续采用项目既有习惯：先在测试或可复现步中锁定（HTTP/反射/脚本），再改实现；涉及 Contracts 的改动走 ADR-0015，不混入内部修复。

---

## 7. 本次未验证边界

- 没有在真实带界面浏览器中人工点击所有表单与文件导入导出流程；配置导出缺陷与分页/诊断刷新问题是通过源码路径与实测 API 行为确认的。
- 未验证 Windows 真实桌面双击 `run.bat`（含打开浏览器窗口）的体验；已验证命令行非交互方式启动、就绪探测与页面服务。
- 未做长时间（>256 提交窗口）页面压测；分页与内存结论基于 `GetCommits` 实现语义和 DTO 结构推导。

---

## 8. P0 四项修复记录（2026-12-15 晚）

- **提交分页**：`loadCommits` 先读 `maxCount=1` 取 `lastCommitId`，再以 `afterCommitId = max(0, lastCommitId - 64)` 请求最新 64 条并倒序显示。实测 73 条提交时显示 `#73…#10`，共 64 条。
- **配置导出**：`V3SessionDispatcher` 随发布保存并暴露当前生效 `V3WorldOptions`（含重建失败不切换、`ResourceAcceptedLiquids` 空值归一为阴/阳默认）；`/api/state` 与 `/api/observations/executions` 返回 `worldOptions`。控制台移除本地猜测/回退；`buildWorldConfigDocument` 在缺失时明确报错。实测自定义世界（初始 Yang×2，当前库存 7）导出仍为 Yang×2。
- **诊断刷新**：进入 API 视图、顶栏刷新、运行推进/故障时重新请求 `/api/diagnostics`；失败只降级显示错误，不抛未处理异常。实测进入视图与刷新都会发起诊断请求。
- **旧执行句柄**：新增 `reconcileOrderHandles(world)`，按当前快照的 executions 句柄集合清理不存在的 `orderInstances[].executionHandle` 并持久化；实测伪造旧句柄在 `loadWorld` 后被清空。
- **验证**：新增 `WebConsoleContractTests`（4 项）+ `WebProjectionTests.HostStateExposesPublishedBootstrapOptionsAcrossRecreation`（1 项），测试先行先红后绿。Debug 构建 0 警告 0 错误、659 用例全绿（11.9s）；Release 构建 0 警告 0 错误、659 用例全绿（9.6s）。公开 API 仍为 `1.0.0-preview.23`。docs/07 已同步测试基线与 `worldOptions` 字段说明。

---

## 9. P1 修复记录（2026-12-15 晚）

按 §6 的 P1 清单第 5–8 项落实；Host 层内部改动，不改 Contracts/Runtime，公开 API 仍为 `1.0.0-preview.23`。

- **容量与状态文案**：`app.js` 增加 `capacityLabel`，`int.MaxValue` 哨兵显示「无上限」；总览区卡与流动视图容量均走该函数。健康标签改为「已启动 · 健康 / 开放装配 / 世界异常」，并加 `title` 说明启动装配已封存（Bootstrap 写入关闭，世界仍可执行命令）。
- **生产器结构化字段**：`SupplyProducerSnapshot` 增加 `Shape`（Liquid 生产器为 `null`）与 `Liquid` 枚举字段；`ResourceSupplyEngine` 内部来源账本改用结构化 `(Kind, Shape, Liquid)` 键，展示字符串仅在输出时生成。控制台生产器配置回填、配置文件导出改用 `p.shape` / `p.liquid`，删除 `split(" · ")`、`lastIndexOf(" / ")` 与 `liquidEnumFromLabel` 逆解析。测试覆盖含分隔符形状名 `甲 · 乙 / 丙` 的快照与账本端到端。
- **总览与 Commit/Workbench**：移除总览重复的「固定世界拓扑」卡片区（`#zones`），保留一套四区资源流动视图并把 Zone Version 并入容量行；Commit 页更名为「Commit 观察记录」并明确 Execution Event 在执行实例页查看；安装表单标注「已占用」槽位并禁用、只列空槽与未安装实例，无可安装组合时禁用提交并显示提示。
- **批量入口上限**：新增 `V3HostLimits` 单一来源并通过 `/api/meta` 的 `hostLimits` 发布：仿真周期 1–1000、Ticks 1–10000、MaxTicks 1–10000、预览批量 1–100 张订单；控制台同步校验并显示上限提示，监视器批量预览超过 100 张时按批自动分块请求。`run-until-idle` 上限由 100000 收到 10000。
- **Dispatcher 与供给引擎拆分**：经评估暂不拆分。`V3SessionDispatcher` 是 Web 宿主私有组合入口（串行化 + 演示供给引擎），外部宿主文档已明确只依赖 Runtime 并自行实现队列/供给；在没有第二个复用宿主前抽离只会扩大公开面。XML 注释与 docs/06 已明确该边界。
- **测试先行**：`WebConsoleContractTests` 增加 6 项、新增 `WebHostLimitTests`（4 项，含上限校验与分隔符形状的结构化回归）；先红后绿。
- **验证**：Debug 构建 0 警告 0 错误，669 用例全绿（13.6s）；Release 构建 0 警告 0 错误，669 用例全绿（10.0s）。实测 `run.bat --no-build --no-open --no-pause` 就绪，`/api/meta` 返回 `hostLimits`，越界 `cycles/1001`、`run-until-idle 10001`、101 条 `preview-batch` 均 400；无头 Edge 渲染总览出现「已启动 · 健康」、订单区「无上限」、四区单套流动视图与上限/槽位提示，无 JS 异常。docs/06、07 与测试基线（647 方法 / 669 用例）已同步。

---

## 10. P2 修复记录（2026-12-15 晚）

按 §6 的 P2 清单第 9–10 项落实；契约变更走 ADR-0015 并新增 ADR-0024。

- **区接受液性进入公开快照（ADMIN-01/ADR-0024）**：`V3ZoneSnapshot` 末尾新增可选 `AcceptedLiquids`（`IReadOnlyList<V3Liquid>`）；Runtime 实时投影（`CaptureZone`）与提交投影（`CaptureCommitZone`）都填充该字段，订单区为空列表、工作台区来自已安装工作台或区默认集合。`V3ApiVersion.Version` 由 `1.0.0-preview.23` 推进到 `1.0.0-preview.24`（Minor 新增字段），`ApiPublicSurfaceTests` 属性快照与版本断言、`HostMovementChannelTests` 版本断言同步更新。`V3CommitSnapshotCache.ZoneKey` 无需扩键（区版本/工作台/槽位代次已覆盖变更来源）。
- **控制台使用快照约束 + 初始散装液 UI**：总览四区流动视图、`当前资源区约束` 与 Workbench 卡片显示 `zone.acceptedLiquids`（仅旧宿主缺少字段时回退 `worldOptions`）；启动配置表单新增「初始散装液性 / 初始散装液量」（默认对齐演示配置阴液 6），前端校验 `0..resourceLiquidCapacity` 且数量 > 0 时液性被资源区接受；世界 ID 变化时用宿主发布 `worldOptions` 同步启动表单，不覆盖同世界未提交编辑。`InitialJars` 产品决策为保持 API/重放输入，不进入表单。
- **静态资源可读性**：`styles.css` 从压缩长行展开为 2479 行可读规则（语义不变，补充 `.flow-accepted` 样式，未删除旧类）；`app.js` 增加 16 处顶层分节注释，保持单文件与既有绑定；未引入构建工具或框架，完整模块拆分暂缓。
- **测试先行**：新增 `ZoneAcceptedLiquidsSnapshotTests`（2 项，实时/提交区快照四区接受液性）、`WebConsoleContractTests` 增加 1 项（启动表单字段/快照来源/表单同步）；先红后绿。
- **验证**：Debug/Release 构建 0 警告 0 错误，**672 用例全绿**（Debug 13.8s / Release 9.5s）；实测 `/api/meta` 返回 `1.0.0-preview.24`，`/api/state` 返回四区 `acceptedLiquids`（Resource/Main/Secondary 阴/阳，Order 空），无头 Edge 渲染总览显示各区「接受液性」与工作台 Accept 信息、样式与格式化前截图一致，无 JS 异常；docs/01、05、06、07、ADR-0010/0015/README、ADR-0024 与测试基线（650 方法 / 672 用例）已同步。
