# 实时循环与 Tick 边界

状态：宿主设计规范 v1.1（2026-12-07）

## 1. 时间概念必须分开

| 概念 | 含义 | 所属 |
|---|---|---|
| Render Frame | 浏览器绘制帧 | Presentation |
| Simulation Delta | 本次宿主模拟经过的秒数 | FPS Host |
| Host Tick | FPS 以固定步长处理输入/世界外部事件的业务刻度 | FPS Host |
| V3 Scheduler Tick | 调用 V3 Scheduler 推进协调的一轮 | V3 Core |
| Execution Step | 一个执行实例推进的过程步骤 | V3 Core |
| Domain Event | V3 世界中发生的领域事实 | V3 Core |
| Logical Cost | V3 模型用于比较动作代价的逻辑量 | V3 Core |
| Wall Clock | 操作系统/浏览器现实时间 | Host |

这些概念不允许互相冒充。FPS 的 10 Hz Host Tick 不意味着 V3 的 Cost=1，也不意味着一次 Scheduler Tick 必定发生一个领域事件。

## 2. 当前实现事实

当前 game.js 通过约 0.1 秒累积器调用 POST /api/tick；只有 `isLaunched=true` 时 GameSession.Tick 才推进 Host Tick 与 WorldScheduler。新会话处于战前 staging，Tick 请求不推进世界；确认出战后每个 Host Tick 推进一次 WorldScheduler，资源生产按 20 Host Tick 周期执行。渲染帧、玩家移动、敌人更新和 V3 推进目前处在同一个前端 update 流程中。

这是一种原型实现。未来应拆分渲染与固定模拟更新，并避免 API 请求未完成时丢弃/重叠推进。

## 3. 目标循环

建议采用固定步长累积器：

- Render Frame：尽可能平滑绘制，不推进领域状态。
- FPS Simulation Step：固定步长更新玩家、敌人、弹丸、冷却、输入缓冲。
- Host World Step：在明确的固定频率下提交外部世界事实，并显式推进 V3。
- Presentation：消费最新快照与领域事件，绘制状态。

必须定义：
- 最大积压时间；
- 单帧最多补进几个模拟步；
- 浏览器后台标签页暂停/恢复策略；
- API 请求未完成时的背压；
- 网络延迟和失败重试；
- reset 后旧响应如何丢弃；
- 会话版本和请求顺序如何保护。

## 4. V3 推进责任

V3 Core 不启动线程、不读取墙钟、不主动运行。宿主决定何时调用推进方法。

一次宿主推进调用应有清晰的线性化边界：外部资源命令是在 Scheduler Tick 之前还是之后，必须固定并测试。不能因代码调用顺序偶然变化而改变世界结果。

建议每个 Host Tick 按以下阶段设计（最终顺序须以 V3 API 契约为准）：

1. 采集并规范化玩家输入；
2. 处理已确认的外部世界命令；
3. 处理周期性外部事件；
4. 调用 V3 一次显式推进；
5. 获取权威快照和新增观察事实；
6. 将领域事实投影为表现事件；
7. 更新 UI。

若外部事件与 V3 Scheduler 同一 Tick 发生，必须有明确先后语义和测试。

## 5. 玩家动作与 V3 执行

玩家移动、射击、装填和技能请求有不同的时间属性：
- 纯视觉动作可由 FPS 固定模拟步推进；
- 影响 V3 资源或领域状态的动作必须转换成 V3 命令；
- 技能请求在 V3 接受并创建 Execution 前不得表现为已释放；
- 技能效果必须由与 Delivered 事实关联的宿主投影触发；
- 失败或中止不得产生成功效果。

如果未来引入“角色能力 K 决定每个系统 Tick 可推进多少动作进度”，它是新的领域语义，需要独立规范，不应简单在 FPS 的 dt 上乘一个系数。应定义参与者进度状态、动作目标、进度累计、Tick 提交、事件达成和失败边界。

## 6. 确定性

可测试的部分应避免未播种随机。敌人生成、资源生成和战斗随机若影响领域结果，需由宿主提供可复现种子或显式输入。随机视觉粒子不必进入 V3。

同一初始快照、同一命令序列和同一 Tick 序列，应得到相同 V3 结果。若 FPS 敌人位置影响订单目标或资源状态，也必须纳入可复现测试。

## 7. 测试

- 固定 Tick 序列可复现；
- 无 delta 的渲染帧不推进 V3；
- 外部资源事件与 Scheduler 推进顺序固定；
- 浏览器后台暂停/恢复不产生无界补帧；
- API 请求不重叠，不发生旧响应覆盖新状态；
- reset 后旧 session 请求被拒绝或丢弃；
- Delivered 之前不释放技能；
- Abort/Failed 不释放技能；
- 同一提交事实只映射一次表现效果。
## 8. 世界时间与历史观察必须分离

世界时间是向前的。FPS 的 Host Tick、V3 Scheduler Tick、World CommitId 和 WorldVersion 各自有自己的含义，不能用“回放上一帧”表达世界倒退。

- Host Tick 由 FPS 主循环按既定顺序推进；不因打开时间线、选择旧记录或自动播放而减少。
- 每次 V3 World Commit 的 CommitId 在同一个 WorldId 内单调递增；WorldVersion 表示提交后的世界版本，不是 Tick。
- V3 的 `World.ObserveCommits` 在提交完成后发布只读事实与快照。FPS 可以保存这些快照用于验证过程准确性。
- 时间线的上一步/下一步/自动播放只移动 UI 观察游标；不得调用 `World.Reset`、`Scheduler.Tick`、恢复资源快照或重建 Execution。
- “返回当前状态”只结束历史观察并显示当前权威 World；它不是从历史快照恢复游戏。
- 当玩家正在观察旧帧时，游戏世界仍按正常顺序向前推进；旧帧不得作为后续命令的写入基准。
- World 被重置或新建时，WorldId 改变；旧 World 的 CommitId 不得与新 World 混排为同一连续序列。

回访的用途是核对“每个提交发生后，世界究竟变成什么状态”，不是让玩家倒流时间。


## 7. 战前 staging 的推进边界（2026-12-07）

- staging 阶段允许读取角色/功法/技能构筑数据，但不得推进 Host Tick、Scheduler Tick、资源生产或持续效果。
- `POST /api/tick` 在未确认出战时返回当前状态，不得改变 tick、WorldVersion、Jar、液体、Execution 或效果剩余时间。
- 只有 `POST /api/launch` 接受有效 Loadout 后，才把会话标记为已出战；随后每次 Host Tick 才推进 V3 Scheduler。
- `POST /api/reset` 结束当前战斗并返回 staging；同一 Host 进程内的已获技能石/技能槽成长事实保留，但本局 World Tick 与任务进度重新开始。
