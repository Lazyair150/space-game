using System.Text.Json.Serialization;

namespace AtbDuel.Contracts;

/// <summary>
/// 结构化事件基类。事件由 Core 产生、Runtime 映射并分配递增 Sequence；
/// 预览中的确定性预测事件 Sequence 为 null。JSON 使用 kind 判别具体类型。
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(DuelSetupLockedEvent), "setupLocked")]
[JsonDerivedType(typeof(DuelMatchRevealedEvent), "matchRevealed")]
[JsonDerivedType(typeof(DuelBattleStartedEvent), "battleStarted")]
[JsonDerivedType(typeof(DuelRoundStartedEvent), "roundStarted")]
[JsonDerivedType(typeof(DuelTickAdvancedEvent), "tickAdvanced")]
[JsonDerivedType(typeof(DuelRandomResolvedEvent), "randomResolved")]
[JsonDerivedType(typeof(DuelReadySelectedEvent), "readySelected")]
[JsonDerivedType(typeof(DuelActionCommittedEvent), "actionCommitted")]
[JsonDerivedType(typeof(DuelOperationSkippedEvent), "operationSkipped")]
[JsonDerivedType(typeof(DuelWeaponSwitchedEvent), "weaponSwitched")]
[JsonDerivedType(typeof(DuelPositionSwappedEvent), "positionSwapped")]
[JsonDerivedType(typeof(DuelDamageAppliedEvent), "damageApplied")]
[JsonDerivedType(typeof(DuelHealAppliedEvent), "healApplied")]
[JsonDerivedType(typeof(DuelUnitDiedEvent), "unitDied")]
[JsonDerivedType(typeof(DuelSkillCastEvent), "skillCast")]
[JsonDerivedType(typeof(DuelWeaponConsumedEvent), "weaponConsumed")]
[JsonDerivedType(typeof(DuelActionEndedEvent), "actionEnded")]
[JsonDerivedType(typeof(DuelRoundEndedEvent), "roundEnded")]
[JsonDerivedType(typeof(DuelUnitRemovedEvent), "unitRemoved")]
[JsonDerivedType(typeof(DuelUnitAdvancedEvent), "unitAdvanced")]
[JsonDerivedType(typeof(DuelGameEndedEvent), "gameEnded")]
public abstract record DuelEvent(long? Sequence, int Revision);

public sealed record DuelUnitTickCap(string UnitId, int TickCap);

public sealed record DuelUnitProgress(string UnitId, int Progress);

public sealed record DuelSetupLockedEvent(long? Sequence, int Revision, DuelSide Side)
    : DuelEvent(Sequence, Revision);

public sealed record DuelMatchRevealedEvent(long? Sequence, int Revision)
    : DuelEvent(Sequence, Revision);

public sealed record DuelBattleStartedEvent(long? Sequence, int Revision)
    : DuelEvent(Sequence, Revision);

public sealed record DuelRoundStartedEvent(
    long? Sequence,
    int Revision,
    int Round,
    IReadOnlyList<DuelUnitTickCap> TickCaps)
    : DuelEvent(Sequence, Revision);

public sealed record DuelTickAdvancedEvent(
    long? Sequence,
    int Revision,
    int Round,
    int TickNumber,
    IReadOnlyList<DuelUnitProgress> Progress)
    : DuelEvent(Sequence, Revision);

public sealed record DuelRandomResolvedEvent(
    long? Sequence,
    int Revision,
    DuelRandomPurpose Purpose,
    int CandidateCount,
    int PickedIndex,
    string? PickedUnitId)
    : DuelEvent(Sequence, Revision);

public sealed record DuelReadySelectedEvent(
    long? Sequence,
    int Revision,
    string UnitId,
    IReadOnlyList<string> ReadyUnitIds,
    bool RandomTieBreak)
    : DuelEvent(Sequence, Revision);

public sealed record DuelActionCommittedEvent(
    long? Sequence,
    int Revision,
    string UnitId,
    DuelActionPlan Plan)
    : DuelEvent(Sequence, Revision);

public sealed record DuelOperationSkippedEvent(
    long? Sequence,
    int Revision,
    string UnitId,
    DuelOperationKind Operation,
    DuelSkipReason Reason)
    : DuelEvent(Sequence, Revision);

public sealed record DuelWeaponSwitchedEvent(
    long? Sequence,
    int Revision,
    string UnitId,
    string NewCurrentWeaponId,
    string NewCurrentDefId,
    string? NewReserveWeaponId,
    string RevealedWeaponId)
    : DuelEvent(Sequence, Revision);

public sealed record DuelPositionSwappedEvent(
    long? Sequence,
    int Revision,
    string UnitId,
    string OtherUnitId,
    int UnitNewCell,
    int OtherNewCell)
    : DuelEvent(Sequence, Revision);

public sealed record DuelDamageAppliedEvent(
    long? Sequence,
    int Revision,
    string SourceUnitId,
    string TargetUnitId,
    DuelOperationKind SourceOperation,
    int RequestedAmount,
    int HpBefore,
    int HpAfter,
    string? WeaponDefId,
    bool CausedDeath)
    : DuelEvent(Sequence, Revision);

public sealed record DuelHealAppliedEvent(
    long? Sequence,
    int Revision,
    string SourceUnitId,
    string TargetUnitId,
    string SkillId,
    int RequestedAmount,
    int HpBefore,
    int HpAfter)
    : DuelEvent(Sequence, Revision);

public sealed record DuelUnitDiedEvent(long? Sequence, int Revision, string UnitId)
    : DuelEvent(Sequence, Revision);

public sealed record DuelSkillCastEvent(
    long? Sequence,
    int Revision,
    string ActorUnitId,
    string WeaponDefId,
    string SkillId)
    : DuelEvent(Sequence, Revision);

public sealed record DuelWeaponConsumedEvent(
    long? Sequence,
    int Revision,
    string UnitId,
    string ConsumedWeaponId,
    string ConsumedDefId,
    string? PromotedWeaponId,
    string? PromotedDefId)
    : DuelEvent(Sequence, Revision);

public sealed record DuelActionEndedEvent(long? Sequence, int Revision, string UnitId)
    : DuelEvent(Sequence, Revision);

public sealed record DuelRoundEndedEvent(long? Sequence, int Revision, int Round)
    : DuelEvent(Sequence, Revision);

public sealed record DuelUnitRemovedEvent(long? Sequence, int Revision, string UnitId, int Cell)
    : DuelEvent(Sequence, Revision);

public sealed record DuelUnitAdvancedEvent(
    long? Sequence,
    int Revision,
    string UnitId,
    int FromCell,
    int ToCell)
    : DuelEvent(Sequence, Revision);

public sealed record DuelGameEndedEvent(long? Sequence, int Revision, DuelWinner Winner)
    : DuelEvent(Sequence, Revision);
