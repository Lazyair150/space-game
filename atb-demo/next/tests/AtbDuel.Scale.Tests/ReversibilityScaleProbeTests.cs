using System.Diagnostics;
using AtbDuel.Authority;
using AtbDuel.Contracts;
using System.Text.Json;
using Xunit;

namespace AtbDuel.Scale.Tests;

/// <summary>
/// F2 cost probe for the F1 root-rebuild mechanism: on a six-unit session with real v3 order
/// modules and every pass recorded in public history, measure append and rollback latency.
/// This is a deliberately loose CI guard; the measured numbers (printed) are the F2 evidence.
/// </summary>
public sealed class ReversibilityScaleProbeTests(ITestOutputHelper output)
{
    private const int Samples = 5;
    private const long GuardBudgetMs = 5000;

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    private static bool TryReachFeasiblePlayer0Order(AuthoritySession session, ref int counter, out ReadoutProjection? readout, out int pendingUnitId)
    {
        for (var tick = 0; tick < 120; tick++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId is int pending)
            {
                var side = spectator.Battle.Units.Single(u => u.UnitId == pending).Side;
                if (side == PlayerSide.Player0)
                {
                    var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == pending);
                    var feasible = own.Domain!.Readouts.FirstOrDefault(r => r.Feasible);
                    if (feasible is not null)
                    {
                        readout = feasible;
                        pendingUnitId = pending;
                        return true;
                    }
                }
            }

            ScaleFixtures.DriveTicks(session, 1, ref counter);
            if (session.Status is AuthoritySessionStatus.Completed or AuthoritySessionStatus.Closed)
            {
                break;
            }
        }

        readout = null;
        pendingUnitId = 0;
        return false;
    }

    [Fact]
    public void Root_rebuild_latency_on_six_unit_history_is_measured_and_guarded()
    {
        using var session = ScaleFixtures.CreateSixUnitSession(seed: 2468, withOrders: true);
        var begin = session.SubmitIntent(
            PlayerSide.Player0,
            ScaleFixtures.Intent(session, PlayerSide.Player0, IntentKind.BeginBattle, "scale-probe-begin"));
        Assert.True(begin.Accepted, begin.Reject?.ToString());
        var counter = 0;
        // Build a substantial accepted-history log before measuring root rebuild.
        var warmTicks = ScaleFixtures.DriveTicks(session, 240, ref counter);
        Assert.Equal(240, warmTicks);
        output.WriteLine($"history setup: ticks={warmTicks} revision={session.Revision} events={session.GetEventsAfter(ViewerScope.Spectator, 0).Count}");
        Assert.True(
            TryReachFeasiblePlayer0Order(session, ref counter, out var readout, out var pendingUnitId),
            "No Player0 unit reached a pending turn with a feasible v3 order within 120 ticks.");
        Assert.NotNull(readout);

        var step = new ActionPlanStep
        {
            ActionId = "combat.use_skill",
            OptionId = readout!.ModuleId!,
            OptionVersion = readout.Token,
            SkillInstanceId = ScaleFixtures.SkillInstanceIdFor(pendingUnitId),
            SkillOrderInstanceId = $"scale-order-{pendingUnitId}",
        };
        var ownerBefore = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == pendingUnitId);
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString());
        var draftId = opened.Draft!.DraftId;

        var revisionBefore = session.Revision;
        var eventsBefore = session.GetEventsAfter(ViewerScope.Spectator, 0).Count;
        var publicBefore = Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            spectator = session.GetView(ViewerScope.Spectator),
            digest = session.ExportReplayDigest(),
        });

        // One warm-up pair, then measured append/rollback pairs, all on the same open draft.
        var warmAppend = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, step);
        Assert.True(warmAppend.Accepted, warmAppend.ActionReject?.Code.ToString() ?? warmAppend.Reject?.ToString());
        var warmRollback = session.RollbackActionDraft(PlayerSide.Player0, draftId, 0);
        Assert.True(warmRollback.Accepted, warmRollback.ActionReject?.Code.ToString() ?? warmRollback.Reject?.ToString());

        var appendMs = new List<double>();
        var rollbackMs = new List<double>();
        for (var i = 0; i < Samples; i++)
        {
            var a = Stopwatch.StartNew();
            var appended = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, step);
            a.Stop();
            Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString());
            appendMs.Add(a.Elapsed.TotalMilliseconds);
            var branchOwner = appended.Draft!.View.OwnUnits!.Single(u => u.UnitId == pendingUnitId);
            Assert.Equal(ownerBefore.Domain!.JarCount - 1, branchOwner.Domain!.JarCount);
            Assert.True(branchOwner.Domain!.BackendVersion > ownerBefore.Domain!.BackendVersion);

            var r = Stopwatch.StartNew();
            var rolledBack = session.RollbackActionDraft(PlayerSide.Player0, draftId, 0);
            r.Stop();
            Assert.True(rolledBack.Accepted, rolledBack.ActionReject?.Code.ToString() ?? rolledBack.Reject?.ToString());
            rollbackMs.Add(r.Elapsed.TotalMilliseconds);
            Assert.Equal(0, rolledBack.Draft!.Depth);
            Assert.Equal(
                Json(ownerBefore.Domain),
                Json(rolledBack.Draft.View.OwnUnits!.Single(u => u.UnitId == pendingUnitId).Domain));
        }

        var appendMean = appendMs.Average();
        var rollbackMean = rollbackMs.Average();
        var max = appendMs.Concat(rollbackMs).Max();
        output.WriteLine($"F2 scale probe: units=6 seed=2468 pendingUnit={pendingUnitId} ticks={session.GetView(ViewerScope.Spectator).Battle.WorldTick} revision={revisionBefore} events={eventsBefore}");
        output.WriteLine($"F2 append v3 order (root rebuild) ms: [{string.Join(", ", appendMs.Select(v => v.ToString("F1")))}] mean={appendMean:F1} max={appendMs.Max():F1}");
        output.WriteLine($"F2 rollback to root ms: [{string.Join(", ", rollbackMs.Select(v => v.ToString("F1")))}] mean={rollbackMean:F1} max={rollbackMs.Max():F1}");

        Assert.Equal(revisionBefore, session.Revision);
        Assert.Equal(eventsBefore, session.GetEventsAfter(ViewerScope.Spectator, 0).Count);
        Assert.Equal(publicBefore, Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            spectator = session.GetView(ViewerScope.Spectator),
            digest = session.ExportReplayDigest(),
        }));
        Assert.True(appendMs.Max() < GuardBudgetMs, $"append exceeded guard budget {GuardBudgetMs}ms: {appendMs.Max():F1}ms");
        Assert.True(rollbackMs.Max() < GuardBudgetMs, $"rollback exceeded guard budget {GuardBudgetMs}ms: {rollbackMs.Max():F1}ms");

        var cancelled = session.CancelActionDraft(PlayerSide.Player0, draftId);
        Assert.True(cancelled.Accepted, cancelled.Reject?.ToString());
    }
}
