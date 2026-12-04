# 原版 Space 功能盘点与新架构迁移矩阵

> 文档性质：产品连续性清单 / 迁移工作底稿。  
> 目标：确保新 Battle Runtime 接回原版 Space 时，不因重写内部架构而丢失原版玩法、内容或玩家信息。  
> 盘点依据：当前分支 space/index.html、style.css、src/、docs/WORLD.md、SPACE.md 中的原型说明。  
> 状态说明：本表是初始盘点，必须在逐项阅读源码和运行原版后补齐准确的 Feature ID、现有测试与具体代码位置。

## 1. 迁移规则

- 保留玩家体验与游戏语义，不要求保留旧代码结构。
- 旧原型状态只能在迁移前作为行为参考；同一功能切换到新 Runtime 后，旧代码不得继续写入权威状态。
- 迁移期间允许影子对比，但旧侧只读，不得双写。
- 每项功能必须经过单元、集成和正式入口 GUI 验证。
- 若某项旧功能决定删除/替换，必须写明原因、替代体验和批准状态。
- 任何未迁移功能在正式 UI 中应标注暂不可用或保留旧入口，不得静默消失。

## 2. 功能域矩阵

状态初始统一为 DISCOVERY；完成源码核验后逐项更新。不得根据“文件存在”标记为完成。

