# ADR-0031: Skill-instance-owned order plans and unified skill execution

- 状态：已接受（2026-12-22）

- Status: Accepted
- Date: 2026-12-22
- Supersedes: [ADR-0023](ADR-0023-order-as-skill-content-bound-effect-and-role-granted-authority.md)

## Context

ADR-0023 treated an order definition as the owner of one skill binding. Runtime resolution therefore coupled a resource recipe to one shared skill definition and made the order itself appear to grant the skill. That model cannot express the required ownership rules:

- a character owns intrinsic skills;
- each concrete weapon instance owns its own skills;
- a weapon type grants defaults, but two copies of that weapon must not share mutable skill instances;
- a skill instance can bind multiple resource-order plans;
- different order difficulties select explicitly authored effect tiers;
- only the currently equipped weapon's skills are available, while a reserve weapon retains its skills for a later switch.

The previous direct `combat.skill` action also allowed an effect to execute without completing a resource order. That bypasses the resource economy and makes order delivery and skill activation two separate rule paths.

## Decision

### 1. Separate shared definitions from owned instances

- `SkillDefinition` is shared immutable content. It describes effect semantics, target rules and explicitly authored power tiers.
- `SkillInstance` is the concrete owned skill. It has a stable `SkillInstanceId`, a `DefinitionId`, an owner reference, and its own list of `SkillOrderPlanDefinition` values.
- `SkillOwnerRef` distinguishes character ownership from concrete weapon-instance ownership.
- `SkillLibrary` is an immutable owner-scoped collection. `CharacterSkillLibrary` exposes the character's own skills plus a live current-weapon view; it does not transfer or duplicate weapon-owned instances.
- Weapon definitions grant default skill definition IDs and default order-plan grants. The authority materializes a new skill instance for each concrete weapon instance. `AdditionalSkillIds` and per-instance plan configuration support individual weapon customization without mutating the weapon template.
- Role definitions can grant character-owned default skills and their order-plan grants.

Instance IDs are deterministic from the character instance, weapon-instance slot identity and skill definition ID. Switching current/reserve weapons changes availability, not identity or ownership.

### 2. One formal action path

The canonical action is `combat.use_skill`. Its plan step carries:

- `SkillInstanceId`: the exact owned skill instance;
- `SkillOrderPlanId`: the exact plan owned by that skill;
- `OptionId`: the installed resource-order module instance;
- `OptionVersion`: the owner-domain readout token;
- target selection, when the skill's target semantics require it.

Candidate generation, preview and execution use the same Kernel `ActionPipeline`. The Kernel verifies that the selected skill instance is registered to the acting character and, for weapon skills, belongs to the exact current weapon instance. The Authority order port independently resolves the instance and plan against the order definition and difficulty. The UI cannot authorize a skill by supplying a definition ID alone. The Host composer serializes these exact candidate identifiers, and the baseline AI receives the same `AuthorityActionCandidate` list through `ControllerDecisionContext`; neither client reconstructs skill legality or chooses an order outside the ActionPipeline.

The former direct `combat.skill` action is removed. `combat.order` remains only as a compatibility input alias for old clients/content; new content and candidates use `combat.use_skill`.

### 3. Resource delivery gates the effect

The execution sequence is:

1. validate the selected skill instance and its owner;
2. validate the selected instance-owned plan and installed order module;
3. preview the resource order using the current readout token;
4. execute the order through the CharacterDomain/ResourceWorld boundary;
5. apply the skill effect only when the terminal order outcome is `Delivered`;
6. record the selected skill instance and plan on the owner-visible order-resolution event.

Failed, aborted, faulted, blocked, cancelled, or otherwise non-delivered outcomes do not apply a skill effect. Weapon state is never consumed or switched by skill use.

Plans are reusable by default. Reuse is governed by the resource order's normal availability and lifecycle policy; no hidden one-use-per-battle rule is introduced.

### 4. Explicit power tiers and resource-cost floor

Each `SkillDefinition` may declare multiple `SkillPowerTierDefinition` entries. A tier explicitly specifies:

- order difficulty;
- effect value;
- maximum targets;
- minimum total resource jars required.

There is no implicit difficulty-to-damage formula. The selected plan's order difficulty must match an authored tier. Content validation, preparation validation, candidate generation and authoritative order resolution all check that the order's resource requirement meets that tier's minimum. A low-cost order cannot expose or execute a higher tier merely by declaring a high difficulty value.

The minimum is authored per tier, not inferred from a hidden balance formula. More detailed resource valuation can be introduced later as a separate economy decision.

