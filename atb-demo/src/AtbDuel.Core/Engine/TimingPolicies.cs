using System.Collections.Immutable;
using AtbDuel.Core.Actions;
using AtbDuel.Core.Observation;
using AtbDuel.Core.State;

namespace AtbDuel.Core.Engine;

/// <summary>开放点 1：可 tick 集合与行动资格判定。</summary>
internal interface ITickParticipantPolicy
{
    bool IsEligible(TimingContext context, UnitState unit);

    bool CanEnterPending(TimingContext context, UnitState unit) => IsEligible(context, unit);

    bool HasEligible(TimingContext context) => context.State.Units.Any(u => IsEligible(context, u));
}

/// <summary>开放点 2：读条目标解析、读条推进、预计就绪时刻与显式改条。</summary>
internal interface ITickProgressPolicy
{
    int ResolveTarget(TimingContext context, UnitState unit);

    void OnRoundStarted(TimingContext context)
    {
        foreach (var unit in context.State.Units.Where(static u => !u.Dead))
        {
            unit.Progress = 0;
            unit.Acted = false;
            unit.TickCap = ResolveTarget(context, unit);
        }
    }

    void Advance(TimingContext context);

    int? ProjectedReadyTick(TimingContext context, UnitState unit) => unit.TickCap;

    bool TryReschedule(TimingContext context, UnitState unit, out int newTarget)
    {
        newTarget = unit.TickCap;
        return false;
    }
}

/// <summary>开放点 3：就绪集合与同 tick 行动者选择。</summary>
internal interface IReadySelectionPolicy
{
    ImmutableArray<UnitId> GetReady(TimingContext context);

    UnitId SelectPending(TimingContext context, IReadOnlyList<UnitId> ready);
}

/// <summary>开放点 5：一次行动完成后的消耗/再动处理。</summary>
internal interface IActionConsumptionPolicy
{
    void CompleteAction(TimingContext context, UnitState actor, ActionPlan plan);
}

internal class DefaultTickParticipantPolicy : ITickParticipantPolicy
{
    public virtual bool IsEligible(TimingContext context, UnitState unit) => !unit.Dead && !unit.Acted;
}

internal class DefaultTickProgressPolicy : ITickProgressPolicy
{
    public virtual int ResolveTarget(TimingContext context, UnitState unit)
    {
        var character = context.Content.Character(unit.CharacterId);
        var modifier = unit.CurrentWeapon is null
            ? 0
            : context.Content.Weapon(unit.CurrentWeapon.DefId).TickModifier;
        return character.BaseTick + modifier;
    }

    public virtual void OnRoundStarted(TimingContext context)
    {
        foreach (var unit in context.State.Units.Where(static u => !u.Dead))
        {
            unit.Progress = 0;
            unit.Acted = false;
            unit.TickCap = ResolveTarget(context, unit);
        }
    }

    public virtual void Advance(TimingContext context)
    {
        var participant = context.Policies.Participant;
        foreach (var unit in context.State.Units)
        {
            if (!participant.IsEligible(context, unit))
                continue;
            unit.Progress = Math.Min(unit.TickCap, unit.Progress + 1);
        }
    }

    public virtual int? ProjectedReadyTick(TimingContext context, UnitState unit) => unit.TickCap;

    public virtual bool TryReschedule(TimingContext context, UnitState unit, out int newTarget)
    {
        newTarget = unit.TickCap;
        return false;
    }
}

internal class DefaultReadySelectionPolicy : IReadySelectionPolicy
{
    public virtual ImmutableArray<UnitId> GetReady(TimingContext context)
    {
        var participant = context.Policies.Participant;
        return context.State.Units
            .Where(u => participant.IsEligible(context, u) && u.Progress >= u.TickCap)
            .OrderBy(u => u.Id.Value, StringComparer.Ordinal)
            .Select(u => u.Id)
            .ToImmutableArray();
    }

    public virtual UnitId SelectPending(TimingContext context, IReadOnlyList<UnitId> ready)
    {
        if (ready.Count == 0)
            throw new InvalidOperationException("就绪队列为空时不能选择待指派行动者。");

        var index = 0;
        var randomTie = false;
        if (ready.Count > 1)
        {
            index = context.Rng.NextInt(ready.Count);
            randomTie = true;
            context.Events.Add(new RandomResolvedEvent(
                context.Revision,
                RandomPurpose.ReadyTieBreak,
                ready.Count,
                index,
                ready[index]));
        }

        var chosen = ready[index];
        context.Events.Add(new ReadySelectedEvent(
            context.Revision,
            chosen,
            ready.ToImmutableArray(),
            randomTie));
        return chosen;
    }
}

internal class DefaultActionConsumptionPolicy : IActionConsumptionPolicy
{
    public virtual void CompleteAction(TimingContext context, UnitState actor, ActionPlan plan)
    {
        actor.Acted = true;
        actor.Progress = actor.TickCap;
    }
}

/// <summary>默认策略集合与可插拔钩子；默认构造即 `02` v1.0 行为。</summary>
internal sealed class TimingPolicySet
{
    public TimingPolicySet(
        ITickParticipantPolicy? participant = null,
        ITickProgressPolicy? progress = null,
        IReadySelectionPolicy? readySelection = null,
        IActionConsumptionPolicy? consumption = null,
        IEnumerable<IRoundSettlementHook>? settlementHooks = null)
    {
        Participant = participant ?? new DefaultTickParticipantPolicy();
        Progress = progress ?? new DefaultTickProgressPolicy();
        ReadySelection = readySelection ?? new DefaultReadySelectionPolicy();
        Consumption = consumption ?? new DefaultActionConsumptionPolicy();

        var indexed = (settlementHooks ?? Array.Empty<IRoundSettlementHook>())
            .Select((hook, index) => (hook, index))
            .ToList();
        SettlementHooks = indexed
            .OrderBy(x => x.hook.Stage)
            .ThenBy(x => x.hook.Order)
            .ThenBy(x => x.index)
            .Select(x => x.hook)
            .ToImmutableArray();
    }

    public static TimingPolicySet Default { get; } = new();

    public ITickParticipantPolicy Participant { get; }

    public ITickProgressPolicy Progress { get; }

    public IReadySelectionPolicy ReadySelection { get; }

    public IActionConsumptionPolicy Consumption { get; }

    public ImmutableArray<IRoundSettlementHook> SettlementHooks { get; }
}
