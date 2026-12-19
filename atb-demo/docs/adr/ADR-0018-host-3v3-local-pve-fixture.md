# ADR-0018 Host 本地单机夹具扩为 3v3：六单位、三份己方私有域、按待行动单位驱动

- 编号：ADR-0018
- 状态：待评审（2026-12-19 提交；Host 3v3 本地夹具的最小实现已先行落地并验证，用户确认前不视为已接受边界，不构成 F4 全量立项）
- 日期：2026-12-19
- 相关决策项：F4 前置之后的第一个可运行表现层增量；不重开 Q14/Q18/Q19/Q20，不改已接受的 ADR-0011/0012/0013/0014/0015/0016/0017
- 上游/依据：`29` §5（F1–F4 路线与 F4 候选）、`34`（六单位多域草稿探针）、`33`/ADR-0014（Host 本地草稿）、`38`
- 影响面：实现与测试仅改 `atb-demo/next/src/AtbDuel.Host` 与 `AtbDuel.Host.Tests`；不改 Contracts、Authority、Kernel、Transport、Characters、V3Integration、v3、白名单或版本号；同步文档/索引/台账
- 替代/被替代：无；不替代任何既有 ADR

## 1. 背景与问题

已接受的 ADR-0014 让最小 Host 具备本地私有草稿；F4 前置探针（`34`）证明了六单位多域草稿的序列化/回滚/确认等价。但 Host 夹具仍是 1v1（P0 单位 1、P1 单位 2），玩家只能操作单个单位，无法实际验证“同侧多个完整角色域 + 同一权威世界 tick + 同一待行动单位规则”在真实界面上成立。用户确认 ADR-0015 后要求“继续任务，推进实际进度”，因此需要一个可运行、可验证、且不先扩大公开规则面的增量。

## 2. 现行实现与本次改动事实

1. **六单位均走既有 AuthoritySetup。** `LocalDuelService.BuildSession` 设置 P0：1 青衫客（cell1，baseTick2）、2 白袍客（cell2，baseTick4）、3 赤霞客（cell3，baseTick6）；P1：4 玄衣客（cell4，baseTick3）、5 墨袍客（cell5，baseTick5）、6 霜刃客（cell6，baseTick7）。全部 maxHp6；每单位 `CurrentWeapon` damage2/TickModifier-1、`ReserveWeapon` damage3/TickModifier0，二者 `Range:6`；每个完整角色域都安装 starter producer（interval2/amount1/buffer2/Wood/Yin）、workbench、order。
2. **共享结构，只有控制器不同。** P0 绑 `LocalHumanController("local-p0")`，P1 绑 `BaselineAiController("pve-ai-p1")`；`DriveAi` 仍只调用 P1 的已绑定控制器，直到轮到 P0 或结束。所有行动仍走既有 revision 校验、`SubmitIntent`、单 pending、单 `SubmitPlan` 前缀规则，没有新增权威方法/契约字段/错误码。
3. **人类回合按投影的侧别判断，不再写死单位 1。** `Snapshot` 取 `pending = view.Battle.Units.FirstOrDefault(u => u.UnitId == view.Battle.PendingUnitId)`，`awaitingHuman = view.Status == Active && pending?.Side == PlayerSide.Player0`。因此 P0 的 1/2/3 任一单位 pending 都是人类回合；P1 的 4/5/6 仍由 AI 自动推进。`LocalDuelLoop` 只增加控制台生命周期同步，不改变单线程队列。
4. **Host 页按视图渲染全部己方域。** `wwwroot/app.js` 从 `state.view.ownUnits` 遍历三份己方域，显示单位名和各自只读资源/模块/读数；攻击按钮从投影的敌方存活单位生成（不再只写死单位 2）。`state.awaitingHuman` 决定是否显示行动区。
5. **草稿按实际行动者显示，避免 pending 在分支内被消耗后退回单位 1。**追加草稿步骤后分支 `View.Battle.PendingUnitId == null`，故前端跟踪 `draftActorId`（打开草稿时取公开 pending；首帧/ad hoc fallback 用分支与公开 `ownUnits` 的差异定位）。草稿预览遍历分支的全部己方域；编辑第二/第三单位时行动选项（含 `w-2-reserve` 等）来自该行动者域，而非默认首单位。合法性仍完全由 Authority 判定，前端只展示。
6. **Range:6 是夹具取值，不是规则或配平。** 六个格子都在此范围内，使人类三单位都有可完成的攻击目标（否则基线 AI 的最邻接策略与近战范围可能让后排无法收尾）；AI 控制器仍只按自身最小策略行动。Host 仍是本地 PVE 夹具，不改 `AuthorityUnitSetup` 规则、不改变 v3 核心、不引入 PvP 控制器或真实网络。

