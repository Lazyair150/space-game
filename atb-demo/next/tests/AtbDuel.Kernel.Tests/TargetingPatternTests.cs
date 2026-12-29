using AtbDuel.Kernel;
using Xunit;

namespace AtbDuel.Kernel.Tests;

/// <summary>
/// 统一目标选取原型（射程 vs 攻击形式范围）与跨侧占位判据的回归测试。
/// </summary>
public sealed class TargetingPatternTests
{
    private static UnitId Id(int value) => new(value);
    private static KernelPlan Plan(params PlanStep[] steps) => new(steps);

    private static readonly IReadOnlyDictionary<string, SkillProfile> NoSkills =
        new Dictionary<string, SkillProfile>(StringComparer.Ordinal);

    private static (KernelMatch Match, UnitId Actor) StartPending(
        UnitSeed[] units,
        BattlefieldLayout? battlefield = null,
        IReadOnlyDictionary<string, SkillProfile>? skills = null,
        ulong seed = 1)
    {
        var match = KernelMatch.Create(
            seed, units, skills: skills ?? NoSkills, battlefield: battlefield);
        Assert.True(match.BeginBattle());
        for (var i = 0; i < 20 && match.State.Battle.PendingUnitId is null; i++)
        {
            Assert.True(match.AdvanceTick());
        }

        Assert.Equal(Id(1), match.State.Battle.PendingUnitId);
        return (match, Id(1));
    }

    private static WeaponProfile PatternWeapon(TargetingPattern pattern, int damage = 3, TargetMode mode = TargetMode.Group)
        => new("pattern-weapon", "pattern", 0, mode, 1, damage, pattern.Reach, Pattern: pattern);

