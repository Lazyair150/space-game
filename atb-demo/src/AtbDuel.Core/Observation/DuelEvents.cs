using System.Collections.Immutable;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Content;
using AtbDuel.Core.State;

namespace AtbDuel.Core.Observation;

internal enum RandomPurpose
{
    ReadyTieBreak,
    RandomAttackTarget,
    RandomSkillTarget,
}

internal enum SkipReason
{
    TargetUnavailable,
    TargetNotAdjacent,
    NoReserveWeapon,
    NoCurrentWeapon,
    SkillUnavailable,
    NoValidTarget,
    TargetInvalid,
}

internal abstract record DuelEvent(int Revision);

internal sealed record SetupLockedEvent(int Revision, Side Side) : DuelEvent(Revision);

internal sealed record MatchRevealedEvent(int Revision) : DuelEvent(Revision);

internal sealed record BattleStartedEvent(int Revision) : DuelEvent(Revision);

internal sealed record RoundStartedEvent(
    int Revision,
    int Round,
    ImmutableArray<UnitTickCap> TickCaps) : DuelEvent(Revision);

internal sealed record TickAdvancedEvent(
    int Revision,
    int Round,
    int TickNumber,
    ImmutableArray<UnitProgress> Progress) : DuelEvent(Revision);

internal sealed record RandomResolvedEvent(
    int Revision,
    RandomPurpose Purpose,
    int CandidateCount,
    int PickedIndex,
    UnitId? PickedUnit = null) : DuelEvent(Revision);

internal sealed record ReadySelectedEvent(
    int Revision,
    UnitId Unit,
    ImmutableArray<UnitId> ReadyUnits,
    bool RandomTieBreak) : DuelEvent(Revision);

internal sealed record ActionCommittedEvent(
    int Revision,
    UnitId Unit,
    ActionPlan Plan) : DuelEvent(Revision);

internal sealed record OperationSkippedEvent(
    int Revision,
    UnitId Unit,
    OperationKind Operation,
    SkipReason Reason) : DuelEvent(Revision);

internal sealed record WeaponSwitchedEvent(
    int Revision,
    UnitId Unit,
    WeaponInstanceId NewCurrentWeapon,
    WeaponDefId NewCurrentDef,
    WeaponInstanceId? NewReserveWeapon,
    WeaponInstanceId RevealedWeapon) : DuelEvent(Revision);

internal sealed record PositionSwappedEvent(
    int Revision,
    UnitId Unit,
    UnitId Other,
    int UnitNewCell,
    int OtherNewCell) : DuelEvent(Revision);

internal sealed record DamageAppliedEvent(
    int Revision,
    UnitId Source,
    UnitId Target,
    OperationKind SourceOperation,
    int RequestedAmount,
    int HpBefore,
    int HpAfter,
    WeaponDefId? WeaponDefId,
    bool CausedDeath) : DuelEvent(Revision);

internal sealed record HealAppliedEvent(
    int Revision,
    UnitId Source,
    UnitId Target,
    SkillId SkillId,
    int RequestedAmount,
    int HpBefore,
    int HpAfter) : DuelEvent(Revision);

internal sealed record UnitDiedEvent(int Revision, UnitId Unit) : DuelEvent(Revision);

internal sealed record SkillCastEvent(
    int Revision,
    UnitId Actor,
    WeaponDefId WeaponDef,
    SkillId Skill) : DuelEvent(Revision);

internal sealed record WeaponConsumedEvent(
    int Revision,
    UnitId Unit,
    WeaponInstanceId ConsumedWeapon,
    WeaponDefId ConsumedDef,
    WeaponInstanceId? PromotedWeapon,
    WeaponDefId? PromotedDef) : DuelEvent(Revision);

internal sealed record ActionEndedEvent(int Revision, UnitId Unit) : DuelEvent(Revision);

internal sealed record RoundEndedEvent(int Revision, int Round) : DuelEvent(Revision);

internal sealed record UnitRemovedEvent(int Revision, UnitId Unit, int Cell) : DuelEvent(Revision);

internal sealed record UnitAdvancedEvent(int Revision, UnitId Unit, int FromCell, int ToCell) : DuelEvent(Revision);

internal sealed record GameEndedEvent(int Revision, Winner Winner) : DuelEvent(Revision);