### 5. Transaction, retry and replay semantics

The change preserves the existing single-process Authority transaction boundary:
- ephemeral previews use a distinct `CreatePreviewFork` path and never consume a cached transaction standby; staged transaction forks remain separate from disposable UI/AI simulations;

- preview and execution operate on the staged Authority branch;
- the order-domain result and Kernel effect are promoted together only when the enclosing action is accepted;
- non-delivery produces no skill effect;
- no asynchronous event bus, Outbox/Inbox or eventual-consistency mechanism is introduced.

The intent fingerprint includes `SkillInstanceId` and `SkillOrderPlanId`, so reusing an intent ID with a different skill/plan is not mistaken for the same command. Kernel canonical replay data includes character skill IDs, weapon skill IDs, skill instance identity, plan selections and the resulting order-resolution metadata.

The owner projection exposes character skills and current-weapon skills as separate libraries. Reserve-weapon skills are not included in the current availability view. Skill instance and plan IDs on resolution events are owner-private; opponent/public projections do not receive them.

## Content migration

The base content pack no longer binds order definitions through `SkillId`. Instead:

- `WeaponDefinition.DefaultSkillIds` grants weapon skills;
- `WeaponDefinition.DefaultSkillOrderPlans` binds order recipes to those skills;
- `RoleCoreDefinition.DefaultSkillIds` and `DefaultSkillOrderPlans` provide the equivalent for character skills;
- `SkillDefinition.PowerTiers` carries explicit effect tiers and minimum resource costs.

The nullable `OrderModuleDefinition.SkillId` remains as a migration-only compatibility field for older packs and tests. New content must use skill-owned plan grants. It is not consulted by the canonical `combat.use_skill` path when an instance and plan are selected.

## Consequences

- Weapon categories remain descriptive metadata and no longer select a skill at runtime.
- Multiple skills can coexist on one weapon, and one skill instance can offer multiple order plans.
- Current/reserve switching changes the available weapon-skill view without moving or recreating instances.
- Character skills and weapon skills share the same action and order execution pipeline but retain different owners.
- Resource cost, effect tier and execution result are checked at more than one trust boundary.
- The older ADR-0023 order-owned binding is superseded; its migration field remains only to read legacy data while content moves to this model.

## Implementation anchors

- `AtbDuel.Characters/Domain/SkillInstances.cs`
- `AtbDuel.Characters/Content/ContentDefinitions.cs`
- `AtbDuel.Characters/Content/ContentPackV2.cs`
- `AtbDuel.Characters/Content/ContentValidation.cs`
- `AtbDuel.Authority/Composition/AuthoritySkillCatalog.cs`
- `AtbDuel.Authority/AuthorityOrderPort.cs`
- `AtbDuel.Authority/AuthorityActionCandidates.cs`
- `AtbDuel.Authority/Controllers/ControllerAbstractions.cs`
- `AtbDuel.Authority/Transactions/AuthorityPreviewForks.cs`
- `AtbDuel.Kernel/Actions/BaselineActions.cs`
- `AtbDuel.Kernel/State/StateFacts.cs`
- `AtbDuel.Host/wwwroot/app.js`

## 6. 实施验证与边界

- 实现与测试锚点见本 ADR 的 Implementation anchors；专项测试覆盖技能实例所有权、当前武器授权、多个订单方案、难度到 PowerTier 的精确匹配、Delivered 门控、玩家与 AI 共用 ActionPipeline，以及内容迁移校验。
- 根操作级因果关联由 ADR-0033 单独规定：本 ADR 只规定技能订单动作必须走统一事务与回放路径，不另行定义 OperationId。
- 本次集成门禁要求治理脚本、Release Build 与完整 Next solution tests 全部通过。2026-12-22 首轮 CI 曾发现 ADR 元数据/冻结哈希登记不完整；已补齐 ADR 元数据、对账既有冻结哈希差异，并扩大 CI 触发路径。随后在代码提交 `a19d02eab01be6857e92d32da83bc97af77b36cd` 上，Push run `51068561975` 与 PR run `51068570647` 的 Governance、Restore、Release Build、完整 Solution Test 均通过；测试结果为 927 passed / 0 failed / 0 skipped。多步骤根 ID 测试使用两个 PlanStep（切换武器、攻击），并断言两个 ActionStepExecuted 事件共享同一 RootOperationId。
- 不改变冻结的 `v3/`、旧原型与原始素材；不引入全局 ActionManager、ECS 或全局事件总线。
