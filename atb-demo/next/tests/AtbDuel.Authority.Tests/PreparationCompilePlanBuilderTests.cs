using AtbDuel.Authority;
using AtbDuel.Characters;
using AtbDuel.Contracts;
using Xunit;

namespace AtbDuel.Authority.Tests;

/// <summary>
/// 编译计划构建器只消费不可变快照；聚合内部集合的后续变化或外部对快照的改写
/// 不得影响编译结果，也不得由协作者推进 Revision。
/// </summary>
public sealed class PreparationCompilePlanBuilderTests
{
    [Fact]
    public void Compile_snapshot_is_detached_from_live_aggregate_state()
    {
        var pack = LoadPack();
        var session = AuthorityFixtures.CreatePreparation(pack, 7123UL);
        ApplySingleSlot(session, PlayerSide.Player0, 1, "char-plan-p0");
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        ApplySingleSlot(session, PlayerSide.Player1, 4, "char-plan-p1");
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);
        var revisionBefore = session.Revision;

        var snapshot = session.CaptureCompileSnapshot();
        // Snapshot arrays/dictionaries are detached copies: mutating them cannot reach the aggregate.
        ((string?[])snapshot.Seats[0].Deployments)[0] = null;
        ((Dictionary<string, PreparationSession.Composition>)snapshot.Seats[0].Compositions).Clear();

        var plan = PreparationCompilePlanBuilder.Build(snapshot);
        Assert.Equal(7123UL, plan.Setup.Seed);
        // The builder consumed the mutated detached snapshot, not the live aggregate.
        Assert.Single(plan.Setup.Units);
        Assert.Single(plan.ModulePlans);
        Assert.Equal(revisionBefore, session.Revision);

        // The live aggregate still compiles both seats from its own untouched state.
        using var compiled = session.Compile().Session!;
        Assert.Equal(2, compiled.GetView(ViewerScope.Player0).Battle.Units.Count);
    }

    [Fact]
    public void Repeated_builds_from_one_snapshot_are_deterministic()
    {
        var pack = LoadPack();
        var session = AuthorityFixtures.CreatePreparation(pack, 9911UL);
        ApplySingleSlot(session, PlayerSide.Player0, 1, "char-det-p0");
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        ApplySingleSlot(session, PlayerSide.Player1, 4, "char-det-p1");
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var snapshot = session.CaptureCompileSnapshot();
        var first = PreparationCompilePlanBuilder.Build(snapshot);
        var second = PreparationCompilePlanBuilder.Build(snapshot);

        Assert.Equal(first.Setup.Seed, second.Setup.Seed);
        Assert.Equal(first.Setup.Units.Select(unit => (unit.UnitId, unit.Side, unit.Cell, unit.Role?.Id)),
            second.Setup.Units.Select(unit => (unit.UnitId, unit.Side, unit.Cell, unit.Role?.Id)));
        Assert.Equal(first.ModulePlans.Select(plan => (plan.UnitId, plan.Producers.Count, plan.Workbenches.Count, plan.Orders.Count)),
            second.ModulePlans.Select(plan => (plan.UnitId, plan.Producers.Count, plan.Workbenches.Count, plan.Orders.Count)));
    }

    [Fact]
    public void Build_rejects_weapon_profile_that_makes_tick_target_non_positive()
    {
        var pack = LoadPack();
        var session = AuthorityFixtures.CreatePreparation(pack, 5101UL);
        ApplySingleSlot(session, PlayerSide.Player0, 1, "char-tick-p0");
        Assert.True(session.Lock(PlayerSide.Player0, session.Revision).Accepted);
        ApplySingleSlot(session, PlayerSide.Player1, 4, "char-tick-p1");
        Assert.True(session.Lock(PlayerSide.Player1, session.Revision).Accepted);

        var snapshot = session.CaptureCompileSnapshot();
        var seat = snapshot.Seats[0];
        var selection = seat.Compositions.Values.First();
        var definition = pack.Weapons.First(weapon => weapon.Id == selection.CurrentWeaponId);
        var profiles = new Dictionary<string, WeaponInstanceProfile>(seat.WeaponProfiles)
        {
            [selection.CurrentWeaponInstanceId!] = WeaponInstanceProfile.FromDefinition(definition) with { TickModifier = -999 },
        };
        ((PreparationCompileSeatSnapshot[])snapshot.Seats)[0] = seat with { WeaponProfiles = profiles };

        var exception = Assert.Throws<InvalidOperationException>(() => PreparationCompilePlanBuilder.Build(snapshot));
        Assert.Contains("cannot equip a weapon", exception.Message, StringComparison.Ordinal);
    }

    private static void ApplySingleSlot(
        PreparationSession session, PlayerSide seat, int cell, string characterInstanceId)
    {
        var pack = PackFor(session);
        var role = pack.Roles.First(role =>
            pack.Weapons.Count(weapon => role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal)) >= 2);
        var weapons = pack.Weapons
            .Where(weapon => role.WeaponCategories.Contains(weapon.Category, StringComparer.Ordinal))
            .Take(2)
            .ToArray();
        var selection = new PreparationSlotSelection(
            role.Id, cell, weapons[0].Id, weapons[1].Id, CharacterInstanceId: characterInstanceId);
        var result = session.SetSlot(seat, session.Revision, 0, selection);
        Assert.True(result.Accepted, $"seat={seat} role={role.Id} reject={result.Reject}");
        var positioned = session.SetPosition(seat, session.Revision, 0, cell);
        Assert.True(positioned.Accepted, $"position={cell} reject={positioned.Reject}");
    }

    private static ContentPackV2 PackFor(PreparationSession _)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "content", "base.v2.json");
            if (File.Exists(candidate))
            {
                var parsed = ContentPackV2Codec.Parse(File.ReadAllText(candidate));
                Assert.True(parsed.Ok);
                return parsed.Document!;
            }
            directory = directory.Parent;
        }
        throw new FileNotFoundException("content/base.v2.json not found.");
    }

    private static ContentPackV2 LoadPack() => PackFor(null!);
}
