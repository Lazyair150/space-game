using AtbDuel.Authority;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Authority-level contract of ADR-0023: a readout describes the skill bound to the acting
/// unit's own installed order, only the owner sees that readout, and the resolved description
/// reaches the kernel action pipeline through the real CharacterDomain order bridge.
/// </summary>
public sealed class OrderSkillAuthorityTests
{
    private static AuthoritySession CreateOrderSession(ulong seed = 71, bool withBinding = true)
    {
        var session = AuthorityFixtures.NewSession(
            seed,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 6),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 5, maxHp: 6));
        AuthorityFixtures.InstallProducer(session, 1, "skill-producer");
        AuthorityFixtures.InstallWorkbench(session, 1, "skill-workbench");
        var definition = AuthorityFixtures.OrderDef("skill-order");
        if (!withBinding)
        {
            definition = definition with { SkillId = null };
        }

        var order = session.CreateOrder(1, definition);
        Assert.True(session.InstallModule(1, order.Id.Value).Accepted);
        AuthorityFixtures.BindBoth(session);
        return session;
    }

    private static ReadoutProjection ReachFeasibleOrder(AuthoritySession session)
    {
        AuthorityFixtures.Begin(session, "skill-drive-start");
        for (var step = 0; step < 80; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                var own = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
                var readout = own.Domain.Readouts.FirstOrDefault(r => r.Feasible);
                if (readout is not null)
                {
                    return readout;
                }
            }

            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(u => u.UnitId == pending).Side;
                var pass = session.SubmitIntent(seat, AuthorityFixtures.PlanIntent(session, seat, [], id: $"skill-pass-{step}"));
                Assert.True(pass.Accepted, $"{seat} pass: {pass.Reject}/{pass.ActionReject?.Code}");
            }
            else
            {
                var advance = session.SubmitIntent(
                    PlayerSide.Player0,
                    AuthorityFixtures.Intent(session, PlayerSide.Player0, IntentKind.AdvanceTick, id: $"skill-tick-{step}"));
                Assert.True(advance.Accepted, $"advance: {advance.Reject}");
            }
        }

        Assert.Fail("Player0 never reached a feasible order readout.");
        return null!;
    }

    private static ActionPlanStep OrderStep(ReadoutProjection readout, int? target = 2)
        => new()
        {
            ActionId = "combat.order",
            TargetUnitId = target,
            OptionId = readout.ModuleId,
            OptionVersion = readout.Token,
        };

    [Fact]
    public void Owner_readout_describes_the_bound_skill_and_delivery_resolves_that_skill_without_consuming_a_weapon()
    {
        using var session = CreateOrderSession();
        var readout = ReachFeasibleOrder(session);
        var skill = Assert.IsType<ProjectedOrderSkill>(readout.Skill);
        Assert.Equal(AuthorityFixtures.TestSkillId, skill.SkillId);
        Assert.Equal(AuthorityFixtures.TestSkill.Name, skill.Name);
        Assert.Equal(ProjectedSkillEffect.Damage, skill.Effect);
        Assert.Equal(ProjectedSkillTargetSide.Enemy, skill.TargetSide);
        Assert.Equal(ProjectedSkillTargetMode.Single, skill.TargetMode);
        Assert.Equal((1, 2, 1), (skill.Range, skill.Value, skill.MaxTargets));
        Assert.False(skill.AllowSelf);

        // The opponent's own view exposes only their own readouts (none here); the public view
        // has no private domain at all. Neither serialized view may reveal the owner's skill.
        var opponent = session.GetView(ViewerScope.Player1);
        var spectator = session.GetView(ViewerScope.Spectator);
        Assert.All(opponent.OwnUnits ?? [], u => Assert.All(u.Domain.Readouts, r => Assert.Null(r.Skill)));
        Assert.Null(spectator.OwnUnits);
        Assert.DoesNotContain(AuthorityFixtures.TestSkillId, AuthorityFixtures.Json(opponent));
        Assert.DoesNotContain(AuthorityFixtures.TestSkillId, AuthorityFixtures.Json(spectator));

        var ownerBefore = session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1);
        var weaponBefore = ownerBefore.CurrentWeaponId;
        var hpBefore = spectator.Battle.Units.Single(u => u.UnitId == 2).Hp;
        var submitted = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [OrderStep(readout)], id: "skill-deliver"));
        Assert.True(submitted.Accepted, submitted.Reject?.ToString() ?? submitted.ActionReject?.Code.ToString());

        var after = session.GetView(ViewerScope.Spectator);
        Assert.Equal(hpBefore - skill.Value, after.Battle.Units.Single(u => u.UnitId == 2).Hp);
        Assert.Equal(weaponBefore, session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).CurrentWeaponId);
        Assert.True(ownerBefore.Domain.JarCount > 0);
        var events = session.GetEventsAfter(ViewerScope.Spectator, 0);
        var resolved = events.ToList().FindIndex(e => e.Kind == ProjectedEventKind.OrderActionResolved);
        var damaged = events.ToList().FindIndex(e => e.Kind == ProjectedEventKind.DamageDealt);
        Assert.True(resolved >= 0 && damaged > resolved);
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.OrderActionResolved
                                    && e.UnitId == 1
                                    && e.Outcome == "Delivered");
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.DamageDealt
                                    && e.UnitId == 1
                                    && e.TargetUnitId == 2
                                    && e.Amount == skill.Value);
    }

    [Fact]
    public void Feasible_order_without_a_binding_reports_no_skill_and_is_rejected_without_side_effects()
    {
        using var session = CreateOrderSession(seed: 72, withBinding: false);
        var readout = ReachFeasibleOrder(session);
        Assert.True(readout.Feasible);
        Assert.Null(readout.Skill);
        var before = AuthorityFixtures.Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        });
        var revision = session.Revision;

        var rejected = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, [OrderStep(readout)], id: "skill-missing-binding"));
        Assert.False(rejected.Accepted);
        Assert.Equal(ActionRejectCode.OrderUnavailable, rejected.ActionReject?.Code);
        Assert.Equal(revision, session.Revision);
        Assert.Equal(before, AuthorityFixtures.Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        }));
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
    }
}
