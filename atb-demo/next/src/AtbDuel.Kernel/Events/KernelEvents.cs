namespace AtbDuel.Kernel;

internal abstract record KernelEvent;

internal readonly record struct UnitTickView(UnitId Unit, int TickTarget);
internal readonly record struct UnitProgressView(UnitId Unit, int Progress);

internal sealed record RoundStarted(int Round, IReadOnlyList<UnitTickView> Targets) : KernelEvent;

internal sealed record TickAdvanced(int WorldTick, IReadOnlyList<UnitProgressView> Progress) : KernelEvent;

internal sealed record RandomResolved(string Purpose, int CandidateCount, int Index, UnitId Picked) : KernelEvent;

internal sealed record ReadySelected(UnitId Unit, IReadOnlyList<UnitId> Ready, bool RandomTie) : KernelEvent;

internal sealed record PendingCancelled(UnitId Unit, TimingChangeReason Reason) : KernelEvent;

internal sealed record ActionConsumed(UnitId Unit) : KernelEvent;

internal sealed record RoundEnded(int Round, int StopTick) : KernelEvent;

internal sealed record UnitRemoved(UnitId Unit) : KernelEvent;

internal sealed record UnitAdvanced(UnitId Unit, int FromCell, int ToCell) : KernelEvent;

internal sealed record ActionStepExecuted(string ActionId, ActionLockSlot LockSlot, UnitId? Target) : KernelEvent;

internal sealed record ActionSkipped(string ActionId, ActionRejectCode Reason) : KernelEvent;

internal sealed record DamageDealt(UnitId Source, UnitId Target, int Amount, int BeforeHp, int AfterHp) : KernelEvent;

internal sealed record Healed(UnitId Source, UnitId Target, int Amount, int BeforeHp, int AfterHp) : KernelEvent;

internal sealed record UnitDied(UnitId Unit) : KernelEvent;

internal sealed record UnitsSwapped(UnitId Actor, UnitId Target, int ActorCell, int TargetCell) : KernelEvent;

internal sealed record WeaponSwitched(UnitId Unit, WeaponInstanceId NewCurrent, WeaponInstanceId? NewReserve) : KernelEvent;

internal sealed record WeaponConsumed(UnitId Unit, WeaponInstanceId Consumed, WeaponInstanceId? Promoted) : KernelEvent;

internal sealed record GameEnded(KernelOutcome Outcome) : KernelEvent;

internal sealed record AssemblyChanged(UnitId Unit, int DomainId, int FromVersion, int ToVersion, AssemblyChangeTrigger Trigger) : KernelEvent;

internal sealed record OrderActionResolved(
    UnitId Actor,
    int OrderId,
    OrderActionOutcome Outcome,
    int DeliveredJars,
    int TotalJars,
    int EventCount,
    int ActualCost) : KernelEvent;

internal sealed record LoggedKernelEvent(long Revision, int Sequence, KernelEvent Event);
