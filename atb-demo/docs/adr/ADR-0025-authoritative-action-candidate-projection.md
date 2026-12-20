# ADR-0025：权威行动候选投影（武器主动技能接线的前端收口）

- 编号：ADR-0025
- 状态：已接受（方向由用户 m14130 明确裁决；本文为实施后补记，不伪称事前评审）
- 日期：2026-12-20
- 决策项：用户 m14130 的 E1/E2/E3/G1/G2 实施，其中 E2/G1 要求把可攻击目标计算收口到权威候选
- 上游/依据：用户 m14130；`docs/51` E1/E2/E3/G1/G2；`docs/54`；已接受 ADR-0008/0011/0014/0024
- 不变量：不改 `v3/` 或旧原型；不改内容 2.5.0；不改既有技能/武器数值；不改变草稿私有/可逆/expectedRevision 事务与“订单仅 Delivered 生效”；不启动 G7 时间、G9 回放、C1/D2 信息契约扩层、D3 故障恢复
- 预期影响面：Authority 新增只读候选查询与 `AuthorityActionCandidate`；Contracts API `0.1.0-preview.7`；Host `/api/state` 的 `HostStateDto` 增 `availableActions`；库式页面改用候选渲染 `combat.attack`、`combat.skill` 的按钮/目标选择。Kernel、Characters、ResourceWorld 规则无改动。

## 1. 背景

用户 m13927 要求对 `docs/51`/`docs/52`/`docs/53` 做三层判据审视；助手只读取证指出武器主动技能 `combat.skill` 的正式路径未接通（`AuthoritySession` 调 `KernelMatch.Create` 未传 `skills`），且前端没有入口。用户 m14130 裁决：

1. E1 必修，保持内核合法性，前端按 `targetMode` 分支；先红灯测试。并指出“权威返回可用行动候选”是会改公共契约的长期方向。
2. E2 必修，前端射程预筛应“收口到权威候选或统一投影判定”，若新增候选契约再 ADR。
3. E3 必修，直接使用权威已提供的明确行动者身份，不再靠 JSON 字符串 diff 推断行动者。
4. G1 开放武器主动技能：把 `setup.Skills` 按 `skill.Category` 构造的 `SkillProfile` 字典传入既有 `KernelMatch.Create(skills:)`；先红灯验证正式 Authority 路径的合法目标/拒绝码/伤害或治疗，不影响订单仅 Delivered 生效。前端按技能 targetMode/range/targetSide 分支，“规则收口到权威候选，别在 UI 复制一套”。
5. G2 补 `prep.swap` 入口，沿用既有动作契约与 expectedRevision 事务。
6. G7/G9/C1/D2/D3 仍等单独裁决，未动。

## 2. 决策

### 2.1 权威侧只读候选

- `AtbDuel.Authority/AuthorityActionCandidates.cs` 的 `AuthoritySession.GetActionCandidates(PlayerSide seat)` **只读**返回 `IReadOnlyList<AuthorityActionCandidate>`；`AuthorityActionCandidate { required string ActionId; int? TargetUnitId; ProjectedOrderSkill? Skill; }`。
- 仅当对局 Active、`pendingUnitId` 属于请求席且草稿归该席时返回；否则空列表（fail-closed）。
- 在 `_match.BeginSimulation()` 得到的私有仿真上先重放该席当前草稿步骤（用与真实提交相同的 `PlanStep`/动作目录）；若任一已有步骤被拒，不返回候选。该仿真不推进真实 revision、不产生事件、不修改 live 状态，也不是玩家草稿。
- 对每个已注册动作（按 `ActionId` ordinal 稳定排序）先试 `targetUnitId = null`；若合法即只产出一个无目标候选（覆盖 Group/Random 普攻、无目标治疗/换位/空目标技能等），不再为它枚举单位；否则按存活单位 id ordinal 枚举目标，以实际合法性判定产出明确目标候选。候选不是另一套规则：合法性仍由同一个 `ActionPipeline`/动作定义给出。
- `Skill` 仅对 `combat.skill` 填写：从仿真快照取行动者当前武器，由其类别找内容中的 `SkillDefinition`，复用的 `ProjectSkillMetadata` 投影只发技能规则元数据，不带角色域引用/对手私有信息。订单技能仍走既有订单桥接与 Delivered 结算。

### 2.2 合同与 Host/UI

