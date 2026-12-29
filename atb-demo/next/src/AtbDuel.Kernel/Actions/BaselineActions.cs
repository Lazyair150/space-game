namespace AtbDuel.Kernel;

internal static class BaselineActions
{
    public const string PrepSwap = "prep.swap";
    public const string PrepSwitch = "prep.switch";
    public const string CombatAttack = "combat.attack";
    public const string CombatUseSkill = "combat.use_skill";

    public static IActionDefinition[] CreateAll() =>
    [
        new PrepSwapAction(),
        new PrepSwitchAction(),
        new CombatAttackAction(),
        new CombatSkillOrderAction(),
    ];
}

internal sealed class PrepSwapAction : IActionDefinition
{
    public string ActionId => BaselineActions.PrepSwap;
    public ActionLockSlot LockSlot => ActionLockSlot.Prep;
    public string? RequiredCapability => KernelCapabilities.PrepSwap;

    private static string? ResolveTargetPositionId(ActionContext ctx, PlanStep step)
    {
        if (!string.IsNullOrWhiteSpace(step.TargetPositionId))
            return step.TargetPositionId;
        if (step.TargetUnitId is UnitId legacyTarget) return ctx.Find(legacyTarget)?.PositionId;
        return null;
    }

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        if (step.TargetUnitId is UnitId self && self == actor.Id)
            return ActionRejectCode.TargetSelfNotAllowed;
        string? targetId;
        if (!string.IsNullOrWhiteSpace(step.TargetPositionId))
            targetId = step.TargetPositionId;
        else if (step.TargetUnitId is UnitId legacyTarget)
        {
            var legacyUnit = ctx.Find(legacyTarget);
            if (legacyUnit is null) return ActionRejectCode.TargetNotFound;
            targetId = legacyUnit.PositionId;
        }
        else
            return ActionRejectCode.TargetRequired;

        var target = ctx.FindPosition(targetId);
        var source = ctx.FindPosition(actor.PositionId);
        if (target is null || source is null || source.OccupantUnitId != actor.Id)
            return ActionRejectCode.TargetNotFound;
        // 格位本身不属阵营：跨侧后可进入相邻空格，但敌方占位格禁止进入或交换。
        var other = target.OccupantUnitId is UnitId occupiedId ? ctx.Find(occupiedId) : null;
        if (target.OccupantUnitId is not null && other is null) return ActionRejectCode.TargetNotFound;
        if (other is not null && other.Side != actor.Side) return ActionRejectCode.TargetMustBeAlly;
        if (!ctx.Battle.Battlefield.AreAdjacent(source.Id, target.Id))
            return ActionRejectCode.TargetNotAdjacent;
        if (other is null)
            return step.TargetUnitId is null ? null : ActionRejectCode.TargetNotAllowed;
        var occupantId = other.Id;
        if (step.TargetUnitId is UnitId selected && selected != occupantId) return ActionRejectCode.TargetNotAllowed;
        if (ctx.IsDead(occupantId)) return ActionRejectCode.TargetDead;
        if (ctx.IsFrozen(occupantId)) return ActionRejectCode.TargetFrozen;
        if (occupantId == actor.Id) return ActionRejectCode.TargetSelfNotAllowed;
        return null;
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var targetId = ResolveTargetPositionId(ctx, step)
            ?? throw new InvalidOperationException("A position exchange requires a target position.");
        var target = ctx.FindPosition(targetId)!;
        var fromCell = actor.Cell;
        var toCell = target.Cell;
        var otherId = target.OccupantUnitId;
        var movedToEmpty = otherId is null;
        if (!ctx.Battle.ExchangeOccupants(actor.Id, targetId))
            throw new InvalidOperationException("The validated position exchange could not be applied.");

        if (ctx.IsPreview)
        {
            ctx.RecordPreview(new PreviewEffect(movedToEmpty ? PreviewEffectKind.Move : PreviewEffectKind.Swap,
                actor.Id, otherId, toCell));
            if (!movedToEmpty && otherId is UnitId previewTarget
                && ctx.OrderActions is IPrepSwapPreviewPort previewPort
                && !previewPort.OnPrepSwapPreview(actor.Id, previewTarget))
                ctx.RequestAbortRemainingSteps();
            return;
        }

        if (movedToEmpty)
        {
            ctx.Emit(new UnitMoved(actor.Id, fromCell, toCell, targetId));
            return;
        }

