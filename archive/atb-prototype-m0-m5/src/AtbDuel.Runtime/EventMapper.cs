using AtbDuel.Contracts;
using CoreEvents = AtbDuel.Core.Observation;

namespace AtbDuel.Runtime;

/// <summary>Core 内部事件 → Contracts 公开事件的唯一映射。</summary>
internal static class EventMapper
{
    public static DuelEvent Map(CoreEvents.DuelEvent evt, long? sequence) => evt switch
    {
        CoreEvents.SetupLockedEvent e => new DuelSetupLockedEvent(
            sequence, e.Revision, ContentMapper.MapSide(e.Side)),
        CoreEvents.MatchRevealedEvent e => new DuelMatchRevealedEvent(sequence, e.Revision),
        CoreEvents.BattleStartedEvent e => new DuelBattleStartedEvent(sequence, e.Revision),
        CoreEvents.RoundStartedEvent e => new DuelRoundStartedEvent(
            sequence,
            e.Revision,
            e.Round,
            e.TickCaps.Select(cap => new DuelUnitTickCap(cap.UnitId.Value, cap.TickCap)).ToArray()),
        CoreEvents.TickAdvancedEvent e => new DuelTickAdvancedEvent(
            sequence,
            e.Revision,
            e.Round,
            e.TickNumber,
            e.Progress.Select(progress => new DuelUnitProgress(progress.UnitId.Value, progress.Progress)).ToArray()),
        CoreEvents.RandomResolvedEvent e => new DuelRandomResolvedEvent(
            sequence,
            e.Revision,
            ContentMapper.MapRandomPurpose(e.Purpose),
            e.CandidateCount,
            e.PickedIndex,
            e.PickedUnit?.Value),
        CoreEvents.ReadySelectedEvent e => new DuelReadySelectedEvent(
            sequence,
            e.Revision,
            e.Unit.Value,
            e.ReadyUnits.Select(id => id.Value).ToArray(),
            e.RandomTieBreak),
        CoreEvents.ActionCommittedEvent e => new DuelActionCommittedEvent(
            sequence,
            e.Revision,
            e.Unit.Value,
            ContentMapper.ToContract(e.Plan)),
        CoreEvents.OperationSkippedEvent e => new DuelOperationSkippedEvent(
            sequence,
            e.Revision,
            e.Unit.Value,
            ContentMapper.MapOperation(e.Operation),
            ContentMapper.MapSkipReason(e.Reason)),
        CoreEvents.WeaponSwitchedEvent e => new DuelWeaponSwitchedEvent(
            sequence,
            e.Revision,
            e.Unit.Value,
            e.NewCurrentWeapon.Value,
            e.NewCurrentDef.Value,
            e.NewReserveWeapon?.Value,
            e.RevealedWeapon.Value),
        CoreEvents.PositionSwappedEvent e => new DuelPositionSwappedEvent(
            sequence,
            e.Revision,
            e.Unit.Value,
            e.Other.Value,
            e.UnitNewCell,
            e.OtherNewCell),
        CoreEvents.DamageAppliedEvent e => new DuelDamageAppliedEvent(
            sequence,
            e.Revision,
            e.Source.Value,
            e.Target.Value,
            ContentMapper.MapOperation(e.SourceOperation),
            e.RequestedAmount,
            e.HpBefore,
            e.HpAfter,
            e.WeaponDefId?.Value,
            e.CausedDeath),
        CoreEvents.HealAppliedEvent e => new DuelHealAppliedEvent(
            sequence,
            e.Revision,
            e.Source.Value,
            e.Target.Value,
            e.SkillId.Value,
            e.RequestedAmount,
            e.HpBefore,
            e.HpAfter),
        CoreEvents.UnitDiedEvent e => new DuelUnitDiedEvent(sequence, e.Revision, e.Unit.Value),
        CoreEvents.SkillCastEvent e => new DuelSkillCastEvent(
            sequence,
            e.Revision,
            e.Actor.Value,
            e.WeaponDef.Value,
            e.Skill.Value),
        CoreEvents.WeaponConsumedEvent e => new DuelWeaponConsumedEvent(
            sequence,
            e.Revision,
            e.Unit.Value,
            e.ConsumedWeapon.Value,
            e.ConsumedDef.Value,
            e.PromotedWeapon?.Value,
            e.PromotedDef?.Value),
        CoreEvents.ActionEndedEvent e => new DuelActionEndedEvent(sequence, e.Revision, e.Unit.Value),
        CoreEvents.RoundEndedEvent e => new DuelRoundEndedEvent(sequence, e.Revision, e.Round),
        CoreEvents.UnitRemovedEvent e => new DuelUnitRemovedEvent(
            sequence, e.Revision, e.Unit.Value, e.Cell),
        CoreEvents.UnitAdvancedEvent e => new DuelUnitAdvancedEvent(
            sequence, e.Revision, e.Unit.Value, e.FromCell, e.ToCell),
        CoreEvents.GameEndedEvent e => new DuelGameEndedEvent(
            sequence, e.Revision, ContentMapper.MapWinner(e.Winner)),
        _ => throw new InvalidOperationException($"未覆盖的核心事件类型：{evt.GetType().Name}"),
    };
}