| Feature ID | 原版功能/内容 | 新架构归属 | UI/玩家体验要求 | 验收要点 |
|---|---|---|---|---|
| APP-001 | 正式启动与主入口 | Application / Presentation | run.bat 默认进入 index.html | 从干净 checkout 启动 |
| APP-002 | 装载/开局流程 | BattleApplication / Scenario Loader | 保留装载简报与开始流程 | Legacy Scenario DTO→Runtime→Application 已有验证页；正式开局流程/HUD 未迁移 |
| MAP-001 | 蜿蜒主脊地图生成 | Map Domain / Scenario | 地图结构与路线语义保留 | 种子可复现、连通性测试 |
| MAP-002 | 转角房间与侧翼支路 | Map Generator | 保留绕行与战术空间 | 路线可达、无封死 |
| MAP-003 | 货箱、舱壁、障碍 | Terrain Domain | 阻挡与视觉一致 | 移动/视线已接 TerrainBoard；攻击光束阻挡待迁移 |
| TER-001 | 格栅资源回复 | Terrain Effects | 显示并按规则回复 | TerrainBoard 与 RoundStart 已结算 charge/heat 地表回复；正式 HUD 提示待迁移 |
| TER-002 | 冷却液地砖 | Terrain Effects | 扫描信息、导电/资源效果 | TerrainBoard 保留资源/导电标签；实际导电效果待迁移 |
| TER-003 | 熔痕/燃烧地砖 | Persistent Effects | 地形改造与后续回合效果 | Flame/Incendiary 可将覆盖地表替换为不可变 scorched TerrainBoard；持续火焰/每回合效果待迁移 |
| MAP-004 | 地图元数据与出生锚点 | Scenario Domain | 单位/资源站按元数据生成 | 不硬编码 UI 坐标 |
| SHIP-001 | 母舰单位 | Ship Domain / Assembly | 船体、护盾、资源和能力面板 | 状态来源单一 |
| SHIP-002 | 巡逻机 | Ship Domain / AI | 敌方单位卡与战场表现 | AI 只生成计划 |
| SHIP-003 | 守卫机 | Ship Domain / AI | 敌方单位卡与战场表现 | 行为与武器配置可测试 |
| SHIP-004 | 母舰/机甲形态切换 | Action / Capability | 保留 F 键/按钮与状态反馈 | TransformShip 已接入 Application；每回合一次、影响移动额度并限制技能形态；正式 UI/能力契约待迁移 |
| SHIP-005 | 飞船船体、护盾、维稳 | Ship Combat State | HUD 展示真实状态 | 伤害与状态变化统一结算 |
| SHIP-006 | 失能、停机、摧毁 | Ship Lifecycle | 状态和提示明确 | 与 Battle Terminal 分离 |
| MOV-001 | BFS 四向移动与步数 | Movement Domain | 保留点击移动/路径反馈 | 运行时提交位置 |
| MOV-002 | 其他单位占格 | Spatial Reservation | 预览与实际阻挡一致 | 玩家/敌方共用 Runtime 位置权威；同刻移动/闪现共用占用快照，目标格争抢阻止；互换/连锁规则仍需补齐 |
| MOV-003 | 视线与射程 | Geometry / Targeting | 预览和实际一致 | Terrain LOS、Beam/Circle 覆盖几何已供敌方/玩家技能规划复用；主武器已接曼哈顿射程与 Terrain LOS 预览、Runtime 准入和 Launch 复检；机甲近战与技能/武器几何统一仍待迁移 |
| WPN-001 | 基础武器与弹体 | Weapon Domain / Battle Runtime | 明确配置、发射、飞行、命中反馈 | BattleSim / Runtime / LaunchWeapon 已实现 BTU 直线飞行、固定发射时瞄准点、移动/摧毁目标脱靶与独立弹体生命周期；每个 BTU 以 supercover 路径检查经过/触及的格子，阻挡地形/越界会终止弹体，动态阻挡在后续推进中生效；Runtime Read Model 按阵营披露弹体，Canvas 绘制弹体和已知轨迹；Runtime 准入与 Launch 均复检曼哈顿射程和 Terrain LOS；正式产品场景提供 starter railgun，通用 Legacy 场景仍不自动赋武器；制导、命中特效、弹药恢复和拦截待完成 |
| MOV-004 | 路线裁剪与绕障 | Movement Domain | 显示合法路径/阻挡原因 | Terrain-aware BFS 预览与 Runtime 路线提交已接入；完整 UI 阻挡原因/路线编辑待迁移 |
| VIS-001 | 玩家视野半径 | Vision Domain | 可见区域正确 | Team Read Model 按玩家 vision + LOS 过滤敌人；可见性边界/地图可见格投影待完成 |
| VIS-002 | 已探索区域与迷雾 | Vision / Presentation | 暗区/未探索轮廓保留 | Runtime Intel 独立记录 visible/explored/terrain；玩家 Read Model 隐藏未探索地形；Prototype Canvas 已绘制 unknown |
| VIS-003 | 敌机残影 | Knowledge / Intel | 失去视野后保留有限信息 | Intel contacts 记录 last-known position/BTU；ghostTurns 按 RoundStart 递减，离开视野后投影残影 |
| VIS-004 | 敌方独立视野 | AI / Vision | 敌人不共享未授权信息 | Enemy Planner 与 Telegraph 按敌方自身 vision + LOS 决定追击/攻击；正式感知记忆待完善 |
| AI-001 | 巡逻/搜索/最后已知位置 | Enemy Planning | 敌方行为可预测且有记录 | 巡逻/追击/搜索移动已接 Application→Runtime→Timeline；旧 AI 仍未从正式入口移除 |
| AI-002 | 开火警觉 | Combat Events / AI | 开火可触发警戒 | 由事件驱动 |
| AI-003 | 敌方攻击意图锁定 | Intent / Telegraph | 红格预告与攻击坐标一致 | Telegraph 锁定覆盖格、可见性投影、Impact 命中/打空与资源扣除已接入；HUD 红格正式表现待迁移 |
| AI-004 | 玩家反应窗口 | WEGO / Reaction | 保留走出预告区域的反制体验 | 同 BTU Movement 先于 Impact，离开锁定覆盖格可打空；完整玩家计划锁定/反应权限尚未实现 |
| SKL-001 | 技能构筑 8 选 4 | Skill Content / Loadout | 保留选择与装载 UI | 旧技能 ID 可迁移并执行；8 选 4 构筑/保存/装载 UI 尚未迁移 |
| SKL-002 | 电弧 | Skill System | 范围预览、伤害、地形联动 | Application 预览/Impact 执行已接入；coolant 倍率与锁定覆盖测试通过 |
| SKL-003 | 火焰喷射 | Skill System / Terrain | 光束与熔痕效果 | Beam 覆盖与 scorched 地形替换已接入；正式表现/持续火焰效果待迁移 |
| SKL-004 | 电磁脉冲 | Skill System / Status | 范围效果与状态变化 | 范围伤害与 stabilityLoss/停机状态已进入 EffectBatch；正式 HUD 提示待迁移 |
| SKL-005 | 雷暴 | Skill System | 范围攻击 | 范围覆盖与多目标 EffectBatch 已接入；完整视觉反馈/平衡验收待迁移 |
| SKL-006 | 位移技能 | Movement / Skill | 位移与路径伤害 | Blink 作为同 BTU Movement 事件与普通移动共用占用仲裁；路径伤害与正式 UI 待迁移 |
| SKL-007 | 燃烧弹 | Skill / Persistent Effect | 地形区域改造 | 覆盖地表 scorched 替换已接入；持续火焰/后续地形效果待迁移 |
| SKL-008 | 熔核炮 | Skill / Combat | 爆发、击退和地形效果 | 爆发伤害与合法格击退已接入；撞障碍额外伤害/维稳损失待迁移 |
| SKL-009 | 泄压 | Resource / Skill | 热量/资源转换体验 | Impact 结算热量回落已接入；正式资源 HUD 与冷却规则待迁移 |
| SKL-010 | 机甲激光刀 | Action / Melee | R 键/近战反馈 | MeleeAttack 已接 Impact 批次；相邻目标重验、维稳损失与 9 格警戒传播已实现；正式 UI 待迁移 |
| SKL-011 | 技能预览 | Targeting / Read Model | 预览格即真实覆盖格 | Application 只读预览与 Impact 锁定覆盖格同源；目标移动后按 Impact 位置重验 |
| SKL-012 | 技能费用/资源提示 | Read Model | 显示费用、禁用原因 | Application 预览/命令准入检查资源并预留费用；完整 HUD 费用提示待迁移 |
| DEF-001 | 戒备/防御姿态 | Reaction / Defense | 保留防御状态与反馈 | GuardShip 恢复 1 维稳并为本回合提供减伤；正式反应预算/触发窗口待迁移 |
| DEF-002 | 主动防御/拦截 | Defense / Projectile | 拦截威胁可观察 | 多威胁仲裁 |
| TASK-001 | 清空敌方目标任务 | Objective Domain | 任务目标与进度显示 | Scenario DTO 保留 clear-hostiles；Runtime 从 Ship Lifecycle 推导目标完成度 |
| TASK-002 | 任务计数 0/3 等 | Objective Read Model | 保留进度提示 | Read Model 已提供 total/destroyed/remaining/status，Prototype 显示进度；正式 HUD 待迁移 |
| CODEX-001 | 图鉴 20 条内容 | Content / Codex | C 键打开分类图鉴 | 内容 ID 稳定 |
| CODEX-002 | 任务简报 | Scenario / Presentation | 说明目标、原因与失败条件 | 与任务规则同源 |
| CODEX-003 | 地砖扫描 | Terrain Query / UI | 悬浮显示地砖说明 | 只读查询 |
| HUD-001 | 左侧玩家飞船面板 | Presentation | 状态、资源、能力、形态 | Read Model 驱动 |
| HUD-002 | 敌方单位面板 | Presentation / Intel | 可见状态与未知信息 | 服从迷雾规则 |
| HUD-003 | 右侧任务面板 | Presentation | 目标、计数、说明 | Application Prototype 已显示 Objective Read Model；正式布局/简报待迁移 |
| HUD-004 | 战斗记录 | Event Log Projection | 事件、命中、结算日志 | 由事实/事件投影 |
| HUD-005 | 地形图例 | Content Read Model | 颜色、资源与说明 | 内容表同源 |
| HUD-006 | 底部技能栏 | Presentation | 卡片、费用、选择、预览 | Application Prototype 已有技能预览/释放验证控件；8选4构筑与正式 HUD 待迁移 |
| HUD-007 | 顶部回合/阶段控件 | Battle State Projection | 回合、计划/结算阶段 | Read Model 提供 BTU/Revision；RoundStart/Pulse 已实现，正式回合/阶段 HUD 待迁移 |
| UI-001 | 键盘快捷键 | Input Adapter | F/G/R/C/空格等按键 | 统一映射与冲突检查 |
| UI-002 | 暂停/恢复 | Presentation / Session Policy | 不残留遮罩或事件 | 逻辑时间规则明确 |
| UI-003 | 返回菜单/重新开局 | Session Lifecycle | 清理旧 Session 和订阅 | 重进战斗状态干净 |
| UI-004 | 胜利/失败弹窗 | Terminal Presentation | 展示结果与任务状态 | Terminal Resolution 驱动 |
| LOG-001 | 事件/战报 | Event Journal | 可追溯行动和结果 | 同一事实源 |
| SAVE-001 | Space 战斗检查点 | Persistence | 中断后继续 | 幂等恢复 |
| SAVE-002 | V3 World 恢复关联 | V3 Adapter / Persistence | 保留 World/Order/Request 关联 | 先对账再推进 |