## 3. 建议的待评审决策边界

1. 仅将 `AtbDuel.Host` 本地单机 PvE 夹具扩展为 **P0 三单位（人类）对 P1 三单位（基线 AI）**，六单位各自有完整角色域和 starter 模块；所有规则与动作仍由已接受的 Authority/Kernel/v3 链路判定。
2. Host 以投影的 `PendingUnitId` 所对应单位的 `Side` 判定 `AwaitingHuman`；同一单位 pending 时才允许人类草稿/普通意图；AI 侧仍由现有 `DriveAi` 推进。不得在 Host 层重排读条、额外调用 tick、共享或复制角色域状态。
3. Host 页面一次展示三份己方私有域与全部敌方单位；行动按钮/读数必须按当前公开 pending 或草稿实际行动者所属域取得；草稿回退/取消/确认仍委托既有 `AuthoritySession` 私有草稿接口，确认前不改公开投影/事件/回放。
4. 上述夹具中的单位名、格子、基础读条、生命、武器数值、`Range:6` 与 starter 模块配置都只是本地演示夹具，不是 DG5/数值配平，不上升为默认规则或公共契约。
5. 不改公开契约、线协议版本、v3、Kernel、Characters、Transport、Architecture 白名单；不启动 3v3 PvP、玩家交易、多草稿、共享资源池、更广的 F4 生产语义或 Q20。

## 4. 替代方案与取舍

- **A. 保持 1v1，只再加一个三单位测试。** 已由 `34` 证明草稿隔离；不能提供真实可玩的多单位入口。不选。
- **B. 改公开契约加 Team DTO / 多单位命令面。** 会扩版本与投影边界，需要新的测试镜像和协议证据，且当前需求可用既有按单位行动接口满足；暂不选。
- **C. 只把 Host 的显示改成三份域但保留硬编码 HumanUnitId=1。** 会造成公开投影的合法 pending 单位 2/3 被页面判成不可行动，且第二/第三单位草稿的行动提示错误；不选。
- **采用（待评审）：** 在 Host 本地夹具内以既有数据与接口扩为六单位真实运行，按 `PendingUnitId` 的侧别定 AwaitingHuman，并用完整 ownUnits 投影和行动者归属修正页面。该增量可运行、可用 Host HTTP 与浏览器验证，同时保持公共规则边界不变。

## 5. 未证明、未决定与边界

- 不证明或启动完整 F4：没有 3v3 PvP、真实联机、玩家交易、多草稿、共享资源池、配平、新内容、新规则或新公开契约。
- `Range:6`/血量/读条等是为了让演示可推进的夹具值，不主张为平衡；不能据此把规则改成全局范围。
- Host 页面在草稿后无 pending 时用 `draftActorId`/分支-公开差异定位行动者仅用于展示；不替代 Authority 的行动者校验，也不改变私有草稿投影本身。
- 未新增性能预算或随机分布主张；Q20、Q18/Q19 的更大外延、F4 其余部分仍待定。
- 本 ADR 提交时待评审；在用户明确确认前，不应把本档当作已接受的最终决策或后续扩展依据。

## 6. 影响、验证与接受判据

- **实现影响**：`AtbDuel.Host` 的夹具/页面变化，`HostHttpTests` 适配 3v3 并新增 1 个“pending 为第二个人类单位”的草稿 Fact；Host 测试 4→5，next 195→196。文档新增 `38`，同步 `README`/ADR 索引/`09`/`29`/根入口。
- **验证证据**：`dotnet build AtbDuel.Host.Tests ... -m:1` 0 warning/0 error；Host.Tests 5/5；`atb-demo/verify.bat --no-pause` exit 0、`[verify] OK`，next Debug/Release 各 196、旧原型 79×2、governance OK。额外独立 headless Edge + CDP 实测：页面初始 3 个己方域/3 个攻击按钮；依次确认单位 1、2、3 的草稿；单位 2 草稿追加后行动面板读数为 `w-2-reserve`（不是单位 1），预览含三份己方域，回退到深度 0 后取消恢复单位 2 的公开待行动，之后仍可确认并继续到单位 3。详见 `38` §4。
- **接受判据**：用户阅读本 ADR 与 `38` 后确认 §3 的 3v3 本地夹具范围；确认后本 ADR 转已接受，仅此范围成为可依据边界，不自动启动其余 F4。
