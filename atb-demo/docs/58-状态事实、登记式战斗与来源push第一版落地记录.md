# 58 状态事实、登记式战斗与来源 push 第一版落地记录

- 日期：2026-12-20
- 范围：用户批准 `docs/57` 后的 W0–W6；方向依据 `docs/56`/`57`，实施契约 [ADR-0027](adr/ADR-0027-state-facts-battle-registry-and-source-registration.md)。
- 结论边界：本轮把存在/冻结/死亡/来源丢失与行动源登记建成最小的一等路径，恢复并保留既有涌现轴；没有迁走 next 的所有旧状态字段，不宣称“全状态等同”或“玩法全面对齐”。
- 环境：Windows / `D:\game\space-game\atb-demo\next`，.NET SDK（以仓库 `global.json` 与 `verify.bat` 固定版本为准），无新增第三方包。最终结果以文末实跑日志与 `verify.bat --no-pause` 输出为准。

## 1. 批准输入与边界

- 用户对 `docs/57` 回执“整份批准。”：状态事实本体、首版批量登记的登记簿、来源 push 注册、缺失在候选层结构性缺席、`derive` 候选来源 + `ActionPipeline` 单源校验推演、经典 DIP 与运行期注册式 DIP、owner_full/public/spectator 分层、不加自动时钟/暂停/调速/控制端点/战中管理。
- 先写 [ADR-0027](adr/ADR-0027-state-facts-battle-registry-and-source-registration.md)，再红灯测试并逐包实施。W0 完成文档状态、台账登记与基线核对。
- 不改 `v3/`、旧 `atb-demo/src`；不删测试或降低断言；`StageCheck` 仍是观察命题，不是执行守卫；单液规则仍只在内容层，不当 Core 公理。没有恢复/战中管理/联机/数值配平。

## 2. 实施结果（按工作包）

### W1 状态事实本体

- 新增 `AtbDuel.Kernel/State/StateFacts.cs`：`StateFactLedger`、`StateFactKind { Exists, Frozen, Dead, Lost }`、带主体/真值/来源/原因/修订/登记 tick/可见域的事实条目。
- 读侧统一 `StateFactReadout`：不存在压倒一切；死亡压倒冻结；`Lost` 表示来源能力不可获得，不吞并死亡/冻结。`Dead` 旧观察镜像保留，新规则读事实。
- 单位开始行动前及目标检查消费状态事实；冻结单位不能作为行动者/攻击目标，但换位规则仍须区分“不能行动”与“不能成为友方换位对象”。

### W2 战斗登记簿

- Kernel state 内新增可克隆、可事务回退、可回放的 `BattleRegistry`；记录 `Entity`、`ActionSlot`（Prep/Combat）与 `AbilitySource`（WeaponSkill/OrderSkill），带单位与槽位身份。
- `BeginBattle` 是唯一批量登记点：单位、既有行动槽、当前/后备武器来源、已安装订单来源在登记后行动才合法。重复登记/非法槽位 fail-fast，不静默覆盖。首版不开放战中动态注册。
- 兼容策略：特定身份键仍保留以支持既有模型与展示；新增 API 只在 Setup 排队订单源，战中拒绝。`Dead` 等事实变化写账本并进入 canonical digest。

### W3 来源 push 与 W6 旧反查退役

- `AuthoritySession` 以当前配置中的技能定义构造按实例携带的 profile 交给 Kernel；Kernel 将当前武器登记为当前 AbilitySource，后备武器不激活，订单源仅属于已安装订单。切武器后可用来源自然随 Current 槽变化。
- 行动定义/展示读取本行动者登记的来源 profile；生产候选与校验不再把内容 `CategoryId → 全局技能字典` 当合法性的真源。
- 旧 `KernelMatch.Create(skills:)` 参数保留给既有测试/迁移兼容，仅在 BeginBattle 作为登记输入；执行期查找已不依赖它。订单合法性不再依赖全局能力开关。

### W4 候选来源、状态守卫与单源推演

- `ActionContext` 扩展只读状态事实/登记访问；`ActionSourceDeriver` 从事实账本、登记簿、当前武器实例与启用订单派生候选来源（warm-up），缺失/冻结/死亡/已耗尽的来源结构性缺席。
- `AuthorityActionCandidates` 改为遍历派生来源并调用同一模拟器试算目标/射程/目标模式；不再自行写 `CategoryId` 反查或独立合法性表。
- `ActionPipeline` 每步仍 re-fetch actor；状态守卫拒绝失效行动。`PrepSwap` 不把冻结友方列为可换位对象；无当前武器时不再产生 `CombatAttack` 候选但仍保留合法 `PrepSwap`。
- 消耗当前武器会写 `Lost` 事实并刷新候选；已有草稿的过期步骤仍由权威拒绝/回退处理，不破坏事务与前缀重放。

### W5 拥有者投影与 UI

- Contracts 增拥有者侧状态事实与登记槽/来源投影；这些只在 `owner_full` 的己方单位中非空，`public`/Spectator 保持空集合；回放初始与终局投影都仅保留视角内信息。
- Host `/api/state` 透传；`app.js` 在己方单位“完整资源世界明细”之外增加“状态事实与来源登记（仅自己可见）”折叠区，展示存在/死亡/冻结/丢失与 weapon/order/action slot 来源。DOM 中世界明细不重复。
- 不新增冻结/解冻玩家按钮；`Frozen` 仍是事实能力与守卫，由测试驱动。

## 3. 契约、回放与兼容