## 3. 内容与语义特别核对

1. 原版电荷/热量与 V3 液体/资源不能因名称相似就直接等同。必须明确各资源的权威归属。
2. 原版“维稳”状态、机甲减伤、地形倍率等战斗规则属于 Space，不能塞进 V3。
3. V3 Ready 只提供可释放资格；技能目标、射程、行动窗口、战术效果由 Space 决定。
4. 原版敌方 Telegraph 是战术信息规则，不应仅作为视觉特效。
5. 地形预览、技能覆盖、实际命中必须调用同一 Geometry/Targeting 逻辑。
6. 旧版玩家回合与敌方回合不能直接等同 WEGO；保留玩家体验时应明确转换为计划、锁定、响应和结算阶段。
7. 旧地图生成和固定关卡数据必须保留可复现种子，避免测试随机漂移。

## 4. 每个 Feature 的状态记录模板

新增/维护 Feature 时按此格式记录：

- Feature ID：
- 原版源码位置：
- 原版玩家行为：
- 原版规则/数据：
- 新架构责任模块：
- 新权威状态：
- Application Command：
- Read Model：
- 需要的 V3 契约（若有）：
- 单元测试：
- 集成测试：
- GUI 验收步骤：
- 状态：
- 未决问题/阻断项：
- 完成提交 SHA：

