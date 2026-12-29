# ATB Next Host 转录与回放责任矩阵

> 本文只描述当前 `atb-demo/next` 已能从代码确认的职责边界。它不是数据库事务日志，也不承诺任意进程崩溃后的恢复。
> 代码基线：`atb/code-review-hardening`。具体状态与待办以同目录的《ATB Next 项目修复与清理总台账》为准。

## 1. 当前数据通道

| 数据/机制 | 权威所有者 | 输入范围与内容 | 可见性/敏感性 | 持久化、版本与恢复边界 |
|---|---|---|---|---|
| Kernel ReplayLog | `KernelMatch` | 初始 UnitSeed/技能、规则集/战场/阶段图/可见性配置、已接受 Kernel 命令、最终摘要 | 权威内部数据，包含隐藏单位、技能和装备事实；不得直接作为客户端投影 | 随 KernelMatch 会话存在；可用于确定性重建和摘要核对；不包含 Host 库存命令、概念选择或完整 Host 状态 |
| Authority ProjectedEvent / ProjectedReplay | `AuthorityProjector` | 从 Kernel 与 Authority 事实按 ViewerScope 投影初始视图、事件流和最终视图 | 按 Public、Owner、AuthorityOnly 字段声明过滤；Owner 只见所属单位私有事实；每个观察者有独立连续序号 | 会话内投影；可从权威会话回放重建；不是完整权威事件账本，不能反向重建隐藏状态 |
| HostTranscript | `LocalDuelService` 持有的 `HostTranscript` | 已接受的准备、概念、角色转移/档案更新、武器/防具/技能个体创建/更新/删除、战斗意图和热座交接；当前不记录角色个体创建 | 完整 Host 操作载荷可能包含 Profile、技能个体与库存私有信息；属于有权限的会话工件，不是观战数据 | 内存操作列表；通过 Session Export API 显式导出；Host 不自动落盘；用于候选会话重建，不是持久化库存审计日志 |
| HostTranscript DTO | Contracts / Host API | 格式/API/内容版本与哈希、seed、hot-seat 模式、操作序列、最终 Kernel digest | 与 HostTranscript 同级的私有输入工件；导出者/导入者必须有会话权限 | 由调用方保存和归档；当前要求精确匹配 API 与内容版本；不提供历史格式自动迁移 |
| HostReadOnlyReplayExporter 输出 | `HostReadOnlyReplayExporter` | 调用 `AuthoritySession.ExportProjectedReplay(viewer)`，附加规则/准备协议上下文 | 严格按请求的 ViewerScope；不导出 Kernel ReplayLog，不混入 HostTranscript 操作载荷 | 只读导出视图；不负责持久化；不是完整会话恢复输入 |
| CharacterDomain.Events | 每个 `CharacterDomain` 实例 | 资源域内模块、订单、生产、资源变化、冻结和跨域转移事件；可关联 CauseEventId | 资源域/拥有者私有事实；不能把其他角色资源域或隐藏数据直接拼进公共投影 | 随资源域实例存在；供 Authority 生成相应拥有者视图；不是整场战斗或 Host 命令历史 |
| ResourceWorld ExecutionEventStream | 单次 `Execution` | 执行阶段、步骤检查、资源观察和执行过程事件 | 资源执行过程观察；是否对 Host 暴露由上层拥有者视图决定，不是公共战斗事件源 | 单次 Execution 内从 1 编号；内存观察流；观察者异常单独记录，不改变发布结果；不是持久化事件源或世界提交账本 |
| World CommitEnvelope / WorldCommitRecord | `World` / `WorldCommitLedger` | 一次成功 Primitive Transition 的提交身份、业务事实、变化区/队列/通道及提交后版本 | 世界内部提交账目；不能等同于玩家可见事件流 | WorldIncarnationId 内 CommitId 单调递增；只保留最近 256 个 envelope，并另存 Last；不保存旧值、不提供回滚/自动恢复，也不是无限历史日志 |
| World CommitFaultRecord | `World` / `WorldCommitLedger` | Validate、Apply、Publish 等阶段的故障位置、异常、事实/参与者/Primitive 进度 | 内部故障诊断，不是普通业务成功事件 | 独立于成功提交记录；RequiresRecovery=true；故障世界拒绝普通后续提交；不承诺自动回滚，必须由独立恢复流程处理 |
| WorldResourceSnapshot | `WorldResourceSnapshotCache` / `World` | 一次成功提交后的当前资源区、工作台和版本快照 | 依拥有者资源域投影规则提供，不是公开回放 | 表示当前提交后状态，不支持按全局事件序号查询历史；WorldVersion 是提交后版本，不是时间戳 |
| PlayerCharacterCollectionStore archive | Host 库存 Store | 角色、席位技能库存、装配、武器与防具个体及 Profile | 玩家私有库存数据 | 原子档案替换；独占档案写锁控制写入；是库存快照，不包含完整战斗状态或 Host 命令顺序 |

**编号不可互换：** Kernel/Authority 的观察者序号、单次 Execution 的 `ExecutionEvent.Sequence`、World 的 `CommitId`、提交后的 `WorldVersion` 和角色资源域 `GlobalTick` 属于不同坐标。`CommitId` 只在同一 `WorldIncarnationId` 内有意义；`WorldVersion` 不是时间戳；Execution 序号在每次 Execution 内重新开始。

