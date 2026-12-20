namespace AtbDuel.Kernel;

/// <summary>
/// Context passed to action definitions. Preview contexts run on a cloned state,
/// forbid emitting kernel events and forbid touching RNG; effects are recorded instead.
/// </summary>
internal sealed class ActionContext
{
    private readonly TimingContext _timing;
    private List<PreviewEffect> _previewEffects = [];

    public ActionContext(
        TimingContext timing,
        ActionRegistry registry,
        CapabilityRegistry capabilities,
        ModuleKindRegistry modules,
        IOrderActionPort? orderActions,
        bool isPreview)
    {
        _timing = timing;
        Registry = registry;
        Capabilities = capabilities;
        Modules = modules;
        OrderActions = orderActions;
        IsPreview = isPreview;
    }

    public bool IsPreview { get; }
    public ActionRegistry Registry { get; }
    public CapabilityRegistry Capabilities { get; }
    public ModuleKindRegistry Modules { get; }
    public IOrderActionPort? OrderActions { get; }
    /// <summary>The feasible order preview verified for the current combat step.</summary>
    internal OrderActionPreview? VerifiedOrderPreview { get; set; }
    public MatchState State => _timing.State;
    public BattleState Battle => _timing.Battle;
    public StateFactLedger Facts => State.Facts;

    public bool IsDead(UnitId unitId) => Facts.Query(StateSubjects.Unit(unitId)).Dead;
    public bool IsFrozen(UnitId unitId) => Facts.Query(StateSubjects.Unit(unitId)).Frozen;

    /// <summary>Consumes only the ability slot pushed for the actor's current weapon instance.</summary>
    public SkillProfile? FindRegisteredWeaponSkill(UnitState actor)
    {
        if (actor.Current is not { } current)
        {
            return null;
        }

        var subject = StateSubjects.WeaponSource(actor.Id, current.InstanceId);
        var record = State.Registry.Find(subject);
        var fact = Facts.Query(subject);
        return record is { Kind: RegistryRecordKind.AbilitySource, AbilityKind: AbilitySourceKind.WeaponSkill }
               && record.WeaponInstance?.Owner == actor.Id
               && record.WeaponInstance?.Ordinal == current.InstanceId.Ordinal
               && fact.Exists && !fact.Lost
            ? record.WeaponSkill
            : null;
    }

    public bool HasRegisteredOrderAbility(UnitId actorId, int orderId)
    {
        var subject = StateSubjects.OrderSource(actorId, orderId);
        var record = State.Registry.Find(subject);
        var fact = Facts.Query(subject);
        return record is { Kind: RegistryRecordKind.AbilitySource, AbilityKind: AbilitySourceKind.OrderSkill }
               && record.OrderId == orderId
               && fact.Exists && !fact.Lost && !fact.Dead && !fact.Frozen;
    }

    public void MarkSourceLost(UnitId owner, string sourceKey, string reason)
    {
        var subject = StateSubjects.Ability(owner, sourceKey);
        if (State.Registry.IsRegistered(subject))
        {
            Facts.SetTruth(
                StateFactKind.Lost, subject, true,
                subject, reason, Battle.WorldTick, StateFactVisibility.OwnerPrivate);
        }
    }

    private void MarkDead(UnitState target)
    {
        target.Dead = true;
        Facts.SetTruth(
            StateFactKind.Dead,
            StateSubjects.Unit(target.Id),
            true,
            "kernel",
            "hp-zero",
            Battle.WorldTick,
            StateFactVisibility.Public);
    }

    public DeterministicRng Rng =>
        IsPreview ? throw new InvalidOperationException("Preview must not access RNG.") : _timing.Rng;

    public void Emit(KernelEvent kernelEvent)
    {
        if (IsPreview)
        {
            throw new InvalidOperationException("Preview must not emit kernel events.");
        }

        _timing.Emit(kernelEvent);
    }

    public UnitState? Find(UnitId id) => _timing.Battle.Find(id);

    public void BeginPreviewStep()
    {
        if (!IsPreview)
        {
            throw new InvalidOperationException("Preview buffer is only available in preview mode.");
        }

        _previewEffects = [];
    }