## 5. 初始优先级

### P0 — 正式产品接回
APP-001、APP-002、BattleApplication、Read Model、HUD-001/003/004/006/007、MOV-001、基础武器、EffectBatch、终局与日志。

**WPN-001 状态补充（2026-12-04）：** 显式武器数据已通过 Legacy Scenario DTO → Legacy Runtime Adapter → Ship Domain；BattleApplication 的 `LaunchWeapon` 命令可调度 Runtime 弹体。正式产品入口已接目标选择、射程/LOS 预览和发射控件；正飞行时间弹体按 BTU 逐步移动，阵营 Read Model 和 Canvas 已接在途弹体投影。未配置 weapon 的通用 Legacy 单位继续保持无武器，不会被 Adapter 擅自赋予默认武器。

### P1 — 原版核心战术体验
MAP、TER、VIS、AI Telegraph、SKL、TASK、形态切换、戒备和胜负。

### P2 — V3 与装配完整闭环
战前装配、Capability Profile、V3 World、Order/Ready、Request/Inbox 对账、持久化恢复。

### P3 — 完整战术深度与发布品质
主动防御/拦截、多目标冲突、跨回合行动、图鉴、平衡、动画、可访问性和长时回归。

初始优先级是交付顺序建议，不代表玩法设计冻结。

## 2026-12-04 增补：视野与 Intel 迁移状态

| 原版机制 | 当前迁移 | 剩余缺口 |
|---|---|---|
| LOS 与单位视野半径 | Runtime 按阵营合并 Operational 观察者，使用 TerrainBoard LOS | 需核对机甲/舰船的视野差异与特殊观察效果 |
| 探索地图 | Read Model 保留曾探索地形快照 | 暂无地图扫描/主动探测动作 |
| 当前可见敌方 | 仅暴露可见敌方的实时状态 | 敌方意图、HUD 信息密度仍需按原版约束 |
| 最后目击残影 | 3 个 RoundStart 后过期；再次发现刷新 | 原版 Ghost 计时与跨回合边界需继续对照 GUI 验收 |

| DEF-001 | GuardShip 戒备减伤 | Battle Runtime / Combat | 规划阶段选择戒备后本回合承受伤害降低 30%；消耗行动槽；RoundStart 清除 | 已实现：Impact 对护盾/船体伤害通道分别按 30% 减伤并向上取整；被动充能防御在其后结算；队伍安全日志显示戒备减伤。主动弹体拦截窗口仍待实现 |

- **Projectile terrain collision (2026-12-04):** Runtime checks each BTU segment against live terrain using supercover traversal, stops at the first blocking cell, and projects a sanitized blocked-shot fact to the firing team. CI Run #837 passed unit/content, bundle, and Browser smoke.

