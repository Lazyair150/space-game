# ATB Next Host 转录与回放责任矩阵

> 本文只描述当前 `atb-demo/next` 已能从代码确认的职责边界。它不是数据库事务日志，也不承诺任意进程崩溃后的恢复。
> 代码基线：`atb/code-review-hardening`。具体状态与待办以同目录的《ATB Next 项目修复与清理总台账》为准。

## 1. 当前数据通道

| 数据/机制 | 当前所有者 | 输入与记录内容 | 持久化/生命周期 | 能力与边界 |
|---|---|---|---|---|
| Kernel ReplayLog / Authority replay digest | Authority / Kernel 会话 | 已接受的战斗意图、计划和确定性战斗状态 | 会话内；导出 digest 用于最终一致性校验 | 能验证回放后的战斗摘要，不等于完整 Host 库存审计 |
| HostTranscript | `LocalDuelService` 持有的 `HostTranscript` | 已接受的准备、概念、角色/装备/技能库存命令、战斗意图、热座交接 | 内存列表；通过 Session Export API 显式导出 DTO | 是 Host 命令转录，不是自动落盘的持久审计日志 |
| HostTranscript DTO | Contracts / Host API | 格式版本、API 版本、内容版本与哈希、seed、hot-seat 模式、操作序列、最终 digest | 由调用方导出/保存/导入；Host 本身不替用户归档导出文件 | 提供可验证的跨会话回放输入；当前要求精确匹配 API 与内容 |
| HostCollectionTranscriptRewinder | Host 回放用例 | 逆序撤销转录中能恢复起点的库存变化 | 仅在隔离的候选 Store 上执行 | 只负责库存逆向还原，不创建会话、不执行正向命令、不触碰活动 Store |
| LocalDuelTranscriptReplayer | Host 回放用例 | 经窄接口读取候选准备会话、库存和命令端口 | 仅候选会话生命周期内 | 通过 Host 用例入口重放；未知命令或无效字段带操作序号失败 |
| CharacterDomain.Events | 每个 CharacterDomain 实例 | 资源域内模块、订单、资源变化、冻结、跨域转移等领域事件；支持关联 Kernel CauseEventId | 随 CharacterDomain 实例存在；不是 HostTranscript 的库存命令列表 | 用于描述资源域内部发生的事实；不能单独代表整场战斗或完整 Host 命令历史 |
| PlayerCharacterCollectionStore archive | Host 库存 Store | 角色、席位技能库存、装配、武器与防具个体及 Profile | 原子档案替换；独占档案写锁控制写入 | 是玩家可编辑库存的持久化快照，不包含完整战斗状态与 Host 命令顺序 |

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
