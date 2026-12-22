# ADR-0027：状态事实本体、战斗登记簿与来源注册

- 状态：已接受（2026-12-20，用户整份批准 `docs/57` 并明确按 W0–W6 实施）
- 范围：W1 状态事实、W2 战斗登记簿、W3 来源 push、W4 派生/试算职责收口、W5 拥有者投影、W6 旧反查退役
- 2026-12-22 实施校正：订单阶段当前状态只由 StateFactLedger 拥有；BattleRegistry 只登记订单执行实例，不再镜像最新 OrderStage。历史阶段仍由 OrderStageReached 事件流保存，事实通过 CauseEventId 指向对应事件。规范摘要不再重复序列化登记簿中的阶段副本。
- 关联：`docs/56`、`docs/57`、ADR-0023、ADR-0026、`docs/51`、`docs/52`、`docs/53`

## 1. 背景与问题

next 已有可回退草稿、每步重取行动者、共享 Combat 锁、死亡断行动等涌现轴，但存在/死亡/冻结/来源丢失仍散落在不同层的 bool 与 enum；技能与订单能力的真源是内容 `CategoryId` 全局查找与端口现取，拥有者投影也看不见状态与槽位来源。`docs/56`/`docs/57` 已确定目标态；本 ADR 把它落成最小契约，不新建通用插件平台。

## 2. 决策

1. **状态事实**：Kernel 新增 `StateFactLedger`，以 `(Subject, StateFactKind)` 为一等键；Kind 为 `Exists/Frozen/Dead/Lost`。每条事实携带主体、真值、来源、原因、修订、登记 tick、可见域。读侧统一收口为 `StateFactReadout`：`Exists=false` 压倒一切，`Dead` 压倒 `Frozen`，`Lost` 仅表示来源能力不可获得，不吞并死亡/冻结。`UnitState.Dead` 保留为兼容观察镜像。
2. **战斗登记簿**：`BattleRegistry` 随 Kernel state 克隆、事务、回放。`BeginBattle` 为唯一批量登记点：为单位登记 Entity、Prep/Combat ActionSlot、当前/后备武器的 `WeaponSkill` AbilitySource；已安装订单在 Setup 通过 `RegisterOrderAbility(unit, orderId)` 排队并在 BeginBattle 登记为 `OrderSkill` AbilitySource。战中不开放动态注册；重复登记关闭进程。`Dead`、`Frozen`、来源撤销均在事实账本留痕并进入规范摘要。
3. **来源 push**：Authority 在 Setup 把配置中的技能资料按当前武器实例/订单实例显式交给 Kernel；武器技能随 Current 槽位激活，切武器、消耗或交换后源自然变化；订单源只对已安装订单登记。行动定义读本行动者已登记的源，不再用 `CategoryId` 查全局技能表。Kernel 构造器的 `skills` 字典仅作旧测试/迁移兼容输入，在 BeginBattle 一次性写进登记簿，不参与执行期查找；展示元数据也随源携带，不回查内容目录。
4. **候选派生单源**：`ActionSourceDeriver` 从事实账本、登记簿及武器/订单源派生可用行动来源；缺失是结构性无候选，不是进入后才拒绝。冻结、死亡、不存在、已耗尽的来源在派生层缺席；目标/射程/时点等仍由同一 `ActionPipeline` 校验。`GetActionCandidates` 遍历 `SimulationSession.Sources`，再用唯一模拟器试推目标；不另写规则。
5. **DIP 与边界**：Kernel 保持零 ProjectReference；行动规则只读 `ActionContext.Facts` 与登记簿。`StageCheck` 是观察命题，不改为强制执行守卫；单液约束仍只属于内容层；`Lost` 不触发世界故障恢复。本轮不新增自动时钟、暂停、调速、控制端点或战斗管理面，不开放战中管理、联机、数值配平或故障恢复。
6. **投影与回放**：`owner_full` 含拥有者的状态事实与登记槽/来源；`public` 与 `spectator` 的 `OwnerDomainProjection` 空集合，序列化无来源或原因泄漏。拥有者 DTO 是 `StateFacts`/`RegisteredSlots`；回放的初始与终局拥有者投影均保留这些信息，只读导出不改变会话。事实与登记进入 `ReplayLog`/canonical digest；`FormatVersion` 保持 1，新列表默认空以兼容旧手工回放。回放只称投影等价，不称全状态等同。
7. **版本与兼容**：契约升 `0.1.0-preview.9`；只增可选或拥有者侧 DTO 字段，不改变既有攻击锁、每步重取行动者、草稿前缀重放、换武器技能变、死亡断行动、订单仅 Delivered 生效与事务边界。旧手动回放无新字段按空列表读取。

