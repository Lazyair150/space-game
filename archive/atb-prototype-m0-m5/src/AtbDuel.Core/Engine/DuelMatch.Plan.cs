using System.Collections.Immutable;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.Errors;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;

namespace AtbDuel.Core.Engine;

internal sealed partial class DuelMatch
{
    public PreviewResult PreviewPlan(Side side, ActionPlan plan) =>
        AnalyzePlan(State, side, plan, simulate: true);

    public CoreResult SubmitPlan(Side side, ActionPlan plan)
    {
        var analysis = AnalyzePlan(State, side, plan, simulate: false);
        if (analysis.Error is { } error)
            return new CoreResult(false, error, ImmutableArray<DuelEvent>.Empty);
        if (State.PendingAction is not { } activeId)
            return CoreResult.Fail(DuelErrorCode.NoPendingAction);

        var working = State.Clone();
        working.Revision++;
        var revision = working.Revision;
        var events = new List<DuelEvent>();
        var actor = working.FindUnit(activeId)!;

        events.Add(new ActionCommittedEvent(revision, actor.Id, plan));
        ExecuteActionSteps(working, actor, plan, revision, events);

        var timingContext = Timing.CreateContext(working, revision, events);
        Timing.Policies.Consumption.CompleteAction(timingContext, actor, plan);
        events.Add(new ActionEndedEvent(revision, actor.Id));
        working.PendingAction = null;
        Timing.ReconcileTiming(timingContext, TimingChangeReason.ActionResolved);

        State = working;
        return CoreResult.Ok(events.ToImmutableArray());
    }

