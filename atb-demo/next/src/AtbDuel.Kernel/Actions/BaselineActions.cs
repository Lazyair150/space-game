namespace AtbDuel.Kernel;

internal static class BaselineActions
{
    public const string PrepSwap = "prep.swap";
    public const string PrepSwitch = "prep.switch";
    public const string CombatAttack = "combat.attack";
    public const string CombatSkill = "combat.skill";
    public const string CombatOrder = "combat.order";

    public static IActionDefinition[] CreateAll() =>
    [
        new PrepSwapAction(),
        new PrepSwitchAction(),
        new CombatAttackAction(),
        new CombatSkillAction(),
        new CombatOrderAction(),
    ];
}

internal sealed class PrepSwapAction : IActionDefinition
{
    public string ActionId => BaselineActions.PrepSwap;
    public ActionLockSlot LockSlot => ActionLockSlot.Prep;
    public string? RequiredCapability => KernelCapabilities.PrepSwap;

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        if (step.TargetUnitId is not UnitId targetId)
        {
            return ActionRejectCode.TargetRequired;
        }

        var other = ctx.Find(targetId);
        if (other is null)
        {
            return ActionRejectCode.TargetNotFound;
        }

        if (ctx.IsDead(other.Id))
        {
            return ActionRejectCode.TargetDead;
        }

        if (ctx.IsFrozen(other.Id))
        {
            return ActionRejectCode.TargetFrozen;
        }

        if (other.Id == actor.Id)
        {
            return ActionRejectCode.TargetSelfNotAllowed;
        }

        if (other.Side != actor.Side)
        {
            return ActionRejectCode.TargetMustBeAlly;
        }

        if (Math.Abs(other.Cell - actor.Cell) != 1)
        {
            return ActionRejectCode.TargetNotAdjacent;
        }

        return null;
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var other = ctx.Find(step.TargetUnitId!.Value)!;
        var actorCell = actor.Cell;
        var otherCell = other.Cell;
        actor.Cell = otherCell;
        other.Cell = actorCell;
        if (ctx.IsPreview)
        {
            ctx.RecordPreview(new PreviewEffect(PreviewEffectKind.Swap, actor.Id, other.Id));
            if (ctx.OrderActions is IPrepSwapPreviewPort previewEffects
                && !previewEffects.OnPrepSwapPreview(actor.Id, other.Id))
            {
                ctx.RequestAbortRemainingSteps();
            }
            return;
        }

        var swappedEventId = ctx.Emit(new UnitsSwapped(actor.Id, other.Id, actorCell, otherCell));
        if (ctx.OrderActions is IPrepSwapEffectPort swapEffects
            && !swapEffects.OnPrepSwapResolved(actor.Id, other.Id, swappedEventId))
        {
            // The swap itself is already completed and stays in this plan. A fault in the
            // attached resource event only prevents subsequent steps from running.
            ctx.RequestAbortRemainingSteps();
        }
    }
}

internal sealed class PrepSwitchAction : IActionDefinition
{
    public string ActionId => BaselineActions.PrepSwitch;
    public ActionLockSlot LockSlot => ActionLockSlot.Prep;
    public string? RequiredCapability => KernelCapabilities.PrepSwitch;

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        if (step.TargetUnitId is not null)
        {
            return ActionRejectCode.TargetNotAllowed;
        }

        return actor.Reserve is null ? ActionRejectCode.ReserveMissing : null;
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var oldCurrent = actor.Current;
        var oldReserve = actor.Reserve!;
        actor.Current = oldReserve;
        actor.Reserve = oldCurrent;
        actor.Current.Revealed = true;
        ctx.MarkWeaponRevealed(actor.Id, actor.Current.InstanceId);
        if (oldCurrent is not null)
        {
            // Revealed is monotonic; an already current weapon never becomes hidden again.
            oldCurrent.Revealed = true;
            ctx.MarkWeaponRevealed(actor.Id, oldCurrent.InstanceId);
        }

        actor.WeaponTickModifier = actor.Current.Profile.TickModifier;
        if (ctx.IsPreview)
        {
            ctx.RecordPreview(new PreviewEffect(PreviewEffectKind.SwitchWeapon, actor.Id, null, actor.Current.Profile.TickModifier));
            return;
        }

        ctx.Emit(new WeaponSwitched(actor.Id, actor.Current.InstanceId, actor.Reserve?.InstanceId));
    }
}

