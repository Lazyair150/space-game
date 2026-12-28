namespace AtbDuel.Kernel;

/// <summary>
/// A committed kernel fact. Each fact carries its own projection semantics via Describe();
/// the authority projector is a generic distributor, never a switch over concrete types.
/// The base default is owner-private + Unknown (produces no viewer event), so a newly added
/// fact is safe by default and needs no projector change.
/// </summary>
internal abstract record KernelEvent
{
    internal virtual FactDescription Describe()
        => new(FactKind.Unknown, FactAudience.Owner, null, default, default);
}

internal readonly record struct UnitTickView(UnitId Unit, int TickTarget);
internal readonly record struct UnitProgressView(UnitId Unit, int Progress);

internal sealed record RoundStarted(int Round, IReadOnlyList<UnitTickView> Targets) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.RoundStarted, FactAudience.Public, null, new FactFields(Round: Round), default);
}

internal sealed record TickAdvanced(int WorldTick, IReadOnlyList<UnitProgressView> Progress) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.TickAdvanced, FactAudience.Public, null, new FactFields(WorldTick: WorldTick), default);
}

internal sealed record RandomResolved(string Purpose, int CandidateCount, int Index, UnitId Picked) : KernelEvent
{
    // Raw RNG outcome: authority-only, produces no viewer event (no sequence gap).
    internal override FactDescription Describe()
        => new(FactKind.Unknown, FactAudience.AuthorityOnly, null, default, default);
}

internal sealed record ReadySelected(UnitId Unit, IReadOnlyList<UnitId> Ready, bool RandomTie) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.ReadySelected,
            FactAudience.Public,
            null,
            new FactFields(UnitId: Unit.Value, Amount: Ready.Count, Detail: RandomTie ? "RandomTie" : "Order"),
            default);
}

internal sealed record PendingCancelled(UnitId Unit, TimingChangeReason Reason) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.PendingCancelled,
            FactAudience.Public,
            null,
            new FactFields(UnitId: Unit.Value, Detail: Reason.ToString()),
            default);
}

internal sealed record ActionConsumed(UnitId Unit) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.ActionConsumed, FactAudience.Public, null, new FactFields(UnitId: Unit.Value), default);
}

internal sealed record RoundEnded(int Round, int StopTick) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.RoundEnded, FactAudience.Public, null, new FactFields(Round: Round, WorldTick: StopTick), default);
}

internal sealed record UnitRemoved(UnitId Unit) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.UnitRemoved, FactAudience.Public, null, new FactFields(UnitId: Unit.Value), default);
}

internal sealed record UnitAdvanced(UnitId Unit, int FromCell, int ToCell) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.UnitAdvanced,
            FactAudience.Public,
            null,
            new FactFields(UnitId: Unit.Value, FromCell: FromCell, ToCell: ToCell),
            default);
}

internal sealed record ActionStepExecuted(string ActionId, ActionLockSlot LockSlot, UnitId? Target) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.ActionStepExecuted,
            FactAudience.Public,
            null,
            new FactFields(TargetUnitId: Target?.Value, ActionId: ActionId, Detail: LockSlot.ToString()),
            default);
}

internal sealed record ActionSkipped(string ActionId, ActionRejectCode Reason) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.ActionSkipped,
            FactAudience.Public,
            null,
            new FactFields(ActionId: ActionId, RejectCode: (int)Reason),
            default);
}

internal sealed record DamageOutcomeSnapshot(
    CombatChannel? Channel,
    ArmorLayerKind? Layer,
    long RawDamageFixed,
    long ConsumeFixed,
    long ArmorSpentFixed,
    long OverflowFixed,
    bool BrokeArmor,
    bool BypassedArmor);

internal sealed record DamageDealt : KernelEvent
{
    public DamageDealt(
        UnitId source,
        UnitId target,
        int amount,
        int beforeHp,
        int afterHp,
        string? detail = null,
        IEnumerable<DamageOutcomeSnapshot>? outcomes = null)
    {
        Source = source;
        Target = target;
        Amount = amount;
        BeforeHp = beforeHp;
        AfterHp = afterHp;
        Detail = detail;
        Outcomes = outcomes is null ? null : Array.AsReadOnly(outcomes.ToArray());
    }

    public UnitId Source { get; }
    public UnitId Target { get; }
    public int Amount { get; }
    public int BeforeHp { get; }
    public int AfterHp { get; }
    /// <summary>
    /// Legacy human-readable summary. Per-channel values are rounded independently and must
    /// not be parsed or summed for damage accounting; use Outcomes for exact fixed-point data.
    /// </summary>
    public string? Detail { get; }
    public IReadOnlyList<DamageOutcomeSnapshot>? Outcomes { get; }

