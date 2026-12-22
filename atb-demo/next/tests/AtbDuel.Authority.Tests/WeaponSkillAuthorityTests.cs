using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Skill definitions are shared content; each weapon definition explicitly grants skill ids,
/// and the runtime binds them to concrete weapon instances. Only the current weapon contributes
/// candidates. These tests exercise the real Authority -> KernelMatch
/// composition, including its character-domain transaction and projection path.
/// </summary>
public sealed class WeaponSkillAuthorityTests
{
    private const string SkillId = "sk_axe_cleave";
    private const string Category = "axe_hammer";
    private const string Current = "w-active-current";
    private const string Reserve = "w-active-reserve";

    private static readonly SkillDefinition AxeStrike = new(
        SkillId,
        "开山一击",
        Category,
        SkillEffect.Damage,
        SkillTargetSide.Enemy,
        WeaponTargetMode.Single,
        Range: 1,
        Value: 4,
        MaxTargets: 1,
        AllowSelf: false);

    private static AuthoritySession CreateSession(
        SkillDefinition skill,
        AuthorityUnitSetup player0,
        AuthorityUnitSetup? player0Ally = null,
        AuthorityUnitSetup? player1 = null)
    {
        var units = new List<AuthorityUnitSetup> { player0 };
        if (player0Ally is not null)
        {
            units.Add(player0Ally);
        }

        units.Add(player1 ?? AuthorityFixtures.Unit(
            2,
            PlayerSide.Player1,
            cell: 4,
            baseTick: 50,
            maxHp: 10));
        var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 20261220,
            Units = units,
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal)
            {
                [skill.Id] = skill,
            },
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "active-skill-start");
        for (var tick = 0; tick < 20
            && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null; tick++)
        {
            AuthorityFixtures.Advance(session);
        }

        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
        return session;
    }

    private static DuelWeaponDefinition Weapon(string id, string category, string? skillId = null)
        => new(
            id,
            category,
            TickModifier: 0,
            DamagePerHit: 1,
            HitCount: 1,
            Range: 1,
            DuelAttackMode.Single,
            DefaultSkillIds: skillId is not null
                ? [skillId]
                : category == Category ? [SkillId] : []);

    private static AuthorityUnitSetup Striker(int cell = 3)
        => AuthorityFixtures.Unit(
            1,
            PlayerSide.Player0,
            cell: cell,
            baseTick: 1,
            maxHp: 10,
            current: Weapon(Current, Category),
            reserve: Weapon(Reserve, Category));

    private static IntentAck Submit(AuthoritySession session, params ActionPlanStep[] steps)
        => session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(session, PlayerSide.Player0, steps));

    [Fact]
    public void Active_skill_resolves_through_authority_damages_and_does_not_deliver_an_order()
    {
        using var session = CreateSession(AxeStrike, Striker());
        var before = session.GetView(ViewerScope.Player0);
        var beforeHp = session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 2).Hp;
        var backendBefore = before.OwnUnits!.Single(u => u.UnitId == 1).Domain.BackendVersion;

        var result = Submit(session, new ActionPlanStep
        {
            ActionId = "combat.skill",
            TargetUnitId = 2,
        });

        Assert.True(result.Accepted, $"{result.Reject}/{result.ActionReject?.Code}");
        var after = session.GetView(ViewerScope.Spectator);
        Assert.Equal(beforeHp - AxeStrike.Value, after.Battle.Units.Single(u => u.UnitId == 2).Hp);
        var events = session.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.ActionStepExecuted
                                    && e.TargetUnitId == 2
                                    && e.ActionId == "combat.skill");
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.DamageDealt
                                    && e.UnitId == 1
                                    && e.TargetUnitId == 2
                                    && e.Amount == AxeStrike.Value);
        Assert.DoesNotContain(events, e => e.Kind is ProjectedEventKind.WeaponConsumed or ProjectedEventKind.WeaponSwitched);
        Assert.DoesNotContain(events, e => e.Kind == ProjectedEventKind.OrderActionResolved);
        Assert.Equal(
            Current,
            session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).CurrentWeaponId);
        Assert.Equal(
            backendBefore,
            session.GetView(ViewerScope.Player0).OwnUnits!.Single(u => u.UnitId == 1).Domain.BackendVersion);
    }

    [Fact]
    public void Active_healing_skill_uses_the_same_catalog_entry_and_target_rules()
    {
        var heal = AxeStrike with
        {
            Id = "sk_staff_mend",
            Name = "回春",
            Category = "staff",
            Effect = SkillEffect.Heal,
            TargetSide = SkillTargetSide.Ally,
            Value = 3,
            AllowSelf = true,
        };
        using var session = CreateSession(
            heal,
            Striker() with
            {
                Hp = 4,
                CurrentWeapon = Weapon(Current, "staff", heal.Id),
                ReserveWeapon = Weapon(Reserve, "staff", heal.Id),
            });

        var result = Submit(session, new ActionPlanStep
        {
            ActionId = "combat.skill",
            TargetUnitId = 1,
        });

        Assert.True(result.Accepted, $"{result.Reject}/{result.ActionReject?.Code}");
        Assert.Equal(7, session.GetView(ViewerScope.Spectator).Battle.Units.Single(u => u.UnitId == 1).Hp);
        var events = session.GetEventsAfter(ViewerScope.Spectator, 0);
        Assert.Contains(events, e => e.Kind == ProjectedEventKind.Healed
                                    && e.UnitId == 1
                                    && e.TargetUnitId == 1
                                    && e.Amount == heal.Value);
        Assert.DoesNotContain(events, e => e.Kind == ProjectedEventKind.OrderActionResolved);
    }

    [Fact]
    public void Active_skill_wrong_range_is_rejected_atomically_with_structured_action_reject()
    {
        using var session = CreateSession(
            AxeStrike,
                Striker(cell: 1),
            player1: AuthorityFixtures.Unit(
                2,
                PlayerSide.Player1,
                cell: 6,
                baseTick: 50,
                maxHp: 10));
        var before = AuthorityFixtures.Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        });
        var revision = session.Revision;

        var result = Submit(session, new ActionPlanStep
        {
            ActionId = "combat.skill",
            TargetUnitId = 2,
        });

        Assert.False(result.Accepted);
        Assert.Equal(AuthorityRejectCode.KernelRejected, result.Reject);
        Assert.Equal(ActionRejectCode.TargetOutOfRange, result.ActionReject?.Code);
        Assert.Equal(revision, session.Revision);
        Assert.Equal(before, AuthorityFixtures.Json(new
        {
            p0 = session.GetView(ViewerScope.Player0),
            p1 = session.GetView(ViewerScope.Player1),
            spectator = session.GetView(ViewerScope.Spectator),
            events = session.GetEventsAfter(ViewerScope.Spectator, 0),
            digest = session.ExportReplayDigest(),
        }));
    }

    [Fact]
    public void Candidates_use_authority_legality_and_project_weapon_skill_metadata()
    {
        using var session = CreateSession(AxeStrike, Striker(cell: 3));

        var candidates = session.GetActionCandidates(PlayerSide.Player0);

        var attack = Assert.Single(candidates, c => c.ActionId == "combat.attack");
        Assert.Equal(2, attack.TargetUnitId);
        var skill = Assert.Single(candidates, c => c.ActionId == "combat.skill");
        Assert.Equal(2, skill.TargetUnitId);
        Assert.NotNull(skill.Skill);
        Assert.Equal(AxeStrike.Id, skill.Skill.SkillId);
        Assert.Equal(ProjectedSkillTargetMode.Single, skill.Skill.TargetMode);
        Assert.Equal(AxeStrike.Value, skill.Skill.Value);
        Assert.Equal(AxeStrike.Range, skill.Skill.Range);
    }

    [Theory]
    [InlineData(DuelAttackMode.Group)]
    [InlineData(DuelAttackMode.Random)]
    public void Candidates_are_targetless_for_area_attacks_instead_of_inventing_one_legal_enemy(
        DuelAttackMode attackMode)
    {
        var areaWeapon = Weapon(Current, Category) with { AttackMode = attackMode };
        using var session = CreateSession(AxeStrike, Striker() with { CurrentWeapon = areaWeapon });

        var candidates = session.GetActionCandidates(PlayerSide.Player0);

        var attack = Assert.Single(candidates, c => c.ActionId == "combat.attack");
        Assert.Null(attack.TargetUnitId);
        Assert.Contains(candidates, c => c.ActionId == "combat.skill" && c.TargetUnitId == 2);
    }

    [Fact]
    public void Candidates_for_a_private_draft_use_its_staged_weapon_and_expose_its_actor_explicitly()
    {
        using var session = CreateSession(
            AxeStrike,
            Striker(cell: 3) with
            {
                CurrentWeapon = Weapon(Current, "sword"),
                ReserveWeapon = Weapon(Reserve, Category),
            });
        Assert.DoesNotContain(
            session.GetActionCandidates(PlayerSide.Player0),
            c => c.ActionId == "combat.skill");

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        Assert.NotNull(opened.Draft);
        Assert.Equal(1, opened.Draft.ActorUnitId);

        var staged = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            opened.Draft.DraftId,
            new ActionPlanStep { ActionId = "prep.switch" });
        Assert.True(staged.Accepted, $"{staged.Reject}/{staged.ActionReject?.Code}");
        Assert.Contains(
            session.GetActionCandidates(PlayerSide.Player0),
            c => c.ActionId == "combat.skill" && c.TargetUnitId == 2);
    }

    [Fact]
    public void Candidates_filter_out_targets_outside_the_authoritative_range()
    {
        using var session = CreateSession(
            AxeStrike,
            Striker(cell: 1),
            player1: AuthorityFixtures.Unit(
                2, PlayerSide.Player1, cell: 6, baseTick: 50, maxHp: 10));

        var candidates = session.GetActionCandidates(PlayerSide.Player0);

        Assert.DoesNotContain(candidates, c => c.ActionId == "combat.attack");
        Assert.DoesNotContain(candidates, c => c.ActionId == "combat.skill");
    }

    [Fact]
    public void Candidates_expose_prep_swap_for_a_live_ally()
    {
        using var session = CreateSession(
            AxeStrike,
            Striker(cell: 3),
            player0Ally: AuthorityFixtures.Unit(
                3, PlayerSide.Player0, cell: 2, baseTick: 50, maxHp: 10));

        var swap = Assert.Single(
            session.GetActionCandidates(PlayerSide.Player0),
            c => c.ActionId == "prep.swap");
        Assert.Equal(3, swap.TargetUnitId);
    }

    [Fact]
    public void Candidates_omit_order_action_when_no_order_source_was_pushed()
    {
        using var session = CreateSession(AxeStrike, Striker(cell: 3));

        var candidates = session.GetActionCandidates(PlayerSide.Player0);

        Assert.DoesNotContain(candidates, c => c.ActionId == "combat.order");
        Assert.Contains(candidates, c => c.ActionId == "combat.skill" && c.TargetUnitId == 2);
    }

    [Fact]
    public void Candidates_after_draft_swap_use_the_actors_new_cell()
    {
        using var session = CreateSession(
            AxeStrike with { Range = 2 },
            Striker(cell: 1) with
            {
                CurrentWeapon = Weapon(Current, Category) with { Range = 2 },
                ReserveWeapon = Weapon(Reserve, Category) with { Range = 2 },
            },
            player0Ally: AuthorityFixtures.Unit(
                3, PlayerSide.Player0, cell: 2, baseTick: 50, maxHp: 10),
            player1: AuthorityFixtures.Unit(
                2, PlayerSide.Player1, cell: 4, baseTick: 50, maxHp: 10));

        Assert.DoesNotContain(session.GetActionCandidates(PlayerSide.Player0), c => c.ActionId == "combat.attack");
        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var swapped = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            opened.Draft!.DraftId,
            new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 3 });
        Assert.True(swapped.Accepted, $"{swapped.Reject}/{swapped.ActionReject?.Code}");

        var candidates = session.GetActionCandidates(PlayerSide.Player0);
        var attack = Assert.Single(candidates, c => c.ActionId == "combat.attack");
        Assert.Equal(2, attack.TargetUnitId);
        var skill = Assert.Single(candidates, c => c.ActionId == "combat.skill");
        Assert.Equal(2, skill.TargetUnitId);
    }

    [Fact]
    public void Draft_swap_branch_drops_area_attack_when_new_cell_has_no_target_in_range()
    {
        var randomWeapon = Weapon(Current, Category) with
        {
            Range = 2,
            AttackMode = DuelAttackMode.Random,
        };
        using var session = CreateSession(
            AxeStrike,
            Striker(cell: 2) with
            {
                CurrentWeapon = randomWeapon,
                ReserveWeapon = Weapon(Reserve, Category) with { Range = 2 },
            },
            player0Ally: AuthorityFixtures.Unit(
                3, PlayerSide.Player0, cell: 1, baseTick: 50, maxHp: 10),
            player1: AuthorityFixtures.Unit(
                2, PlayerSide.Player1, cell: 4, baseTick: 50, maxHp: 10));

        // Distance 2: the random attack has one legal enemy and targetless entry is offered.
        Assert.Contains(session.GetActionCandidates(PlayerSide.Player0), c => c.ActionId == "combat.attack");

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var draftId = opened.Draft!.DraftId;
        var swapped = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 3 });
        Assert.True(swapped.Accepted, $"{swapped.Reject}/{swapped.ActionReject?.Code}");

        // Distance 3 after the swap: every later decision must see the branch state.
        Assert.DoesNotContain(session.GetActionCandidates(PlayerSide.Player0), c => c.ActionId == "combat.attack");
        var rejected = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            draftId,
            new ActionPlanStep { ActionId = "combat.attack" });
        Assert.False(rejected.Accepted);
        Assert.Equal(ActionRejectCode.NoLegalTarget, rejected.ActionReject?.Code);
        Assert.Equal(1, session.GetActionDraftView(PlayerSide.Player0, draftId)!.Depth);

        var preview = session.PreviewActionPlan(PlayerSide.Player0, new ActionPlan
        {
            Steps =
            [
                new ActionPlanStep { ActionId = "prep.swap", TargetUnitId = 3 },
                new ActionPlanStep { ActionId = "combat.attack" },
            ],
        });
        Assert.False(preview.Accepted);
        Assert.Equal(ActionRejectCode.NoLegalTarget, preview.Reject?.Code);
        Assert.Equal(1, preview.Reject?.StepIndex);
    }


    [Fact]
    public void One_weapon_can_grant_multiple_distinct_skills_and_candidate_token_selects_the_instance()
    {
        var secondSkill = AxeStrike with
        {
            Id = "sk_axe_guard",
            Name = "护身架势",
            Effect = SkillEffect.Heal,
            TargetSide = SkillTargetSide.Ally,
            Value = 2,
            AllowSelf = true,
        };
        var weapon = Weapon(Current, Category) with
        {
            DefaultSkillIds = [AxeStrike.Id, secondSkill.Id],
        };
        using var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 20261220,
            Units =
            [
                Striker() with { CurrentWeapon = weapon },
                AuthorityFixtures.Unit(2, PlayerSide.Player1, cell: 4, baseTick: 50, maxHp: 10),
            ],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal)
            {
                [AxeStrike.Id] = AxeStrike,
                [secondSkill.Id] = secondSkill,
            },
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "multi-skill-start");
        for (var tick = 0; tick < 20
            && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null; tick++)
        {
            AuthorityFixtures.Advance(session);
        }

        var candidates = session.GetActionCandidates(PlayerSide.Player0)
            .Where(candidate => candidate.ActionId == "combat.skill")
            .ToArray();
        Assert.Equal(2, candidates.Length);
        Assert.Equal(
            new[] { AxeStrike.Id, secondSkill.Id }.OrderBy(id => id, StringComparer.Ordinal),
            candidates.Select(candidate => candidate.Skill!.SkillId).OrderBy(id => id, StringComparer.Ordinal));
        Assert.All(candidates, candidate => Assert.False(string.IsNullOrWhiteSpace(candidate.OptionVersion)));
        Assert.Equal(2, candidates.Select(candidate => candidate.OptionVersion).Distinct(StringComparer.Ordinal).Count());

        var chosen = Assert.Single(candidates, candidate => candidate.Skill!.SkillId == AxeStrike.Id);
        var result = Submit(session, new ActionPlanStep
        {
            ActionId = "combat.skill",
            TargetUnitId = 2,
            OptionVersion = chosen.OptionVersion,
        });

        Assert.True(result.Accepted, $"{result.Reject}/{result.ActionReject?.Code}");
        Assert.Equal(6, session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2).Hp);
    }

    [Fact]
    public void Candidates_after_draft_switch_expose_the_new_weapons_skill_metadata()
    {
        var swordSkill = new SkillDefinition(
            "sk_sword_jab", "刺击", "sword", SkillEffect.Damage, SkillTargetSide.Enemy,
            WeaponTargetMode.Single, Range: 1, Value: 2, MaxTargets: 1, AllowSelf: false);
        using var session = AuthoritySession.Create(new AuthoritySetup
        {
            Seed = 20261220,
            Units =
            [
                Striker(cell: 3) with
                {
                    CurrentWeapon = Weapon(Current, "sword", swordSkill.Id),
                    ReserveWeapon = Weapon(Reserve, Category),
                },
                AuthorityFixtures.Unit(2, PlayerSide.Player1, cell: 4, baseTick: 50, maxHp: 10),
            ],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal)
            {
                [swordSkill.Id] = swordSkill,
                [AxeStrike.Id] = AxeStrike,
            },
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "switch-skill-start");
        for (var tick = 0; tick < 20
            && session.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null; tick++)
        {
            AuthorityFixtures.Advance(session);
        }

        var before = Assert.Single(session.GetActionCandidates(PlayerSide.Player0), c => c.ActionId == "combat.skill");
        Assert.Equal(swordSkill.Id, before.Skill!.SkillId);
        Assert.Equal(swordSkill.Value, before.Skill.Value);

        var opened = session.OpenActionDraft(PlayerSide.Player0);
        Assert.True(opened.Accepted);
        var switched = session.TryAppendActionDraftStep(
            PlayerSide.Player0,
            opened.Draft!.DraftId,
            new ActionPlanStep { ActionId = "prep.switch" });
        Assert.True(switched.Accepted, $"{switched.Reject}/{switched.ActionReject?.Code}");

        var after = Assert.Single(session.GetActionCandidates(PlayerSide.Player0), c => c.ActionId == "combat.skill");
        Assert.Equal(AxeStrike.Id, after.Skill!.SkillId);
        Assert.Equal(AxeStrike.Value, after.Skill.Value);
    }
}
