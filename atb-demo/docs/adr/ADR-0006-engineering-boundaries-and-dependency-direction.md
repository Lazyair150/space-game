# ADR-0006 重建工程边界与依赖方向

- 编号：ADR-0006
- 状态：已接受
- 接受：2026-12-16（用户确认接受，DG1 关闭）
- 日期：2026-12-16
- 相关决策项：07 §7.2、§7.3；08 §4、§5
- 上游/依据：`07` §3.3、§7.2–§7.4；`03` §3.1；`08` §4.1
- 影响面：文档（工程/测试规范）、契约（分层）、工程（新解决方案）、测试（依赖方向/公开面）
- 替代/被替代：无

## 1. 背景与问题

`07` 判定旧原型的单层单位模型、动作硬编码、单进程本地权威与简单 viewer 过滤不能作为目标基底，
并建议了新的工程边界，但明确“名称与拆分待 ADR”。需要先固定依赖方向与职责，才能开始 R1 骨架与自动化构建。

## 2. 决策（提案）

1. 目标系统采用新解决方案，工程职责与依赖方向固定如下（〔建议〕名称，待评审确认）：
   - `AtbDuel.Kernel`：纯规则内核（回合/世界 tick、状态、行动/效果管线、结算、不变量、确定性、规则事件）；**零项目依赖、无 IO、无 v3、无传输**。
   - `AtbDuel.Contracts`：版本化公共契约（意图、快照、事件、投影、错误、回放 DTO）；零项目依赖。
   - `AtbDuel.Characters`：角色核心/卡面、角色域端口、模块定义/实例/装配关系的领域层；不引用传输与 Web。
   - `AtbDuel.V3Integration`：角色域背后的 v3 适配（生产引擎、监视刷新、订单宏执行器），隔离 v3 细节；只被 Characters/组合层引用，不泄漏到 Kernel/Contracts。
   - `AtbDuel.Content`：内容定义、校验、注册表（形状/液性/角色卡/模块模板/订单库/规则集参数）。
   - `AtbDuel.Authority`：权威对局运行时（参与者/控制器绑定、指令验证与排序、时钟与窗口调度、投影分发、回放/重连）。
   - `AtbDuel.Transport.*`（Local/Online）：传输适配，可替换；不持有规则状态。
   - `AtbDuel.Web` / `AtbDuel.Client`：宿主与展示；客户端不持有权威状态、不实现规则计算。
   - `tools/AtbDuel.ContentTool`：内容校验/配平/枚举；测试工程按边界拆分。
2. 依赖方向（必须）：
   - Kernel 不引用 Characters/V3Integration/Content/Authority/Transport/Web；
   - Contracts 不引用任何项目；Characters 通过端口与 Kernel 交互，不引用传输/Web；
   - Authority 组合 Kernel + Characters + Contracts 等，并对外只经版本化契约；
   - Web/Client 不引用 Kernel/V3Integration；V3Integration 不得被 Kernel 或 Contracts 引用。
3. 扩展点与缺失态按 08 §4.1 分层：L0 不变量/协议由测试锁定；L1 策略端口须有默认实现 + 可替换实现 + 缺失态；L2 内容参数版本化；L3 玩法规则必须走 ADR + 规则文档 + 契约版本 + 测试先行。
4. 新工程从 R1 起建立自动化构建与质量门（见 `verify.bat` / `scripts/check-governance.py`），阶段出口不得以“本地能跑”代替自动化结果。

## 3. 未决与边界

- 具体工程名、是否合并部分小工程、是否使用单解决方案多项目，可在 R1.1 骨架评审时微调；**依赖方向与职责边界**不得放宽。
- 性能预算与缓存/合批机制（Q6）待定；不得提前引入跨层镜像缓存。
- 本 ADR 不决定联机协议与部署拓扑（Q9）。

## 4. 替代方案与取舍

- **在旧 `AtbDuel.Core`/`Contracts` 上就地扩展**：会继承单层单位模型与封闭动作枚举，已被 `07` §3.3 排除，放弃。
- **一个万能 Core 工程装下内核+角色+v3**：破坏可测试边界与 v3 隔离，放弃；若初期工程过多，可先建 Kernel/Contracts/Characters/V3Integration 四个必要边界，其余按阶段加入，但不得反向依赖。

## 5. 影响与迁移

- 新项目路径可在 R1.1 确定，需与旧原型目录清晰区分（原型冻结于 `atb-demo/src`，不移动旧文件）。
- 架构测试/公开面快照在 R1.1 即建立；`08` §5.4 R1.1 的交付物与验收判据按本 ADR 执行。

## 6. 验证与验收

- 自动化架构测试：禁止的 ProjectReference 不存在（Kernel 零引用、Contracts 零引用、Web 不引用 Kernel/V3Integration、V3Integration 不被 Kernel/Contracts 引用）。
- 公开面快照测试：各契约/运行时工程的公开类型与成员受锁定。
- 依赖图检查在 `verify.bat` 中可重复执行；阶段出口记录实际命令与结果。

## 7. 注册注记（非新决策）

- 2026-12-18（用户批准 `27` §7 下一步后）：新增宿主工程 `AtbDuel.Host`，承担 §2 所列宿主/展示职责；其 `ProjectReference` 仅 `Contracts`/`Authority`/`Characters`，不引用 `Kernel`/`V3Integration`/`Transport`，不持有规则状态或触碰 v3。新增测试工程 `AtbDuel.Host.Tests`（引用 `Host`/`Contracts`）。架构白名单、`slnx`、`verify.bat` 与 `09` 台账已同步；§2 的依赖方向与职责边界未放宽。