## 3. 备选与取舍

- 不继续在 ActionPipeline 按 `CategoryId` 现查：无法满足来源结构性缺席，且保留错误真源。
- 不建通用事件总线/插件平台：只需单位、行动槽、能力来源三类最小登记。
- 不重写旧 UnitState 测试观察字段：保留 `Dead` 兼容镜像，新规则读事实。
- 不新增玩家冻结/解冻操作：`Frozen` 先作为事实能力与守卫，由测试驱动；不扩成战斗管理面。
- 不把普通静态 DIP 替换成服务定位器：经典依赖保持，运行期登记只承担“来源实例化”职责。

## 4. 契约与数据形状

- `StateFactEntry(Subject, Kind, Value, Source, Reason, Revision, Tick, Visibility)`；`StateSubjects` 定义 `unit:{id}`、行动槽、武器源与订单源稳定主体键。
- `RegistryRecord` 区分 `Entity`、`ActionSlot`、`AbilitySource`；AbilitySource 带实际武器实例或订单号与所需 profile。`RegistryRecord` 经状态克隆/事务保留。
- 拥有者投影：`StateFacts` 与 `RegisteredSlots` 仅从拥有者主体切片，`IsOwnerSubject` 不接受他人单位前缀；其他席位为空。
- 回放命令新增登记订单源/冻结设置记录，旧字段保持；canonical 写入事实账本、登记簿、命令扩展及携带源元数据的 `SkillProfile`。

## 5. 后果与边界

- 候选里没有来源就不会出现行动；过期的已有草稿若源消失，由行动流水线给出对应拒绝且不破坏其他合法步骤。
- 武器技能与订单技能共享内容技能定义，但按实例/订单登记，互不授予合法性；订单效果仍仅 Delivered 后由统一结算触发。
- `Frozen` 与 `Lost` 不新增业务 UI 操作面；拥有者可在明细看到事实及登记来源。公开/观众仍只保留既有公开字段。
- 不意味着所有 next 状态已迁出旧字段；本轮只将存在/冻结/死亡/来源丢失与行动源登记建成一等路径。`Dead` 兼容镜像在事务 clone/提交时必须与事实一致。
- 无 schema 数字版本升级；任何 digest 变化由测试重新固定并说明原因，不宣称全状态等同。

## 6. 验收与追溯

- W1–W4/W6：Kernel 红灯覆盖四态优先级与非法组合、重复/非法登记关闭、缺失来源不产生候选、Frozen/Dead 阻止行动、切武器技能随槽切换、技能耗源写 Lost 并使下一候选缺席、订单只来自已登记来源；正式 Authority 路径保持共享 Combat 锁、换武器技能变、死亡断行动、回退重选。
- 正式 Authority 候选仅遍历派生的来源并用真实模拟器校验；展示元数据取自登记的源 profile，回到不变式（runtime 无全局 `CategoryId` 反查）。
- W5：拥有者 DTO/回放/UI 展示事实与来源；公开与观众 JSON 无泄漏；契约公共表面快照更新并过双构建。
- 各包结果记录于 `docs/58` 与交接 `33`；最终事实以本轮实际运行的全量 `verify.bat --no-pause` 输出为准。
