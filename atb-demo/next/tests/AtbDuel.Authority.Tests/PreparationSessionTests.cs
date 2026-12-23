using System.Text.Json;
using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

public sealed class PreparationSessionTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Fact]
    public void Different_owned_character_instances_can_share_the_same_role_template()
    {
        var pack = Pack.Value;
        var candidate = pack.Roles
            .Select(role => new
            {
                Role = role,
                Weapons = pack.Weapons
                    .Where(weapon => role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal))
                    .Take(4)
                    .ToArray(),
            })
            .FirstOrDefault(item => item.Weapons.Length == 4);
        Assert.NotNull(candidate);

        var session = PreparationSession.Create(pack, 8080UL);
        var first = new PreparationSlotSelection(
            candidate!.Role.Id,
            0,
            candidate.Weapons[0].Id,
            candidate.Weapons[1].Id,
            CharacterInstanceId: "char-owned-first");
        var second = new PreparationSlotSelection(
            candidate.Role.Id,
            0,
            candidate.Weapons[2].Id,
            candidate.Weapons[3].Id,
            CharacterInstanceId: "char-owned-second");

        Assert.True(session.SetSlot(PlayerSide.Player0, 0, 0, first).Accepted);
        Assert.True(session.SetSlot(PlayerSide.Player0, 1, 1, second).Accepted);
        var slots = session.GetCurrentView().DraftSlots;
        Assert.Equal(candidate.Role.Id, slots[0].RoleId);
        Assert.Equal(candidate.Role.Id, slots[1].RoleId);
        Assert.Equal("char-owned-first", slots[0].CharacterInstanceId);
        Assert.Equal("char-owned-second", slots[1].CharacterInstanceId);
        Assert.NotEqual(slots[0].RoleInstanceId, slots[1].RoleInstanceId);
    }

    [Fact]
    public void Drafts_are_seat_private_reveal_omits_reserves_and_ordinary_begin_starts_compiled_session()
    {
        var pack = Pack.Value;
        var session = PreparationSession.Create(pack, 424242UL);
        var initial = session.GetCurrentView();
        Assert.Equal(PreparationStage.PreparingPlayer0, initial.Stage);
        Assert.Equal(PlayerSide.Player0, initial.ActingSeat);
        Assert.False(initial.Player0Locked);
        Assert.False(initial.Player1Locked);
        Assert.Equal(3, initial.DraftSlots.Count);
        Assert.All(initial.DraftSlots, slot => Assert.Null(slot.RoleId));
        Assert.Empty(initial.RevealedSlots);
        Assert.False(initial.CanStartBattle);
        Assert.Throws<InvalidOperationException>(() => session.GetView(PlayerSide.Player1));
        Assert.Equal(PreparationRejectCode.NotReady, session.Compile().Reject);
        Assert.Equal(PreparationStage.PreparingPlayer0, session.Stage);

        var p0 = ChooseRoster(pack, PlayerSide.Player0);
        ApplyRoster(session, PlayerSide.Player0, p0);
        var p0Draft = session.GetCurrentView();
        Assert.Equal(p0[0].ReserveWeaponId, p0Draft.DraftSlots[0].ReserveWeaponId);
        var p0DraftJson = JsonSerializer.Serialize(p0Draft);
        Assert.Contains(p0[0].ReserveWeaponId, p0DraftJson, StringComparison.Ordinal);
        var revisionBeforeLock = session.Revision;
        var lockedP0 = session.Lock(PlayerSide.Player0, session.Revision);
        Assert.True(lockedP0.Accepted);
        Assert.Equal(revisionBeforeLock + 1, session.Revision);
        Assert.Equal(PreparationStage.PreparingPlayer1, session.Stage);
        Assert.Throws<InvalidOperationException>(() => session.GetView(PlayerSide.Player0));

        var p1View = session.GetView(PlayerSide.Player1);
        Assert.Equal(PlayerSide.Player1, p1View.ActingSeat);
        Assert.True(p1View.Player0Locked);
        Assert.False(p1View.Player1Locked);
        Assert.All(p1View.DraftSlots, slot => Assert.Null(slot.RoleId));
        Assert.Empty(p1View.RevealedSlots);

        var p1 = ChooseRoster(pack, PlayerSide.Player1);
        ApplyRoster(session, PlayerSide.Player1, p1);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);
        Assert.Equal(PreparationStage.Revealed, session.Stage);
        Assert.Equal(
            PreparationRejectCode.RosterLocked,
            session.SetSlot(PlayerSide.Player0, session.Revision, 0, p0[0]).Reject);
        Assert.Equal(
            PreparationRejectCode.RosterLocked,
            session.ClearSlot(PlayerSide.Player0, session.Revision, 0).Reject);
        Assert.Equal(PreparationRejectCode.RosterLocked, session.Lock(PlayerSide.Player0, session.Revision).Reject);

        var revealed0 = session.GetView(PlayerSide.Player0);
        var revealed1 = session.GetView(PlayerSide.Player1);
        Assert.Equal(JsonSerializer.Serialize(revealed0), JsonSerializer.Serialize(revealed1));
        Assert.Empty(revealed0.DraftSlots);
        Assert.Equal(6, revealed0.RevealedSlots.Count);
        Assert.All(revealed0.RevealedSlots, slot => Assert.InRange(slot.Cell, 1, 6));
        Assert.All(revealed0.RevealedSlots, slot => Assert.NotEmpty(slot.CurrentWeaponId));
        Assert.True(revealed0.CanStartBattle);
        var revealedJson = JsonSerializer.Serialize(revealed0);
        Assert.DoesNotContain("ReserveWeapon", revealedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("reserveWeapon", revealedJson, StringComparison.Ordinal);

        var revealedRevision = session.Revision;
        var compile = session.Compile();
        Assert.True(compile.Accepted);
        Assert.Equal(PreparationRejectCode.None, compile.Reject);
        Assert.Equal(revealedRevision + 1, session.Revision);
        Assert.Equal(PreparationStage.Consumed, session.Stage);
        Assert.NotNull(compile.Session);
        using var compiled = compile.Session!;

        Assert.Equal(PreparationRejectCode.AlreadyConsumed, session.Compile().Reject);
        Assert.Equal(PreparationRejectCode.AlreadyConsumed, session.Lock(PlayerSide.Player0, session.Revision).Reject);
        Assert.Equal(
            PreparationRejectCode.AlreadyConsumed,
            session.SetSlot(PlayerSide.Player0, session.Revision, 0, p0[0]).Reject);
        Assert.False(session.GetCurrentView().CanStartBattle);

        // Compilation creates a real Setup session: it has not auto-started, and only an ordinary
        // BeginBattle intent moves the same AuthoritySession into an active battle.
        Assert.Equal(AuthoritySessionStatus.Setup, compiled.Status);
        Assert.Equal(MatchPhase.Setup, compiled.GetView(ViewerScope.Player0).Battle.Phase);
        Assert.Equal(0, compiled.Revision);
        Assert.Equal(6, compiled.GetView(ViewerScope.Player0).Battle.Units.Count);
        Assert.NotNull(compiled.GetControllerBinding(PlayerSide.Player0));
        Assert.NotNull(compiled.GetControllerBinding(PlayerSide.Player1));
        Assert.IsType<LocalHumanController>(compiled.GetControllerBinding(PlayerSide.Player0)!.Controller);
        Assert.IsType<LocalHumanController>(compiled.GetControllerBinding(PlayerSide.Player1)!.Controller);

        var owner0 = compiled.GetView(ViewerScope.Player0);
        Assert.Equal(3, owner0.OwnUnits!.Count);
        for (var i = 0; i < 3; i++)
        {
            var unitId = i + 1;
            var chosen = p0[i];
            var unit = owner0.Battle.Units.Single(u => u.UnitId == unitId);
            Assert.Equal(chosen.Cell, unit.Cell);
            Assert.Equal(chosen.CurrentWeaponId, unit.CurrentWeaponId);
            var role = pack.Roles.Single(r => r.Id == chosen.RoleId);
            Assert.Equal(role.MaxHp, unit.MaxHp);
            Assert.Equal(unit.MaxHp, unit.Hp);
            var own = owner0.OwnUnits!.Single(u => u.UnitId == unitId);
            Assert.Equal(chosen.ReserveWeaponId, own.ReserveWeaponId);
            Assert.Equal(0, own.Domain.JarCount);
            var world = pack.Roles.Single(r => r.Id == chosen.RoleId).World;
            Assert.Equal(
                role.Defaults!.ProducerIds.Append(world.Workbench.DefinitionId).Append(world.Order.DefinitionId).Order(),
                own.Domain.Modules.Select(m => m.DefinitionId).Order());
        }

        var owner1 = compiled.GetView(ViewerScope.Player1);
        Assert.Equal(3, owner1.OwnUnits!.Count);
        for (var i = 0; i < 3; i++)
        {
            var chosen = p1[i];
            var unitId = 4 + i;
            var unit = owner1.Battle.Units.Single(u => u.UnitId == unitId);
            Assert.Equal(chosen.Cell, unit.Cell);
            Assert.Equal(chosen.CurrentWeaponId, unit.CurrentWeaponId);
            Assert.Equal(chosen.ReserveWeaponId, owner1.OwnUnits!.Single(u => u.UnitId == unitId).ReserveWeaponId);
            var role = pack.Roles.Single(r => r.Id == chosen.RoleId);
            var world = role.World;
            Assert.Equal(
                role.Defaults!.ProducerIds.Append(world.Workbench.DefinitionId).Append(world.Order.DefinitionId).Order(),
                owner1.OwnUnits!.Single(u => u.UnitId == unitId).Domain.Modules.Select(m => m.DefinitionId).Order());
        }

        Assert.Null(compiled.GetView(ViewerScope.Spectator).OwnUnits);

        var begin = compiled.SubmitIntent(
            PlayerSide.Player0,
            AuthorityFixtures.Intent(compiled, PlayerSide.Player0, IntentKind.BeginBattle, "s1c-begin"));
        Assert.True(begin.Accepted, $"{begin.Reject}/{begin.ActionReject?.Code}");
        Assert.Equal(AuthoritySessionStatus.Active, compiled.Status);
        Assert.Equal(MatchPhase.Battle, compiled.GetView(ViewerScope.Player0).Battle.Phase);
    }

    [Fact]
    public void Preparation_rejections_are_structured_atomic_and_cover_cross_slot_rules()
    {
        var pack = Pack.Value;
        var session = PreparationSession.Create(pack, 7UL);
        var roster = ChooseRoster(pack, PlayerSide.Player0);
        var valid = roster[0];
        var role = pack.Roles.Single(r => r.Id == valid.RoleId);
        var unusedAllowed = pack.Weapons
            .Where(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)
                        && w.Id != valid.CurrentWeaponId && w.Id != valid.ReserveWeaponId)
            .Take(2)
            .ToList();
        Assert.Equal(2, unusedAllowed.Count);
        var otherCell = Enumerable.Range(1, 3).First(cell => cell != valid.Cell);

        void Expect(PreparationCommandResult result, PreparationRejectCode code, long revision)
        {
            Assert.False(result.Accepted);
            Assert.Equal(code, result.Reject);
            Assert.Equal(revision, result.Revision);
            Assert.Equal(revision, session.Revision);
        }

        Expect(session.SetSlot(PlayerSide.Player1, 0, 0, valid), PreparationRejectCode.NotCurrentSeat, 0);
        Expect(session.SetSlot(PlayerSide.Player0, 99, 0, valid), PreparationRejectCode.StaleRevision, 0);
        Expect(session.SetSlot(PlayerSide.Player0, 0, -1, valid), PreparationRejectCode.InvalidSlot, 0);
        Expect(session.SetSlot(PlayerSide.Player0, 0, 3, valid), PreparationRejectCode.InvalidSlot, 0);
        Expect(
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { RoleId = "role-missing" }),
            PreparationRejectCode.UnknownRole,
            0);
        Expect(
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { CurrentWeaponId = "weapon-missing" }),
            PreparationRejectCode.UnknownWeapon,
            0);
        Expect(
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { ReserveWeaponId = "weapon-missing" }),
            PreparationRejectCode.UnknownWeapon,
            0);
        Expect(
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { ReserveWeaponId = valid.CurrentWeaponId }),
            PreparationRejectCode.DuplicateWeapon,
            0);
        var disallowed = pack.Weapons.First(w => !role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal));
        Expect(
            session.SetSlot(PlayerSide.Player0, 0, 0, valid with { CurrentWeaponId = disallowed.Id }),
            PreparationRejectCode.WeaponNotAllowed,
            0);
        Expect(session.ClearSlot(PlayerSide.Player0, 0, 5), PreparationRejectCode.InvalidSlot, 0);
        Expect(session.Lock(PlayerSide.Player0, 0), PreparationRejectCode.IncompleteRoster, 0);

        var accepted = session.SetSlot(PlayerSide.Player0, 0, 0, valid);
        Assert.True(accepted.Accepted);
        Assert.Equal(1, accepted.Revision);
        Assert.Equal(1, session.Revision);
        Assert.Null(session.GetCurrentView().DraftSlots[0].Cell);
        Expect(session.Lock(PlayerSide.Player0, 1), PreparationRejectCode.PositionUnassigned, 1);

        var currentWeapon = pack.Weapons.Single(w => w.Id == valid.CurrentWeaponId);
        var sharingRole = pack.Roles
            .Where(r => r.Id != role.Id && r.WeaponCategories.Contains(currentWeapon.Category, StringComparer.Ordinal))
            .Select(r => new
            {
                Role = r,
                Reserve = pack.Weapons.FirstOrDefault(w =>
                    w.Id != currentWeapon.Id
                    && r.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)),
            })
            .FirstOrDefault(candidate => candidate.Reserve is not null);
        Assert.NotNull(sharingRole);
        Expect(
            session.SetSlot(
                PlayerSide.Player0,
                1,
                1,
                valid with
                {
                    RoleId = sharingRole!.Role.Id,
                    Cell = otherCell,
                    CurrentWeaponId = currentWeapon.Id,
                    ReserveWeaponId = sharingRole.Reserve!.Id,
                }),
            PreparationRejectCode.DuplicateWeapon,
            1);
        var firstCharacterId = session.GetCurrentView().DraftSlots[0].CharacterInstanceId;
        Expect(
            session.SetSlot(
                PlayerSide.Player0,
                1,
                1,
                valid with
                {
                    CharacterInstanceId = firstCharacterId,
                    Cell = otherCell,
                    CurrentWeaponId = unusedAllowed[0].Id,
                    ReserveWeaponId = unusedAllowed[1].Id,
                }),
            PreparationRejectCode.DuplicateCharacter,
            1);

        PreparationSlotSelection? occupiedAttempt = null;
        foreach (var otherRole in pack.Roles.Where(r => r.Id != role.Id))
        {
            var pair = pack.Weapons
                .Where(w => otherRole.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)
                            && w.Id != valid.CurrentWeaponId && w.Id != valid.ReserveWeaponId)
                .Take(2)
                .ToList();
            if (pair.Count == 2)
            {
                occupiedAttempt = new PreparationSlotSelection(otherRole.Id, valid.Cell, pair[0].Id, pair[1].Id);
                break;
            }
        }

        Assert.NotNull(occupiedAttempt);
        var addedCharacter = session.SetSlot(PlayerSide.Player0, 1, 1, occupiedAttempt!);
        Assert.True(addedCharacter.Accepted);
        Assert.Equal(2, addedCharacter.Revision);
        Assert.Null(session.GetCurrentView().DraftSlots[1].Cell);

        // The character team is built first. Formation then assigns empty cells independently.
        var placedFirst = session.SetPosition(PlayerSide.Player0, 2, 0, valid.Cell);
        Assert.True(placedFirst.Accepted);
        Assert.Equal(3, placedFirst.Revision);
        Expect(session.SetPosition(PlayerSide.Player0, 3, 1, valid.Cell), PreparationRejectCode.CellOccupied, 3);
        var placedSecond = session.SetPosition(PlayerSide.Player0, 3, 1, otherCell);
        Assert.True(placedSecond.Accepted);
        Assert.Equal(4, placedSecond.Revision);

        // Moving an already placed character onto an occupied cell swaps positions atomically.
        var swapped = session.SetPosition(PlayerSide.Player0, 4, 1, valid.Cell);
        Assert.True(swapped.Accepted);
        Assert.Equal(5, swapped.Revision);
        var formation = session.GetCurrentView().DraftSlots;
        Assert.Equal(otherCell, formation[0].Cell);
        Assert.Equal(valid.Cell, formation[1].Cell);
        Assert.Equal(occupiedAttempt!.RoleId, formation[1].RoleId);
        Assert.Equal(occupiedAttempt.CurrentWeaponId, formation[1].CurrentWeaponId);

        Expect(session.SetPosition(PlayerSide.Player0, 5, 1, 4), PreparationRejectCode.CellOutOfRange, 5);
        Expect(session.SetPosition(PlayerSide.Player0, 5, 1, 7), PreparationRejectCode.CellOutOfRange, 5);

        var cleared = session.ClearSlot(PlayerSide.Player0, 5, 0);
        Assert.True(cleared.Accepted);
        Assert.Equal(6, cleared.Revision);
        Assert.Null(session.GetCurrentView().DraftSlots[0].RoleId);
        Expect(session.SetSlot(PlayerSide.Player0, 5, 0, valid), PreparationRejectCode.StaleRevision, 6);
        Expect(session.Lock(PlayerSide.Player0, 5), PreparationRejectCode.StaleRevision, 6);
        var clearedSecond = session.ClearSlot(PlayerSide.Player0, 6, 1);
        Assert.True(clearedSecond.Accepted);
        Assert.Equal(7, clearedSecond.Revision);
        Expect(session.Lock(PlayerSide.Player0, 7), PreparationRejectCode.IncompleteRoster, 7);

        ApplyRoster(session, PlayerSide.Player0, roster);
        var locked = session.Lock(PlayerSide.Player0, session.Revision);
        Assert.True(locked.Accepted);
        Assert.Equal(PreparationStage.PreparingPlayer1, session.Stage);
        var revision = session.Revision;
        Expect(session.SetSlot(PlayerSide.Player0, revision, 0, valid), PreparationRejectCode.NotCurrentSeat, revision);
        Expect(session.ClearSlot(PlayerSide.Player0, revision, 0), PreparationRejectCode.NotCurrentSeat, revision);
        Expect(session.Lock(PlayerSide.Player0, revision), PreparationRejectCode.NotCurrentSeat, revision);
    }

    [Fact]
    public void Public_skill_inventory_creates_distinct_instances_and_persists_slot_and_order_plan_references()
    {
        var pack = Pack.Value;
        var session = PreparationSession.Create(pack, 17UL);
        var view = session.GetCurrentView();
        var inventory = view.SkillInventory!;
        Assert.NotEmpty(inventory);
        Assert.Equal(pack.Skills.Sum(skill => skill.InventoryCopies), inventory.Count);
        Assert.All(inventory, item => Assert.Contains(":copy:", item.InstanceId, StringComparison.Ordinal));

        var role = pack.Roles.First(candidate => candidate.WeaponCategories.Count > 0);
        var pair = pack.Weapons
            .Where(weapon => role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal))
            .Take(2)
            .ToArray();
        Assert.Equal(2, pair.Length);
        var currentDefinitionId = Assert.Single(pair[0].DefaultSkillIds!);
        var reserveDefinitionId = Assert.Single(pair[1].DefaultSkillIds!);
        var currentSkill = inventory.Single(item =>
            item.DefinitionId == currentDefinitionId && item.InstanceId.EndsWith(":copy:1", StringComparison.Ordinal));
        var reserveSkill = inventory.Single(item =>
            item.DefinitionId == reserveDefinitionId && item.InstanceId.EndsWith(":copy:2", StringComparison.Ordinal));
        var characterSkill = inventory.First(item => item.Kind == SkillKind.Character
            && item.InstanceId.EndsWith(":copy:1", StringComparison.Ordinal));

        var configuredPlans = inventory
            .SelectMany(skill => skill.OrderPlans.Select(plan =>
                new PreparationSkillOrderPlanSelection(skill.InstanceId, plan.Id, plan.OrderDefinitionId, plan.Difficulty)))
            .ToList();
        var removedPlan = configuredPlans.FirstOrDefault(plan => plan.SkillInstanceId == currentSkill.InstanceId);
        if (removedPlan is not null)
            configuredPlans.Remove(removedPlan);

        var selection = new PreparationSlotSelection(
            role.Id,
            1,
            pair[0].Id,
            pair[1].Id,
            CharacterSkillInstanceIds: [characterSkill.InstanceId],
            CurrentWeaponSkillInstanceIds: [currentSkill.InstanceId],
            ReserveWeaponSkillInstanceIds: [reserveSkill.InstanceId],
            SkillOrderPlans: configuredPlans);
        var saved = session.SetSlot(PlayerSide.Player0, session.Revision, 0, selection);

        Assert.True(saved.Accepted, saved.Reject.ToString());
        var persisted = session.GetCurrentView();
        var draft = persisted.DraftSlots[0];
        Assert.Equal([currentSkill.InstanceId], draft.CurrentWeaponSkillInstanceIds);
        Assert.Equal([reserveSkill.InstanceId], draft.ReserveWeaponSkillInstanceIds);
        var persistedInventory = persisted.SkillInventory!;
        var persistedSkill = persistedInventory.Single(item => item.InstanceId == currentSkill.InstanceId);
        Assert.DoesNotContain(persistedSkill.OrderPlans, plan => plan.Id == removedPlan?.PlanId);
        Assert.Contains(persistedInventory, item => item.InstanceId == currentSkill.InstanceId);
        Assert.Contains(persistedInventory, item => item.InstanceId == reserveSkill.InstanceId);

        var duplicate = session.SetSlot(
            PlayerSide.Player0,
            session.Revision,
            0,
            selection with
            {
                CurrentWeaponSkillInstanceIds = [currentSkill.InstanceId],
                ReserveWeaponSkillInstanceIds = [currentSkill.InstanceId],
            });
        Assert.False(duplicate.Accepted);
        Assert.Equal(PreparationRejectCode.SkillAlreadyInstalled, duplicate.Reject);
        Assert.Equal(saved.Revision, session.Revision);

        var usedRoleIds = new HashSet<string>(StringComparer.Ordinal) { role.Id };
        var usedWeaponIds = new HashSet<string>(StringComparer.Ordinal) { pair[0].Id, pair[1].Id };
        for (var slotIndex = 1; slotIndex < 3; slotIndex++)
        {
            var nextRole = pack.Roles
                .Where(candidate => !usedRoleIds.Contains(candidate.Id))
                .Select(candidate => new
                {
                    Role = candidate,
                    Weapons = pack.Weapons
                        .Where(weapon => candidate.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal)
                            && !usedWeaponIds.Contains(weapon.Id))
                        .Take(2)
                        .ToArray(),
                })
                .First(candidate => candidate.Weapons.Length == 2);
            var fillSelection = new PreparationSlotSelection(
                nextRole.Role.Id,
                slotIndex + 1,
                nextRole.Weapons[0].Id,
                nextRole.Weapons[1].Id);
            var fill = session.SetSlot(PlayerSide.Player0, session.Revision, slotIndex, fillSelection);
            Assert.True(fill.Accepted, fill.Reject.ToString());
            usedRoleIds.Add(nextRole.Role.Id);
            foreach (var weapon in nextRole.Weapons) usedWeaponIds.Add(weapon.Id);
        }
        for (var slotIndex = 0; slotIndex < 3; slotIndex++)
        {
            var placed = session.SetPosition(PlayerSide.Player0, session.Revision, slotIndex, slotIndex + 1);
            Assert.True(placed.Accepted, placed.Reject.ToString());
        }
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        var player1Roster = ChooseRoster(pack, PlayerSide.Player1);
        ApplyRoster(session, PlayerSide.Player1, player1Roster);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var owner = compiled.GetView(ViewerScope.Player0).OwnUnits!.Single(unit => unit.UnitId == 1);
        Assert.Equal(characterSkill.InstanceId, owner.CharacterSkillSlots.Single().InstalledSkillId);
        Assert.Equal(currentSkill.InstanceId, owner.CurrentWeaponSkillSlots.Single().InstalledSkillId);
        Assert.Equal(reserveSkill.InstanceId, owner.ReserveWeaponSkillSlots.Single().InstalledSkillId);
        Assert.Equal(characterSkill.InstanceId, Assert.Single(owner.CharacterSkills).Id);
        Assert.Equal(currentSkill.InstanceId, Assert.Single(owner.CurrentWeaponSkills).Id);
        Assert.Equal(reserveSkill.InstanceId, Assert.Single(owner.ReserveWeaponSkills).Id);
    }

    private static void ApplyRoster(
        PreparationSession session,
        PlayerSide seat,
        IReadOnlyList<PreparationSlotSelection> roster)
    {
        for (var i = 0; i < roster.Count; i++)
        {
            var result = session.SetSlot(seat, session.Revision, i, roster[i]);
            Assert.True(result.Accepted, $"slot {i}: {result.Reject}");
            Assert.Null(session.GetCurrentView().DraftSlots[i].Cell);
            var placed = session.SetPosition(seat, session.Revision, i, roster[i].Cell);
            Assert.True(placed.Accepted, $"formation slot {i}: {placed.Reject}");
        }
    }

    private static List<PreparationSlotSelection> ChooseRoster(ContentPackV2 pack, PlayerSide seat)
    {
        var usedRoles = new HashSet<string>(StringComparer.Ordinal);
        var usedWeapons = new HashSet<string>(StringComparer.Ordinal);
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
                        .Where(w => role.WeaponCategories.Contains(w.Category, StringComparer.Ordinal)
                                    && !usedWeapons.Contains(w.Id))
                        .Take(2)
                        .ToList(),
                })
                .FirstOrDefault(candidate => candidate.Weapons.Count == 2);
            Assert.NotNull(chosen);
            usedRoles.Add(chosen!.Role.Id);
            usedWeapons.Add(chosen.Weapons[0].Id);
            usedWeapons.Add(chosen.Weapons[1].Id);
            roster.Add(new PreparationSlotSelection(
                chosen.Role.Id,
                firstCell + slot,
                chosen.Weapons[0].Id,
                chosen.Weapons[1].Id));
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
}
