# 33 状态事实、登记式战斗与来源 push 第一版落地记录

- 日期：2026-12-20
- 给接手 AI：用户已对 `docs/57` 回执“整份批准。”；`docs/56` 的诊断不再只是建议，方向层裁决已进入 [ADR-0027](../atb-demo/docs/adr/ADR-0027-state-facts-battle-registry-and-source-registration.md) 与 [docs/58](../atb-demo/docs/58-状态事实、登记式战斗与来源push第一版落地记录.md)。
- 当前真实基线：内容 **2.5.0**，API **`0.1.0-preview.9`**，next **874/874 × Debug/Release**（最终数字以下一轮实跑 verify 输出为准），旧原型 79×2；未 commit；未改 `v3/` 与旧 `atb-demo/src`。

## 这轮到底改了什么

1. **状态是一等事实**：Kernel `StateFactLedger` 记 `Exists/Frozen/Dead/Lost`，`StateFactReadout` 统一优先级（不存在压倒全部；死亡压倒冻结；Lost 只表示来源能力不可获得）。旧 `UnitState.Dead` 保留镜像，不宣称所有 next 状态都迁完。
2. **战斗登记簿**：`BattleRegistry` 随 Kernel state 克隆/事务/回放；BeginBattle 批量登记 Entity、Prep/Combat ActionSlot、Current/Reserve WeaponSkill AbilitySource、Setup 已排队的 OrderSkill AbilitySource。首版战中不动态登记；重复/非法 fail-fast。
3. **来源 push，不再以内容反查当合法性真源**：Authority 把 Setup 的技能资料随当前武器实例/订单实例交给 Kernel；行动定义与展示读本行动者登记的源。旧 `KernelMatch.Create(skills:)` 只作为兼容入口在 BeginBattle 转登记，执行期不按 `CategoryId` 查表。订单仍只来自已安装源，仅 Delivered 触发一次统一效果。
4. **derive 单源**：`ActionSourceDeriver` 从事实/登记/槽位派生候选来源；来源不存在/死亡/冻结/已耗尽就在候选层缺席。Authority 只遍历 `SimulationSession.Sources` 并用真实模拟器试算目标/射程/时点，不再自己反查内容或复制规则。`ActionPipeline` 每步仍 re-fetch actor；`StageCheck` 未改成执行守卫。
5. **Owner 信息**：Contracts 只给 owner 私有投影增 `StateFacts`/`RegisteredSlots`，public/spectator 保持空；Host/UI 每名己方单位多一个“状态事实与来源登记（仅自己可见）”折叠区，截图 [host-s8-state-ontology.png](../atb-demo/docs/assets/host-s8-state-ontology.png)。没有给玩家新增冻结/解冻或战中管理按钮。
6. **回放与兼容**：新事实/登记与命令扩展进 canonical digest，`FormatVersion` 仍为 1，旧手工回放缺失新字段按空；只声称投影等价，不声称全状态等同。Contracts 新拒绝码 `ActorFrozen`/`TargetFrozen`；版本 `preview.9`。

## 保留的涌现轴（不准回归）

- `ActionLockSlot.Combat` 共享攻击锁。
- `ActionPipeline` 每步重取 actor。
- `GetActionCandidates` 重放草稿前缀后只调同一模拟器。
- 换当前武器技能变（后备不激活）；技能耗源写 `Lost` 后下一候选缺席；死亡/冻结断行动；已有草稿可回退/取消。
- 无当前武器时仍可合法换位；冻结友方不出现在 PrepSwap 候选。`OrderSkill` 仅 Delivered 生效，订单间不新增取消/冷却语义。

## 八轴验收简表

| 轴 | 证据 | 边界 |
|---|---|---|
| 状态 | `StateOntologyTests` 8 Facts；事实优先级/冻结/死亡/Lost/登记失败 | 其他旧状态未全迁入账本 |
| 归属 | 武器按实例/当前槽、订单按单位+订单登记；切武器/耗源/非法登记测试 | 不是通用插件总线 |
| 涌现 | 既有约 800 项回归 + 换武器/死亡/耗源/草稿回退 + Authority 武器/订单技能 | 不改数值与规则语义 |
| 缺失 | 无来源/死亡/冻结/耗尽候选结构性缺席；过期草稿仍拒绝/回退 | 射程/时点仍由 pipeline |
| DIP | Kernel零 ProjectReference；Architecture 新护栏禁运行期 CategoryId/_skills | 经典 DIP 保持，不换服务定位器 |
| 信息 | owner DTO/回放/UI 显示登记与状态；public/spectator 空；PublicSurface 反射快照 | 不声称所有状态都可见 |
| 回放 | KernelCanonical/Replay、CommandRecord 扩展；回放/投影测试 | 只投影等价，非全状态等同 |
| 治理 | docs/57批准、ADR-0027、docs/58、台账/索引/说明书同步、最终 verify | 未 commit；不改 v3/旧原型 |

## 实跑与工具提示

- 权威最终命令：`cd D:\game\space-game; .\atb-demo\verify.bat --no-pause`（本轮最终日志见 `docs/58`；历史中间失败不算验收）。
- 新增重要源码：`atb-demo/next/src/AtbDuel.Kernel/State/StateFacts.cs`；主要改动：`KernelMatch.cs`、`Actions/ActionContext.cs`、`ActionPipeline.cs`、`BaselineActions.cs`、`Replay/KernelCanonical.cs`、`AuthoritySession.cs`、`AuthorityActionCandidates.cs`、`Contracts/Projection.cs`、`Host/wwwroot/app.js`。测试入口 `StateOntologyTests.cs`、`DependencyDirectionTests.cs` 与既有 Order/WeaponSkill/Alignment/PublicSurface。
- 真实 Edge 临时 smoke 曾验证预览 `preview.9` 的 owner 明细、状态事实与登记（两个己方单位各有折叠区），未新增控制端点。临时脚本不属于仓库测试，不把截屏当作全规则证明。
- 未获授权/未做：战中动态登记、自动时钟/暂停/调速/控制端点、回放导入执行、故障恢复、战中管理、联机、配平、持久化。不要用“状态本体第一版已落地”偷换成“所有状态迁完/全玩法对齐”。