- `AtbDuelApi.Version`：`0.1.0-preview.8` → **`0.1.0-preview.9`**；内容包仍 **2.5.0**，没有数值/文案内容迁移。
- Contracts 公开面更新并过 Reflection/PublicSurface 快照；新增 `ActorFrozen`/`TargetFrozen` 拒绝码，既有拒绝码含义保持。
- `KernelCommandRecord` 增可选 `OrderId`、`Frozen`；Kernel canonical 写入状态事实账本/登记簿与源 profile 元数据，规范摘要因此变化；`FormatVersion` 保持 1，旧手工回放缺字段按空集合兼容。
- 回放只声称“同一命令前缀的公开/拥有者投影等价”，不声称内部全状态等同；`StateFactLedger` 进入实现是为了让投影差异可解释、可复现。

## 4. 验收证据

### 4.1 自动化

- 新增 `AtbDuel.Kernel.Tests/StateOntologyTests.cs`：覆盖状态事实优先级、登记唯一性/非法登记、冻结/死亡阻断、武器源随 Current 槽变化、技能耗源 `Lost` 后候选缺席、订单只来自已登记源、无当前武器不派生攻击、冻结友方不参与换位、旧来源反查不再授予合法性等。 
- `Architecture/DependencyDirectionTests` 增 Kernel 零工程引用与运行期不反查内容目录的护栏；既有 `OrderActionKernelTests`、`OrderSkillKernelTests`、`WeaponSkillAuthorityTests`、`AlignmentProjectionTests` 等为适配新登记/事实路径只增加 Setup 注册或契约版本 pin，未删除断言。
- 最终命令（实际执行于文档与源码定稿后的工作树）：

```powershell
cd D:\game\space-game
.\atb-demo\verify.bat --no-pause
```

  结果：退出码 `0`、`[verify] OK`、治理门 OK；旧原型 `AtbDuel.Tests` 各 79 × Debug/Release；next 各程序集总数与分项见最终台账/根说明书快照（以本轮真实日志为准）。最终汇总：**874/874 × Debug/Release**（以末尾结果为准）。

### 4.2 真实浏览器

- 使用实际 `AtbDuel.Host` + 独立 headless Edge（临时 profile，端口 5200 / CDP 9340）走通准备→开战→推进到 P0 可行动，读取 owner 私有投影与展开 details；截图 [host-s8-state-ontology.png](assets/host-s8-state-ontology.png)。
- 页面显示：owner 私有栏每个己方单位可展开“状态事实与来源登记（仅自己可见）”，出现真实 `unit:1` 事实（存在/死亡/失能等）、weapon/order/ability source 与 prep/combat action slot；世界明细仍展示资源区/Jar/工作台。无 Pause/控制入口，原有只读回放/手动单步入口仍在。
- 此证据是界面可操作性校验，不替代自动化、不声称覆盖所有单位/所有技能分支。

### 4.3 八轴自查

| 轴 | 本轮结果 | 证据/未覆盖边界 |
|---|---|---|
| 状态 | 存在/冻结/死亡/丢失成为 Kernel 一等事实读侧；旧 `Dead` 保留镜像 | StateOntologyTests；其他旧状态（订单执行/阶段等）尚未全部迁成同一事实，不声称全状态本体完成 |
| 归属 | 武器按实例、订单按单位+订单登记 AbilitySource；槽/源带所有者 | Kernel 登记与 Authority 候选；仍有测试适配用的兼容入口 |
| 涌现 | 共享 Combat 锁、每步 re-fetch、换武器技能变、死亡/耗源断候选、草稿回退保留 | 既有专项 + 新 `Lost` 测试 + 浏览器实示 |
| 缺失 | 无来源/冻结/死亡在派生候选层缺席；过期草稿仍有拒绝与回退 | Kernel 新测；目标/时点仍由 pipeline 校验 |
| DIP | Kernel 零 ProjectReference；运行期来源由外层注册到行动实例 | Architecture 护栏；不是通用插件平台 |
| 信息 | owner_full 增状态事实/登记只读投影；public/spectator 保持空 | AlignmentProjectionTests + 公开面快照 + Edge |
| 回放 | 事实/登记/命令扩展进回放及 canonical；格式版本保持 1 兼容 | Replay/ContractMirror 等既有加新；仅投影等价，不称全状态等同 |
| 治理 | ADR-0027、索引、台账、说明书与交接同步；未 commit、未改冻结目录 | 本文件、docs/09、交接33；最终 verify 日志 |

## 5. 未做 / 后续候选（本轮未获授权，不当作缺陷偷做）

- 战中动态登记/注销、战中换位/换装管理面、自动时钟、暂停、调速、控制端点、回放导入/执行、故障恢复。
- 把所有其他 next 状态迁入状态账本；目前只先做用户点名的存在/冻结/死亡/来源丢失与行动源注册。旧领域状态与 Kernel phase 等保持原职责。
- 新战斗规则、数值配平、额外技能、联机、持久化、性能压测；不改 `v3/` 或旧原型。
- 未创建 commit；用户只要求实施与记录，没有提交授权。

## 6. 结果校准

本轮先后发现并修正：冻结友方被错误列为 PrepSwap 候选、无 Current 武器仍派生攻击、旧测试未登记订单源或未等待 Setup 完成、公开快照反射顺序漂移、EOL 噪声污染 diff。最终代码/文档状态应以本轮末尾 `verify.bat --no-pause` 实际输出为准；历史中间失败不计作验收结论。