    /// <summary>中线相连的一维布局：格位自身不属阵营，仅邻接关系决定可移动范围。</summary>
    private static BattlefieldLayout ConnectedLine()
    {
        var ids = new[] { "", "P0-1", "P0-2", "P0-3", "P1-1", "P1-2", "P1-3" };
        var positions = new List<BattlefieldPosition>(6);
        for (var cell = 1; cell <= 6; cell++)
        {
            var adjacent = new List<string>(2);
            if (cell > 1) adjacent.Add(ids[cell - 1]);
            if (cell < 6) adjacent.Add(ids[cell + 1]);
            positions.Add(new BattlefieldPosition(
                ids[cell],
                cell <= 3 ? KernelSide.Player0 : KernelSide.Player1,
                cell <= 3 ? cell : cell - 3,
                cell,
                adjacent));
        }

        return new BattlefieldLayout(
            "connected-linear-3v3",
            positions,
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["P0-3", "P0-2", "P0-1"],
                [KernelSide.Player1] = ["P1-1", "P1-2", "P1-3"],
            });
    }

    [Fact]
    public void Centered_pattern_applies_to_own_cell_and_both_sides_without_occupant_requirement()
    {
        // 陨石式：射程 2、形式宽度 3、中心格 3、敌友皆受影响、自身格 0 可被覆盖且空格可施放。
        var pattern = new TargetingPattern(2, 3, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player0, 2, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(4, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P0-3"));
        Assert.True(match.PreviewPlan(plan).Accepted);
        Assert.True(match.SubmitPlan(plan).Accepted);

        Assert.Equal(17, match.State.Battle.Find(Id(1))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(4))!.Hp);
    }

    [Fact]
    public void Width_two_pattern_covers_self_cell_and_rejects_incomplete_placement()
    {
        var pattern = new TargetingPattern(1, 2, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player0, 2, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 4, 50, maxHp: 20),
        ]);

        Assert.Equal([-1, 0], pattern.Offsets);
        var tooFar = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P0-1"));
        Assert.Equal(ActionRejectCode.PatternOutOfReach, match.PreviewPlan(tooFar).Reject!.Code);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P0-3"));
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(17, match.State.Battle.Find(Id(1))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void First_eligible_blocker_stops_ray_at_first_living_affected_unit()
    {
        var pattern = new TargetingPattern(3, 3, AffectedSide.Enemy, Blocker: BlockerRule.FirstEligible);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
            UnitSeed.Battle(4, KernelSide.Player1, 6, 50, maxHp: 20),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-2"));
        Assert.True(match.PreviewPlan(plan).Accepted);
        Assert.True(match.SubmitPlan(plan).Accepted);

        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(4))!.Hp);
    }

    [Fact]
    public void Dead_occupant_does_not_block_first_eligible_ray()
    {
        var pattern = new TargetingPattern(3, 3, AffectedSide.Enemy, Blocker: BlockerRule.FirstEligible);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 10, dead: true),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
            UnitSeed.Battle(4, KernelSide.Player1, 6, 50, maxHp: 20),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-2"));
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(17, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(4))!.Hp);
    }

    [Fact]
    public void Cross_side_movement_enters_empty_cells_but_rejects_enemy_occupied_cells()
    {
        var battlefield = ConnectedLine();
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1),
            UnitSeed.Battle(2, KernelSide.Player1, 5, 50),
            UnitSeed.Battle(3, KernelSide.Player0, 2, 50),
        ], battlefield);

        // 敌方占位格跨侧禁止进入。
        var enemyOccupied = Plan(new PlanStep(BaselineActions.PrepSwap, TargetPositionId: "P1-2"));
        Assert.Equal(ActionRejectCode.TargetMustBeAlly, match.PreviewPlan(enemyOccupied).Reject!.Code);

        // 相邻空格跨侧可进入（格位本身不属阵营）。
        var crossSideEmpty = Plan(new PlanStep(BaselineActions.PrepSwap, TargetPositionId: "P1-1"));
        Assert.True(match.PreviewPlan(crossSideEmpty).Accepted);
        Assert.True(match.SubmitPlan(crossSideEmpty).Accepted);
        Assert.Equal(4, match.State.Battle.Find(Id(1))!.Cell);
        Assert.Equal("P1-1", match.State.Battle.Find(Id(1))!.PositionId);
    }

    [Fact]
    public void Explicit_center_anchored_width_one_pattern_requires_anchor_and_stops_at_first_enemy_ray()
    {
        // 大剑射线：Width=1 且显式 Center 锚定，方向由中心格派生，首个敌人截断。
        var pattern = new TargetingPattern(3, 1, AffectedSide.Enemy, Blocker: BlockerRule.FirstEligible,
            Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        Assert.Equal(ActionRejectCode.TargetRequired, match.PreviewPlan(Plan(new PlanStep(BaselineActions.CombatAttack))).Reject!.Code);
        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-2"));
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Ally_pattern_covers_self_cell_and_allies_within_the_window()
    {
        var pattern = new TargetingPattern(2, 3, AffectedSide.Ally, AllowSelf: true, RequiresOccupant: true);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, hp: 10, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player0, 2, 50, maxHp: 20, hp: 10),
            UnitSeed.Battle(3, KernelSide.Player1, 4, 50, maxHp: 20, hp: 10),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P0-3"));
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(7, match.State.Battle.Find(Id(1))!.Hp);
        Assert.Equal(7, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(10, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Non_continuous_cell_topology_steps_by_declared_adjacency()
    {
        var positions = new[]
        {
            new BattlefieldPosition("N1", KernelSide.Player0, 1, 10, ["N2"]),
            new BattlefieldPosition("N2", KernelSide.Player0, 2, 20, ["N1", "N3"]),
            new BattlefieldPosition("N3", KernelSide.Player1, 1, 30, ["N2", "N4"]),
            new BattlefieldPosition("N4", KernelSide.Player1, 2, 40, ["N3"]),
        };
        var layout = new BattlefieldLayout("sparse-line", positions,
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["N2", "N1"],
                [KernelSide.Player1] = ["N3", "N4"],
            },
            (from, to) => Math.Abs(Array.IndexOf(positions, from) - Array.IndexOf(positions, to)));

        Assert.Equal("N3", layout.Step("N2", 1, 1)?.Id);
        Assert.Equal("N4", layout.Step("N2", 1, 2)?.Id);
        Assert.Null(layout.Step("N1", -1, 1));
        Assert.Equal("N3", layout.Ray("N2", 1)[0].Id);

        var pattern = new TargetingPattern(1, 3, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 20, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 40, 50, maxHp: 20),
        ], layout);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "N3"));
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(17, match.State.Battle.Find(Id(1))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
    }
}