    private PreviewResult AnalyzePlan(DuelState state, Side side, ActionPlan plan, bool simulate)
    {
        if (state.Phase != Phase.Battle)
            return PreviewResult.Fail(DuelErrorCode.InvalidPhase, "只有战斗阶段才能指派行动。");

        if (state.PendingAction is not { } activeId)
            return PreviewResult.Fail(DuelErrorCode.NoPendingAction, "当前没有待指派的行动。");

        var active = state.FindUnit(activeId);
        if (active is null || active.Dead)
            return PreviewResult.Fail(DuelErrorCode.NoPendingAction, "待行动单位不存在或已死亡。");

        if (active.Owner != side)
            return PreviewResult.Fail(DuelErrorCode.WrongSide, "只有待行动单位的所有者可以指派行动。");

        if (plan is null || plan.Prep is null || plan.Combat is null)
            return PreviewResult.Fail(DuelErrorCode.InvalidPlan, "行动计划结构无效。");

        if (!ActionCatalog.TryPrep(plan.Prep.Kind, out var prepDefinition) ||
            !ActionCatalog.TryCombat(plan.Combat.Kind, out var combatDefinition))
        {
            return PreviewResult.Fail(DuelErrorCode.InvalidPlan, "行动计划包含未注册的操作种类。");
        }

        if (prepDefinition.TargetPolicy == ActionTargetPolicy.Required && plan.Prep.TargetUnitId is null)
            return PreviewResult.Fail(DuelErrorCode.InvalidPlan, "换位必须指定相邻队友。");

        if (prepDefinition.TargetPolicy == ActionTargetPolicy.Forbidden && plan.Prep.TargetUnitId is not null)
            return PreviewResult.Fail(DuelErrorCode.InvalidPlan, "该整备操作不得携带目标。");

        if (combatDefinition.TargetPolicy == ActionTargetPolicy.Forbidden && plan.Combat.TargetUnitId is not null)
            return PreviewResult.Fail(DuelErrorCode.InvalidPlan, "未选择交战操作时不得指定目标。");

        switch (prepDefinition.Operation)
        {
            case OperationKind.Swap:
            {
                var target = plan.Prep.TargetUnitId is { } swapId ? state.FindUnit(swapId) : null;
                if (target is null || target.Dead || target.Owner != active.Owner ||
                    target.Id == active.Id || Distance(active.Cell, target.Cell) != 1)
                {
                    return PreviewResult.Fail(DuelErrorCode.NoValidSwapTarget, "换位目标必须是相邻存活的己方单位。");
                }

                break;
            }
            case OperationKind.Switch:
                if (active.ReserveWeapon is null)
                    return PreviewResult.Fail(DuelErrorCode.NoReserveWeapon, "该单位没有后备武器可供切换。");
                break;
        }

        var viewState = state.Clone();
        var viewActor = viewState.FindUnit(activeId)!;
        if (plan.Order == ActionOrder.PrepFirst)
            ApplyPrepSilently(viewState, viewActor, plan.Prep);

        var viewCell = viewActor.Cell;
        var viewWeapon = viewActor.CurrentWeapon is null ? null : Content.Weapon(viewActor.CurrentWeapon.DefId);
        var viewSkill = viewWeapon is null ? null : Content.SkillFor(viewWeapon.Category);
        var attackCandidates = GetAttackCandidates(viewState, viewActor, viewWeapon);
        var skillCandidates = viewSkill is null
            ? new List<UnitState>()
            : GetTargetCandidates(viewState, viewActor, viewSkill.TargetSide, viewSkill.Range, viewSkill.AllowSelf);

        var containsRandom = false;
        switch (combatDefinition.Operation)
        {
            case null:
                break;

            case OperationKind.Attack:
            {
                var mode = viewWeapon?.TargetMode ?? TargetMode.Single;
                if (mode == TargetMode.Single)
                {
                    if (plan.Combat.TargetUnitId is not { } targetId)
                        return PreviewResult.Fail(DuelErrorCode.TargetRequired, "单体攻击必须指定射程内的存活敌人。");

                    if (!attackCandidates.Any(u => u.Id == targetId))
                        return PreviewResult.Fail(DuelErrorCode.TargetInvalid, "攻击目标不在射程内、已死亡或阵营不符。");
                }
                else
                {
                    if (plan.Combat.TargetUnitId is not null)
                        return PreviewResult.Fail(DuelErrorCode.TargetNotAllowed, "该目标模式不允许指定单一目标。");

                    containsRandom = mode == TargetMode.Random;
                }

                break;
            }

            case OperationKind.Skill:
            {
                if (viewWeapon is null || viewSkill is null)
                    return PreviewResult.Fail(DuelErrorCode.SkillUnavailable, "没有武器或该武器类别没有可用技能。");

                if (skillCandidates.Count == 0)
                    return PreviewResult.Fail(DuelErrorCode.NoSkillTarget, "技能没有合法目标，不能执行。");

                if (viewSkill.TargetMode == TargetMode.Single)
                {
                    if (plan.Combat.TargetUnitId is not { } targetId)
                        return PreviewResult.Fail(DuelErrorCode.TargetRequired, "单体技能必须指定合法目标。");

                    if (!skillCandidates.Any(u => u.Id == targetId))
                        return PreviewResult.Fail(DuelErrorCode.TargetInvalid, "技能目标不在射程内、已死亡或阵营不符。");
                }
                else
                {
                    if (plan.Combat.TargetUnitId is not null)
                        return PreviewResult.Fail(DuelErrorCode.TargetNotAllowed, "该目标模式不允许指定单一目标。");

                    containsRandom = viewSkill.TargetMode == TargetMode.Random;
                }

                break;
            }
        }

        var deterministicEvents = ImmutableArray<DuelEvent>.Empty;
        if (simulate && !containsRandom)
        {
            var simulatedState = state.Clone();
            var simulatedActor = simulatedState.FindUnit(activeId)!;
            var simulatedEvents = new List<DuelEvent>();
            ExecuteActionSteps(simulatedState, simulatedActor, plan, state.Revision + 1, simulatedEvents);
            deterministicEvents = simulatedEvents.ToImmutableArray();
        }

        var preview = new ActionPreview(
            activeId,
            plan.Order,
            viewCell,
            viewWeapon?.Range ?? 1,
            viewWeapon,
            viewWeapon is null,
            viewSkill,
            attackCandidates.Select(u => u.Id).ToImmutableArray(),
            skillCandidates.Select(u => u.Id).ToImmutableArray(),
            containsRandom,
            combatDefinition.Operation == OperationKind.Skill ? viewActor.CurrentWeapon?.Id : null,
            combatDefinition.Operation == OperationKind.Skill ? viewActor.ReserveWeapon?.Id : null,
            deterministicEvents);

        return PreviewResult.Ok(preview);
    }

    private static void ApplyPrepSilently(DuelState state, UnitState actor, PrepAction prep)
    {
        switch (prep.Kind)
        {
            case PrepKind.Swap:
            {
                var target = state.FindUnit(prep.TargetUnitId!.Value)!;
                (actor.Cell, target.Cell) = (target.Cell, actor.Cell);
                break;
            }
            case PrepKind.Switch:
            {
                var oldCurrent = actor.CurrentWeapon;
                var reserve = actor.ReserveWeapon!;
                reserve.Revealed = true;
                if (oldCurrent is not null)
                    oldCurrent.Revealed = true;
                actor.CurrentWeapon = reserve;
                actor.ReserveWeapon = oldCurrent;
                break;
            }
        }
    }

    private void ExecuteActionSteps(
        DuelState state,
        UnitState actor,
        ActionPlan plan,
        int revision,
        List<DuelEvent> events)
    {
        if (plan.Order == ActionOrder.PrepFirst)
        {
            ExecutePrep(state, actor, plan.Prep, revision, events);
            ExecuteCombat(state, actor, plan.Combat, revision, events);
        }
        else
        {
            ExecuteCombat(state, actor, plan.Combat, revision, events);
            ExecutePrep(state, actor, plan.Prep, revision, events);
        }
    }

