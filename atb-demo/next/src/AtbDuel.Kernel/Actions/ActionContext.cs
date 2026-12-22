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
    private bool _abortRemainingSteps;
    public bool AbortRemainingStepsRequested => _abortRemainingSteps;
    public void RequestAbortRemainingSteps() => _abortRemainingSteps = true;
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

    /// <summary>Global id of the most recent kernel event emitted in this command.</summary>
    public int? CurrentEventId => _timing.CurrentEventId;

    /// <summary>
    /// Action slots are registered battle facts. A missing or non-existent slot makes actions
    /// using that lock structurally unavailable instead of being assumed from the definition.
    /// </summary>
    public bool HasRegisteredActionSlot(UnitId actorId, ActionLockSlot slot)
    {
        if (State.Battle.Phase != KernelPhase.Battle)
        {
            return true;
        }

        var subject = StateSubjects.ActionSlot(actorId, slot);
        var record = State.Registry.Find(subject);
        var fact = Facts.Query(subject);
        return record is { Kind: RegistryRecordKind.ActionSlot }
               && record.LockSlot == slot
               && fact.Exists
               && !fact.Dead
               && !fact.Frozen;
    }

    /// <summary>Consumes only the ability slot pushed for the actor's current weapon instance.</summary>
    public SkillProfile? FindRegisteredWeaponSkill(UnitState actor, string? sourceSubject = null)
    {
        if (actor.Current is not { } current)
        {
            return null;
        }

        var records = State.Registry.Records
            .Where(record => record.Kind == RegistryRecordKind.AbilitySource
                && record.AbilityKind == AbilitySourceKind.WeaponSkill
                && record.WeaponInstance == current.InstanceId
                && (sourceSubject is null || string.Equals(record.Subject, sourceSubject, StringComparison.Ordinal)))
            .ToArray();
        // Legacy plans without a source token remain unambiguous only while the current weapon
        // has exactly one skill. Multi-skill weapons must select the instance source explicitly.
        if (records.Length != 1)
        {
            return null;
        }

        var record = records[0];
        var fact = Facts.Query(record.Subject);
        return fact.Exists && !fact.Lost ? record.WeaponSkill : null;
    }

    /// <summary>
    /// Validates a skill-instance selection against the pushed registry. Character skills are
    /// always eligible while their owner is alive; weapon skills must belong to the exact
    /// currently equipped weapon instance (never the reserve weapon).
    /// </summary>
    public bool HasRegisteredSkillInstance(UnitState actor, string skillInstanceId)
    {
        if (string.IsNullOrWhiteSpace(skillInstanceId)) return false;
        var records = State.Registry.Records.Where(record =>
            record.Kind == RegistryRecordKind.AbilitySource
            && record.OwnerSubject == StateSubjects.Unit(actor.Id)
            && record.AbilityKind is AbilitySourceKind.CharacterSkill or AbilitySourceKind.WeaponSkill
            && string.Equals((record.Skill ?? record.WeaponSkill)?.SkillInstanceId, skillInstanceId, StringComparison.Ordinal));

        foreach (var record in records)
        {
            if (record.AbilityKind == AbilitySourceKind.WeaponSkill
                && (actor.Current is null || record.WeaponInstance != actor.Current.InstanceId))
                continue;
            var fact = Facts.Query(record.Subject);
            if (fact.CanAct && !fact.Lost) return true;
        }
        return false;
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
                subject, reason, Battle.WorldTick, StateFactVisibility.OwnerPrivate, CurrentEventId);
        }
    }

    /// <summary>Weapon reveal lives on the registered weapon record; the slot flag is a mirror.</summary>
    public void MarkWeaponRevealed(UnitId owner, WeaponInstanceId weapon)
        => State.Registry.MarkWeaponRevealed(new WeaponInstanceId(owner, weapon.Ordinal));

    /// <summary>Marks the consumed weapon record lost (capability exhausted) as a lifecycle fact.</summary>
    public void MarkWeaponConsumed(UnitId owner, WeaponInstanceId weapon)
    {
        var subject = StateSubjects.Weapon(owner, weapon);
        if (State.Registry.Find(subject) is { Kind: RegistryRecordKind.Weapon })
        {
            Facts.SetTruth(
                StateFactKind.Lost, subject, true,
                "kernel", "weapon-consumed", Battle.WorldTick, StateFactVisibility.OwnerPrivate, CurrentEventId);
        }
    }

    /// <summary>
    /// Records the stage transitions reported by the order macro on the installed order-instance
    /// subject: latest stage on the registry record and as an owner-private state fact, plus one
    /// fact-owned owner event per transition. Fails closed when the order instance was not
    /// registered in the BeginBattle batch (no dynamic subjects are invented mid-battle).
    /// </summary>
    public void RecordOrderExecution(UnitId actorId, int orderId, IReadOnlyList<OrderStageTransition>? stages)
    {
        if (stages is null || stages.Count == 0)
        {
            return;
        }

        if (IsPreview)
        {
            throw new InvalidOperationException("Preview must not record order stage facts.");
        }

        var subject = StateSubjects.OrderRun(actorId, orderId);
        if (State.Registry.Find(subject) is not { Kind: RegistryRecordKind.OrderExecution })
        {
            throw new InvalidOperationException(
                $"Order instance subject {subject} was not registered at BeginBattle.");
        }

        foreach (var stage in stages)
        {
            State.Registry.SetOrderStage(subject, stage);
            var eventId = Emit(new OrderStageReached(actorId, orderId, stage));
            Facts.SetOrderStage(
                subject,
                stage,
                "order-macro",
                "stage:" + stage.State,
                Battle.WorldTick,
                StateFactVisibility.OwnerPrivate,
                eventId);
        }
    }

    private void MarkDead(UnitState target)
    {
        Facts.SetTruth(
            StateFactKind.Dead,
            StateSubjects.Unit(target.Id),
            true,
            "kernel",
            "hp-zero",
            Battle.WorldTick,
            StateFactVisibility.Public,
            CurrentEventId);
        target.MarkDead();
    }

    public DeterministicRng Rng =>
        IsPreview ? throw new InvalidOperationException("Preview must not access RNG.") : _timing.Rng;

    public int Emit(KernelEvent kernelEvent)
    {
        if (IsPreview)
        {
            throw new InvalidOperationException("Preview must not emit kernel events.");
        }

        return _timing.Emit(kernelEvent);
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
        if (IsDead(target.Id))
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
        if (ctx.IsDead(target.Id) || ctx.IsFrozen(target.Id))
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

        if (ctx.IsDead(id))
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
