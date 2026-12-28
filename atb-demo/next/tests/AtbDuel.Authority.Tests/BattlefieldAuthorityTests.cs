using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// Environment concept: battlefield. Replacing the concept (duel 1v1, asymmetric seats, custom
/// home cells) reshapes preparation, compilation and the running match without touching flow.
/// </summary>
public sealed class BattlefieldAuthorityTests
{
    private static readonly Lazy<ContentPackV2> Pack = new(LoadPack);

    [Fact]
    public void Duel_battlefield_prepares_compiles_and_runs_with_one_seat_per_side()
    {
        var pack = Pack.Value;
        var duel = BattlefieldDefinition.Duel();
        var session = AuthorityFixtures.CreatePreparation(pack, 601UL, duel);
        var initial = session.GetCurrentView();
        Assert.Equal(1, initial.MaxUnitsPerSide);
        Assert.Equal("duel-1v1", initial.Battlefield.Id);
        Assert.Equal(2, initial.Battlefield.Positions.Count);
        Assert.Single(initial.DraftSlots);

        var p0Role = pack.Roles[0];
        var p0 = Slot(pack, p0Role, "char-duel-0", "w-duel-0");
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, p0).Accepted);
        Assert.Equal(
            PreparationRejectCode.InvalidSlot,
            session.SetSlot(PlayerSide.Player0, session.Revision, 1, p0 with { CharacterInstanceId = "char-duel-x" }).Reject);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.Equal(
            PreparationRejectCode.CellOutOfRange,
            session.SetPosition(PlayerSide.Player0, session.Revision, 0, 2).Reject);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        var p1Role = pack.Roles[1];
        var p1 = Slot(pack, p1Role, "char-duel-1", "w-duel-1");
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, p1).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 2).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var spectator = compiled.GetView(ViewerScope.Spectator);
        Assert.Equal([1, 2], spectator.Battle.Units.Select(unit => unit.UnitId).ToArray());
        Assert.Equal(["P0-1", "P1-1"], spectator.Battle.Positions.Select(position => position.Id).ToArray());
        Assert.Equal([1, 2], spectator.Battle.Positions.Select(position => position.Cell).ToArray());
        Assert.All(spectator.Battle.Positions, position => Assert.Empty(position.AdjacentPositionIds));

        AuthorityFixtures.Begin(compiled);
        for (var i = 0; i < 50 && compiled.GetView(ViewerScope.Spectator).Battle.PendingUnitId is null; i++)
        {
            AuthorityFixtures.Advance(compiled);
        }

        Assert.NotNull(compiled.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
    }

    [Fact]
    public void Asymmetric_battlefield_accepts_different_seat_counts_and_home_cells_per_side()
    {
        var pack = Pack.Value;
        var field = new BattlefieldDefinition(
            "asymmetric-2v1",
            [
                new BattlefieldPositionDefinition("A1", BattlefieldSide.Player0, 1, 1, ["A2"]),
                new BattlefieldPositionDefinition("A2", BattlefieldSide.Player0, 2, 2, ["A1"]),
                new BattlefieldPositionDefinition("B1", BattlefieldSide.Player1, 1, 9, []),
            ],
            new Dictionary<BattlefieldSide, IReadOnlyList<string>>
            {
                [BattlefieldSide.Player0] = ["A2", "A1"],
                [BattlefieldSide.Player1] = ["B1"],
            });
        var session = AuthorityFixtures.CreatePreparation(pack, 602UL, field);
        var initial = session.GetCurrentView();
        Assert.Equal(2, initial.MaxUnitsPerSide);
        Assert.Equal(2, initial.DraftSlots.Count);
        Assert.Equal("asymmetric-2v1", initial.Battlefield.Id);
        Assert.Equal([1, 2, 9], initial.Battlefield.Positions.Select(position => position.Cell).ToArray());
        Assert.Equal([BattlefieldSide.Player0, BattlefieldSide.Player1],
            initial.Battlefield.Positions.Select(position => position.Side).Distinct().ToArray());

        var first = Slot(pack, pack.Roles[0], "char-a1", "w-a1");
        var second = Slot(pack, pack.Roles[2], "char-a2", "w-a2");
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 0, first).Accepted);
        Assert.True(session.SetSlot(PlayerSide.Player0, session.Revision, 1, second).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 0, 1).Accepted);
        Assert.True(session.SetPosition(PlayerSide.Player0, session.Revision, 1, 2).Accepted);
        Assert.Equal(
            PreparationRejectCode.CellOutOfRange,
            session.SetPosition(PlayerSide.Player0, session.Revision, 1, 9).Reject);
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);

        var p1View = session.GetCurrentView();
        Assert.Single(p1View.DraftSlots);
        var third = Slot(pack, pack.Roles[1], "char-b1", "w-b1");
        Assert.Equal(
            PreparationRejectCode.InvalidSlot,
            session.SetSlot(PlayerSide.Player1, session.Revision, 1, third with { CharacterInstanceId = "char-b2" }).Reject);
        Assert.True(session.SetSlot(PlayerSide.Player1, session.Revision, 0, third).Accepted);
        Assert.Equal(
            PreparationRejectCode.CellOutOfRange,
            session.SetPosition(PlayerSide.Player1, session.Revision, 0, 2).Reject);
        Assert.True(session.SetPosition(PlayerSide.Player1, session.Revision, 0, 9).Accepted);
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var compile = session.Compile();
        Assert.True(compile.Accepted, compile.Reject.ToString());
        using var compiled = compile.Session!;
        var battle = compiled.GetView(ViewerScope.Spectator).Battle;
        // Unit ids come from the concept's seat capacity: seat 0 owns 1..2, seat 1 continues at 3.
        Assert.Equal([1, 2, 3], battle.Units.Select(unit => unit.UnitId).ToArray());
        Assert.Equal(["A1", "A2", "B1"], battle.Positions.Select(position => position.Id).ToArray());
        Assert.Equal([1, 2, 9], battle.Positions.Select(position => position.Cell).ToArray());
        Assert.Equal(9, battle.Units.Single(unit => unit.UnitId == 3).Cell);
    }

    [Fact]
    public void Authority_setup_runs_on_an_injected_battlefield_concept()
    {
        var duel = BattlefieldDefinition.Duel();
        var units = new[]
        {
            AuthorityFixtures.Unit(1, PlayerSide.Player0, 1, baseTick: 1, maxHp: 4),
            AuthorityFixtures.Unit(2, PlayerSide.Player1, 2, baseTick: 50, maxHp: 4),
        };
        using var session = AuthorityFixtures.CreateSession(new AuthoritySetup
        {
            Seed = 9,
            Units = units,
            Battlefield = duel,
            Skills = new Dictionary<string, SkillDefinition>
            {
                [AuthorityFixtures.TestSkillId] = AuthorityFixtures.TestSkill,
                [AuthorityFixtures.CharacterTestSkillId] = AuthorityFixtures.CharacterTestSkill,
            },
        });
        AuthorityFixtures.BindBoth(session);

        var spectator = session.GetView(ViewerScope.Spectator);
        Assert.Equal(["P0-1", "P1-1"], spectator.Battle.Positions.Select(position => position.Id).ToArray());
        Assert.Equal([1, 2], spectator.Battle.Positions.Select(position => position.Cell).ToArray());
        Assert.Equal(1, spectator.Battle.Positions.Single(position => position.Id == "P0-1").OccupantUnitId);
        Assert.Equal(2, spectator.Battle.Positions.Single(position => position.Id == "P1-1").OccupantUnitId);

        AuthorityFixtures.Begin(session);
        AuthorityFixtures.Advance(session);
        Assert.Equal(1, session.GetView(ViewerScope.Spectator).Battle.PendingUnitId);
    }

    private static PreparationSlotSelection Slot(ContentPackV2 pack, RoleCoreDefinition role, string characterId, string weaponInstanceId)
    {
        var weapon = pack.Weapons.First(item => role.WeaponCategories.Contains(item.Category, StringComparer.Ordinal));
        return new PreparationSlotSelection(
            role.Id,
            0,
            weapon.Id,
            null,
            CharacterInstanceId: characterId,
            CurrentWeaponInstanceId: weaponInstanceId,
            ArmorIds: []);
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
                Assert.True(parsed.Ok, string.Join("; ", parsed.Errors.Select(e => e.Code + ": " + e.Message)));
                return Assert.IsType<ContentPackV2>(parsed.Document);
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate content/base.v2.json from " + AppContext.BaseDirectory);
    }
}
