using AtbDuel.Core.Content;
using AtbDuel.Core.Observation;
using AtbDuel.Core.Rng;
using AtbDuel.Core.State;

namespace AtbDuel.Core.Engine;

/// <summary>一次时间轴操作/重算所共享的只读上下文；策略通过它读取状态、内容并产出事件。</summary>
internal sealed class TimingContext
{
    public TimingContext(
        DuelContent content,
        DuelState state,
        int revision,
        List<DuelEvent> events,
        TimingPolicySet policies)
    {
        Content = content;
        State = state;
        Revision = revision;
        Events = events;
        Policies = policies;
    }

    public DuelContent Content { get; }

    public DuelState State { get; }

    public int Revision { get; }

    public List<DuelEvent> Events { get; }

    public TimingPolicySet Policies { get; }

    public DeterministicRng Rng => State.Rng;

    public void Emit(DuelEvent evt) => Events.Add(evt);
}
