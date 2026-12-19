# 02 atb-demo 事实基线：用 v3 的 ATB 对战系统

> 依据：`atb-demo/docs/README.md`、`01`–`28`、`docs/adr/ADR-0001..0006`、`docs/09-决策台账.md`，并对照 `atb-demo/src`、`atb-demo/next/src` 代码实测。
> 该项目的文档体系本身就是一条带日期的决策时间线：`README` 的"当前状态"段与 `09` 台账 §6/§7 是最可靠的进度入口。

## 1. 两条工程线（别混）

| 线 | 解决方案 | 定位 | 现状 |
|---|---|---|---|
| 原型线 | `AtbDuel.slnx`（`src/AtbDuel.Core/Contracts/Runtime/Web`、`tools/`、`tests/`） | M0–M5 的验证原型，**冻结为规则回归资产，不作为目标架构基底**（`07` §3.3） | 79 用例持续全绿、源码/契约/内容不动；契约 `1.0.0-preview.1` 冻结 |
| 重建线 | `next/AtbDuel.Next.slnx` | 按 `07` 审计方向重建的目标系统主体（R0–R5 + V3C + Host） | R0–R4 归档、R5 延后；契约 `0.1.0-preview.1` 独立起算，与旧版不兼容 |

原始材料（4 份 docx/html）保持不动；`docs/01` 还原意图、`docs/02` 是规则契约 v1.0（与内容数值分离），`docs/07` 是"为什么不能在原型上继续叠加"的核心审计。

## 2. 底层逻辑：从 `07` 审计立起来的原则

### 实体与职责（目标系统总图的骨架）
- **角色核心** = 公开固定属性（单一液性、单一默认形状、资源区初始容量、HP、BaseTick、可用武器类别）。形状木火土金水只是语义标签，不过度延伸（Q1）。
- **角色域（Character Domain）** = 每个单位私有的 v3 世界壳 + 模块实例（生产器/工作台/订单）+ 生产运行 + 监视读数 + 订单宏执行器。**不知道 ATB 回合/位置/HP**。
- **Battle World（内核）** = 回合/全局 tick/读条/行动锁/伤害死亡/胜负；**不拥有角色域内部资源、不直接调用 v3**。
- **权威（Authority）** = 唯一意图入口、时钟调度、按视角投影分发、重连/回放；**不定义玩法规则**。
- **控制器**（Local/RemoteHuman/AI/Scripted）= "看合法投影 → 产出意图"同一接口；AI 默认只看合法投影，窥视须显式配置并留审计。
- **模块/装配关系** = 模块个体独立可装配；**装配变化是配置变更事实，不是游戏动作、不占行动/锁**（ADR-0003），但必须进入对战状态/事件/回放。

### 事实四分类（ADR-0004，反硬编码红线）
① 状态事实（单所有者持有）/ ② 机制结果事实（结构化事件、可重放）/ ③ 派生读数（可丢弃重算、带版本戳）/ ④ 涌现事实（节奏、取舍、信息优势、克制——**禁止写成规则状态**）。
允许写死：不变量；不允许写死：平衡答案、胜率倾向、策略优先级。未完成模块走显式缺失态，不写临时伪规则。

### 双时钟（ADR-0001）
- ATB 统一世界 tick 是**唯一经济时钟**；角色读条进度是该坐标上的投影，不存在按角色独立跳动的第二时钟。
- **v3 调度 tick 只存在于订单行动宏内部**，不向快照/回放暴露为时间事实。
- 已确认的口径（DG1/Q7）：回合开始锁定读条目标 = BaseTick + 主武器修正；行动窗口暂停世界；回合内不改条；回合切换重置。
- 后续实测修正：内核 `WorldTick` 回合内重置，跨回合累计全局 tick 由权威层维护并驱动角色域生产/刷新（DG4 确认，字段名不变）——**新代码把 WorldTick 当全局 tick 就会错**（`27` §3.2）。

## 3. 重建线分层（`next/`，依赖方向由架构测试强制）

```
AtbDuel.Kernel        零工程引用、零公开类型；时间轴/行动效果管线/确定性回放/能力门控/装配分区
AtbDuel.Contracts     版本化公开 DTO/意图/投影/回放；公开面快照锁定
AtbDuel.Characters    角色核心/角色域/模块实例/装配/订单宏/内容模型 v2
AtbDuel.V3Integration 唯一引用 v3 的生产侧适配：V3DomainBackend + 版本兼容门禁
AtbDuel.Transport     协议信封 + 进程内确定性 Hub（非真实网络）
AtbDuel.Authority     唯一意图入口 AuthoritySession + 控制器/AI/窥视审计 + 单点投影 + 传输网关 + 遥测
AtbDuel.Host          最小单机表现宿主（Host-1，仅消费投影与意图）
tools/ContentTool     validate/balance/enumerate
```
`DependencyDirectionTests.cs` 实测白名单逐项登记了上述工程及其允许引用；`Kernel_exposes_no_public_types` 与 `Kernel_and_contracts_do_not_reference_characters_or_v3` 均为真。外部引用仅允许 `JarSystem.V3.*`。

## 4. 关键机制（R1–R4 已落地并实测）

