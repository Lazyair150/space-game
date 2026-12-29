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
    /// <summary>Injected settlement strategy; action flow never names a concrete damage formula.</summary>
    public IDamageSettlementPolicy Settlement => _timing.Policies.Settlement;
    /// <summary>Injected unarmed capability; null makes weaponless basic attacks illegal.</summary>
    public WeaponProfile? Unarmed => _timing.Policies.Unarmed;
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
        if (!State.Battle.PhaseAllows(KernelPhaseCapability.Combat))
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
            && string.Equals(record.Skill?.SkillInstanceId, skillInstanceId, StringComparison.Ordinal));

        foreach (var record in records)
        {
            if (record.AbilityKind == AbilitySourceKind.WeaponSkill
                && (actor.Current is null || record.WeaponInstance != actor.Current.InstanceId))
                continue;
            var fact = Facts.Query(record.Subject);
            if (fact.CanAct) return true;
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

    /// <summary>
    /// Discloses one weapon identity: the battle slot flag mirrors the registered weapon
    /// record, which remains the persistent reveal ledger. Callers consult the visibility
    /// environment concept before invoking this helper at a disclosure point.
    /// </summary>
    public void RevealWeapon(WeaponState? weapon)
    {
        if (weapon is null)
        {
            return;
        }

        weapon.Revealed = true;
        State.Registry.MarkWeaponRevealed(weapon.InstanceId);
    }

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
    public BattlePositionState? FindPosition(string id) => _timing.Battle.FindPosition(id);
    public int DistanceBetween(UnitId first, UnitId second)
    {
        var firstPosition = Battle.PositionFor(first)
            ?? throw new InvalidOperationException($"Unit {first} has no battlefield position.");
        var secondPosition = Battle.PositionFor(second)
            ?? throw new InvalidOperationException($"Unit {second} has no battlefield position.");
        return Battle.Battlefield.Distance(firstPosition.Id, secondPosition.Id);
    }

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

    /// <summary>
    /// Settle a concrete attacker-composed packet against a fresh target defense snapshot,
    /// then submit the result to the mutable match state.
    /// </summary>
    /// <summary>
    /// Settle a concrete attacker-composed packet against a fresh target defense snapshot,
    /// then submit the result to mutable match state. Healing target is an explicit caller
    /// decision (defaulting to the damage target for legacy content); lifesteal passes source
    /// instead, so healing is never inferred solely from the damage target.
    /// </summary>
    public void ApplyDamagePacket(
        UnitState source, UnitState target, DamagePacket packet, UnitState? healingTarget = null)
    {
        if (IsDead(target.Id))
        {
            return;
        }

        var defense = new TargetDefenseState(
            target.PhysicalArmor,
            target.MagicArmor,
            target.ChannelResistanceBasisPoints);
        var result = Settlement.Resolve(packet, defense);
        ArgumentNullException.ThrowIfNull(result);
        result.ValidateAgainst(packet, defense);
        CommitDamageSettlement(source, target, result, healingTarget);
    }

    /// <summary>
    /// Apply a pure settlement result to target state: armor pools first, overflow to true HP,
    /// mark death (if HP reaches zero), then optional healing to the explicitly chosen target.
    /// Death is terminal: a lethal damage packet prevents the healing portion from reviving
    /// that target. Preview mutates the clone and records effects; resolution emits the existing
    /// DamageDealt/Healed facts with a deterministic settlement detail string.
    /// </summary>
    private void CommitDamageSettlement(
        UnitState source, UnitState target, DamageSettlementResult result, UnitState? healingTarget)
    {
        ArgumentNullException.ThrowIfNull(result);
        var physicalSpent = result.PhysicalArmorSpentRounded;
        var magicSpent = result.MagicArmorSpentRounded;
        if (physicalSpent > target.PhysicalArmor || magicSpent > target.MagicArmor)
        {
            throw new InvalidOperationException("Damage settlement attempted to spend more armor than the captured target defense contains.");
        }

        var hpLoss = Math.Min(result.HpLossRounded, target.Hp);
        var hadDamageChannel = result.Outcomes.Count > 0;

        if (physicalSpent > 0 || magicSpent > 0 || hpLoss > 0 || hadDamageChannel)
        {
            var beforeHp = target.Hp;
            target.PhysicalArmor -= physicalSpent;
            target.MagicArmor -= magicSpent;
            target.Hp = Math.Max(0, target.Hp - hpLoss);
            var afterHp = target.Hp;
            if (IsPreview)
            {
                if (afterHp == 0)
                {
                    MarkDead(target);
                }

                // Keep preview aligned with the resolution event contract: a non-empty damage packet
                // remains observable even when fixed-point rounding produces zero HP loss.
                if (hadDamageChannel || hpLoss > 0 || physicalSpent > 0 || magicSpent > 0)
                {
                    RecordPreview(new PreviewEffect(PreviewEffectKind.Damage, target.Id, source.Id, beforeHp - afterHp));
                }
            }
            else
            {
                Emit(new DamageDealt(
                    source.Id,
                    target.Id,
                    beforeHp - afterHp,
                    beforeHp,
                    afterHp,
                    result.Describe(),
                    result.Outcomes.Select(outcome => new DamageOutcomeSnapshot(
                        outcome.Channel,
                        outcome.Layer,
                        outcome.RawDamageFixed,
                        outcome.ConsumeFixed,
                        outcome.ArmorSpentFixed,
                        outcome.OverflowFixed,
                        outcome.BrokeArmor,
                        outcome.BypassedArmor)).ToArray()));
                if (afterHp == 0)
                {
                    MarkDead(target);
                    Emit(new UnitDied(target.Id));
                }
            }
        }

        if (result.Healing > 0)
        {
            ApplyHeal(source, healingTarget ?? target, result.Healing);
        }
    }

    /// <summary>Single shared damage application: preview records/mutates clone; resolution emits events.</summary>
    public void ApplyDamage(UnitState source, UnitState target, int amount)
    {
        if (IsDead(target.Id))
        {
            return;
        }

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
        var after = (int)Math.Min((long)target.MaxHp, (long)before + Math.Max(0, amount));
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
    public static bool IsLegalTarget(
        ActionContext ctx, UnitState actor, UnitState target, TargetSide side, int range, bool allowSelf,
        bool canSelectTargetsBehindUnits = true)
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

        if (ctx.DistanceBetween(actor.Id, target.Id) > range)
            return false;

        return canSelectTargetsBehindUnits || !HasBlockingUnitBetween(ctx, actor, target);
    }

    public static List<UnitState> LegalTargets(
        ActionContext ctx, UnitState actor, TargetSide side, int range, bool allowSelf,
        bool canSelectTargetsBehindUnits = true)
        => ctx.Battle.Units
            .Where(u => IsLegalTarget(ctx, actor, u, side, range, allowSelf, canSelectTargetsBehindUnits))
            .OrderBy(u => u.Id)
            .ToList();

    /// <summary>
    /// 沿已声明邻接的一维射线查找首个活着的占位单位。阻挡与 TargetSide / AffectedSide 正交：
    /// 友军、敌军与冻结单位都可阻挡，尸体不挡刀，施法者自身不阻挡自己。
    /// </summary>
    private static bool HasBlockingUnitBetween(
        ActionContext ctx, UnitState actor, UnitState target)
    {
        var origin = ctx.Battle.PositionFor(actor.Id);
        var destination = ctx.Battle.PositionFor(target.Id);
        if (origin is null || destination is null)
            return true;

        foreach (var position in ctx.Battle.Battlefield.TraceLine(
                     origin.Id, destination.Id, ctx.DistanceBetween(actor.Id, target.Id)))
        {
            if (string.Equals(position.Id, destination.Id, StringComparison.Ordinal))
                break;

            var occupantId = ctx.FindPosition(position.Id)?.OccupantUnitId;
            if (occupantId is not UnitId blockerId || blockerId == actor.Id || ctx.IsDead(blockerId))
                continue;
            if (ctx.Find(blockerId) is not null)
                return true;
        }

        return false;
    }

    public static ActionRejectCode? ValidateSingleTarget(
        ActionContext ctx,
        UnitState actor,
        UnitId? targetId,
        TargetSide side,
        int range,
        bool allowSelf,
        bool canSelectTargetsBehindUnits = true)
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

        if (ctx.DistanceBetween(actor.Id, target.Id) > range)
        {
            return ActionRejectCode.TargetOutOfRange;
        }
        if (!canSelectTargetsBehindUnits && HasBlockingUnitBetween(ctx, actor, target))
        {
            return ActionRejectCode.TargetNotAllowed;
        }

        return null;
    }
}