        var swappedEventId = ctx.Emit(new UnitsSwapped(actor.Id, otherId!.Value, fromCell, toCell));
        if (ctx.OrderActions is IPrepSwapEffectPort swapPort
            && !swapPort.OnPrepSwapResolved(actor.Id, otherId.Value, swappedEventId))
            ctx.RequestAbortRemainingSteps();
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
        if (ctx.Battle.Visibility.RevealOnSwitch)
        {
            ctx.RevealWeapon(actor.Current);
            // Reveal is monotonic; an already disclosed weapon never becomes hidden again.
            ctx.RevealWeapon(oldCurrent);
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

    private static WeaponProfile? EffectiveProfile(ActionContext ctx, UnitState actor)
        => actor.Current?.Profile ?? ctx.Unarmed;

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var profile = EffectiveProfile(ctx, actor);
        if (profile is null)
        {
            return ActionRejectCode.NoCurrentWeapon;
        }

        return TargetingResolver.CheckLegality(ctx, actor, profile.Targeting, profile.AttackMode, step);
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var profile = EffectiveProfile(ctx, actor);
        if (profile is null)
        {
            return;
        }

        TargetingResolver.Execute(
            ctx, actor, profile.Targeting, profile.AttackMode,
            profile.HitCount, maxTargets: 1, step,
            profile.SegmentMultiplier,
            (target, multiplier) => ApplyWeaponSegment(ctx, actor, target, profile, multiplier),
            "AttackTarget", profile.DamagePerHit);
    }

    private static void ApplyWeaponSegment(
        ActionContext ctx,
        UnitState actor,
        UnitState target,
        WeaponProfile profile,
        int segmentMultiplierBasisPoints)
    {
        // Using the equipped weapon is a disclosure point when the visibility concept allows it.
        if (ctx.Battle.Visibility.RevealOnUse
            && actor.Current is { } weapon
            && string.Equals(weapon.Profile.Id, profile.Id, StringComparison.Ordinal))
        {
            ctx.RevealWeapon(weapon);
        }

        var packet = DamagePacketComposer.ComposeAttack(
            profile.EffectiveAttackDamageProfile,
            new CombatantAttack(actor.PhysicalAttack, actor.MagicAttack),
            segmentMultiplierBasisPoints);
        ctx.ApplyDamagePacket(actor, target, packet);
    }

}

internal static class SkillEffectResolver
{
    internal static void ApplyEffectSegment(
        ActionContext ctx, UnitState actor, UnitState target, SkillProfile skill, int segmentMultiplierBasisPoints)
    {
        if (ctx.IsDead(target.Id))
            return;

        // Compose the segment without target data. ApplyDamagePacket captures the
        // target's current defense after the previous segment has been submitted.
        var packet = skill.AttackDamageProfile is { } attackProfile
            ? DamagePacketComposer.ComposeAttack(
                attackProfile,
                new CombatantAttack(actor.PhysicalAttack, actor.MagicAttack),
                segmentMultiplierBasisPoints)
            : DamagePacketComposer.ComposeEffects(skill.EffectiveEffects, segmentMultiplierBasisPoints);
        ctx.ApplyDamagePacket(actor, target, packet);
    }
}

/// <summary>
/// Unified skill action: the caller selects an owned SkillInstance and one of its own order
/// instances. The order must be delivered before the skill effect is applied; its configured
/// total Jar count selects the skill level. No weapon state is consumed or changed by skill use.
/// </summary>
internal sealed class CombatSkillOrderAction : IActionDefinition
{
    public string ActionId => BaselineActions.CombatUseSkill;
    public ActionLockSlot LockSlot => ActionLockSlot.Combat;
    public string? RequiredCapability => KernelCapabilities.CombatUseSkill;

    public ActionRejectCode? CheckLegality(ActionContext ctx, UnitState actor, PlanStep step)
    {
        // Check the selected source before the resource adapter. A character without an
        // installed character/current-weapon skill is rejected as NoSkillAvailable even in a
        // bare Kernel fixture that intentionally has no CharacterDomain order port.
        if (string.IsNullOrWhiteSpace(step.SkillInstanceId)
            || string.IsNullOrWhiteSpace(step.SkillOrderInstanceId)
            || !ctx.HasRegisteredSkillInstance(actor, step.SkillInstanceId))
            return ActionRejectCode.NoSkillAvailable;

        if (step.OptionId is not int orderId)
            return ActionRejectCode.OrderSelectionRequired;

        if (ctx.OrderActions is not IOrderActionPort port)
            return ActionRejectCode.OrderUnavailable;

        if (string.IsNullOrWhiteSpace(step.OptionVersion))
        {
            return ActionRejectCode.OrderReadoutRequired;
        }

        var preview = port.PreviewOrder(new OrderActionRequest(actor.Id, orderId, step.OptionVersion)
        {
            SkillInstanceId = step.SkillInstanceId,
            SkillOrderInstanceId = step.SkillOrderInstanceId,
        });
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

        ctx.VerifiedOrderPreview = preview with { Skill = FreezeSkillBinding(skill) };
        return TargetingResolver.CheckLegality(ctx, actor, skill.Targeting, skill.TargetMode, step);
    }

