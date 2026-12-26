using System.Text.Json;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Q14 read-only characterization. Random attack drafts are executed today with the same
/// deterministic kernel RNG as direct submissions; these probes record that behavior without
/// deciding whether a future draft RNG contract should keep it.
/// </summary>
public sealed class RandomDraftProbeTests(ITestOutputHelper output)
{
    private static readonly ActionPlanStep RandomAttack = new() { ActionId = "combat.attack" };

    private static AuthoritySession Duel(ulong seed)
    {
        var random = new WeaponDefinition(
            "q14-random-weapon",
            "q14-random-weapon",
            "blade",
            3,
            3,
            WeaponTargetMode.Random,
            0,
            [new WeaponDamageComponent(DamageChannel.Strike, 2)],
            SkillSlotCapacity: 2);
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, cell: 3, baseTick: 2, maxHp: 20, current: random),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, cell: 4, baseTick: 40, maxHp: 20),
            AuthorityFixtures.Unit(3, PlayerSide.Player1, cell: 5, baseTick: 50, maxHp: 20),
            AuthorityFixtures.Unit(4, PlayerSide.Player1, cell: 6, baseTick: 60, maxHp: 20));
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    private static void ReachPendingPlayer0(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session, "q14-begin");
        for (var i = 0; i < 10; i++)
        {
            var pending = session.GetView(ViewerScope.Spectator).Battle.PendingUnitId;
            if (pending == 1)
            {
                return;
            }

            Assert.Null(pending);
            Assert.Equal(AuthoritySessionStatus.Active, session.Status);
            AuthorityFixtures.Advance(session);
        }

        Assert.Fail("Unit 1 never became the pending actor.");
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    private static string PublicSnapshot(AuthoritySession session)
        => Json(new
        {
            revision = session.Revision,
            status = session.Status,
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            p0Events = session.GetEventsAfter(ViewerScope.Player0, 0),
            p1Events = session.GetEventsAfter(ViewerScope.Player1, 0),
            spectatorEvents = session.GetEventsAfter(ViewerScope.Spectator, 0),
            spectatorReplay = session.ExportProjectedReplay(ViewerScope.Spectator),
            digest = session.ExportReplayDigest(),
        });

    [Fact]
    public void Random_attack_draft_result_follows_seed_and_prefix_and_confirms_exactly_as_seen()
    {
        const ulong seed = 20261219UL;
        using var session = Duel(seed);
        using var reference = Duel(seed);
        ReachPendingPlayer0(session);
        ReachPendingPlayer0(reference);

        var confirmedRoot = PublicSnapshot(session);
        var rootOwnerView = session.GetView(ViewerScope.Player0);
        var initialTotalHp = rootOwnerView.Battle.Units.Sum(u => u.Hp);
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted, opened.Reject?.ToString() ?? "open rejected");
        var draftId = opened.Draft!.DraftId;

        var first = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, RandomAttack);
        Assert.True(first.Accepted, first.ActionReject?.Code.ToString() ?? first.Reject?.ToString() ?? "append rejected");
        var firstDraft = first.Draft!;
        var firstView = Json(firstDraft.View);
        var firstTotalHp = firstDraft.View.Battle.Units.Sum(u => u.Hp);

        Assert.Equal(1, firstDraft.Depth);
        Assert.Equal(RandomAttack.ActionId, Assert.Single(firstDraft.Steps).ActionId);
        Assert.Equal(6, initialTotalHp - firstTotalHp);
        Assert.Equal(confirmedRoot, PublicSnapshot(session));
        Assert.NotEqual(Json(rootOwnerView), firstView);
        Assert.NotEqual(Json(session.GetView(ViewerScope.Player0)), firstView);

        var rolledBack = session.RollbackActionDraft(PlayerSide.Player0, draftId, 0);
        Assert.True(rolledBack.Accepted, rolledBack.Reject?.ToString() ?? "rollback rejected");
        Assert.Equal(0, rolledBack.Draft!.Depth);
        Assert.Empty(rolledBack.Draft.Steps);
        Assert.Equal(Json(rootOwnerView), Json(rolledBack.Draft.View));
        Assert.Equal(confirmedRoot, PublicSnapshot(session));

        var repeated = session.TryAppendActionDraftStep(PlayerSide.Player0, draftId, RandomAttack);
        Assert.True(repeated.Accepted, repeated.ActionReject?.Code.ToString() ?? repeated.Reject?.ToString() ?? "repeat rejected");
        Assert.Equal(Json(firstDraft), Json(repeated.Draft));

        var cancelled = session.CancelActionDraft(PlayerSide.Player0, draftId);
        Assert.True(cancelled.Accepted, cancelled.Reject?.ToString() ?? "cancel rejected");
        Assert.Equal(confirmedRoot, PublicSnapshot(session));

        var reopened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(reopened.Accepted, reopened.Reject?.ToString() ?? "reopen rejected");
        var replayed = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            reopened.Draft!.DraftId,
            RandomAttack);
        Assert.True(replayed.Accepted, replayed.ActionReject?.Code.ToString() ?? replayed.Reject?.ToString() ?? "replay rejected");
        Assert.Equal(firstView, Json(replayed.Draft!.View));

        var confirmed = session.ConfirmActionDraft(PlayerSide.Player0, reopened.Draft.DraftId, "q14-confirm");
        Assert.True(confirmed.Accepted, confirmed.Reject?.ToString() ?? confirmed.ActionReject?.Code.ToString() ?? "confirm rejected");
        Assert.Null(session.GetActionDraftView(PlayerSide.Player0, reopened.Draft.DraftId));
        Assert.Equal(firstView, Json(session.GetView(ViewerScope.Player0)));
        Assert.NotEqual(confirmedRoot, PublicSnapshot(session));

        var direct = reference.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(
                reference,
                PlayerSide.Player0,
                IntentKind.SubmitPlan,
                id: "q14-confirm",
                plan: new ActionPlan { Steps = [RandomAttack] }));
        Assert.True(direct.Accepted, direct.Reject?.ToString() ?? direct.ActionReject?.Code.ToString() ?? "direct rejected");
        Assert.Equal(PublicSnapshot(reference), PublicSnapshot(session));

        var final = session.GetView(ViewerScope.Spectator).Battle.Units
            .Select(u => $"{u.UnitId}:{u.Hp}");
        output.WriteLine($"seed={seed} random hits=3, totalHp {initialTotalHp}->{finalTotalHp(final)}; units={string.Join(',', final)}");
    }

    private static int finalTotalHp(IEnumerable<string> values)
        => values.Sum(v => int.Parse(v.Split(':')[1]));

    [Fact]
    public void Different_seeds_change_random_attack_draft_outcome_for_the_same_prefix()
    {
        var outcomes = new SortedDictionary<string, ulong>(StringComparer.Ordinal);
        for (ulong seed = 1; seed <= 32; seed++)
        {
            using var session = Duel(seed);
            ReachPendingPlayer0(session);
            var opened = session.OpenActionDraft(PlayerSide.Player0);
            Assert.True(opened.Accepted, opened.Reject?.ToString() ?? "open rejected");
            var appended = session.TryAppendActionDraftStep(
                PlayerSide.Player0,
                opened.Draft!.DraftId,
                RandomAttack);
            Assert.True(appended.Accepted, appended.ActionReject?.Code.ToString() ?? appended.Reject?.ToString() ?? "append rejected");
            var signature = string.Join(',', appended.Draft!.View.Battle.Units.Select(u => $"{u.UnitId}:{u.Hp}"));
            outcomes.TryAdd(signature, seed);
        }

        output.WriteLine($"distinct draft outcomes={outcomes.Count}: {string.Join(" | ", outcomes.Select(p => $"seed {p.Value} => {p.Key}"))}");
        Assert.True(outcomes.Count > 1, "The random attack must produce seed-dependent draft outcomes.");
    }
}