    internal override FactDescription Describe()
        => new(
            FactKind.DamageDealt,
            FactAudience.Public,
            null,
            new FactFields(
                UnitId: Source.Value,
                TargetUnitId: Target.Value,
                Amount: Amount,
                BeforeHp: BeforeHp,
                AfterHp: AfterHp,
                Detail: Detail,
                DamageOutcomes: Outcomes),
            default);
}

internal sealed record Healed(UnitId Source, UnitId Target, int Amount, int BeforeHp, int AfterHp) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.Healed,
            FactAudience.Public,
            null,
            new FactFields(
                UnitId: Source.Value,
                TargetUnitId: Target.Value,
                Amount: Amount,
                BeforeHp: BeforeHp,
                AfterHp: AfterHp),
            default);
}

internal sealed record UnitDied(UnitId Unit) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.UnitDied, FactAudience.Public, null, new FactFields(UnitId: Unit.Value), default);
}

internal sealed record UnitMoved(UnitId Unit, int FromCell, int ToCell, string PositionId) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.UnitMoved, FactAudience.Public, null,
            new FactFields(UnitId: Unit.Value, FromCell: FromCell, ToCell: ToCell, Detail: PositionId), default);
}

internal sealed record UnitsSwapped(UnitId Actor, UnitId Target, int ActorCell, int TargetCell) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.UnitsSwapped,
            FactAudience.Public,
            null,
            new FactFields(
                UnitId: Actor.Value,
                TargetUnitId: Target.Value,
                FromCell: ActorCell,
                ToCell: TargetCell),
            default);
}

internal sealed record WeaponSwitched(UnitId Unit, WeaponInstanceId NewCurrent, WeaponInstanceId? NewReserve) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.WeaponSwitched,
            FactAudience.Public,
            Unit,
            new FactFields(UnitId: Unit.Value, Weapon: NewCurrent),
            NewReserve is WeaponInstanceId reserve ? new FactFields(OtherWeapon: reserve) : default);
}

internal sealed record WeaponConsumed(UnitId Unit, WeaponInstanceId Consumed, WeaponInstanceId? Promoted) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.WeaponConsumed,
            FactAudience.Public,
            Unit,
            new FactFields(
                UnitId: Unit.Value,
                Weapon: Consumed,
                OtherWeapon: Promoted is WeaponInstanceId promoted ? promoted : null),
            default);
}

internal sealed record GameEnded(KernelOutcome Outcome) : KernelEvent
{
    internal override FactDescription Describe()
        => new(FactKind.GameEnded, FactAudience.Public, null, new FactFields(Outcome: Outcome.ToString()), default);
}

internal sealed record AssemblyChanged(UnitId Unit, int DomainId, int FromVersion, int ToVersion, AssemblyChangeTrigger Trigger) : KernelEvent
{
    // Assembly/config change is owner-private by default: no public placeholder, no sequence gap.
    internal override FactDescription Describe()
        => new(
            FactKind.AssemblyChanged,
            FactAudience.Owner,
            Unit,
            new FactFields(UnitId: Unit.Value, FromVersion: FromVersion, ToVersion: ToVersion, Detail: Trigger.ToString()),
            default);
}

internal sealed record OrderStageReached(
    UnitId Actor,
    int OrderId,
    OrderStageTransition Stage) : KernelEvent
{
    // Owner-private: order execution progress belongs to the owning player's stream only.
    internal override FactDescription Describe()
        => new(
            FactKind.OrderStageReached,
            FactAudience.Owner,
            Actor,
            new FactFields(UnitId: Actor.Value),
            new FactFields(
                OrderId: OrderId,
                SchedulerTick: Stage.SchedulerTick,
                Outcome: Stage.State.ToString(),
                StageIndex: Stage.StageIndex,
                StageName: Stage.StageName,
                StageOk: Stage.StageOk,
                DeliveredJars: Stage.DeliveredJars,
                TotalJars: Stage.TotalJars,
                ActualCost: Stage.ActualCost));
}

internal sealed record OrderActionResolved(
    UnitId Actor,
    int OrderId,
    OrderActionOutcome Outcome,
    int DeliveredJars,
    int TotalJars,
    int EventCount,
    int ActualCost,
    string? SkillInstanceId = null,
    string? SkillOrderInstanceId = null,
    string? FailureReason = null) : KernelEvent
{
    internal override FactDescription Describe()
        => new(
            FactKind.OrderActionResolved,
            FactAudience.Public,
            Actor,
            new FactFields(UnitId: Actor.Value, Outcome: Outcome.ToString()),
            new FactFields(
                OrderId: OrderId,
                DeliveredJars: DeliveredJars,
                TotalJars: TotalJars,
                ActualCost: ActualCost,
                EventCount: EventCount,
                SkillInstanceId: SkillInstanceId,
                SkillOrderInstanceId: SkillOrderInstanceId,
                Detail: FailureReason));
}

internal sealed record LoggedKernelEvent(
    long Revision,
    int Sequence,
    KernelEvent Event,
    int? CauseEventId = null,
    OperationId? RootOperationId = null);