    public IReadOnlyList<PreviewEffect> EndPreviewStep()
    {
        if (!IsPreview)
        {
            throw new InvalidOperationException("Preview buffer is only available in preview mode.");
        }

        var result = _previewEffects.ToArray();
        _previewEffects = [];
        return result;
    }

    public void RecordPreview(PreviewEffect effect)
    {
        if (!IsPreview)
        {
            throw new InvalidOperationException("Preview effects can only be recorded in preview mode.");
        }

        _previewEffects.Add(effect);
    }

    /// <summary>Single shared damage application: preview records/mutates clone; resolution emits events.</summary>
    public void ApplyDamage(UnitState source, UnitState target, int amount)
    {
        var before = target.Hp;
        var after = Math.Max(0, before - Math.Max(0, amount));
        target.Hp = after;
        if (IsPreview)
        {
            if (after == 0)
            {
                MarkDead(target);
            }

            RecordPreview(new PreviewEffect(PreviewEffectKind.Damage, target.Id, source.Id, before - after));
            return;
        }

        Emit(new DamageDealt(source.Id, target.Id, before - after, before, after));
        if (after == 0)
        {
            MarkDead(target);
            Emit(new UnitDied(target.Id));
        }
    }

    /// <summary>Single shared heal application: alive targets only, capped at MaxHp; zero healing still legal.</summary>
    public void ApplyHeal(UnitState source, UnitState target, int amount)
    {
        if (target.Dead || IsDead(target.Id))
        {
            return;
        }

        var before = target.Hp;
        var after = Math.Min(target.MaxHp, before + Math.Max(0, amount));
        target.Hp = after;
        if (IsPreview)
        {
            RecordPreview(new PreviewEffect(PreviewEffectKind.Heal, target.Id, source.Id, after - before));
            return;
        }

        Emit(new Healed(source.Id, target.Id, after - before, before, after));
    }
}

internal static class ActionTargeting
{
    public static bool IsLegalTarget(ActionContext ctx, UnitState actor, UnitState target, TargetSide side, int range, bool allowSelf)
    {
        if (target.Dead || ctx.IsDead(target.Id) || ctx.IsFrozen(target.Id))
        {
            return false;
        }

        if (side == TargetSide.Enemy)
        {
            if (target.Side == actor.Side)
            {
                return false;
            }
        }
        else
        {
            if (target.Side != actor.Side)
            {
                return false;
            }

            if (!allowSelf && target.Id == actor.Id)
            {
                return false;
            }
        }

        return Math.Abs(actor.Cell - target.Cell) <= range;
    }

    public static List<UnitState> LegalTargets(ActionContext ctx, UnitState actor, TargetSide side, int range, bool allowSelf)
        => ctx.Battle.Units
            .Where(u => IsLegalTarget(ctx, actor, u, side, range, allowSelf))
            .OrderBy(u => u.Id)
            .ToList();

    public static ActionRejectCode? ValidateSingleTarget(
        ActionContext ctx,
        UnitState actor,
        UnitId? targetId,
        TargetSide side,
        int range,
        bool allowSelf)
    {
        if (targetId is not UnitId id)
        {
            return ActionRejectCode.TargetRequired;
        }

        var target = ctx.Find(id);
        if (target is null)
        {
            return ActionRejectCode.TargetNotFound;
        }

        if (target.Dead || ctx.IsDead(id))
        {
            return ActionRejectCode.TargetDead;
        }

        if (ctx.IsFrozen(id))
        {
            return ActionRejectCode.TargetFrozen;
        }

        if (side == TargetSide.Enemy)
        {
            if (target.Side == actor.Side)
            {
                return ActionRejectCode.TargetMustBeEnemy;
            }
        }
        else
        {
            if (target.Side != actor.Side)
            {
                return ActionRejectCode.TargetMustBeAlly;
            }

            if (!allowSelf && target.Id == actor.Id)
            {
                return ActionRejectCode.TargetSelfNotAllowed;
            }
        }

        if (Math.Abs(actor.Cell - target.Cell) > range)
        {
            return ActionRejectCode.TargetOutOfRange;
        }

        return null;
    }
}