- 这是公共查询面扩展：新 Authority 类型/方法；Host `HostStateDto.AvailableActions`（JSON `availableActions`）是新增字段；`AtbDuelApi.Version` 升到 `0.1.0-preview.7`。API 字段缺省时旧页面仍能工作（null → 空列表）。
- `app.js` 使用权威候选渲染普通攻击和武器主动技能的按钮/目标下拉/状态文案；不在页面里为这些动作重算射程、侧别、目标模式或合法性。
- `prep.swap` 候选来自同一权威查询；UI 仅显示权威给出的换位目标。`combat.order` 的目标选择仍沿用原有 `legalOrderTargets`/订单读数路径，本轮没有把它并入新候选契约。
- E3 的明确行动者：`AuthorityDraftView`/`ActionDraft` 的 `ActorUnitId` 由 Authority 在创建草稿时直接填入，Host `HostDraftDto` 透传；页面用 `draft.actorUnitId` 指向己方单位，删掉 `JSON.stringify` 比较推断 `draftOwnUnit()` 的方法。
- API 字段为加法式扩展；不修改 `AtbDuel.ResourceWorld`、Kernel 合法性、内容版本或已有行动语义。

## 3. 备选与取舍

- **仅在前端按 `targetMode` 分支并本地筛射程**：能过 E1/E2 的表面例子，但前端会复制技能/射程/存活/侧别规则，双源易漂移，不满足 m14130 G1/E2 的收口要求。
- **将候选写回草稿再取消以询问合法性**：会创建草稿/推进 revision 或依赖回退，违反只读查询与“先补红灯再实现”的最小暴露，不接受。
- **只加按钮不做技能接线**：`CombatSkillAction` 会因 `_skills` 空字典返回 `NoSkillAvailable`，正是否决方案；因此 Authority 构造 `KernelMatch` 时按 `skill.Category` 传全部 `SkillProfile`，同一内容 `skills[]` 同时按 `skillId` 供订单、按 `category` 供武器主动技能，不新建定义。
- **另造武器→技能映射或改内容版本/契约**：用户已核实内容包 `SkillDefinition.Category` 就是武器类别键，不必也不得另造。

## 4. 验证义务（已由后续实现与测试覆盖）

- Authority 正式路径：武器主动技能可用时不再 `NoSkillAvailable`；无技能/非法目标拒绝码正确；单体/群攻/随机目标规则；伤害/治疗效果；订单仅 Delivered 生效不被改变；候选查询不创建/改变真实草稿、revision、事件或 RNG。
- 候选/草稿/确认一致性：候选产出的 TargetUnitId（null 或具体）可直接构造合法草稿，且同根、同前缀、确认等价；无权限席、非当前行动者、无效草稿返回空。
- Host HTTP：`availableActions` 随状态返回，旧 JSON 缺字段兼容；浏览器三种模式（单体主动技能选权威目标、群攻/随机主动技能无目标、普攻群攻/随机无目标、换位按钮）实跑与截图。
- 红灯到绿灯的全量计数与真实浏览器证据见 `docs/54`；不以此 ADR 追认 G7/G9/C1/D2/D3。

## 5. 流程说明

用户 m14130 先明确“权威候选方向认可”，同时要求该候选契约“另立小 ADR”。实际实施顺序是先写并跑失败测试、再改生产代码，**ADR 文本在实现与浏览器验证之后才补写**；因此本文不是事前评审，不应被引用为已履行“先 ADR 再改公共契约”的顺序。方向授权来自用户 m14130，候选的加法式合同与未包含项以本文和 `docs/54` 明示，留待用户复核。

## 6. 遗留、边界与复核

- 本轮只落地用户 m14130 明示的 E1/E2/E3/G1/G2；**G7 时间体验、G9 回放导出导入、C1/D2 私有信息扩层、D3 `CommitFaulted` 故障后语义**仍未裁决，不在本文授权范围。
- G1 只接通“当前武器类别 → 一个技能”的既有字典入口；同一 `category` 多技能的选择/轮换未定义、未实现，不宣称已支持任意多主动技能。`combat.order` 的目标选择仍走原订单读数路径，本轮没有并入候选契约。
- 代码改动、红灯→绿灯、真实 headless Edge 与全量验证证据见 `docs/54`；任何后续实现仍须遵守三层判据，不能以本文的形式化自洽反推方向合理。