internal sealed class CombatAttackAction : IActionDefinition
{
    public string ActionId => BaselineActions.CombatAttack;
    public ActionLockSlot LockSlot => ActionLockSlot.Combat;
    public string? RequiredCapability => KernelCapabilities.CombatAttack;

    private static WeaponProfile EffectiveProfile(UnitState actor)
        => actor.Current?.Profile ?? UnarmedProfile.Instance;

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var profile = EffectiveProfile(actor);
        if (profile.AttackMode == TargetMode.Single)
        {
            return ActionTargeting.ValidateSingleTarget(ctx, actor, step.TargetUnitId, TargetSide.Enemy, profile.Range, allowSelf: false);
        }

        if (step.TargetUnitId is not null)
        {
            return ActionRejectCode.TargetNotAllowed;
        }

        // Group/Random attacks pick their own targets, so their legality depends on the SAME
        // branch state as target selection: range and live enemies after every earlier step.
        // An empty target set is an illegal action, never a legal no-op that silently skips.
        return ActionTargeting.LegalTargets(ctx, actor, TargetSide.Enemy, profile.Range, allowSelf: false).Count == 0
            ? ActionRejectCode.NoLegalTarget
            : null;
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var profile = EffectiveProfile(actor);
        switch (profile.AttackMode)
        {
            case TargetMode.Single:
                ResolveSingle(ctx, actor, step.TargetUnitId, profile);
                break;
            case TargetMode.Group:
                ResolveGroup(ctx, actor, profile);
                break;
            case TargetMode.Random:
                ResolveRandom(ctx, actor, profile);
                break;
        }
    }

    private static void ResolveSingle(ActionContext ctx, UnitState actor, UnitId? targetId, WeaponProfile profile)
    {
        for (var hit = 0; hit < profile.HitCount; hit++)
        {
            var target = targetId is UnitId id ? ctx.Find(id) : null;
        if (target is null || ctx.IsDead(target.Id) || target.Side == actor.Side ||
                Math.Abs(target.Cell - actor.Cell) > profile.Range)
            {
                break;
            }

            ctx.ApplyDamage(actor, target, profile.DamagePerHit);
        }
    }

    private static void ResolveGroup(ActionContext ctx, UnitState actor, WeaponProfile profile)
    {
        for (var hit = 0; hit < profile.HitCount; hit++)
        {
            var targets = ActionTargeting.LegalTargets(ctx, actor, TargetSide.Enemy, profile.Range, allowSelf: false);
            if (targets.Count == 0)
            {
                break;
            }

            foreach (var target in targets)
            {
                ctx.ApplyDamage(actor, target, profile.DamagePerHit);
            }
        }
    }

    private static void ResolveRandom(ActionContext ctx, UnitState actor, WeaponProfile profile)
    {
        for (var hit = 0; hit < profile.HitCount; hit++)
        {
            var targets = ActionTargeting.LegalTargets(ctx, actor, TargetSide.Enemy, profile.Range, allowSelf: false);
            if (targets.Count == 0)
            {
                break;
            }

            if (ctx.IsPreview)
            {
                ctx.RecordPreview(new PreviewEffect(
                    PreviewEffectKind.RandomChoice,
                    actor.Id,
                    null,
                    profile.DamagePerHit,
                    targets.Count));
                continue;
            }

            var index = ctx.Rng.NextInt(targets.Count);
            var picked = targets[index];
            ctx.Emit(new RandomResolved("AttackTarget", targets.Count, index, picked.Id));
            ctx.ApplyDamage(actor, picked, profile.DamagePerHit);
        }
    }
}

internal sealed class CombatSkillAction : IActionDefinition
{
    public string ActionId => BaselineActions.CombatSkill;
    public ActionLockSlot LockSlot => ActionLockSlot.Combat;
    public string? RequiredCapability => KernelCapabilities.CombatSkill;

    private static bool TryGetSkill(ActionContext ctx, UnitState actor, out SkillProfile skill)
    {
        skill = null!;
        var registered = ctx.FindRegisteredWeaponSkill(actor);
        if (registered is null)
        {
            return false;
        }

        skill = registered;
        return true;
    }

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        if (actor.Current is null)
        {
            return ActionRejectCode.NoCurrentWeapon;
        }

        if (!TryGetSkill(ctx, actor, out var skill))
        {
            return ActionRejectCode.NoSkillAvailable;
        }

        if (skill.TargetMode == TargetMode.Single)
        {
            return ActionTargeting.ValidateSingleTarget(
                ctx, actor, step.TargetUnitId, skill.TargetSide, skill.Range, skill.AllowSelf);
        }