    public void Resolve(ActionContext ctx, UnitState actor, PlanStep step)
    {
        var port = ctx.OrderActions!;
        var request = new OrderActionRequest(actor.Id, step.OptionId!.Value, step.OptionVersion!)
        {
            CauseEventId = ctx.CurrentEventId,
            SkillInstanceId = step.SkillInstanceId,
            SkillOrderInstanceId = step.SkillOrderInstanceId,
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
        var deliveredSkill = result.Skill is null ? null : FreezeSkillBinding(result.Skill);
        if (result.Outcome == OrderActionOutcome.Delivered
            && (deliveredSkill is null || !SameSkillBinding(deliveredSkill, expectedSkill)))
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
            result.ActualCost,
            step.SkillInstanceId,
            step.SkillOrderInstanceId,
            result.FailureReason));
        if (result.Outcome == OrderActionOutcome.Delivered && deliveredSkill is not null)
        {
            ResolveSkill(ctx, actor, step, deliveredSkill);
        }
    }

    private static OrderSkillSpec FreezeSkillBinding(OrderSkillSpec skill)
        => skill with
        {
            Effects = skill.Effects is null ? null : Array.AsReadOnly(skill.Effects.ToArray()),
            SegmentMultipliersBasisPoints = skill.SegmentMultipliersBasisPoints is null
                ? null
                : Array.AsReadOnly(skill.SegmentMultipliersBasisPoints.ToArray()),
        };

    private static bool SameSkillBinding(OrderSkillSpec left, OrderSkillSpec right)
        => string.Equals(left.SkillId, right.SkillId, StringComparison.Ordinal)
           && left.EffectKind == right.EffectKind
           && left.TargetSide == right.TargetSide
           && left.TargetMode == right.TargetMode
           && left.Range == right.Range
           && left.Value == right.Value
           && left.MaxTargets == right.MaxTargets
           && left.AllowSelf == right.AllowSelf
           && left.CanSelectTargetsBehindUnits == right.CanSelectTargetsBehindUnits
           && left.Targeting == right.Targeting
           && string.Equals(left.AttributeGrade, right.AttributeGrade, StringComparison.Ordinal)
           && string.Equals(left.SkillInstanceId, right.SkillInstanceId, StringComparison.Ordinal)
           && string.Equals(left.SkillOrderInstanceId, right.SkillOrderInstanceId, StringComparison.Ordinal)
           && string.Equals(left.DisplayName, right.DisplayName, StringComparison.Ordinal)
           && left.Level == right.Level
           && (left.Effects ?? []).SequenceEqual(right.Effects ?? [])
           && left.HitCount == right.HitCount
           && (left.SegmentMultipliersBasisPoints ?? []).SequenceEqual(right.SegmentMultipliersBasisPoints ?? [])
           && SameAttackDamageProfile(left.AttackDamageProfile, right.AttackDamageProfile);

    private static bool SameAttackDamageProfile(AttackDamageProfile? left, AttackDamageProfile? right)
        => left is null
            ? right is null
            : right is not null
                && left.AttackKind == right.AttackKind
                && left.AttributeCoefficientBasisPoints == right.AttributeCoefficientBasisPoints
                && left.Panel.SequenceEqual(right.Panel);

    private static void ResolveSkill(ActionContext ctx, UnitState actor, PlanStep step, OrderSkillSpec spec)
    {
        var skill = new SkillProfile(
            "order",
            spec.TargetSide,
            spec.Range,
            spec.TargetMode,
            spec.EffectKind,
            spec.Value,
            spec.MaxTargets,
            spec.AllowSelf,
            SourceSkillId: spec.SkillId,
            SkillInstanceId: spec.SkillInstanceId)
        {
            Effects = spec.Effects,
            AttackDamageProfile = spec.AttackDamageProfile,
            HitCount = spec.HitCount,
            SegmentMultipliersBasisPoints = spec.SegmentMultipliersBasisPoints,
            CanSelectTargetsBehindUnits = spec.CanSelectTargetsBehindUnits,
            Pattern = spec.Pattern,
            AttributeGrade = spec.AttributeGrade,
        };
        TargetingResolver.Execute(
            ctx, actor, skill.Targeting, skill.TargetMode,
            skill.HitCount, skill.MaxTargets, step,
            skill.SegmentMultiplier,
            (target, multiplier) => SkillEffectResolver.ApplyEffectSegment(ctx, actor, target, skill, multiplier),
            "SkillTarget", skill.Value);
    }
}
