using System.Text.Json;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class PreparationSessionTests
{
    [Fact]
    public void Preparation_slot_snapshot_is_detached_and_round_trips_the_saved_selection()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 99117UL);
        var selection = ChooseRoster(pack, PlayerSide.Player0)[0];
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);

        var saved = session.GetSelection(PlayerSide.Player0, 0);
        var snapshot = session.GetSelectionSnapshot(PlayerSide.Player0, 0);
        var restored = snapshot.ToSelection();

        Assert.Equal(saved.RoleId, restored.RoleId);
        Assert.Equal(saved.CharacterInstanceId, restored.CharacterInstanceId);
        Assert.Equal(saved.CurrentWeaponId, restored.CurrentWeaponId);
        Assert.Equal(saved.CurrentWeaponInstanceId, restored.CurrentWeaponInstanceId);
        Assert.Equal(saved.CharacterSkillInstanceIds, restored.CharacterSkillInstanceIds);
        Assert.Equal(saved.ArmorInstanceIds, restored.ArmorInstanceIds);
        Assert.NotNull(restored.CurrentWeaponInstanceId);
    }


    [Fact]
    public void Replacing_a_character_in_a_slot_releases_its_equipment_for_the_next_character()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 99231UL);
        var roster = ChooseRoster(pack, PlayerSide.Player0);
        var skill = session.GetSkillInventory(PlayerSide.Player0).Instances
            .First(instance => instance.Kind == SkillKind.Character);
        var armor = pack.ArmorLibrary[0];
        session.RegisterArmorProfile(
            PlayerSide.Player0,
            "armor:swap",
            armor,
            ArmorInstanceProfile.FromDefinition(armor));

        var equipped = roster[0] with
        {
            CurrentWeaponInstanceId = "weapon:swap-current",
            ReserveWeaponInstanceId = "weapon:swap-reserve",
            ArmorIds = [armor.Id],
            ArmorInstanceIds = ["armor:swap"],
            CharacterSkillInstanceIds = [skill.Id.Value],
        };
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, equipped).Accepted);

        // 同一槽位换上另一个角色个体：被换下的角色必须释放它的武器、防具与
        // 技能安装。否则这些引用会变成没有宿主的幽灵组成，让新角色永远
        // 无法装备同一实例（误报「已被其它角色装备」）。
        var replacement = equipped with { CharacterInstanceId = "char-p0-swap" };
        var replaced = session.SetSlot(PlayerSide.Player0, session.Revision, 0, replacement);
        Assert.True(replaced.Accepted, replaced.Reject.ToString());
        Assert.Equal("char-p0-swap", session.GetSelection(PlayerSide.Player0, 0).CharacterInstanceId);

        // 真实占用仍然必须被拒绝：另一个仍在编的槽位不能使用同一实例。
        var weaponConflict = session.SetSlot(
            PlayerSide.Player0,
            session.Revision,
            1,
            roster[0] with
            {
                CharacterInstanceId = "char-p0-other",
                Cell = 2,
                CurrentWeaponInstanceId = "weapon:swap-current",
                ReserveWeaponInstanceId = "weapon:swap-reserve",
                ArmorIds = [],
                ArmorInstanceIds = [],
                CharacterSkillInstanceIds = [],
            });
        Assert.Equal(PreparationRejectCode.DuplicateWeapon, weaponConflict.Reject);

        var armorConflict = session.SetSlot(
            PlayerSide.Player0,
            session.Revision,
            1,
            roster[0] with
            {
                CharacterInstanceId = "char-p0-other",
                Cell = 2,
                CurrentWeaponInstanceId = "weapon:other-current",
                ReserveWeaponInstanceId = "weapon:other-reserve",
                ArmorIds = [armor.Id],
                ArmorInstanceIds = ["armor:swap"],
                CharacterSkillInstanceIds = [],
            });
        Assert.Equal(PreparationRejectCode.DuplicateArmor, armorConflict.Reject);

        var skillConflict = session.SetSlot(
            PlayerSide.Player0,
            session.Revision,
            1,
            roster[0] with
            {
                CharacterInstanceId = "char-p0-other",
                Cell = 2,
                CurrentWeaponInstanceId = "weapon:other-current",
                ReserveWeaponInstanceId = "weapon:other-reserve",
                ArmorIds = [],
                ArmorInstanceIds = [],
                CharacterSkillInstanceIds = [skill.Id.Value],
            });
        Assert.Equal(PreparationRejectCode.SkillAlreadyInstalled, skillConflict.Reject);
    }

    [Fact]
    public void Preparation_checkpoint_restores_composition_profiles_inventory_and_revision()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 99119UL);
        var selection = ChooseRoster(pack, PlayerSide.Player0)[0];
        var skill = session.GetSkillInventory(PlayerSide.Player0).Instances
            .First(instance => instance.Kind == SkillKind.Character);
        selection = selection with { CharacterSkillInstanceIds = [skill.Id.Value] };
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, selection.Cell).Accepted);

        var revisionBefore = session.Revision;
        var savedBefore = session.GetSelection(PlayerSide.Player0, 0);
        var inventoryBefore = session.GetSkillInventory(PlayerSide.Player0).Instances
            .Select(instance => instance.Id.Value).ToArray();
        var checkpoint = session.CaptureCheckpoint();

        Assert.True(session.ClearSlot(PlayerSide.Player0, session.Revision, 0).Accepted);
        var candidateArmor = pack.ArmorLibrary[0];
        session.RegisterArmorProfile(
            PlayerSide.Player0,
            "armor:uncommitted-candidate",
            candidateArmor,
            ArmorInstanceProfile.FromDefinition(candidateArmor));
        Assert.True(session.Revision > revisionBefore);

        session.RestoreCheckpoint(checkpoint);

        Assert.Equal(revisionBefore, session.Revision);
        var restored = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Equal(savedBefore.CharacterInstanceId, restored.CharacterInstanceId);
        Assert.Equal(savedBefore.CharacterSkillInstanceIds, restored.CharacterSkillInstanceIds);
        Assert.Equal(savedBefore.CurrentWeaponInstanceId, restored.CurrentWeaponInstanceId);
        Assert.Equal(savedBefore.Cell, session.GetCurrentView().DraftSlots[0].Cell);
        Assert.Null(session.GetCurrentView().DraftSlots[1].RoleId);
        Assert.Equal(inventoryBefore, session.GetSkillInventory(PlayerSide.Player0).Instances
            .Select(instance => instance.Id.Value).ToArray());

        var rejectedCandidate = session.SetSlot(
            PlayerSide.Player0,
            session.Revision,
            1,
            ChooseRoster(pack, PlayerSide.Player0)[1] with
            {
                ArmorIds = [candidateArmor.Id],
                ArmorInstanceIds = ["armor:uncommitted-candidate"],
            });
        Assert.Equal(PreparationRejectCode.UnknownArmor, rejectedCandidate.Reject);
    }

    [Fact]
    public void Preparation_view_projector_preserves_the_view_contract_without_recomputing_policy()
    {
        var view = AuthorityFixtures.CreatePreparation(Pack.Value, 99118UL).GetCurrentView();
        var snapshot = new PreparationViewSnapshot(
            view.Stage,
            view.Revision,
            view.ActingSeat,
            view.Player0Locked,
            view.Player1Locked,
            view.DraftSlots,
            view.RevealedSlots,
            view.CanStartBattle,
            view.MaxUnitsPerSide,
            view.Battlefield,
            view.ProtocolId,
            view.InitialActingSeat,
            view.SkillInventory);

        var projected = PreparationViewProjector.Project(snapshot);

        Assert.Equal(view.Stage, projected.Stage);
        Assert.Equal(view.Revision, projected.Revision);
        Assert.Equal(view.ActingSeat, projected.ActingSeat);
        Assert.Equal(view.DraftSlots, projected.DraftSlots);
        Assert.Equal(view.RevealedSlots, projected.RevealedSlots);
        Assert.Equal(view.SkillInventory, projected.SkillInventory);
    }

    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);
    private static readonly ShapeId Wood = new("wood");

    [Fact]
    public void Preparation_starts_empty_and_drafts_are_seat_private_until_reveal()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 424242UL);
        var initial = session.GetCurrentView();
        Assert.Equal(PreparationStage.PreparingPlayer0, initial.Stage);
        Assert.Equal(PlayerSide.Player0, initial.ActingSeat);
        Assert.Equal(3, initial.DraftSlots.Count);
        Assert.All(initial.DraftSlots, slot => Assert.Null(slot.RoleId));
        Assert.Empty(initial.RevealedSlots);
        Assert.False(initial.CanStartBattle);
        Assert.Throws<InvalidOperationException>(() => session.GetView(PlayerSide.Player1));
        Assert.Equal(PreparationRejectCode.NotReady, session.Compile().Reject);

        var p0 = ChooseRoster(pack, PlayerSide.Player0);
        ApplyRoster(session, PlayerSide.Player0, p0);
        var locked0 = session.Lock(PlayerSide.Player0, session.Revision);
        Assert.True(locked0.Accepted);
        Assert.Equal(PreparationStage.PreparingPlayer1, session.Stage);
        Assert.Throws<InvalidOperationException>(() => session.GetView(PlayerSide.Player0));

        var p1 = ChooseRoster(pack, PlayerSide.Player1);
        ApplyRoster(session, PlayerSide.Player1, p1);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);
        Assert.Equal(PreparationStage.Revealed, session.Stage);
        Assert.Equal(PreparationRejectCode.RosterLocked, session.SetSlot(PlayerSide.Player0, session.Revision, 0, p0[0]).Reject);

        var revealed = session.GetView(PlayerSide.Player1);
        Assert.Equal(6, revealed.RevealedSlots.Count);
        Assert.All(revealed.RevealedSlots, slot => Assert.NotEmpty(slot.CurrentWeaponId));
        Assert.True(revealed.CanStartBattle);
        var revealedJson = JsonSerializer.Serialize(revealed);
        Assert.DoesNotContain("reserveWeapon", revealedJson, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(revealed.CharacterSkillLibraries!);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        Assert.Equal(PreparationStage.Consumed, session.Stage);
        using var compiled = compile.Session!;
        Assert.Equal(AuthoritySessionStatus.Setup, compiled.Status);
        Assert.Equal(6, compiled.GetView(ViewerScope.Player0).Battle.Units.Count);
        Assert.Equal(PreparationRejectCode.AlreadyConsumed, session.Compile().Reject);
    }

    [Fact]
    public void Same_weapon_template_is_allowed_in_both_weapon_slots_but_the_same_weapon_individual_is_not()
    {
        var pack = Pack.Value;
        var role = pack.Roles[0];
        var weapon = pack.Weapons.First(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var session = AuthorityFixtures.CreatePreparation(pack, 7UL);

        var sameTemplate = new PreparationSlotSelection(
            role.Id, 0, weapon.Id, weapon.Id,
            CharacterInstanceId: "char-1",
            CurrentWeaponInstanceId: "weapon-a",
            ReserveWeaponInstanceId: "weapon-b");
        var saved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, sameTemplate);
        Assert.True(saved.Accepted, saved.Reject.ToString());
        var slot = session.GetCurrentView().DraftSlots[0];
        Assert.Equal("weapon-a", slot.CurrentWeaponInstanceId);
        Assert.Equal("weapon-b", slot.ReserveWeaponInstanceId);
        Assert.Equal(weapon.Id, slot.CurrentWeaponId);
        Assert.Equal(weapon.Id, slot.ReserveWeaponId);

        var sameIndividual = sameTemplate with { ReserveWeaponInstanceId = "weapon-a" };
        Assert.Equal(
            PreparationRejectCode.DuplicateWeapon,
            session.SetSlot(PlayerSide.Player0, session.Revision, 0, sameIndividual).Reject);

        var anotherRole = pack.Roles.First(r => r.Id != role.Id
            && pack.Weapons.Any(w => r.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)));
        var otherWeapon = pack.Weapons.First(w => anotherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var reuseWeaponIndividual = new PreparationSlotSelection(
            anotherRole.Id, 0, otherWeapon.Id, otherWeapon.Id,
            CharacterInstanceId: "char-2",
            CurrentWeaponInstanceId: "weapon-a",
            ReserveWeaponInstanceId: "weapon-c");
        Assert.Equal(
            PreparationRejectCode.DuplicateWeapon,
            session.SetSlot(PlayerSide.Player0, session.Revision, 1, reuseWeaponIndividual).Reject);
    }

    [Fact]
    public void Distinct_character_individuals_may_share_one_role_template_in_the_same_lineup()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 11UL);
        var role = pack.Roles[0];
        var weapons = pack.Weapons.Where(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)).Take(2).ToArray();
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id, 0, weapons[0].Id, weapons[1].Id, CharacterInstanceId: "char-first")).Accepted);
        var second = session.SetSlot(PlayerSide.Player0, session.Revision, 1, new PreparationSlotSelection(
            role.Id, 0, weapons[0].Id, weapons[1].Id, CharacterInstanceId: "char-second"));
        Assert.True(second.Accepted, second.Reject.ToString());

        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 1, 2).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        Assert.Equal("char-first", session.GetSelection(PlayerSide.Player0, 0).CharacterInstanceId);
        Assert.Equal("char-second", session.GetSelection(PlayerSide.Player0, 1).CharacterInstanceId);
    }

    [Fact]
    public void Skill_instances_belong_to_the_seat_and_can_be_installed_on_different_hosts_only_once()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 19UL);
        var roleA = pack.Roles[0];
        var roleB = pack.Roles[1];
        var weaponA = pack.Weapons.First(w => roleA.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var weaponB = pack.Weapons.First(w => roleB.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var inventory = session.GetSkillInventory(PlayerSide.Player0);
        Assert.Equal(pack.Skills.Count, inventory.Instances.Count);
        Assert.Equal(inventory.Instances.Select(item => item.Id), session.GetSkillInventory(PlayerSide.Player0).Instances.Select(item => item.Id));

        var characterSkillA = inventory.Instances.First(skill => skill.Kind == SkillKind.Character);
        var weaponSkillA = inventory.Instances.First(skill => skill.Kind == SkillKind.Weapon);
        var characterSkillB = CharacterSkillLibrary.CreateAdditionalInstance(
            pack.Skills.Single(definition => definition.Id == characterSkillA.DefinitionId), inventory);
        var weaponSkillB = CharacterSkillLibrary.CreateAdditionalInstance(
            pack.Skills.Single(definition => definition.Id == weaponSkillA.DefinitionId), inventory);
        session.RegisterSkillInventory(PlayerSide.Player0, inventory.Add(characterSkillB).Add(weaponSkillB));

        var first = new PreparationSlotSelection(
            roleA.Id, 0, weaponA.Id, weaponA.Id,
            CharacterSkillInstanceIds: [characterSkillA.Id.Value],
            CurrentWeaponSkillInstanceIds: [weaponSkillA.Id.Value],
            CharacterInstanceId: "char-a",
            CurrentWeaponInstanceId: "w-a1",
            ReserveWeaponInstanceId: "w-a2");
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, first).Accepted);

        // The same seat-owned instance cannot be installed on a second character at the same time.
        var duplicate = new PreparationSlotSelection(
            roleB.Id, 0, weaponB.Id, weaponB.Id,
            CharacterSkillInstanceIds: [characterSkillA.Id.Value],
            CharacterInstanceId: "char-b",
            CurrentWeaponInstanceId: "w-b1",
            ReserveWeaponInstanceId: "w-b2");
        Assert.Equal(
            PreparationRejectCode.SkillAlreadyInstalled,
            session.SetSlot(PlayerSide.Player0, session.Revision, 1, duplicate).Reject);

        var second = new PreparationSlotSelection(
            roleB.Id, 0, weaponB.Id, weaponB.Id,
            CharacterSkillInstanceIds: [characterSkillB.Id.Value],
            CurrentWeaponSkillInstanceIds: [weaponSkillB.Id.Value],
            CharacterInstanceId: "char-b",
            CurrentWeaponInstanceId: "w-b1",
            ReserveWeaponInstanceId: "w-b2");
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 1, second).Accepted);
        var slots = session.GetCurrentView().DraftSlots;
        Assert.Equal([characterSkillA.Id.Value], slots[0].CharacterSkillInstanceIds!);
        Assert.Equal([weaponSkillA.Id.Value], slots[0].CurrentWeaponSkillInstanceIds!);
        Assert.Equal([characterSkillB.Id.Value], slots[1].CharacterSkillInstanceIds!);
        Assert.Equal([weaponSkillB.Id.Value], slots[1].CurrentWeaponSkillInstanceIds!);
        Assert.Equal(pack.Skills.Count + 2, session.GetSkillInventory(PlayerSide.Player0).Instances.Count);
    }

    [Fact]
    public void Skill_order_slots_are_configured_on_the_skill_instance_and_resolve_lv1_lv2_lv3_from_total_jars()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 23UL);
        var skill = session.GetSkillInventory(PlayerSide.Player0).Instances.First(s => s.DefinitionId == "sk_axe");
        var definition = pack.Skills.Single(s => s.Id == "sk_axe");
        var thresholds = definition.PowerTiers!.OrderBy(t => t.Level).ToArray();
        Assert.Equal(3, thresholds.Length);

        var lowEnabled = new SkillOrderInstance("o-low", [new OrderRequirement(Wood, LiquidKind.Yin, (int)thresholds[0].MinimumTotalJars - 1)]);
        var belowFloor = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, skill.Id.Value, [lowEnabled]);
        Assert.True(belowFloor.Accepted, "An order below Lv.1 remains a valid saved configuration.");
        var low = lowEnabled with { Enabled = false };
        var mid = new SkillOrderInstance("o-mid", [new OrderRequirement(Wood, LiquidKind.Yin, thresholds[1].MinimumTotalJars)]);
        var high = new SkillOrderInstance("o-high", [new OrderRequirement(Wood, LiquidKind.Yin, thresholds[2].MinimumTotalJars)]);
        var configured = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, skill.Id.Value, [low, mid, high]);
        Assert.True(configured.Accepted, configured.Reject.ToString());

        var view = session.GetCurrentView().SkillInventory!.Instances
            .Single(item => item.InstanceId == skill.Id.Value);
        Assert.Equal(3, view.Orders.Count);
        Assert.Equal(0, view.Orders.Single(o => o.Id == "o-low").ResolvedLevel);
        Assert.Equal(2, view.Orders.Single(o => o.Id == "o-mid").ResolvedLevel);
        Assert.Equal(3, view.Orders.Single(o => o.Id == "o-high").ResolvedLevel);
        Assert.Equal(thresholds[1].Value, view.Orders.Single(o => o.Id == "o-mid").ResolvedTier!.Value);

        var duplicateIds = session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, skill.Id.Value,
            [low, low with { Requirements = [new OrderRequirement(Wood, LiquidKind.Empty, 1)] }]);
        Assert.False(duplicateIds.Accepted);
        Assert.Equal(PreparationRejectCode.InvalidLoadout, duplicateIds.Reject);

        var invalidLiquid = session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, skill.Id.Value,
            [new SkillOrderInstance("bad", [new OrderRequirement(Wood, (LiquidKind)99, 1)])]);
        Assert.False(invalidLiquid.Accepted);
        Assert.Equal(PreparationRejectCode.InvalidLoadout, invalidLiquid.Reject);

        // Configuring one skill never wipes another skill's configured orders.
        var other = session.GetSkillInventory(PlayerSide.Player0).Instances.First(s => s.DefinitionId != "sk_axe");
        var otherFloor = (int)pack.Skills.Single(item => item.Id == other.DefinitionId).PowerTiers!.Min(tier => tier.MinimumTotalJars);
        Assert.True(session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, other.Id.Value,
            [new SkillOrderInstance("o-other", [new OrderRequirement(Wood, LiquidKind.Yin, otherFloor)])]).Accepted);
        Assert.Equal(3, session.GetCurrentView().SkillInventory!
            .Instances.Single(item => item.InstanceId == skill.Id.Value).Orders.Count);

        var otherLiquid = Pack.Value.Roles[0].World!.Liquid == LiquidKind.Yin ? LiquidKind.Yang : LiquidKind.Yin;
        var mismatchedButWellFormed = session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, skill.Id.Value,
            [new SkillOrderInstance("other-liquid", [new OrderRequirement(Wood, otherLiquid, 1)])]);
        Assert.True(mismatchedButWellFormed.Accepted, "Liquid compatibility is evaluated when executing, not when saving.");
    }

    [Fact]
    public void Changing_order_requirement_liquid_to_an_unused_combination_is_accepted_and_duplicates_have_a_specific_reject()
    {
        var session = AuthorityFixtures.CreatePreparation(Pack.Value, 31UL);
        var skill = session.GetSkillInventory(PlayerSide.Player0).Instances.First(s => s.DefinitionId == "sk_bow");
        var requirements = new[]
        {
            new OrderRequirement(Wood, LiquidKind.Yin, 1),
            new OrderRequirement(Wood, LiquidKind.Yang, 1),
            new OrderRequirement(Wood, LiquidKind.Empty, 2),
        };
        var initial = session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, skill.Id.Value,
            [new SkillOrderInstance("order-liquid", requirements)]);
        Assert.True(initial.Accepted, initial.Reject.ToString());

        // 木阴 → 木空 collides with the existing 木空 entry; the caller must be told
        // which invariant failed rather than receiving the generic InvalidLoadout.
        var duplicate = session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, skill.Id.Value,
            [new SkillOrderInstance("order-liquid",
            [
                requirements[0] with { Liquid = LiquidKind.Empty },
                requirements[1],
                requirements[2],
            ])]);
        Assert.False(duplicate.Accepted);
        Assert.Equal(PreparationRejectCode.DuplicateOrderRequirement, duplicate.Reject);

        // Changing 木阳 → 木空 after removing the existing 木空 entry is legal.
        var changed = session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, skill.Id.Value,
            [new SkillOrderInstance("order-liquid",
            [
                requirements[0] with { Liquid = LiquidKind.Empty },
                requirements[1],
            ])]);
        Assert.True(changed.Accepted, changed.Reject.ToString());
        var view = session.GetCurrentView().SkillInventory!.Instances
            .Single(item => item.InstanceId == skill.Id.Value).Orders.Single();
        Assert.Equal(2, view.Requirements.Count);
        Assert.Contains(view.Requirements, item => item.Shape == Wood && item.Liquid == LiquidKind.Empty);
    }

    [Fact]
    public void Same_definition_scrolls_keep_independent_orders_and_can_be_removed_individually()
    {
        var session = AuthorityFixtures.CreatePreparation(Pack.Value, 29UL);
        var owner = new CharacterInstanceId("char-1");
        var library = session.GetSkillInventory(PlayerSide.Player0);
        var original = library.Instances.First(item => item.Kind == SkillKind.Character);
        var definition = Pack.Value.Skills.Single(item => item.Id == original.DefinitionId);
        var copy = CharacterSkillLibrary.CreateAdditionalInstance(definition, library);
        session.RegisterCharacterSkillLibrary(PlayerSide.Player0, owner.Value, library.Add(copy));

        var originalOrder = new SkillOrderInstance(
            "same-order-id",
            [new OrderRequirement(Wood, LiquidKind.Yin, 2)]);
        var copiedOrder = new SkillOrderInstance(
            "same-order-id",
            [new OrderRequirement(Wood, LiquidKind.Yang, 7)]);

        Assert.True(session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, original.Id.Value, [originalOrder]).Accepted);
        Assert.True(session.ConfigureSkillOrders(
            PlayerSide.Player0, session.Revision, copy.Id.Value, [copiedOrder]).Accepted);

        var instances = session.GetCurrentView().SkillInventory!.Instances
            .Where(item => item.DefinitionId == original.DefinitionId)
            .ToArray();
        Assert.Equal(2, instances.Length);
        Assert.Equal(originalOrder.Requirements, instances.Single(item => item.InstanceId == original.Id.Value).Orders.Single().Requirements);
        Assert.Equal(copiedOrder.Requirements, instances.Single(item => item.InstanceId == copy.Id.Value).Orders.Single().Requirements);

        var removed = session.RemoveSkillInstance(PlayerSide.Player0, session.Revision, copy.Id.Value);
        Assert.True(removed.Accepted, removed.Reject.ToString());
        var remaining = session.GetCurrentView().SkillInventory!.Instances
            .Where(item => item.DefinitionId == original.DefinitionId)
            .ToArray();
        var only = Assert.Single(remaining);
        Assert.Equal(original.Id.Value, only.InstanceId);
        Assert.Equal(originalOrder.Requirements, only.Orders.Single().Requirements);
    }

    [Fact]
    public void Explicitly_empty_module_lists_do_not_reapply_role_defaults()
    {
        var pack = Pack.Value;
        var role = pack.Roles.Single(item => item.Id == "c01");
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        Assert.NotEmpty(role.Defaults!.ProducerIds);
        Assert.False(string.IsNullOrWhiteSpace(role.Defaults.WorkbenchId));

        var session = AuthorityFixtures.CreatePreparation(pack, 37UL);
        var explicitEmpty = new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            null,
            Producers: [],
            Workbenches: [],
            CharacterInstanceId: "char-explicit-empty-modules",
            ArmorIds: []);
        var emptySaved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, explicitEmpty);
        Assert.True(emptySaved.Accepted, emptySaved.Reject.ToString());

        var emptyRestored = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Empty(emptyRestored.Producers!);
        Assert.Empty(emptyRestored.Workbenches!);

        // Null means "use role defaults"; an explicit empty collection means "use none".
        var useDefaults = new PreparationSlotSelection(
            role.Id,
            1,
            weapon.Id,
            null,
            CharacterInstanceId: "char-role-default-modules",
            ArmorIds: []);
        var defaultsSaved = session.SetSlot(PlayerSide.Player0, session.Revision, 1, useDefaults);
        Assert.True(defaultsSaved.Accepted, defaultsSaved.Reject.ToString());

        var defaultsRestored = session.GetSelection(PlayerSide.Player0, 1);
        Assert.Equal(role.Defaults.ProducerIds.Count, defaultsRestored.Producers!.Count);
        Assert.Single(defaultsRestored.Workbenches!);
    }

    [Fact]
    public void Producer_and_workbench_instances_keep_independent_settings_even_when_they_do_not_match_the_role_domain()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.World is not null);
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var otherLiquid = role.World!.Liquid == LiquidKind.Yin ? LiquidKind.Yang : LiquidKind.Yin;
        var producerTemplate = pack.ProducerLibrary!.First(item => item.OutputKind != ProducerOutputKind.EmptyJar);
        var firstProducer = producerTemplate with { Liquid = otherLiquid, AmountPerCycle = 0, BufferCapacity = 0 };
        var secondProducer = producerTemplate with { Liquid = role.World.Liquid };
        var workbenchTemplate = pack.WorkbenchLibrary!.First();
        var primaryWorkbench = workbenchTemplate with
        {
            Slot = WorkbenchSlot.Main,
            JarCapacity = 0,
            LiquidCapacity = 0,
            MainShapes = [],
            ExtraShapes = [],
            AcceptedLiquids = [],
            StoredLiquidType = otherLiquid,
        };
        var secondaryWorkbench = workbenchTemplate with
        {
            Slot = WorkbenchSlot.Secondary,
            MainShapes = [],
            ExtraShapes = [],
            AcceptedLiquids = [role.World.Liquid],
            StoredLiquidType = otherLiquid,
        };

        var session = AuthorityFixtures.CreatePreparation(pack, 31UL);
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            null,
            CharacterInstanceId: "char-modules",
            CurrentWeaponInstanceId: "weapon-current",
            Producers:
            [
                new PreparationProducerSelection("producer-a", firstProducer, true),
                new PreparationProducerSelection("producer-b", secondProducer, true),
            ],
            Workbenches:
            [
                new PreparationWorkbenchSelection("bench-a", primaryWorkbench, true),
                new PreparationWorkbenchSelection("bench-b", secondaryWorkbench, true),
            ],
            ArmorIds: []);

        var saved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection);
        Assert.True(saved.Accepted, saved.Reject.ToString());
        var restored = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Equal(2, restored.Producers!.Count);
        Assert.Equal(2, restored.Workbenches!.Count);
        Assert.Equal(otherLiquid, restored.Producers[0].Definition.Liquid);
        Assert.Equal(0, restored.Producers[0].Definition.AmountPerCycle);
        Assert.Equal(0, restored.Producers[0].Definition.BufferCapacity);
        Assert.Equal(role.World.Liquid, restored.Producers[1].Definition.Liquid);
        Assert.Equal(0, restored.Workbenches[0].Definition.JarCapacity);
        Assert.Equal(0, restored.Workbenches[0].Definition.LiquidCapacity);
        Assert.Empty(restored.Workbenches[0].Definition.MainShapes);
        Assert.Empty(restored.Workbenches[0].Definition.AcceptedLiquids);
        Assert.Equal(otherLiquid, restored.Workbenches[0].Definition.StoredLiquidType);
        Assert.Equal(role.World.Liquid, restored.Workbenches[1].Definition.AcceptedLiquids.Single());
        Assert.Equal(otherLiquid, restored.Workbenches[1].Definition.StoredLiquidType);
    }

    [Fact]
    public void Compile_preserves_module_configuration_that_does_not_match_the_role_resource_domain()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.World is not null);
        var otherRole = pack.Roles.First(item => item.Id != role.Id
            && item.World is not null && item.World.Shape != role.World!.Shape);
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var otherWeapon = pack.Weapons.First(item => otherRole.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var otherLiquid = role.World!.Liquid == LiquidKind.Yin ? LiquidKind.Yang : LiquidKind.Yin;
        var producer = pack.ProducerLibrary!.First(item => item.OutputKind == ProducerOutputKind.Liquid)
            with { Liquid = otherLiquid, AmountPerCycle = 1, BufferCapacity = 0 };
        var shape = otherRole.World!.Shape;
        var workbench = pack.WorkbenchLibrary!.First() with
        {
            Slot = WorkbenchSlot.Main,
            JarCapacity = 0,
            LiquidCapacity = 0,
            MainShapes = [],
            ExtraShapes = [],
            AcceptedLiquids = [],
            StoredLiquidType = otherLiquid,
        };

        var session = AuthorityFixtures.CreatePreparation(pack, 37UL);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            null,
            CharacterInstanceId: "char-domain-independent",
            CurrentWeaponInstanceId: "weapon-domain-independent",
            Producers: [new PreparationProducerSelection("producer-independent", producer, true)],
            Workbenches: [new PreparationWorkbenchSelection("workbench-independent", workbench, true)],
            ArmorIds: [])).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, new PreparationSlotSelection(
            otherRole.Id,
            0,
            otherWeapon.Id,
            null,
            CharacterInstanceId: "char-other-domain",
            CurrentWeaponInstanceId: "weapon-other-domain")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compiled = session.Compile();
        Assert.True(compiled.Accepted, compiled.Reject.ToString());
        using var authority = compiled.Session!;
        var own = authority.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Contains(own.Domain!.Modules, item => item.DefinitionId == producer.DefinitionId);
        Assert.Contains(own.Domain.Modules, item => item.DefinitionId == workbench.DefinitionId);

        var saved = session.GetSelection(PlayerSide.Player0, 0);
        var savedProducers = saved.Producers!;
        var savedWorkbenches = saved.Workbenches!;
        Assert.Equal(otherLiquid, savedProducers.Single().Definition.Liquid);
        Assert.Equal(0, savedWorkbenches.Single().Definition.JarCapacity);
        Assert.Equal(0, savedWorkbenches.Single().Definition.LiquidCapacity);
        Assert.Empty(savedWorkbenches.Single().Definition.MainShapes);
        Assert.Empty(savedWorkbenches.Single().Definition.AcceptedLiquids);
        Assert.Equal(otherLiquid, savedWorkbenches.Single().Definition.StoredLiquidType);

        // Zero-capacity production is a legal configuration, not a preparation/compile error.
        // The installed instance remains visible and reports its inability only after runtime starts.
        AuthorityFixtures.Begin(authority, "zero-capacity-producer-start");
        AuthorityFixtures.Advance(authority);
        var runtimeOwner = authority.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Contains(runtimeOwner.Domain!.Modules, item =>
            item.DefinitionId == producer.DefinitionId && item.Installed
            && item.RuntimeBlockReason == "BufferCapacityZero");
        Assert.Contains(runtimeOwner.Domain.DomainEvents, item =>
            item.Kind == ProjectedDomainEventKind.ProducerDeliveryBlocked
            && item.Detail == "BufferCapacityZero");
        Assert.Contains(runtimeOwner.Domain.DomainEvents, item =>
            item.Kind == ProjectedDomainEventKind.WorkbenchRuntimeBlocked
            && item.Detail == "InvalidArgument");
        Assert.Contains(runtimeOwner.Domain.Modules, item =>
            item.DefinitionId == workbench.DefinitionId && item.Installed && item.Enabled
            && item.RuntimeBlockReason == "InvalidArgument");
    }

    [Fact]
    public void Worldless_role_keeps_configured_resource_modules_without_failing_match_compile()
    {
        var pack = Pack.Value;
        var worldlessRole = pack.Roles.First(item => item.World is null);
        var resourceRole = pack.Roles.First(item => item.World is not null);
        var worldlessWeapon = pack.Weapons.First(item => worldlessRole.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var resourceWeapon = pack.Weapons.First(item => resourceRole.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var producer = pack.ProducerLibrary!.First(item => item.OutputKind == ProducerOutputKind.Liquid);
        var workbench = pack.WorkbenchLibrary!.First();

        var session = AuthorityFixtures.CreatePreparation(pack, 41UL);
        var saved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            worldlessRole.Id,
            0,
            worldlessWeapon.Id,
            null,
            CharacterInstanceId: "char-worldless-modules",
            CurrentWeaponInstanceId: "weapon-worldless-modules",
            Producers: [new PreparationProducerSelection("producer-kept", producer, true)],
            Workbenches: [new PreparationWorkbenchSelection("workbench-kept", workbench, true)],
            ArmorIds: []));
        Assert.True(saved.Accepted, saved.Reject.ToString());
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, new PreparationSlotSelection(
            resourceRole.Id,
            0,
            resourceWeapon.Id,
            null,
            CharacterInstanceId: "char-resource-role",
            CurrentWeaponInstanceId: "weapon-resource-role")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compiled = session.Compile();
        Assert.True(compiled.Accepted, compiled.Reject.ToString());
        using var authority = compiled.Session!;
        var worldlessUnit = authority.GetView(ViewerScope.Player0).OwnUnits!.Single();
        Assert.Null(worldlessUnit.Domain);

        var retained = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Equal("producer-kept", Assert.Single(retained.Producers!).Key);
        Assert.Equal("workbench-kept", Assert.Single(retained.Workbenches!).Key);
    }

    [Fact]
    public void Skill_instance_identity_cannot_be_registered_to_characters_on_different_seats()
    {
        var session = AuthorityFixtures.CreatePreparation(Pack.Value, 44UL);
        var source = session.GetSkillInventory(PlayerSide.Player0);
        var scroll = source.Instances.First();

        Assert.Throws<InvalidOperationException>(() =>
            session.RegisterCharacterSkillLibrary(
                PlayerSide.Player1,
                "char-global-target",
                new SkillLibrary([scroll])));
    }

    [Fact]
    public void TransferSkillInstance_moves_the_same_scroll_and_orders_and_detaches_only_the_source_installation()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.SkillSlotCapacity > 0 && item.World is not null);
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        const string sourceCharacterId = "char-scroll-source";
        const string targetCharacterId = "char-scroll-target";

        var session = AuthorityFixtures.CreatePreparation(pack, 43UL);
        var sourceLibrary = session.GetSkillInventory(PlayerSide.Player0);
        _ = session.GetSkillInventory(PlayerSide.Player0);
        var scroll = sourceLibrary.Instances.First(item =>
            item.Kind == SkillKind.Character
            && pack.Skills.Single(definition => definition.Id == item.DefinitionId).PowerTiers!
                .Any(tier => tier.TargetSide == SkillTargetSide.Enemy && tier.Effect == SkillEffect.Damage));
        var world = role.World!;
        var scrollDefinition = pack.Skills.Single(definition => definition.Id == scroll.DefinitionId);
        var minimumJars = scrollDefinition.PowerTiers!.Min(tier => tier.MinimumTotalJars);
        var order = new SkillOrderInstance("transfer-order", [new OrderRequirement(world.Shape, world.Liquid, minimumJars)]);
        var configured = session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, scroll.Id.Value, [order]);
        Assert.True(configured.Accepted, configured.Reject.ToString());

        var producerDefinition = new ProducerModuleDefinition(
            "producer-scroll-transfer",
            1,
            ProducerOutputKind.Jar,
            1,
            8,
            world.Shape,
            world.Liquid);
        var workbenchDefinition = new WorkbenchModuleDefinition(
            "workbench-scroll-transfer",
            WorkbenchSlot.Main,
            8,
            8,
            [world.Shape],
            [],
            [world.Liquid],
            world.Liquid,
            0);
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            null,
            Producers: [new PreparationProducerSelection("producer-scroll-transfer", producerDefinition)],
            Workbenches: [new PreparationWorkbenchSelection("workbench-scroll-transfer", workbenchDefinition)],
            CharacterInstanceId: sourceCharacterId,
            CurrentWeaponInstanceId: "weapon-scroll-source",
            CharacterSkillInstanceIds: [scroll.Id.Value],
            ArmorIds: []);
        var saved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection);
        Assert.True(saved.Accepted, saved.Reject.ToString());

        // Both character contexts resolve the same seat-owned inventory. Ownership never moves
        // when the installation host changes; only the composition relation is reassigned.
        var stillOwned = session.GetSkillInventory(PlayerSide.Player0);
        var retainedScroll = Assert.Single(stillOwned.Instances, item => item.Id == scroll.Id);
        var retainedOrder = Assert.Single(retainedScroll.Orders);
        Assert.Equal(order.Id, retainedOrder.Id);
        Assert.Equal(order.Enabled, retainedOrder.Enabled);
        Assert.Equal(order.TotalJars, retainedOrder.TotalJars);
        var retainedRequirement = Assert.Single(retainedOrder.Requirements);
        Assert.Equal(world.Shape, retainedRequirement.Shape);
        Assert.Equal(world.Liquid, retainedRequirement.Liquid);
        Assert.Equal(minimumJars, retainedRequirement.Count);
        Assert.Contains(scroll.Id.Value, session.GetSelection(PlayerSide.Player0, 0).CharacterSkillInstanceIds ?? []);

        // A skill cannot be installed on two hosts simultaneously: while the source character
        // is still in the roster, a second character in another slot must be refused.
        var duplicateInstall = session.SetSlot(PlayerSide.Player0, session.Revision, 1, selection with
        {
            CharacterInstanceId = targetCharacterId,
            Cell = 4,
            CurrentWeaponInstanceId = "weapon-scroll-target",
        });
        Assert.False(duplicateInstall.Accepted);
        Assert.Equal(PreparationRejectCode.SkillAlreadyInstalled, duplicateInstall.Reject);

        // Replacing the occupant of a slot releases the source installation: the same
        // individual becomes installable on the new occupant without clearing the slot first.
        var replacedSource = session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection with
        {
            CharacterInstanceId = targetCharacterId,
            CurrentWeaponInstanceId = "weapon-scroll-target",
        });
        Assert.True(replacedSource.Accepted, replacedSource.Reject.ToString());
        Assert.Equal(targetCharacterId, session.GetSelection(PlayerSide.Player0, 0).CharacterInstanceId);

        var clearedSourceSlot = session.ClearSlot(PlayerSide.Player0, session.Revision, 0);
        Assert.True(clearedSourceSlot.Accepted, clearedSourceSlot.Reject.ToString());
        var targetSelection = selection with
        {
            CharacterInstanceId = targetCharacterId,
            CurrentWeaponInstanceId = "weapon-scroll-target",
            CharacterSkillInstanceIds = [scroll.Id.Value],
        };
        var installedOnTarget = session.SetSlot(PlayerSide.Player0, session.Revision, 0, targetSelection);
        Assert.True(installedOnTarget.Accepted, installedOnTarget.Reject.ToString());
        Assert.Equal(targetCharacterId, session.GetSelection(PlayerSide.Player0, 0).CharacterInstanceId);
        Assert.Contains(scroll.Id.Value, session.GetSelection(PlayerSide.Player0, 0).CharacterSkillInstanceIds ?? []);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 3).Accepted);
        var lockedPlayer0 = session.Lock(PlayerSide.Player0, session.Revision);
        Assert.True(lockedPlayer0.Accepted, lockedPlayer0.Reject.ToString());

        var otherRole = pack.Roles.First(item => !string.Equals(item.Id, role.Id, StringComparison.Ordinal));
        var otherWeapon = pack.Weapons.First(item => otherRole.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, new PreparationSlotSelection(
            otherRole.Id, 0, otherWeapon.Id, otherWeapon.Id,
            CharacterInstanceId: "char-scroll-player1",
            CurrentWeaponInstanceId: "weapon-scroll-player1",
            ReserveWeaponInstanceId: "weapon-scroll-player1-reserve")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var targetUnit = compiled.GetView(ViewerScope.Player0).OwnUnits!.Single();
        var expectedOrderModule = $"{scroll.Id.Value}/order:{order.Id}";
        Assert.Contains(targetUnit.Domain!.Modules, module => module.DefinitionId == expectedOrderModule && module.Enabled);
        var recipientUnitId = targetUnit.UnitId;
        var enemyUnitId = compiled.GetView(ViewerScope.Spectator).Battle.Units
            .Single(unit => unit.UnitId != recipientUnitId).UnitId;

        // Verify the recipient can actually use the transferred order in the live authority
        // runtime; a compiled module alone is not enough to prove instance isolation.
        AuthorityFixtures.Begin(compiled, "scroll-transfer-runtime-start");
        AuthorityActionCandidate? runtimeCandidate = null;
        for (var step = 0; step < 300; step++)
        {
            var spectator = compiled.GetView(ViewerScope.Spectator);
            if (spectator.Battle.PendingUnitId == recipientUnitId)
            {
                runtimeCandidate = compiled.GetActionCandidates(PlayerSide.Player0).FirstOrDefault(item =>
                    item.ActionId == "combat.use_skill"
                    && item.SkillInstanceId == scroll.Id.Value
                    && item.SkillOrderInstanceId == order.Id
                    // Group/random skills choose their own legal targets; only single-target
                    // skills expose a concrete TargetUnitId in the candidate projection.
                    && (item.Skill?.TargetMode != ProjectedSkillTargetMode.Single
                        || item.TargetUnitId == enemyUnitId));
                if (runtimeCandidate is not null)
                    break;
            }

            if (spectator.Battle.PendingUnitId is int pending)
            {
                var seat = spectator.Battle.Units.Single(unit => unit.UnitId == pending).Side;
                var pass = compiled.SubmitIntent(
                    seat,
                    AuthorityFixtures.PlanIntent(compiled, seat, [], id: $"scroll-transfer-pass-{step}"));
                Assert.True(pass.Accepted, $"{seat} pass: {pass.Reject}/{pass.ActionReject?.Code}");
            }
            else
            {
                AuthorityFixtures.Advance(compiled);
            }
        }

        if (runtimeCandidate is null)
        {
            var finalView = compiled.GetView(ViewerScope.Spectator);
            var ownerView = compiled.GetView(ViewerScope.Player0).OwnUnits?.SingleOrDefault();
            throw new InvalidOperationException(
                "Transferred order never became an action candidate. "
                + $"Battle={AuthorityFixtures.Json(finalView.Battle)}; "
                + $"P0Readouts={AuthorityFixtures.Json(ownerView?.Domain?.Readouts)}; "
                + $"Candidates={AuthorityFixtures.Json(compiled.GetActionCandidates(PlayerSide.Player0))}");
        }
        var delivered = compiled.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.PlanIntent(
                compiled,
                PlayerSide.Player0,
                [
                    new ActionPlanStep
                    {
                        ActionId = runtimeCandidate!.ActionId,
                        TargetUnitId = runtimeCandidate.TargetUnitId,
                        OptionId = runtimeCandidate.OptionId,
                        OptionVersion = runtimeCandidate.OptionVersion,
                        SkillInstanceId = runtimeCandidate.SkillInstanceId,
                        SkillOrderInstanceId = runtimeCandidate.SkillOrderInstanceId,
                    },
                ],
                id: "scroll-transfer-deliver"));
        Assert.True(delivered.Accepted, $"{delivered.Reject}/{delivered.ActionReject?.Code}");
        Assert.Contains(compiled.GetEventsAfter(ViewerScope.Spectator, 0), item =>
            item.Kind == ProjectedEventKind.OrderActionResolved && item.Outcome == "Delivered");
    }

    [Fact]
    public void Compile_creates_order_modules_for_installed_skill_order_instances_only()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 31UL);
        var inventory = session.GetSkillInventory(PlayerSide.Player0);
        var characterSkill = inventory.Instances.First(s => s.Kind == SkillKind.Character);
        var definition = pack.Skills.Single(skill => skill.Id == characterSkill.DefinitionId);
        var secondScroll = CharacterSkillLibrary.CreateAdditionalInstance(definition, inventory);
        session.RegisterCharacterSkillLibrary(PlayerSide.Player0, "char-1", inventory.Add(secondScroll));
        Assert.Equal(characterSkill.DefinitionId, secondScroll.DefinitionId);

        Assert.True(session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, characterSkill.Id.Value,
            [
                new SkillOrderInstance("o-active", [new OrderRequirement(Wood, LiquidKind.Yin, 2)]),
                new SkillOrderInstance("o-disabled", [new OrderRequirement(Wood, LiquidKind.Yin, 4)], Enabled: false),
            ]).Accepted);
        Assert.True(session.ConfigureSkillOrders(PlayerSide.Player0, session.Revision, secondScroll.Id.Value,
            [new SkillOrderInstance("o-second-instance", [new OrderRequirement(Wood, LiquidKind.Yang, 5)])]).Accepted);

        var role = pack.Roles.First(item => item.SkillSlotCapacity >= 2 && item.World is not null);
        var weapon = pack.Weapons.First(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id, 0, weapon.Id, weapon.Id,
            CharacterSkillInstanceIds: [characterSkill.Id.Value, secondScroll.Id.Value],
            CharacterInstanceId: "char-1",
            CurrentWeaponInstanceId: "w-1",
            ReserveWeaponInstanceId: "w-2")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        var otherRole = pack.Roles[1];
        var otherWeapon = pack.Weapons.First(w => otherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, new PreparationSlotSelection(
            otherRole.Id, 0, otherWeapon.Id, otherWeapon.Id,
            CharacterInstanceId: "char-p1",
            CurrentWeaponInstanceId: "w-p1",
            ReserveWeaponInstanceId: "w-p2")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var owner = compiled.GetView(ViewerScope.Player0).OwnUnits!.Single();
        var orderModules = owner.Domain!.Modules.Where(m => m.DefinitionId.Contains("/order:", StringComparison.Ordinal)).ToArray();
        var activeKey = $"{characterSkill.Id.Value}/order:o-active";
        var disabledKey = $"{characterSkill.Id.Value}/order:o-disabled";
        var secondInstanceKey = $"{secondScroll.Id.Value}/order:o-second-instance";
        Assert.Contains(orderModules, m => m.DefinitionId == activeKey && m.Enabled);
        Assert.Contains(orderModules, m => m.DefinitionId == disabledKey && !m.Enabled);
        Assert.Contains(orderModules, m => m.DefinitionId == secondInstanceKey && m.Enabled);
        Assert.Equal(3, orderModules.Length);
    }

    [Fact]
    public void Character_instance_profile_overrides_template_weapon_categories()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 17UL);
        var role = pack.Roles[0];
        var allowedWeapon = pack.Weapons.First(weapon =>
            role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal));
        var disallowedWeapon = pack.Weapons.First(weapon =>
            !role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal));
        var profile = CharacterInstanceProfile.FromDefinition(role) with
        {
            BaseTick = role.BaseTick + 3,
            WeaponCategories = [allowedWeapon.Category],
        };
        session.RegisterCharacterProfile(PlayerSide.Player0, "char-profile", role.Id, profile);

        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            allowedWeapon.Id,
            null,
            CharacterInstanceId: "char-profile");

        Assert.Equal(
            PreparationRejectCode.WeaponNotAllowed,
            session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection with
            {
                CurrentWeaponId = disallowedWeapon.Id,
            }).Reject);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);
    }

    [Fact]
    public void Draft_view_exposes_authority_computed_effective_attributes_and_individual_sources()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.World is not null && item.SkillSlotCapacity > 0 && item.WeaponCategories.Count > 0);
        var weapon = pack.Weapons.First(item => item.SkillSlotCapacity > 0 && role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var armor = pack.ArmorLibrary.First(item => item.PhysicalArmor > 0 && item.MagicArmor == 0);
        var session = AuthorityFixtures.CreatePreparation(pack, 991UL);
        var jarStocks = pack.Shapes.Shapes
            .Select((shape, index) => new CharacterJarStock(
                shape.Id.Value,
                (LiquidKind)(index % 3),
                1))
            .ToArray();
        var characterProfile = CharacterInstanceProfile.FromDefinition(role) with
        {
            BaseTick = role.BaseTick + 7,
            PhysicalAttack = role.PhysicalAttack + 5,
            ResourceWorld = CharacterInstanceProfile.FromDefinition(role).ResourceWorld! with
            {
                ResourceZoneInitialCapacity = Math.Max(5, role.World!.ResourceZoneInitialCapacity),
                JarStocks = jarStocks,
            },
        };
        var weaponProfile = WeaponInstanceProfile.FromDefinition(weapon) with
        {
            Name = "Preview weapon individual",
            TickModifier = weapon.TickModifier + 4,
        };
        var reserveWeaponProfile = WeaponInstanceProfile.FromDefinition(weapon) with
        {
            Name = "Preview reserve individual",
            TickModifier = weapon.TickModifier - 2,
        };
        var armorProfile = ArmorInstanceProfile.FromDefinition(armor) with
        {
            Name = "Preview armor individual",
            PhysicalArmor = armor.PhysicalArmor + 13,
        };

        session.RegisterCharacterProfile(PlayerSide.Player0, "character-preview", role.Id, characterProfile);
        session.RegisterWeaponProfile(PlayerSide.Player0, "weapon-preview", weapon, weaponProfile);
        session.RegisterWeaponProfile(PlayerSide.Player0, "weapon-reserve", weapon, reserveWeaponProfile);
        var skillInventory = session.GetCurrentView().SkillInventory!.Instances;
        var characterSkill = skillInventory.First(skill =>
            skill.Kind == SkillKind.Character
            && (skill.Definition.ExclusiveRoleIds is null || skill.Definition.ExclusiveRoleIds.Contains(role.Id, StringComparer.Ordinal)));
        var weaponSkill = skillInventory.First(skill =>
            skill.Kind == SkillKind.Weapon
            && (skill.Definition.ExclusiveRoleIds is null || skill.Definition.ExclusiveRoleIds.Contains(role.Id, StringComparer.Ordinal)));
        session.RegisterArmorProfile(PlayerSide.Player0, "armor-preview", armor, armorProfile);

        var saved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            weapon.Id,
            CharacterInstanceId: "character-preview",
            CurrentWeaponInstanceId: "weapon-preview",
            ReserveWeaponInstanceId: "weapon-reserve",
            CharacterSkillInstanceIds: [characterSkill.InstanceId],
            CurrentWeaponSkillInstanceIds: [weaponSkill.InstanceId],
            ArmorInstanceIds: ["armor-preview"]));
        Assert.True(saved.Accepted, saved.Reject.ToString());

        var preview = Assert.IsType<PreparationEffectiveAttributesView>(
            session.GetCurrentView().DraftSlots[0].EffectiveAttributes);
        Assert.Equal("character-preview", preview.CharacterInstanceId);
        Assert.Equal(characterProfile.MaxHp, preview.MaxHp);
        Assert.Equal(characterProfile.BaseTick, preview.BaseTick);
        Assert.Equal(weaponProfile.TickModifier, preview.CurrentWeaponTickModifier);
        Assert.Equal(characterProfile.BaseTick + weaponProfile.TickModifier, preview.EffectiveTickTarget);
        Assert.Equal(characterProfile.PhysicalAttack, preview.PhysicalAttack);
        Assert.Equal(5, preview.ResourceJarStocks!.Count);
        Assert.Equal(5, preview.ResourceJarStocks.Sum(stock => stock.Count));
        Assert.Equal(
            pack.Shapes.Shapes.Select(shape => shape.Id.Value).OrderBy(id => id, StringComparer.Ordinal),
            preview.ResourceJarStocks.Select(stock => stock.ShapeId).OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal(armorProfile.PhysicalArmor, preview.PhysicalArmor);
        Assert.Equal("weapon-preview", preview.CurrentWeapon!.InstanceId);
        Assert.Equal("Preview weapon individual", preview.CurrentWeapon.Name);
        Assert.Contains(preview.ArmorSources, source =>
            source.InstanceId == "armor-preview"
            && source.Name == "Preview armor individual"
            && source.PhysicalArmor == armorProfile.PhysicalArmor);
        Assert.Equal(role.MaxHp, preview.CharacterTemplateDefaults!.MaxHp);
        Assert.Equal(characterProfile.MaxHp, preview.CharacterIndividualValues!.MaxHp);
        Assert.Equal(2, preview.WeaponProfileSources!.Count);
        var currentWeaponSource = Assert.Single(preview.WeaponProfileSources, source => source.IsCurrent);
        Assert.Equal(weapon.TickModifier, currentWeaponSource.TemplateDefaults.TickModifier);
        Assert.Equal(weaponProfile.TickModifier, currentWeaponSource.IndividualValues.TickModifier);
        Assert.Equal(weaponProfile.TickModifier, currentWeaponSource.EffectiveValues.TickModifier);
        Assert.Equal(weaponProfile.Name, currentWeaponSource.EffectiveValues.Name);
        var reserveWeaponSource = Assert.Single(preview.WeaponProfileSources, source => !source.IsCurrent);
        Assert.Equal(weapon.TickModifier, reserveWeaponSource.TemplateDefaults.TickModifier);
        Assert.Equal(reserveWeaponProfile.TickModifier, reserveWeaponSource.IndividualValues.TickModifier);
        Assert.Equal(reserveWeaponProfile.TickModifier, reserveWeaponSource.EffectiveValues.TickModifier);
        var armorProfileSource = Assert.Single(preview.ArmorProfileSources!);
        Assert.Equal(armor.PhysicalArmor, armorProfileSource.TemplateDefaults.PhysicalArmor);
        Assert.Equal(armorProfile.PhysicalArmor, armorProfileSource.IndividualValues.PhysicalArmor);
        Assert.Equal(armorProfile.PhysicalArmor, armorProfileSource.EffectiveValues.PhysicalArmor);
        Assert.Equal(5, preview.CharacterIndividualValues.ResourceWorld!.JarStocks!.Count);
        Assert.Equal(2, preview.InstalledSkillSources!.Count);
        Assert.Contains(preview.InstalledSkillSources, source => source.Slot == "角色技能槽");
        Assert.Contains(preview.InstalledSkillSources, source => source.Slot == "当前武器技能槽");
    }

    [Fact]
    public void Character_profile_mixed_jar_stocks_reach_the_compiled_character_domain()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.World is not null && item.WeaponCategories.Count > 0);
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var jarStocks = pack.Shapes.Shapes
            .Select((shape, index) => new CharacterJarStock(shape.Id.Value, (LiquidKind)(index % 3), 1))
            .ToArray();
        var profile = CharacterInstanceProfile.FromDefinition(role) with
        {
            MaxHp = role.MaxHp + 11,
            BaseTick = role.BaseTick + 2,
            PhysicalAttack = role.PhysicalAttack + 3,
            MagicAttack = role.MagicAttack + 4,
            ResourceWorld = CharacterInstanceProfile.FromDefinition(role).ResourceWorld! with
            {
                ResourceZoneInitialCapacity = Math.Max(5, role.World!.ResourceZoneInitialCapacity),
                JarStocks = jarStocks,
            },
        };
        var weaponProfile = WeaponInstanceProfile.FromDefinition(weapon) with
        {
            Name = "Compiled weapon individual",
            TickModifier = weapon.TickModifier + 5,
        };
        var armor = pack.ArmorLibrary.First(item => item.PhysicalArmor > 0 && item.MagicArmor == 0);
        var armorProfile = ArmorInstanceProfile.FromDefinition(armor) with
        {
            PhysicalArmor = armor.PhysicalArmor + 7,
        };
        var session = AuthorityFixtures.CreatePreparation(pack, 481516UL);
        session.RegisterCharacterProfile(PlayerSide.Player0, "character-stock", role.Id, profile);
        session.RegisterWeaponProfile(PlayerSide.Player0, "weapon-stock", weapon, weaponProfile);
        session.RegisterArmorProfile(PlayerSide.Player0, "armor-stock", armor, armorProfile);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id, 0, weapon.Id, null,
            CharacterInstanceId: "character-stock",
            CurrentWeaponInstanceId: "weapon-stock",
            ArmorInstanceIds: ["armor-stock"])).Accepted);
        var preview = Assert.IsType<PreparationEffectiveAttributesView>(
            session.GetCurrentView().DraftSlots[0].EffectiveAttributes);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        var opponentRole = pack.Roles.First(item => item.WeaponCategories.Count > 0);
        var opponentWeapon = pack.Weapons.First(item => opponentRole.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, new PreparationSlotSelection(
            opponentRole.Id, 0, opponentWeapon.Id, null,
            CharacterInstanceId: "character-opponent",
            CurrentWeaponInstanceId: "weapon-opponent")).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compiled = session.Compile();
        Assert.True(compiled.Accepted, compiled.Reject.ToString());
        using var authority = compiled.Session!;
        var ownerView = authority.GetView(ViewerScope.Player0);
        var owner = ownerView.OwnUnits!.Single();
        var frozenUnit = Assert.Single(ownerView.Battle.Units, unit => unit.UnitId == owner.UnitId);
        Assert.NotNull(owner.Domain);
        Assert.Equal(preview.MaxHp, frozenUnit.MaxHp);
        Assert.Equal(preview.PhysicalAttack, frozenUnit.PhysicalAttack);
        Assert.Equal(preview.MagicAttack, frozenUnit.MagicAttack);
        Assert.Equal(preview.PhysicalArmor, frozenUnit.MaxPhysicalArmor);
        Assert.Equal(preview.MagicArmor, frozenUnit.MaxMagicArmor);
        Assert.Equal(preview.CurrentWeaponTickModifier, owner.CurrentWeapon!.TickModifier);
        Assert.Equal(preview.BaseTick + owner.CurrentWeapon.TickModifier, preview.EffectiveTickTarget);
        Assert.Equal(
            preview.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => item.BasisPoints),
            frozenUnit.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => item.BasisPoints));
        Assert.Equal(jarStocks.Length, owner.Domain!.JarCount);
        var resourceZone = Assert.Single(owner.Domain.World!.Zones, zone => zone.Zone == 0);
        Assert.Equal(
            pack.Shapes.Shapes.Select(shape => shape.Name).OrderBy(name => name, StringComparer.Ordinal),
            resourceZone.Jars.Select(jar => jar.Shape).OrderBy(name => name, StringComparer.Ordinal));
        Assert.Contains(resourceZone.Jars, jar => jar.Liquid == (int)LiquidKind.Empty);
        Assert.Contains(resourceZone.Jars, jar => jar.Liquid == (int)LiquidKind.Yin);
        Assert.Contains(resourceZone.Jars, jar => jar.Liquid == (int)LiquidKind.Yang);
    }

    [Fact]
    public void Preparation_rejections_are_structured_atomic_and_cover_slot_and_assignment_rules()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 7UL);
        var role = pack.Roles[0];
        var weapons = pack.Weapons.Where(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)).Take(2).ToArray();
        var valid = new PreparationSlotSelection(role.Id, 0, weapons[0].Id, weapons[1].Id, CharacterInstanceId: "char-1");

        Assert.Equal(PreparationRejectCode.UnknownRole, session.SetSlot(PlayerSide.Player0, 0, 0, valid with { RoleId = "missing" }).Reject);
        Assert.Equal(PreparationRejectCode.UnknownWeapon, session.SetSlot(PlayerSide.Player0, 0, 0, valid with { CurrentWeaponId = "missing" }).Reject);
        var disallowed = pack.Weapons.First(w => !role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        Assert.Equal(PreparationRejectCode.UnknownCharacter, session.SetSlot(PlayerSide.Player0, 0, 0, valid with { CharacterInstanceId = "" }).Reject);
        Assert.Equal(PreparationRejectCode.StaleRevision, session.SetSlot(PlayerSide.Player0, 99, 0, valid).Reject);
        Assert.Equal(PreparationRejectCode.NotCurrentSeat, session.SetSlot(PlayerSide.Player1, 0, 0, valid).Reject);
        Assert.Equal(PreparationRejectCode.InvalidSlot, session.SetSlot(PlayerSide.Player0, 0, 9, valid).Reject);

        var skill = session.GetSkillInventory(PlayerSide.Player0).Instances.First(s => s.Kind == SkillKind.Character);
        var wrongKindSkill = session.GetSkillInventory(PlayerSide.Player0).Instances.First(s => s.Kind == SkillKind.Weapon);
        Assert.Equal(
            PreparationRejectCode.SkillKindMismatch,
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { CharacterSkillInstanceIds = [wrongKindSkill.Id.Value] }).Reject);
        Assert.Equal(
            PreparationRejectCode.SkillNotFound,
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { CharacterSkillInstanceIds = ["missing-skill"] }).Reject);
        Assert.Equal(
            PreparationRejectCode.SkillSlotCapacityExceeded,
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { CharacterSkillInstanceIds = [skill.Id.Value, skill.Id.Value, skill.Id.Value] }).Reject);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, valid).Accepted);
        var otherRole = pack.Roles[1];
        var otherWeapon = pack.Weapons.First(w => otherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        Assert.Equal(
            PreparationRejectCode.DuplicateCharacter,
            session.SetSlot(PlayerSide.Player0, session.Revision, 1, new PreparationSlotSelection(otherRole.Id, 0, otherWeapon.Id, otherWeapon.Id, CharacterInstanceId: "char-1")).Reject);
        Assert.Equal(PreparationRejectCode.PositionUnassigned, session.Lock(PlayerSide.Player0, session.Revision).Reject);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.Equal(PreparationRejectCode.CellOutOfRange, session.SetPosition(PlayerSide.Player0, session.Revision, 0, 4).Reject);
        Assert.True(session.ClearSlot(PlayerSide.Player0, session.Revision, 0).Accepted);
        Assert.Equal(PreparationRejectCode.IncompleteRoster, session.Lock(PlayerSide.Player0, session.Revision).Reject);
        Assert.Equal(
            PreparationRejectCode.WeaponNotAllowed,
            session.SetSlot(
                PlayerSide.Player0,
                session.Revision,
                0,
                valid with { CurrentWeaponId = disallowed.Id }).Reject);
        Assert.Equal(
            PreparationRejectCode.WeaponNotAllowed,
            session.SetSlot(
                PlayerSide.Player0,
                session.Revision,
                0,
                valid with { ReserveWeaponId = disallowed.Id }).Reject);
    }

    [Fact]
    public void Saved_slot_selection_keeps_the_character_owned_armor_composition()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 41UL);
        var role = pack.Roles[0];
        var weapon = pack.Weapons.First(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var armors = pack.ArmorLibrary.Take(2).Select(armor => armor.Id).ToArray();
        Assert.Equal(2, armors.Length);
        var selection = new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            weapon.Id,
            CharacterInstanceId: "char-armored",
            CurrentWeaponInstanceId: "w-a",
            ReserveWeaponInstanceId: "w-b",
            ArmorIds: armors);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);

        var saved = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Equal(armors, saved.ArmorIds);
    }

    [Fact]
    public void Compile_builds_unit_defense_from_the_character_owned_armor_composition()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 43UL);
        var role = pack.Roles[0];
        var otherRole = pack.Roles[1];
        var weapon = pack.Weapons.First(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var otherWeapon = pack.Weapons.First(w => otherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        var armor = pack.ArmorLibrary.First(item => item.PhysicalArmor + item.MagicArmor > 0);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id, 0, weapon.Id, weapon.Id,
            CharacterInstanceId: "char-armored",
            CurrentWeaponInstanceId: "w-a",
            ReserveWeaponInstanceId: "w-b",
            ArmorIds: [armor.Id])).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, new PreparationSlotSelection(
            otherRole.Id, 0, otherWeapon.Id, otherWeapon.Id,
            CharacterInstanceId: "char-bare",
            CurrentWeaponInstanceId: "w-c",
            ReserveWeaponInstanceId: "w-d",
            ArmorIds: [])).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var units = compiled.GetView(ViewerScope.Spectator).Battle.Units;
        var armored = units.Single(unit => unit.UnitId == 1);
        var bare = units.Single(unit => unit.UnitId == 4);
        Assert.Equal(armor.PhysicalArmor, armored.PhysicalArmor);
        Assert.Equal(armor.MagicArmor, armored.MagicArmor);
        // Absence is legal: a character without armor fields zero pools and baseline resistance.
        Assert.Equal(0, bare.PhysicalArmor);
        Assert.Equal(0, bare.MagicArmor);
    }


    [Fact]
    public void Armor_profile_registration_enforces_global_instance_ownership_and_stable_definition()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 20261228UL);
        var armor = pack.ArmorLibrary[0];
        var otherArmor = pack.ArmorLibrary.First(item => item.Id != armor.Id);
        var profile = ArmorInstanceProfile.FromDefinition(armor) with { Name = "Original owner profile" };

        session.RegisterArmorProfile(PlayerSide.Player0, "armor:globally-owned", armor, profile);

        Assert.Throws<InvalidOperationException>(() =>
            session.RegisterArmorProfile(
                PlayerSide.Player1,
                "armor:globally-owned",
                armor,
                ArmorInstanceProfile.FromDefinition(armor)));

        Assert.Throws<ArgumentException>(() =>
            session.RegisterArmorProfile(
                PlayerSide.Player0,
                "armor:globally-owned",
                otherArmor,
                ArmorInstanceProfile.FromDefinition(otherArmor)));

        var updatedProfile = profile with { Name = "Updated profile" };
        session.RegisterArmorProfile(PlayerSide.Player0, "armor:globally-owned", armor, updatedProfile);
    }

    [Fact]
    public void Weapon_profile_registration_can_be_released_before_reusing_an_instance_identity()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 20261231UL);
        var original = pack.Weapons[0];
        var replacement = pack.Weapons.First(item => item.Id != original.Id);
        const string instanceId = "weapon:deleted-and-recreated";

        session.RegisterWeaponProfile(PlayerSide.Player0, instanceId, original, WeaponInstanceProfile.FromDefinition(original));
        Assert.True(session.UnregisterWeaponProfile(PlayerSide.Player0, instanceId));
        session.RegisterWeaponProfile(PlayerSide.Player0, instanceId, replacement, WeaponInstanceProfile.FromDefinition(replacement));
    }

    [Fact]
    public void Weapon_profile_registration_cannot_be_released_while_the_individual_is_equipped()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 20261232UL);
        var role = pack.Roles[0];
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        const string instanceId = "weapon:still-equipped";

        session.RegisterWeaponProfile(PlayerSide.Player0, instanceId, weapon, WeaponInstanceProfile.FromDefinition(weapon));
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id, 0, weapon.Id, null,
            CharacterInstanceId: "char-weapon-still-equipped",
            CurrentWeaponInstanceId: instanceId)).Accepted);

        Assert.Throws<InvalidOperationException>(() => session.UnregisterWeaponProfile(PlayerSide.Player0, instanceId));
    }

    [Fact]
    public void Armor_profile_registration_can_be_released_before_reusing_an_instance_identity()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 20261229UL);
        var original = pack.ArmorLibrary[0];
        var replacement = pack.ArmorLibrary.First(item => item.Id != original.Id);
        const string instanceId = "armor:deleted-and-recreated";

        session.RegisterArmorProfile(
            PlayerSide.Player0,
            instanceId,
            original,
            ArmorInstanceProfile.FromDefinition(original));

        Assert.True(session.UnregisterArmorProfile(PlayerSide.Player0, instanceId));

        // Deletion ends the old individual identity's lifetime; a newly created
        // inventory individual may reuse the textual ID with another definition.
        session.RegisterArmorProfile(
            PlayerSide.Player0,
            instanceId,
            replacement,
            ArmorInstanceProfile.FromDefinition(replacement));
    }

    [Fact]
    public void Armor_profile_registration_cannot_be_released_while_the_individual_is_equipped()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 20261230UL);
        var role = pack.Roles[0];
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var armor = pack.ArmorLibrary.First(item => item.PhysicalArmor + item.MagicArmor > 0);
        const string instanceId = "armor:still-equipped";

        session.RegisterArmorProfile(
            PlayerSide.Player0,
            instanceId,
            armor,
            ArmorInstanceProfile.FromDefinition(armor));
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id, 0, weapon.Id, weapon.Id,
            CharacterInstanceId: "char-armor-still-equipped",
            CurrentWeaponInstanceId: "weapon-armor-current",
            ReserveWeaponInstanceId: "weapon-armor-reserve",
            ArmorIds: [armor.Id],
            ArmorInstanceIds: [instanceId])).Accepted);

        Assert.Throws<InvalidOperationException>(() =>
            session.UnregisterArmorProfile(PlayerSide.Player0, instanceId));
    }

    [Fact]
    public void Compile_uses_registered_armor_individual_profile_instead_of_shared_template()
    {
        var pack = Pack.Value;
        var session = AuthorityFixtures.CreatePreparation(pack, 44UL);
        var role = pack.Roles[0];
        var otherRole = pack.Roles[1];
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var otherWeapon = pack.Weapons.First(item => otherRole.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var armor = pack.ArmorLibrary.First(item => item.PhysicalArmor + item.MagicArmor > 0);
        var instanceId = "armor-instance:profiled";
        var profile = ArmorInstanceProfile.FromDefinition(armor) with
        {
            Name = "Individually reinforced",
            PhysicalArmor = armor.PhysicalArmor > 0 ? armor.PhysicalArmor + 3 : 0,
            MagicArmor = armor.MagicArmor > 0 ? armor.MagicArmor + 3 : 0,
        };
        session.RegisterArmorProfile(PlayerSide.Player0, instanceId, armor, profile);

        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, new PreparationSlotSelection(
            role.Id, 0, weapon.Id, weapon.Id,
            CharacterInstanceId: "char-armor-profiled",
            CurrentWeaponInstanceId: "w-armor-profile-current",
            ReserveWeaponInstanceId: "w-armor-profile-reserve",
            ArmorIds: [armor.Id],
            ArmorInstanceIds: [instanceId])).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, new PreparationSlotSelection(
            otherRole.Id, 0, otherWeapon.Id, otherWeapon.Id,
            CharacterInstanceId: "char-armor-profile-bare",
            CurrentWeaponInstanceId: "w-armor-profile-bare-current",
            ReserveWeaponInstanceId: "w-armor-profile-bare-reserve",
            ArmorIds: [])).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 4).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var authority = compile.Session!;
        var armored = authority.GetView(ViewerScope.Spectator).Battle.Units.Single(item => item.UnitId == 1);
        Assert.Equal(profile.PhysicalArmor, armored.PhysicalArmor);
        Assert.Equal(profile.MagicArmor, armored.MagicArmor);
        Assert.Equal(armor.PhysicalArmor, ArmorInstanceProfile.FromDefinition(armor).PhysicalArmor);
        Assert.Equal(armor.MagicArmor, ArmorInstanceProfile.FromDefinition(armor).MagicArmor);
        Assert.NotEqual(armor.Name, profile.Name);
        var saved = session.GetSelection(PlayerSide.Player0, 0);
        Assert.Equal([instanceId], saved.ArmorInstanceIds);
        Assert.Equal([armor.Id], saved.ArmorIds);
    }

    [Fact]
    public void Replacing_and_removing_armor_recomputes_defense_from_character_base_without_accumulation()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.WeaponCategories.Count > 0);
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var physicalArmor = pack.ArmorLibrary.First(item => item.PhysicalArmor > 0 && item.MagicArmor == 0);
        var magicArmor = pack.ArmorLibrary.First(item => item.MagicArmor > 0);
        var baseResistances = Enumerable.Repeat(12000, 7).ToArray();
        var characterProfile = CharacterInstanceProfile.FromDefinition(role) with
        {
            PhysicalArmor = 11,
            MagicArmor = 13,
            ChannelResistanceBasisPoints = baseResistances,
        };
        var session = AuthorityFixtures.CreatePreparation(pack, 20261228UL);
        session.RegisterCharacterProfile(PlayerSide.Player0, "character-armor-swap", role.Id, characterProfile);

        PreparationSlotSelection Selection(IReadOnlyList<string> armorIds)
            => new(
                role.Id, 0, weapon.Id, null,
                CharacterInstanceId: "character-armor-swap",
                CurrentWeaponInstanceId: "weapon-armor-swap",
                ArmorIds: armorIds);

        PreparationEffectiveAttributesView Preview()
            => Assert.IsType<PreparationEffectiveAttributesView>(
                session.GetCurrentView().DraftSlots[0].EffectiveAttributes);

        var equippedPhysical = session.SetSlot(
            PlayerSide.Player0, session.Revision, 0, Selection([physicalArmor.Id]));
        Assert.True(equippedPhysical.Accepted, equippedPhysical.Reject.ToString());
        var physicalPreview = Preview();
        Assert.Equal(11 + physicalArmor.PhysicalArmor, physicalPreview.PhysicalArmor);
        Assert.Equal(13, physicalPreview.MagicArmor);
        var expectedPhysicalResistances = baseResistances.ToArray();
        foreach (var resistance in physicalArmor.ChannelResistances ?? [])
            expectedPhysicalResistances[(int)resistance.Channel] += resistance.BonusBasisPoints;
        Assert.Equal(
            expectedPhysicalResistances,
            physicalPreview.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => item.BasisPoints));

        var equippedMagic = session.SetSlot(
            PlayerSide.Player0, session.Revision, 0, Selection([magicArmor.Id]));
        Assert.True(equippedMagic.Accepted, equippedMagic.Reject.ToString());
        var magicPreview = Preview();
        Assert.Equal(11, magicPreview.PhysicalArmor);
        Assert.Equal(13 + magicArmor.MagicArmor, magicPreview.MagicArmor);
        var expectedMagicResistances = baseResistances.ToArray();
        foreach (var resistance in magicArmor.ChannelResistances ?? [])
            expectedMagicResistances[(int)resistance.Channel] += resistance.BonusBasisPoints;
        Assert.Equal(
            expectedMagicResistances,
            magicPreview.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => item.BasisPoints));

        var removedArmor = session.SetSlot(
            PlayerSide.Player0, session.Revision, 0, Selection([]));
        Assert.True(removedArmor.Accepted, removedArmor.Reject.ToString());
        var barePreview = Preview();
        Assert.Equal(11, barePreview.PhysicalArmor);
        Assert.Equal(13, barePreview.MagicArmor);
        Assert.Equal(
            baseResistances,
            barePreview.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => item.BasisPoints));

        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        var opponent = ChooseRoster(pack, PlayerSide.Player1)[0];
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, opponent).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, opponent.Cell).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var authority = compile.Session!;
        var compiledUnit = authority.GetView(ViewerScope.Spectator).Battle.Units.Single(item => item.UnitId == 1);
        Assert.Equal(11, compiledUnit.PhysicalArmor);
        Assert.Equal(13, compiledUnit.MagicArmor);
        Assert.Equal(
            baseResistances,
            compiledUnit.ChannelResistances.OrderBy(item => (int)item.Channel).Select(item => item.BasisPoints));
    }

    private static void ApplyRoster(PreparationSession session, PlayerSide seat, IReadOnlyList<PreparationSlotSelection> roster)
    {
        for (var i = 0; i < roster.Count; i++)
        {
            var result = session.SetSlot(seat, session.Revision, i, roster[i]);
            Assert.True(result.Accepted, $"slot {i}: {result.Reject}");
            var placed = session.SetPosition(seat, session.Revision, i, roster[i].Cell);
            Assert.True(placed.Accepted, $"formation slot {i}: {placed.Reject}");
        }
    }

    private static List<PreparationSlotSelection> ChooseRoster(ContentPackV2 pack, PlayerSide seat)
    {
        var usedRoles = new HashSet<string>(StringComparer.Ordinal);
        var roster = new List<PreparationSlotSelection>(3);
        var firstCell = seat == PlayerSide.Player0 ? 1 : 4;
        for (var slot = 0; slot < 3; slot++)
        {
            var chosen = pack.Roles
                .Where(role => !usedRoles.Contains(role.Id))
                .Select(role => new
                {
                    Role = role,
                    Weapons = pack.Weapons
                        .Where(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal))
                        .Take(2)
                        .ToList(),
                })
                .First(candidate => candidate.Weapons.Count == 2);
            usedRoles.Add(chosen.Role.Id);
            roster.Add(new PreparationSlotSelection(
                chosen.Role.Id,
                firstCell + slot,
                chosen.Weapons[0].Id,
                chosen.Weapons[1].Id,
                CharacterInstanceId: $"char-{(seat == PlayerSide.Player0 ? "p0" : "p1")}-{slot}"));
        }

        return roster;
    }

    private static ContentPackV2 LoadPack()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
            if (File.Exists(candidate))
            {
                var parsed = ContentPackV2Codec.Parse(File.ReadAllText(candidate));
                Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => $"{e.Code} {e.Path}")));
                return parsed.Document!;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate next/content/base.v2.json from " + AppContext.BaseDirectory);
    }

    [Fact]
    public void Preparation_session_freezes_mutable_content_inputs_at_creation()
    {
        var pack = Pack.Value;
        var role = pack.Roles.First(item => item.WeaponCategories.Count > 0);
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        var resistanceSource = Enumerable.Repeat(12_000, DamageChannelRules.MaxChannelCount).ToArray();
        var mutableRoles = pack.Roles
            .Select(item => item.Id == role.Id
                ? item with { ChannelResistanceBasisPoints = resistanceSource }
                : item)
            .ToList();
        var mutablePack = pack with
        {
            Pack = pack.Pack with { Roles = mutableRoles },
        };
        var sourceHash = ContentPackV2Codec.ComputeHash(mutablePack);
        var session = AuthorityFixtures.CreatePreparation(mutablePack, 481516UL);

        // Mutate both a nested source array and the caller-owned top-level list
        // after the preparation session has captured its snapshot.
        resistanceSource[0] = 30_000;
        var roleIndex = mutableRoles.FindIndex(item => item.Id == role.Id);
        mutableRoles[roleIndex] = mutableRoles[roleIndex] with { PhysicalArmor = 999 };

        Assert.Equal(sourceHash, session.ContentHash);
        var saved = session.SetSlot(
            PlayerSide.Player0,
            session.Revision,
            0,
            new PreparationSlotSelection(
                role.Id,
                0,
                weapon.Id,
                null,
                CharacterInstanceId: "character-content-snapshot",
                CurrentWeaponInstanceId: "weapon-content-snapshot",
                ArmorIds: []));
        Assert.True(saved.Accepted, saved.Reject.ToString());

        var preview = Assert.IsType<PreparationEffectiveAttributesView>(
            session.GetCurrentView().DraftSlots[0].EffectiveAttributes);
        Assert.Equal(role.PhysicalArmor, preview.PhysicalArmor);
        Assert.Equal(
            12_000,
            preview.ChannelResistances.Single(item => (int)item.Channel == 0).BasisPoints);
    }

}