        if (step.TargetUnitId is not null)
        {
            return ActionRejectCode.TargetNotAllowed;
        }

        return ActionTargeting.LegalTargets(ctx, actor, skill.TargetSide, skill.Range, skill.AllowSelf).Count == 0
            ? ActionRejectCode.NoLegalTarget
            : null;
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        TryGetSkill(ctx, actor, out var skill);
        switch (skill.TargetMode)
        {
            case TargetMode.Single:
                ApplyEffect(ctx, actor, ctx.Find(step.TargetUnitId!.Value)!, skill);
                break;
            case TargetMode.Group:
                foreach (var each in ActionTargeting.LegalTargets(ctx, actor, skill.TargetSide, skill.Range, skill.AllowSelf))
                {
                    ApplyEffect(ctx, actor, each, skill);
                }

                break;
            case TargetMode.Random:
                ResolveRandom(ctx, actor, skill);
                break;
        }

        ConsumeCurrentWeapon(ctx, actor);
    }

    internal static void ResolveRandom(ActionContext ctx, UnitState actor, SkillProfile skill)
    {
        var candidates = ActionTargeting.LegalTargets(ctx, actor, skill.TargetSide, skill.Range, skill.AllowSelf);
        if (candidates.Count == 0)
        {
            return;
        }

        if (ctx.IsPreview)
        {
            ctx.RecordPreview(new PreviewEffect(
                PreviewEffectKind.RandomChoice,
                actor.Id,
                null,
                skill.Value,
                candidates.Count));
            return;
        }

        var picks = Math.Min(Math.Max(0, skill.MaxTargets), candidates.Count);
        var remaining = new List<UnitState>(candidates);
        for (var i = 0; i < picks; i++)
        {
            var index = ctx.Rng.NextInt(remaining.Count);
            var picked = remaining[index];
            ctx.Emit(new RandomResolved("SkillTarget", remaining.Count, index, picked.Id));
            ApplyEffect(ctx, actor, picked, skill);
            remaining.RemoveAt(index);
        }
    }

    internal static void ApplyEffect(ActionContext ctx, UnitState actor, UnitState target, SkillProfile skill)
    {
        if (skill.EffectKind == EffectKind.Damage)
        {
            ctx.ApplyDamage(actor, target, skill.Value);
        }
        else
        {
            ctx.ApplyHeal(actor, target, skill.Value);
        }
    }

    private static void ConsumeCurrentWeapon(ActionContext ctx, UnitState actor)
    {
        var consumed = actor.Current!;
        var promoted = actor.Reserve;
        ctx.MarkSourceLost(actor.Id, "weapon:" + consumed.InstanceId.Ordinal, "weapon-consumed");
        ctx.MarkWeaponConsumed(actor.Id, consumed.InstanceId);
        actor.Current = promoted;
        actor.Reserve = null;
        if (promoted is not null)
        {
            promoted.Revealed = true;
            ctx.MarkWeaponRevealed(actor.Id, promoted.InstanceId);
        }

        actor.WeaponTickModifier = promoted?.Profile.TickModifier ?? 0;
        if (ctx.IsPreview)
        {
            ctx.RecordPreview(new PreviewEffect(PreviewEffectKind.WeaponConsumed, actor.Id, null));
            return;
        }

        ctx.Emit(new WeaponConsumed(actor.Id, consumed.InstanceId, promoted?.InstanceId));
    }
}


/// <summary>
/// Order action: uses the combat lock and delegates the embedded v3 scheduler macro to the
/// acting unit's <see cref="IOrderActionPort"/>. A Delivered outcome then applies the one
/// skill binding declared by the order port through the same rules as weapon skills, without
/// touching weapon state. Non-delivered terminal outcomes are committed without any effect.
/// </summary>
internal sealed class CombatOrderAction : IActionDefinition
{
    public string ActionId => BaselineActions.CombatOrder;
    public ActionLockSlot LockSlot => ActionLockSlot.Combat;

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        if (ctx.OrderActions is not IOrderActionPort port)
        {
            return ActionRejectCode.OrderUnavailable;
        }

        if (step.OptionId is not int orderId)
        {
            return ActionRejectCode.OrderSelectionRequired;
        }

        if (!ctx.HasRegisteredOrderAbility(actor.Id, orderId))
        {
            return ActionRejectCode.OrderUnavailable;
        }

