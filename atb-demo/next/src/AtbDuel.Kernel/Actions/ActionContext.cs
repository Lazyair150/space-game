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
        IReadOnlyDictionary<string, SkillProfile> skills,
        CapabilityRegistry capabilities,
        ModuleKindRegistry modules,
        IOrderActionPort? orderActions,
        bool isPreview)
    {
        _timing = timing;
        Registry = registry;
        Skills = skills;
        Capabilities = capabilities;
        Modules = modules;
        OrderActions = orderActions;
        IsPreview = isPreview;
    }

    public bool IsPreview { get; }
    public ActionRegistry Registry { get; }
    public IReadOnlyDictionary<string, SkillProfile> Skills { get; }
    public CapabilityRegistry Capabilities { get; }
    public ModuleKindRegistry Modules { get; }
    public IOrderActionPort? OrderActions { get; }
    /// <summary>The feasible order preview verified for the current combat step.</summary>
    internal OrderActionPreview? VerifiedOrderPreview { get; set; }
    public MatchState State => _timing.State;
    public BattleState Battle => _timing.Battle;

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
                target.Dead = true;
            }

            RecordPreview(new PreviewEffect(PreviewEffectKind.Damage, target.Id, source.Id, before - after));
            return;
        }

        Emit(new DamageDealt(source.Id, target.Id, before - after, before, after));
        if (after == 0)
        {
            target.Dead = true;
            Emit(new UnitDied(target.Id));
        }
    }

    /// <summary>Single shared heal application: alive targets only, capped at MaxHp; zero healing still legal.</summary>
    public void ApplyHeal(UnitState source, UnitState target, int amount)
    {
        if (target.Dead)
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
    public static bool IsLegalTarget(UnitState actor, UnitState target, TargetSide side, int range, bool allowSelf)
    {
        if (target.Dead)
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
            .Where(u => IsLegalTarget(actor, u, side, range, allowSelf))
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

        if (target.Dead)
        {
            return ActionRejectCode.TargetDead;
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