- **确定性基线**：SplitMix64 种子 RNG；命令日志只记已接受命令；回放导出/重建校验规则集+配置摘要+逐命令+终局摘要（SHA-256，不依赖时间/线程/枚举顺序）。原型 golden trace（65 tick/24 行动/24 就绪选择）逐命令对照，未解释规则差异 0。
- **行动管线**：`ActionRegistry` 四基线动作（swap/switch/attack/skill）+ 可扩展注册；预览用状态克隆不耗 RNG；执行期逐步复核、失效跳过；统一拒绝码。订单行动 `combat.order` 后补入，占交战锁、无目标、不绑武器。
- **能力/模块缺失态**：不可变 `CapabilityRegistry`/`ModuleKindRegistry`，三/四态可用性；行动门控优先级 `UnknownAction → CapabilityUnavailable → ModuleUnavailable → LockAlreadyUsed → 合法性`；缺失步骤不生效、整份计划原子拒绝。
- **订单行动与读数令牌**（R3）：`ReadoutStamp.Token`，提交时权威复核；过期/失配结构化拒绝且不泄漏细节；`IOrderLifecyclePolicy` 默认无状态；8 终局；失败/阻塞/取消不回滚。
- **权威与信息公平**（R4）：`AuthoritySession.SubmitIntent` 唯一入口（15 拒绝码、幂等重放/冲突、公开修订、暂停/恢复）；`AuthorityProjector` 单点过滤，每视角连续 `1..N` 事件流，隐藏事件不占序号；逐视角泄漏扫描、隐藏配置不可区分、揭示单调、投影回放与实时视图一致。
- **传输网关**：协议版本/令牌单绑定/玩家只提交己方意图/篡改越权拒绝/心跳；断线 Resync 增量一致、观战只读。**进程内实现，不是真实网络**（DG4/Q9 明确首版基础）。

## 5. 当前主线：V3C 兼容 + 最小单机宿主（`26`/`28`）

### v3 兼容门禁与差分（重点）
- `V3IntegrationCompatibility` 显式锁定 `SupportedV3ApiVersion = "1.0.0-preview.24"`（`V3IntegrationCompatibility.cs:12` 实测）；`V3DomainBackend` 构造时校验，不匹配即抛错。v3 升级必须先评审、更新 pin、重跑两轮差分。
- 语义对齐修正：内容校验新增 `order.liquid.mixed`（`ContentValidation.cs:222` 实测），基础包升 `2.0.1`、12 张订单全单液性；`ExecuteOrder` 对 `Blocked`/`LimitReached` 统一 `AbortExecution` 清理锁/预留/队列，不泄漏到下一订单。
- 直接差分测试 `AtbDuel.V3Compatibility.Tests` 共 14 项（首轮 7 + 第二轮 7），对照适配层与直接 `V3WorldSession`：A 路线直交/Fill、B 路线双工作台（缺 Secondary 两边都不可行）、Reshape/Drain、不可行纯读、两步宿主转移（每边界 FIFO 每 tick 只处理队首）、锁/预留占位与终态清零、混合液性双向拒绝、线程亲和。
- 兼容矩阵（`28` §2.3）：✅ 已验证 12 项；⚠ 直接 v3 已钉住但角色域未暴露（锁/预留占位、两步转移）；⏳ 未覆盖 `RemoveJar`/`RemoveLiquid`、`GetExecutionEvents` 细粒度事件（无消费者，按需再补）。

### 最小单机表现宿主 Host-1
- `next/src/AtbDuel.Host`（Web SDK 最小页面）只引用 Contracts/Authority/Characters，**不引用 Kernel/V3Integration/Transport**，不含规则判定、不碰 v3。
- `LocalDuelLoop` 专用线程创建并独占会话；HTTP 请求只入队等待，**从不在请求线程触碰 v3**——这是对 v3 线程亲和的直接妥协，也是未来"每对局单执行器"的参考。
- 夹具 1v1（P0 真人 vs P1 基线 AI），仅消费投影与意图；`AtbDuel.Host.Tests` 2 项 HTTP 黑盒验收（完整对局同种子一致 / 非法意图结构化拒绝 + 新局重置）。`docs/assets/host-ui.png` 为无头 Edge 截图。
- 明确不含：热座切换、PvE 装配来源/存档、难度、匹配/账号、真实网络、会话持久化。

## 6. 决策门与进度（`09` 台账，代码/实测一致）

| 门 | 状态 |
|---|---|
| DG1（版本起点 Q12 + Q7 细则） | 已关闭 2026-12-16 |
| DG2（Q11 最低集 + Q8 默认冻结） | 已关闭 2026-12-17 |
| DG3（Q6/Q4/Q5 默认 + R2/R3 归档） | 已关闭 2026-12-17 |
| DG4（投影默认口径/全局 tick/Q9 首版/Q10/Q11） | 已关闭 2026-12-18 |
| DG5（Q5 收益映射、Q10 难度数值、最终配平） | **暂缓**（数值属主框架完成后的阶段） |

R5 延后不归档（`25` 不作为发布承诺）；R5 资产（内容模型 v2、`base.v2.json`、ContentTool v2、Telemetry、Scale 测试）原地保留为结构基线，**不得把其中数值当玩法定稿**。
