using System.Text.Json;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class ArmorAuthorityTests
{
    private static WeaponDefinition HeavyBlade => new(
        "w-heavy-blade",
        "w-heavy-blade",
        "blade",
        1,
        3,
        WeaponTargetMode.Single,
        0,
        [new WeaponDamageComponent(DamageChannel.Strike, 10)],
        WeaponAttackKind.Physical,
        1000,
        0,
        SkillSlotCapacity: 2);

    private static ArmorEquipment Equip(string id, int physical, int magic, params ChannelResistance[] resistances)
    {
        var definition = new ArmorDefinition(
            id,
            id,
            physical,
            magic,
            resistances.Length == 0 ? null : resistances);
        return new ArmorEquipment(
            "armor-slot:1",
            new ArmorInstance(new ArmorInstanceId($"test/{id}"), definition));
    }


    [Fact]
    public void Armor_individual_profile_changes_only_its_own_defense_values()
    {
        var definition = new ArmorDefinition(
            "armor-profile-template",
            "Template cuirass",
            5,
            0,
            [new ChannelResistance(DamageChannel.Strike, 1000)]);
        var first = new ArmorInstance(new ArmorInstanceId("armor:profile:first"), definition);
        var second = new ArmorInstance(new ArmorInstanceId("armor:profile:second"), definition);

        first.UpdateProfile(first.Profile with
        {
            Name = "Reinforced cuirass",
            PhysicalArmor = 11,
            MagicArmor = 0,
            ChannelResistances = [new ChannelResistance(DamageChannel.Strike, 2500)],
        });
        var magicDefinition = new ArmorDefinition(
            "armor-magic-template",
            "Template ward",
            0,
            2,
            [new ChannelResistance(DamageChannel.Fire, 500)]);
        var magicArmor = new ArmorInstance(new ArmorInstanceId("armor:profile:magic"), magicDefinition);

        var totals = ArmorComposition.Evaluate([
            new ArmorEquipment("armor-slot:1", first),
            new ArmorEquipment("armor-slot:2", second),
            new ArmorEquipment("armor-slot:3", magicArmor),
        ]);

        Assert.Equal(16, totals.PhysicalArmor);
        Assert.Equal(2, totals.MagicArmor);
        Assert.Equal(13500, totals.ChannelResistanceBasisPoints[(int)DamageChannel.Strike]);
        Assert.Equal(10500, totals.ChannelResistanceBasisPoints[(int)DamageChannel.Fire]);
        Assert.Equal("Reinforced cuirass", first.Profile.Name);
        Assert.Equal("Template cuirass", second.Profile.Name);
        Assert.Equal(5, definition.PhysicalArmor);
        Assert.Equal(0, definition.MagicArmor);
        Assert.Equal(1000, definition.BonusBasisPointsFor(DamageChannel.Strike));
    }

    [Fact]
    public void Armor_individual_profile_rejects_invalid_defense_values()
    {
        var armor = new ArmorInstance(
            new ArmorInstanceId("armor:profile:invalid"),
            new ArmorDefinition("armor-profile-valid", "Valid", 5, 0));
        Assert.Throws<ArgumentException>(() => armor.UpdateProfile(armor.Profile with { PhysicalArmor = -1 }));
        Assert.Throws<ArgumentException>(() => armor.UpdateProfile(armor.Profile with { PhysicalArmor = 0, MagicArmor = 0 }));
    }

    [Fact]
    public void Authority_session_freezes_equipped_armor_composition_into_match_defense_pools()
    {
        var definition = new ArmorDefinition(
            "armor-authority-snapshot",
            "Snapshot cuirass",
            5,
            0,
            [new ChannelResistance(DamageChannel.Strike, 1_000)]);
        var inventoryArmor = new ArmorInstance(
            new ArmorInstanceId("armor:authority-snapshot"),
            definition);
        var equipped = new List<ArmorEquipment>
        {
            new("armor-slot:1", inventoryArmor),
        };
        var defender = AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 50, maxHp: 20) with
        {
            EquippedArmors = equipped,
        };

        using var session = AuthorityFixtures.NewSession(
            4242,
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 3),
            defender);

        // The compiled match owns its initial defense pools. Later inventory/profile edits
        // must not rewrite the already-created combat configuration.
        inventoryArmor.UpdateProfile(inventoryArmor.Profile with
        {
            PhysicalArmor = 17,
            ChannelResistances = [new ChannelResistance(DamageChannel.Strike, 9_000)],
        });
        equipped.Clear();

        var compiled = session.GetView(ViewerScope.Spectator).Battle.Units.Single(item => item.UnitId == 2);
        Assert.Equal(5, compiled.PhysicalArmor);
        Assert.Equal(5, compiled.MaxPhysicalArmor);
        Assert.Equal(11_000, compiled.ChannelResistances
            .Single(item => item.Channel.ToString() == "Strike").BasisPoints);
    }

    [Fact]
    public void Armor_pool_absorbs_weapon_damage_before_true_hp_using_channel_kc()
    {
        var attacker = AuthorityFixtures.Unit(1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10, current: HeavyBlade);
        var defender = AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 50, maxHp: 20) with
        {
            EquippedArmors = [Equip("armor-strike-proof", physical: 5, magic: 0, new ChannelResistance(DamageChannel.Strike, 10000))],
        };

        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 4242,
            Units = [attacker, defender],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal),
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "armor-start");

        // Advance the ATB clock until player 0 becomes pending.
        for (var step = 0; step < 50; step++)
        {
            var view = session.GetView(ViewerScope.Spectator);
            if (view.Battle.PendingUnitId == 1)
            {
                break;
            }

            if (view.Battle.PendingUnitId is int pending)
            {
                var side = view.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                Assert.True(session.SubmitIntent(side, AuthorityFixtures.PlanIntent(session, side, [], id: $"armor-pass-{step}")).Accepted);
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }

        var before = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2);
        Assert.Equal(20, before.Hp);
        Assert.Equal(5, before.PhysicalArmor);
        Assert.Equal(0, before.MagicArmor);

        var submitted = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 2 }],
                id: "armor-attack"));
        Assert.True(submitted.Accepted, $"{submitted.Reject}/{submitted.ActionReject?.Code}");

        var after = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2);
        // 10 raw / k_c 2.00 = 5 consume; the 5-point physical armor absorbs it exactly, so HP is untouched.
        Assert.Equal(20, after.Hp);
        Assert.Equal(0, after.PhysicalArmor);
        Assert.Equal(0, after.MagicArmor);
        var damage = session.GetEventsAfter(ViewerScope.Spectator, 0)
            .Last(item => item.Kind == ProjectedEventKind.DamageDealt);
        Assert.Equal(0, damage.Amount);
        Assert.Contains("Strike:5:0:0", damage.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void Ordered_skill_effects_route_elemental_damage_to_magic_armor()
    {
        var wood = new ShapeId("wood");
        var skill = new SkillInstance(
            new SkillInstanceId("seat:p0/skill:fire"),
            "sk_fire_test",
            SkillKind.Weapon,
            [new SkillOrderInstance("o1", [new OrderRequirement(wood, LiquidKind.Yin, 1)])]);
        var definition = new SkillDefinition(
            "sk_fire_test",
            "火诀",
            "staff",
            SkillKind.Weapon,
            null,
            [
                new SkillPowerTierDefinition(1, 1, 10, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(DamageChannel.Fire, 10)], SkillAttackKind.Magic, 1000),
                new SkillPowerTierDefinition(2, 3, 12, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(DamageChannel.Fire, 12)], SkillAttackKind.Magic, 1000),
                new SkillPowerTierDefinition(3, 6, 15, 1, 3, SkillEffect.Damage, SkillTargetSide.Enemy, WeaponTargetMode.Single, false,
                    [new SkillEffectComponent(DamageChannel.Fire, 15)], SkillAttackKind.Magic, 1000),
            ]);
        var attacker = AuthorityFixtures.Unit(
            1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10,
            domain: AuthorityFixtures.Domain(1) with
            {
                Role = AuthorityFixtures.Role() with { MagicAttack = 10 },
            }) with
        {
            Weapons = WeaponComposition.Of(
                AuthorityFixtures.Weapon("weapon-current", "w-p0-1-current"),
                AuthorityFixtures.Weapon("weapon-reserve", "w-p0-1-reserve")),
            CurrentWeaponSkillInstanceIds = [skill.Id],
            ReserveWeaponSkillInstanceIds = [],
        };
        var defender = AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 50, maxHp: 20) with
        {
            EquippedArmors = [Equip("armor-two-pools", physical: 5, magic: 10)],
        };
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 99,
            Units = [attacker, defender],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal) { [definition.Id] = definition },
            SkillInventory = new SkillLibrary([skill]),
        });
        AuthorityFixtures.InstallProducer(session, 1, "p-fire");
        AuthorityFixtures.InstallWorkbench(session, 1, "w-fire");
        var module = session.CreateOrder(1, new OrderModuleDefinition(
            $"{skill.Id.Value}/order:o1", OrderType.A, [new OrderRequirement(wood, LiquidKind.Yin, 1)]));
        Assert.True(session.InstallModule(1, module.Id.Value).Accepted);
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "fire-start");

        AuthorityActionCandidate? candidate = null;
        for (var step = 0; step < 300 && candidate is null; step++)
        {
            var spectator = session.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == 1)
            {
                candidate = session.GetActionCandidates(PlayerSide.Player0).FirstOrDefault(item =>
                    item.ActionId == "combat.use_skill" && item.TargetUnitId == 2);
                if (candidate is not null)
                {
                    break;
                }
            }

            if (spectator.Battle.PendingUnitId is int pending)
            {
                var side = spectator.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                Assert.True(session.SubmitIntent(side, AuthorityFixtures.PlanIntent(session, side, [], id: $"fire-pass-{step}")).Accepted);
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }

        Assert.NotNull(candidate);
        var submitted = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session,
                PlayerSide.Player0,
                [
                    new ActionPlanStep
                    {
                        ActionId = candidate!.ActionId,
                        TargetUnitId = candidate.TargetUnitId,
                        OptionId = candidate.OptionId,
                        OptionVersion = candidate.OptionVersion,
                        SkillInstanceId = candidate.SkillInstanceId,
                        SkillOrderInstanceId = candidate.SkillOrderInstanceId,
                    },
                ],
                id: "fire-order"));
        Assert.True(submitted.Accepted, $"{submitted.Reject}/{submitted.ActionReject?.Code}");

        var target = session.GetView(ViewerScope.Spectator).Battle.Units.Single(unit => unit.UnitId == 2);
        Assert.Equal(19, target.Hp);
        Assert.Equal(5, target.PhysicalArmor);
        Assert.Equal(0, target.MagicArmor);
        var damage = session.GetEventsAfter(ViewerScope.Spectator, 0)
            .Last(item => item.Kind == ProjectedEventKind.DamageDealt);
        Assert.Contains("Fire:10:1:1", damage.Detail, StringComparison.Ordinal);
        var outcome = Assert.Single(damage.DamageOutcomes!);
        Assert.Equal(ProjectedDamageChannel.Fire, outcome.Channel);
        Assert.Equal(ProjectedArmorLayer.Magic, outcome.Layer);
        Assert.Equal(110000, outcome.RawDamageFixed);
        Assert.Equal(110000, outcome.ArmorConsumptionFixed);
        Assert.Equal(100000, outcome.ArmorSpentFixed);
        Assert.Equal(10000, outcome.OverflowFixed);
        Assert.True(outcome.BrokeArmor);

        // The same public fact is projected without losing structured fixed-point outcomes
        // for either player, the spectator, or the exported projected replay.
        foreach (var viewer in Enum.GetValues<ViewerScope>())
        {
            var projected = session.GetEventsAfter(viewer, 0)
                .Last(item => item.Kind == ProjectedEventKind.DamageDealt);
            Assert.Equal(outcome, Assert.Single(projected.DamageOutcomes!));

            var exported = session.ExportProjectedReplay(viewer);
            var replayDamage = Assert.Single(exported.Events,
                item => item.Kind == ProjectedEventKind.DamageDealt);
            Assert.Equal(outcome, Assert.Single(replayDamage.DamageOutcomes!));
        }

        // Structured outcomes are also part of the public JSON contract, not only an
        // in-memory projection detail.
        var spectatorReplay = session.ExportProjectedReplay(ViewerScope.Spectator);
        var roundTripped = System.Text.Json.JsonSerializer.Deserialize<ProjectedReplay>(
            AuthorityFixtures.Json(spectatorReplay));
        Assert.NotNull(roundTripped);
        var roundTrippedDamage = Assert.Single(roundTripped!.Events,
            item => item.Kind == ProjectedEventKind.DamageDealt);
        Assert.Equal(outcome, Assert.Single(roundTrippedDamage.DamageOutcomes!));
    }

    [Fact]
    public void Armor_composition_checks_addition_and_total_defense_bounds()
    {
        var oneArmor = Equip("armor-boundary", physical: 1, magic: 0);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ArmorComposition.Evaluate([oneArmor], int.MaxValue, 0, null));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ArmorComposition.Evaluate([oneArmor], 1_000_000, 0, null));

        var resistanceArmor = Equip("armor-resistance-boundary", 0, 0,
            new ChannelResistance(DamageChannel.Strike, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ArmorComposition.Evaluate([resistanceArmor], 0, 0,
                Enumerable.Repeat(1_000_000, DamageChannelRules.MaxChannelCount).ToArray()));
    }

    [Fact]
    public void Character_instance_profile_rejects_out_of_range_combat_attributes()
    {
        var role = AuthorityFixtures.Role();
        var profile = CharacterInstanceProfile.FromDefinition(role) with { PhysicalArmor = 1_000_001 };
        Assert.Throws<ArgumentException>(() => profile.Validate(
            role,
            ShapeCatalog.Create(1, [new ShapeDefinition(new ShapeId("wood"), "木", "木", "#22c55e")]),
            role.WeaponCategories));
    }


    [Fact]
    public void Structured_damage_outcomes_survive_all_authority_viewers_and_projected_replay_json()
    {
        var attacker = AuthorityFixtures.Unit(
            1, PlayerSide.Player0, 3, baseTick: 2, maxHp: 10,
            current: new WeaponDefinition(
                "w-mixed-panel", "w-mixed-panel", "blade", 1, 2, WeaponTargetMode.Single, 0,
                [
                    new WeaponDamageComponent(DamageChannel.Strike, 2),
                    new WeaponDamageComponent(DamageChannel.Fire, 3),
                ],
                WeaponAttackKind.Physical, 1000, 0, SkillSlotCapacity: 2));
        var defender = AuthorityFixtures.Unit(2, PlayerSide.Player1, 4, baseTick: 50, maxHp: 20);
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 7812,
            Units = [attacker, defender],
            Skills = new Dictionary<string, SkillDefinition>(StringComparer.Ordinal),
        });
        AuthorityFixtures.BindBoth(session);
        AuthorityFixtures.Begin(session, "structured-damage-start");

        for (var step = 0; step < 50; step++)
        {
            var pending = session.GetView(ViewerScope.Spectator).Battle.PendingUnitId;
            if (pending == 1) break;
            if (pending is int pendingUnit)
            {
                var side = session.GetView(ViewerScope.Spectator).Battle.Units
                    .Single(unit => unit.UnitId == pendingUnit).Side;
                var pass = session.SubmitIntent(
                    side,
                    AuthorityFixtures.PlanIntent(session, side, [], id: $"structured-damage-pass-{step}"));
                Assert.True(pass.Accepted, pass.Reject?.ToString());
            }
            else
            {
                AuthorityFixtures.Advance(session);
            }
        }

        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
        var attack = session.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                session, PlayerSide.Player0,
                [new ActionPlanStep { ActionId = "combat.attack", TargetUnitId = 2 }],
                id: "structured-damage-attack"));
        Assert.True(attack.Accepted, attack.Reject?.ToString() ?? attack.ActionReject?.Code.ToString());

        foreach (var viewer in new[] { ViewerScope.Player0, ViewerScope.Player1, ViewerScope.Spectator })
        {
            var damage = Assert.Single(
                session.GetEventsAfter(viewer, 0),
                item => item.Kind == ProjectedEventKind.DamageDealt && item.TargetUnitId == 2);
            Assert.Equal(5, damage.Amount);
            Assert.Equal(20, damage.BeforeHp);
            Assert.Equal(15, damage.AfterHp);
            Assert.Collection(
                damage.DamageOutcomes!,
                strike =>
                {
                    Assert.Equal(ProjectedDamageChannel.Strike, strike.Channel);
                    Assert.Equal(ProjectedArmorLayer.Physical, strike.Layer);
                    Assert.Equal(20000, strike.RawDamageFixed);
                    Assert.Equal(20000, strike.ArmorConsumptionFixed);
                    Assert.Equal(0, strike.ArmorSpentFixed);
                    Assert.Equal(20000, strike.OverflowFixed);
                },
                fire =>
                {
                    Assert.Equal(ProjectedDamageChannel.Fire, fire.Channel);
                    Assert.Equal(ProjectedArmorLayer.Magic, fire.Layer);
                    Assert.Equal(30000, fire.RawDamageFixed);
                    Assert.Equal(30000, fire.ArmorConsumptionFixed);
                    Assert.Equal(0, fire.ArmorSpentFixed);
                    Assert.Equal(30000, fire.OverflowFixed);
                });

            var replay = session.ExportProjectedReplay(viewer);
            var replayDamage = Assert.Single(
                replay.Events,
                item => item.Kind == ProjectedEventKind.DamageDealt && item.TargetUnitId == 2);
            Assert.Equal(damage.DamageOutcomes, replayDamage.DamageOutcomes);
            var restored = JsonSerializer.Deserialize<ProjectedReplay>(JsonSerializer.Serialize(replay));
            Assert.NotNull(restored);
            var restoredDamage = Assert.Single(
                restored!.Events,
                item => item.Kind == ProjectedEventKind.DamageDealt && item.TargetUnitId == 2);
            Assert.Equal(damage.DamageOutcomes, restoredDamage.DamageOutcomes);
        }
    }

    [Fact]
    public void Character_and_armor_defense_profile_collections_are_frozen_and_read_only()
    {
        var roleResistances = Enumerable.Repeat(10_000, DamageChannelRules.MaxChannelCount).ToArray();
        var role = AuthorityFixtures.Role() with { ChannelResistanceBasisPoints = roleResistances };
        var characterProfile = CharacterInstanceProfile.FromDefinition(role);
        Assert.IsNotType<int[]>(characterProfile.ChannelResistanceBasisPoints);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<int>)characterProfile.ChannelResistanceBasisPoints!)[0] = 20_000);

        var editedRoleResistances = Enumerable.Repeat(10_000, DamageChannelRules.MaxChannelCount).ToArray();
        var validatedCharacterProfile = (characterProfile with
        {
            ChannelResistanceBasisPoints = editedRoleResistances,
        }).Validate(role, ShapeCatalog.Create(1, [new ShapeDefinition(new ShapeId("wood"), "木", "木", "#22c55e")]), role.WeaponCategories);
        editedRoleResistances[0] = 30_000;
        Assert.Equal(10_000, validatedCharacterProfile.ChannelResistanceBasisPoints![0]);
        Assert.IsNotType<int[]>(validatedCharacterProfile.ChannelResistanceBasisPoints);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<int>)validatedCharacterProfile.ChannelResistanceBasisPoints)[0] = 20_000);

        var armorResistances = new List<ChannelResistance>
        {
            new(DamageChannel.Strike, 1_000),
        };
        var armorDefinition = new ArmorDefinition("armor-frozen", "Frozen", 1, 0, armorResistances);
        var armorProfile = ArmorInstanceProfile.FromDefinition(armorDefinition);
        Assert.IsNotType<ChannelResistance[]>(armorProfile.ChannelResistances);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ChannelResistance>)armorProfile.ChannelResistances!)[0] =
                new ChannelResistance(DamageChannel.Strike, 2_000));

        var editableArmorResistances = new List<ChannelResistance>
        {
            new(DamageChannel.Strike, 1_500),
        };
        var armor = new ArmorInstance(
            new ArmorInstanceId("armor:frozen-profile"),
            armorDefinition,
            armorProfile with { ChannelResistances = editableArmorResistances });
        editableArmorResistances[0] = new ChannelResistance(DamageChannel.Strike, 9_000);
        Assert.Equal(1_500, Assert.Single(armor.Profile.ChannelResistances!).BonusBasisPoints);
        Assert.IsNotType<ChannelResistance[]>(armor.Profile.ChannelResistances);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<ChannelResistance>)armor.Profile.ChannelResistances!)[0] =
                new ChannelResistance(DamageChannel.Strike, 2_500));

        var totals = ArmorComposition.Evaluate([new ArmorEquipment("armor-slot:1", armor)]);
        Assert.IsNotType<int[]>(totals.ChannelResistanceBasisPoints);
        Assert.Throws<NotSupportedException>(() =>
            ((IList<int>)totals.ChannelResistanceBasisPoints)[0] = 50_000);
    }

}
