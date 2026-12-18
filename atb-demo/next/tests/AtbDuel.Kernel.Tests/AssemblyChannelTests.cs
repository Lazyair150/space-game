using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

public sealed class AssemblyChannelTests
{
    private static UnitId Id(int value) => new(value);

    private static KernelMatch Match(ulong seed = 21) =>
        KernelMatch.Create(
            seed,
            [
                UnitSeed.Battle(1, KernelSide.Player0, 1, 2, maxHp: 10),
                UnitSeed.Battle(2, KernelSide.Player1, 4, 2, maxHp: 10),
            ]);

    [Fact]
    public void Assembly_change_is_a_config_fact_not_an_action_or_timing_event()
    {
        var match = Match();
        Assert.Equal(1, match.State.Assembly.Find(Id(1))!.Version);
        Assert.Equal(1, match.State.Assembly.Find(Id(1))!.DomainId);

        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.AdvanceTick());
        var pending = match.State.Battle.PendingUnitId;
        Assert.NotNull(pending);
        var pendingId = pending!.Value;
        var beforeTick = match.State.Battle.WorldTick;
        var beforeProgress = match.State.Battle.Find(pendingId)!.Progress;
        var beforeEvents = match.Events.Count;
        var beforeRevision = match.Revision;
        var beforeBatch = match.State.Battle.Units.Select(u => (u.Id, u.Cell, u.Hp, u.Acted, u.Progress, u.TickTarget)).ToArray();

        Assert.True(match.CommitAssemblyChange(pendingId));

        var link = match.State.Assembly.Find(pendingId)!;
        Assert.Equal(2, link.Version);
        Assert.Equal(pendingId.Value, link.DomainId);
        Assert.Equal(beforeRevision + 1, match.Revision);
        Assert.Equal(beforeTick, match.State.Battle.WorldTick);
        Assert.Equal(pendingId, match.State.Battle.PendingUnitId);
        Assert.Equal(beforeProgress, match.State.Battle.Find(pendingId)!.Progress);
        Assert.Equal(
            beforeBatch,
            match.State.Battle.Units.Select(u => (u.Id, u.Cell, u.Hp, u.Acted, u.Progress, u.TickTarget)).ToArray());

        var newEvents = match.Events.Skip(beforeEvents).Select(e => e.Event).ToArray();
        var changed = Assert.Single(newEvents);
        var assemblyEvent = Assert.IsType<AssemblyChanged>(changed);
        Assert.Equal((pendingId, pendingId.Value, 1, 2), (assemblyEvent.Unit, assemblyEvent.DomainId, assemblyEvent.FromVersion, assemblyEvent.ToVersion));
        Assert.DoesNotContain(newEvents, e => e is ActionConsumed or ActionStepExecuted or ReadySelected or TickAdvanced);

        // The pending actor can still complete its action afterwards; the change consumed nothing.
        Assert.True(match.SubmitPlan(KernelPlan.Empty).Accepted);
        Assert.True(match.State.Battle.Find(pendingId)!.Acted);
        var other = new UnitId(3 - pendingId.Value);
        Assert.Equal(other, match.State.Battle.PendingUnitId);
        Assert.False(match.State.Battle.Find(other)!.Acted);
    }

    [Fact]
    public void Assembly_change_works_outside_actor_turn_and_rejects_unknown_units_atomically()
    {
        var match = Match();
        Assert.True(match.BeginBattle());
        Assert.False(match.CommitAssemblyChange(Id(99)));
        Assert.Equal(1, match.Revision);

        // No pending actor: still a valid authoritative configuration commit.
        Assert.True(match.CommitAssemblyChange(Id(2)));
        Assert.Equal(2, match.State.Assembly.Find(Id(2))!.Version);
        Assert.Equal(1, match.Events.Count(e => e.Event is AssemblyChanged));

        var revision = match.Revision;
        Assert.False(match.CommitAssemblyChange(Id(99)));
        Assert.Equal(revision, match.Revision);
    }

    [Fact]
    public void Assembly_versions_survive_replay_and_unlogged_mutations_fail_digest()
    {
        var match = Match(seed: 31);
        Assert.True(match.BeginBattle());
        Assert.True(match.AdvanceTick());
        Assert.True(match.CommitAssemblyChange(Id(1)));
        Assert.True(match.AdvanceTick());
        Assert.True(match.SubmitPlan(KernelPlan.Empty).Accepted);
        Assert.True(match.CommitAssemblyChange(Id(2)));

        var log = match.ExportReplay();
        Assert.Contains(log.Commands, c => c.CommandId == KernelCommandIds.CommitAssemblyChange && c.UnitId == Id(1));
        Assert.Equal(2, log.Commands.Count(c => c.CommandId == KernelCommandIds.CommitAssemblyChange));
        Assert.Equal(2, log.Commands.Count(c => c.CommandId == KernelCommandIds.AdvanceTick));

        var rebuilt = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.True(rebuilt.Ok, rebuilt.Failure?.Code.ToString());
        Assert.Equal(2, rebuilt.Match!.State.Assembly.Find(Id(1))!.Version);
        Assert.Equal(2, rebuilt.Match.State.Assembly.Find(Id(2))!.Version);
        Assert.Equal(log.FinalDigest, rebuilt.Match.ExportReplay().FinalDigest);

        var tampered = log with
        {
            Commands = log.Commands.Where(c => c.CommandId != KernelCommandIds.CommitAssemblyChange || c.UnitId != Id(1)).ToArray(),
        };
        var failed = KernelMatch.Replay(tampered, KernelRuleset.Baseline);
        Assert.False(failed.Ok);
        Assert.Equal(ReplayFailureCode.FinalRevisionMismatch, failed.Failure!.Code);
    }

    [Fact]
    public void Assembly_change_trigger_source_is_recorded_and_replayed()
    {
        var match = Match(seed: 41);
        Assert.True(match.BeginBattle());
        var triggers = new[]
        {
            AssemblyChangeTrigger.ActionEffect,
            AssemblyChangeTrigger.PhaseEvent,
            AssemblyChangeTrigger.ExternalCommand,
        };
        foreach (var trigger in triggers)
        {
            Assert.True(match.CommitAssemblyChange(Id(1), trigger));
        }

        Assert.Equal(
            triggers,
            match.Events.Skip(1).Select(e => e.Event).OfType<AssemblyChanged>().Select(e => e.Trigger).ToArray());
        Assert.Equal(4, match.State.Assembly.Find(Id(1))!.Version);

        var log = match.ExportReplay();
        var rebuilt = KernelMatch.Replay(log, KernelRuleset.Baseline);
        Assert.True(rebuilt.Ok, rebuilt.Failure?.Code.ToString());
        Assert.Equal(
            triggers,
            rebuilt.Match!.Events.Select(e => e.Event).OfType<AssemblyChanged>().Select(e => e.Trigger).ToArray());
        Assert.Equal(0, match.State.Battle.WorldTick);
    }
}