    private void ExecutePrep(
        DuelState state,
        UnitState actor,
        PrepAction prep,
        int revision,
        List<DuelEvent> events)
    {
        var definition = ActionCatalog.Prep(prep.Kind);
        switch (definition.Operation)
        {
            case null:
                return;

            case OperationKind.Swap:
            {
                var target = prep.TargetUnitId is { } targetId ? state.FindUnit(targetId) : null;
                if (target is null || target.Dead || target.Owner != actor.Owner || target.Id == actor.Id)
                {
                    events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Swap, SkipReason.TargetUnavailable));
                    return;
                }

                if (Distance(target.Cell, actor.Cell) != 1)
                {
                    events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Swap, SkipReason.TargetNotAdjacent));
                    return;
                }

                var actorCell = actor.Cell;
                actor.Cell = target.Cell;
                target.Cell = actorCell;
                events.Add(new PositionSwappedEvent(revision, actor.Id, target.Id, actor.Cell, target.Cell));
                return;
            }

            case OperationKind.Switch:
            {
                if (actor.ReserveWeapon is null)
                {
                    events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Switch, SkipReason.NoReserveWeapon));
                    return;
                }

                var oldCurrent = actor.CurrentWeapon;
                var reserve = actor.ReserveWeapon;
                reserve.Revealed = true;
                if (oldCurrent is not null)
                    oldCurrent.Revealed = true;

                actor.CurrentWeapon = reserve;
                actor.ReserveWeapon = oldCurrent;
                events.Add(new WeaponSwitchedEvent(
                    revision,
                    actor.Id,
                    reserve.Id,
                    reserve.DefId,
                    oldCurrent?.Id,
                    reserve.Id));
                return;
            }

            default:
                throw new InvalidOperationException($"整备动作 {definition.Id} 缺少结算实现。");
        }
    }

    private void ExecuteCombat(
        DuelState state,
        UnitState actor,
        CombatAction combat,
        int revision,
        List<DuelEvent> events)
    {
        var definition = ActionCatalog.Combat(combat.Kind);
        switch (definition.Operation)
        {
            case null:
                return;
            case OperationKind.Attack:
                ExecuteAttack(state, actor, combat, revision, events);
                return;
            case OperationKind.Skill:
                ExecuteSkill(state, actor, combat, revision, events);
                return;
            default:
                throw new InvalidOperationException($"交战动作 {definition.Id} 缺少结算实现。");
        }
    }

    private void ExecuteAttack(
        DuelState state,
        UnitState actor,
        CombatAction combat,
        int revision,
        List<DuelEvent> events)
    {
        var weapon = actor.CurrentWeapon is null ? null : Content.Weapon(actor.CurrentWeapon.DefId);
        var hitCount = weapon?.HitCount ?? 1;
        var damage = weapon?.DamagePerHit ?? 1;
        var range = weapon?.Range ?? 1;
        var mode = weapon?.TargetMode ?? TargetMode.Single;
        var weaponDefId = weapon?.Id;

        for (var hit = 0; hit < hitCount; hit++)
        {
            var eligible = state.Units
                .Where(u => !u.Dead && u.Owner != actor.Owner && Distance(actor.Cell, u.Cell) <= range)
                .OrderBy(u => u.Id.Value, StringComparer.Ordinal)
                .ToList();

            if (eligible.Count == 0)
                break;

            switch (mode)
            {
                case TargetMode.Single:
                {
                    var target = combat.TargetUnitId is { } targetId ? state.FindUnit(targetId) : null;
                    if (target is null || target.Dead || target.Owner == actor.Owner ||
                        Distance(actor.Cell, target.Cell) > range)
                    {
                        return;
                    }

                    ApplyDamage(state, actor.Id, target, OperationKind.Attack, damage, weaponDefId, revision, events);
                    break;
                }

                case TargetMode.Group:
                    foreach (var target in eligible)
                        ApplyDamage(state, actor.Id, target, OperationKind.Attack, damage, weaponDefId, revision, events);
                    break;

                case TargetMode.Random:
                {
                    var index = PickRandomIndex(state, revision, events, RandomPurpose.RandomAttackTarget, eligible);
                    ApplyDamage(state, actor.Id, eligible[index], OperationKind.Attack, damage, weaponDefId, revision, events);
                    break;
                }
            }
        }
    }

    private void ExecuteSkill(
        DuelState state,
        UnitState actor,
        CombatAction combat,
        int revision,
        List<DuelEvent> events)
    {
        var weaponInstance = actor.CurrentWeapon;
        if (weaponInstance is null)
        {
            events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Skill, SkipReason.NoCurrentWeapon));
            return;
        }

        var weaponDef = Content.Weapon(weaponInstance.DefId);
        var skill = Content.SkillFor(weaponDef.Category);
        if (skill is null)
        {
            events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Skill, SkipReason.SkillUnavailable));
            return;
        }

        var candidates = GetTargetCandidates(state, actor, skill.TargetSide, skill.Range, skill.AllowSelf);
        if (candidates.Count == 0)
        {
            events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Skill, SkipReason.NoValidTarget));
            return;
        }

        UnitState? singleTarget = null;
        if (skill.TargetMode == TargetMode.Single)
        {
            singleTarget = combat.TargetUnitId is { } targetId
                ? candidates.FirstOrDefault(u => u.Id == targetId)
                : null;
            if (singleTarget is null)
            {
                events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Skill, SkipReason.TargetInvalid));
                return;
            }
        }
        else if (combat.TargetUnitId is not null)
        {
            events.Add(new OperationSkippedEvent(revision, actor.Id, OperationKind.Skill, SkipReason.TargetInvalid));
            return;
        }

        events.Add(new SkillCastEvent(revision, actor.Id, weaponDef.Id, skill.Id));

        switch (skill.TargetMode)
        {
            case TargetMode.Single:
                ApplySkillEffect(state, actor.Id, singleTarget!, skill, weaponDef.Id, revision, events);
                break;

            case TargetMode.Group:
                foreach (var target in candidates)
                    ApplySkillEffect(state, actor.Id, target, skill, weaponDef.Id, revision, events);
                break;

            case TargetMode.Random:
            {
                var remaining = candidates.ToList();
                var count = Math.Min(skill.MaxTargets, remaining.Count);
                for (var i = 0; i < count; i++)
                {
                    var index = PickRandomIndex(state, revision, events, RandomPurpose.RandomSkillTarget, remaining);
                    var target = remaining[index];
                    remaining.RemoveAt(index);
                    ApplySkillEffect(state, actor.Id, target, skill, weaponDef.Id, revision, events);
                }

                break;
            }
        }

        var consumed = weaponInstance;
        var promoted = actor.ReserveWeapon;
        if (promoted is not null)
        {
            promoted.Revealed = true;
            actor.CurrentWeapon = promoted;
            actor.ReserveWeapon = null;
        }
        else
        {
            actor.CurrentWeapon = null;
        }

        events.Add(new WeaponConsumedEvent(
            revision,
            actor.Id,
            consumed.Id,
            consumed.DefId,
            promoted?.Id,
            promoted?.DefId));
    }

    private void ApplySkillEffect(
        DuelState state,
        UnitId sourceId,
        UnitState target,
        SkillDef skill,
        WeaponDefId carrierWeaponDefId,
        int revision,
        List<DuelEvent> events)
    {
        if (skill.Effect == EffectKind.Damage)
        {
            ApplyDamage(state, sourceId, target, OperationKind.Skill, skill.Value, carrierWeaponDefId, revision, events);
            return;
        }

        ApplyHeal(sourceId, target, skill, revision, events);
    }

    private void ApplyDamage(
        DuelState state,
        UnitId sourceId,
        UnitState target,
        OperationKind sourceOperation,
        int requestedAmount,
        WeaponDefId? weaponDefId,
        int revision,
        List<DuelEvent> events)
    {
        if (target.Dead)
            return;

        var before = target.Hp;
        var after = Math.Max(0, before - requestedAmount);
        target.Hp = after;
        var died = after == 0;
        if (died)
            target.Dead = true;

        events.Add(new DamageAppliedEvent(
            revision,
            sourceId,
            target.Id,
            sourceOperation,
            requestedAmount,
            before,
            after,
            weaponDefId,
            died));
        if (died)
            events.Add(new UnitDiedEvent(revision, target.Id));
    }

    private static void ApplyHeal(
        UnitId sourceId,
        UnitState target,
        SkillDef skill,
        int revision,
        List<DuelEvent> events)
    {
        if (target.Dead)
            return;

        var before = target.Hp;
        var after = Math.Min(target.MaxHp, before + skill.Value);
        target.Hp = after;
        events.Add(new HealAppliedEvent(revision, sourceId, target.Id, skill.Id, skill.Value, before, after));
    }

    private static int PickRandomIndex(
        DuelState state,
        int revision,
        List<DuelEvent> events,
        RandomPurpose purpose,
        List<UnitState> candidates)
    {
        if (candidates.Count <= 0)
            throw new InvalidOperationException("随机选择必须有候选。");

        if (candidates.Count == 1)
            return 0;

        var index = state.Rng.NextInt(candidates.Count);
        events.Add(new RandomResolvedEvent(revision, purpose, candidates.Count, index, candidates[index].Id));
        return index;
    }
}