**责任区分：** Kernel ReplayLog 是战斗确定性重建输入；Authority ProjectedReplay 是观察者过滤后的只读视图；HostTranscript 是可回放的 Host 命令转录子集；库存 archive 是玩家库存当前快照；ResourceWorld ExecutionEvent 是执行过程观察；WorldCommitLedger 是有界提交/故障账目。它们不能互相替代，也没有共同的全局提交序号。

## 2. 回放导入的实际提交顺序

1. 校验 transcript format、API version、content version/hash、hot-seat 模式及 Operations 非空。
2. 创建独立候选 LocalDuelService；候选库存写入先被抑制。
3. 在候选库存上逆序恢复转录开始前的库存状态。
4. 按原序调用候选 Host 用例入口重放每个操作；转录期间禁止重复记录。
5. 导出候选 Authority replay digest，并与输入 transcript digest 精确比较。
6. 在候选仍隔离时先物化最终 HostState 响应，并预先复制输入操作和构建新的 Transcript 操作列表。
7. 摘要和响应均验证成功后，候选库存恢复持久化能力；档案写入成功后才接管活动会话、准备状态和 Store 所有权。
8. 接管后仅执行预先构建的 Transcript 列表引用替换，避免在提交之后再分配/枚举外部输入。
9. 候选失败时由候选对象释放资源；活动会话和活动库存不应被部分替换。

这条路径是“候选重建 + 摘要验证 + 接管”，不是把 Transcript 直接反序列化为权威状态。

## 3. 当前已明确的安全边界

- 活动会话的状态访问由 `LocalDuelService._gate` 串行保护。
- 回放操作通过 `IHostReplayTarget` 窄接口访问；接口不由公开服务实现，具体适配器为私有嵌套类型。
- 候选回放库存与活动库存隔离；逆向库存恢复只作用于候选 Store。
- 未知操作、缺失必要字段、阶段不匹配或摘要不一致会拒绝导入。
- 档案写锁保护跨进程写入；未取得写锁的 Store 保留档案并进入只读保护状态。
- 档案写入失败时，库存操作通过快照/回滚恢复内存状态；已提交会话的旧资源释放错误只记录日志，不应反向报告新会话接管失败。
- 回放导入的响应投影和 Transcript 输入快照均在候选会话接管前完成；接管后只做预先构建列表的引用替换，避免“请求报错但活动会话已被替换”的常规异常窗口。
- CharacterDomain 的跨域资源转移明确允许部分提交：Faulted 保留已完成子步骤，并冻结双方资源域；它不是库存档案事务，也不是 HostTranscript 的逆向回滚操作。

## 4. 仍未解决的责任缺口

- [ ] HostTranscript 目前是内存转录，尚无与库存档案原子提交的持久命令收据。
- [ ] 当前没有 `collection.character.create` 操作：角色创建后的个体由库存档案提供给候选回放，因而在回放视角中可能早于原始创建命令出现。需决定角色创建是否属于转录时间线；若属于，应补充创建快照、逆向删除和正向重放。
- [ ] HTTP 写请求没有稳定 CommandId；响应丢失后的重试可能再次进入命令处理，Revision 只能阻止部分旧请求，不能代替幂等收据。
- [ ] Transcript 导出由调用方负责保存；没有自动滚动归档、保留策略或损坏恢复流程。
- [ ] 库存档案是当前快照；HostTranscript 是命令序列；二者没有共同的提交序号或崩溃恢复日志。
- [ ] CharacterDomain.Events 的保留范围、快照包含策略、对外投影和长期持久化契约仍需逐层核对。
- [ ] Kernel replay digest 验证的是战斗确定性结果；需明确哪些 Host 外围状态（库存、概念、交接、显示元数据）由 transcript 负责校验，哪些不属于 digest。
- [ ] 内容版本或 API 版本变化时当前导入会拒绝；尚未建立历史 Transcript 的显式迁移/兼容策略。
- [x] 对导入响应投影失败做故障注入，确认接管回调未执行。
- [ ] 对导入流程做进程级故障注入：在候选回放、摘要匹配、档案写入、会话接管各边界中断进程，验证下次启动看到的档案与活动状态语义。

## 5. 相关代码

- `AtbDuel.Host/HostTranscript.cs`
- `AtbDuel.Host/UseCases/LocalDuelReplayUseCases.cs`
- `AtbDuel.Host/UseCases/LocalDuelTranscriptReplayer.cs`
- `AtbDuel.Host/HostCollectionTranscriptRewinder.cs`
- `AtbDuel.Host/LocalDuelService.cs`
- `AtbDuel.Host/PlayerCharacterCollectionStore.cs`
- `AtbDuel.Characters/Domain/CharacterDomain.cs`
- `AtbDuel.Host/HostApiEndpoints.cs`
- `AtbDuel.Host/CharacterCollectionArchiveLock.cs`

## 6. 测试定位

- `TranscriptReplayerTests`：回放窄接口封装与非法操作索引。
- `HostWriteFaultInjectionTests`：档案写入失败、跨层状态回滚和候选会话隔离。
- `CharacterCollectionArchiveLockTests`：独占锁、同进程持有者、崩溃遗留空锁文件和只读保护。
- `LocalDuelLoopLifecycleTests`：Host 生命周期与循环服务行为。
- 以上测试通过不等于已验证操作系统级进程崩溃一致性；该项仍需独立故障注入。