        if (string.IsNullOrWhiteSpace(step.OptionVersion))
        {
            return ActionRejectCode.OrderReadoutRequired;
        }

        var preview = port.PreviewOrder(new OrderActionRequest(actor.Id, orderId, step.OptionVersion));
        ActionRejectCode? readiness = preview.Readiness switch
        {
            OrderActionReadiness.Feasible => null,
            OrderActionReadiness.SelectionRequired => ActionRejectCode.OrderSelectionRequired,
            OrderActionReadiness.NotFound => ActionRejectCode.OrderNotFound,
            OrderActionReadiness.Unavailable => ActionRejectCode.OrderUnavailable,
            OrderActionReadiness.Infeasible => ActionRejectCode.OrderInfeasible,
            OrderActionReadiness.ReadoutRequired => ActionRejectCode.OrderReadoutRequired,
            OrderActionReadiness.ReadoutStale => ActionRejectCode.OrderReadoutStale,
            _ => ActionRejectCode.OrderUnavailable,
        };
        if (readiness is not null)
        {
            return readiness;
        }

        if (preview.Skill is not OrderSkillSpec skill)
        {
            return ActionRejectCode.OrderUnavailable;
        }

        ctx.VerifiedOrderPreview = preview;
        if (skill.TargetMode == TargetMode.Single)
        {
            return ActionTargeting.ValidateSingleTarget(
                ctx, actor, step.TargetUnitId, skill.TargetSide, skill.Range, skill.AllowSelf);
        }

        if (step.TargetUnitId is not null)
        {
            return ActionRejectCode.TargetNotAllowed;
        }

        return ActionTargeting.LegalTargets(ctx, actor, skill.TargetSide, skill.Range, skill.AllowSelf).Count == 0
            ? ActionRejectCode.NoLegalTarget
            : null;
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var port = ctx.OrderActions!;
        var request = new OrderActionRequest(actor.Id, step.OptionId!.Value, step.OptionVersion!)
        {
            CauseEventId = ctx.CurrentEventId,
        };
        if (ctx.IsPreview)
        {
            var verified = ctx.VerifiedOrderPreview
                ?? throw new InvalidOperationException("An order preview must use the verified feasible binding.");
            ctx.RecordPreview(new PreviewEffect(
                PreviewEffectKind.OrderAction,
                actor.Id,
                null,
                verified.TotalJars,
                verified.PlannerCost));
            ResolveSkill(ctx, actor, step, verified.Skill!);

            return;
        }

        var expectedSkill = ctx.VerifiedOrderPreview?.Skill
            ?? throw new InvalidOperationException("An order execution must retain the feasible skill binding checked at submission.");

        var result = port.ExecuteOrder(request);
        if (result.Outcome == OrderActionOutcome.Delivered
            && (result.Skill is null || !string.Equals(result.Skill.SkillId, expectedSkill.SkillId, StringComparison.Ordinal) || result.Skill != expectedSkill))
        {
            throw new InvalidOperationException("A delivered order must return the same non-null skill binding as its preview.");
        }

        ctx.RecordOrderExecution(actor.Id, request.OrderId, result.Stages);

        ctx.Emit(new OrderActionResolved(
            actor.Id,
            request.OrderId,
            result.Outcome,
            result.DeliveredJars,
            result.TotalJars,
            result.EventCount,
            result.ActualCost));
        if (result.Outcome == OrderActionOutcome.Delivered && result.Skill is OrderSkillSpec deliveredSkill)
        {
            ResolveSkill(ctx, actor, step, deliveredSkill);
        }
    }

    private static void ResolveSkill(ActionContext ctx, UnitState actor, PlanStep step, OrderSkillSpec spec)
    {
        var skill = new SkillProfile("order", spec.TargetSide, spec.Range, spec.TargetMode, spec.EffectKind, spec.Value, spec.MaxTargets, spec.AllowSelf);
        switch (skill.TargetMode)
        {
            case TargetMode.Single:
                CombatSkillAction.ApplyEffect(ctx, actor, ctx.Find(step.TargetUnitId!.Value)!, skill);
                break;
            case TargetMode.Group:
                foreach (var each in ActionTargeting.LegalTargets(ctx, actor, skill.TargetSide, skill.Range, skill.AllowSelf))
                {
                    CombatSkillAction.ApplyEffect(ctx, actor, each, skill);
                }

                break;
            case TargetMode.Random:
                CombatSkillAction.ResolveRandom(ctx, actor, skill);
                break;
        }
    }
}
