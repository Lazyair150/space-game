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
        var pattern = new TargetingPattern(2, 3, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false,
            Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player0, 2, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(4, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P0-3"));
        var preview = match.PreviewPlan(plan);
        Assert.True(preview.Accepted, preview.Reject?.Code.ToString());
        Assert.True(match.SubmitPlan(plan).Accepted);

        Assert.Equal(17, match.State.Battle.Find(Id(1))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(4))!.Hp);
    }

    [Fact]
    public void Width_two_pattern_covers_self_cell_and_rejects_incomplete_placement()
    {
        var pattern = new TargetingPattern(1, 2, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false,
            Anchor: PatternAnchorMode.Center);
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
        var pattern = new TargetingPattern(3, 3, AffectedSide.Enemy, Blocker: BlockerRule.FirstUnit,
            Anchor: PatternAnchorMode.Center);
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
        var pattern = new TargetingPattern(3, 3, AffectedSide.Enemy, Blocker: BlockerRule.FirstUnit,
            Anchor: PatternAnchorMode.Center);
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
        var pattern = new TargetingPattern(3, 1, AffectedSide.Enemy, Blocker: BlockerRule.FirstUnit,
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
        var pattern = new TargetingPattern(2, 3, AffectedSide.Ally, AllowSelf: true, RequiresOccupant: true,
            Anchor: PatternAnchorMode.Center);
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

        var pattern = new TargetingPattern(1, 3, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false,
            Anchor: PatternAnchorMode.Center);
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

    [Fact]
    public void First_unit_blocking_is_independent_of_affected_side_and_freezes()
    {
        var pattern = new TargetingPattern(
            4, 3, AffectedSide.Enemy, Blocker: BlockerRule.FirstUnit, Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 2, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player0, 3, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(4, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        // cell 3 的友军是首个占位单位，即使 Affected=Enemy 也截断射线，后排敌人不可达。
        var blockedByAlly = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-1"));
        Assert.Equal(ActionRejectCode.NoLegalTarget, match.PreviewPlan(blockedByAlly).Reject!.Code);

        match.State.Facts.SetTruth(
            StateFactKind.Frozen,
            StateSubjects.Unit(Id(2)),
            true,
            "test",
            "frozen-ally",
            match.State.Battle.WorldTick,
            StateFactVisibility.Public);
        Assert.Equal(ActionRejectCode.NoLegalTarget, match.PreviewPlan(blockedByAlly).Reject!.Code);
    }

    [Fact]
    public void Frozen_enemy_blocks_ray_without_receiving_damage()
    {
        var pattern = new TargetingPattern(
            3, 3, AffectedSide.Enemy, Blocker: BlockerRule.FirstUnit, Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        match.State.Facts.SetTruth(
            StateFactKind.Frozen,
            StateSubjects.Unit(Id(2)),
            true,
            "test",
            "frozen-front",
            match.State.Battle.WorldTick,
            StateFactVisibility.Public);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-2"));
        Assert.Equal(ActionRejectCode.NoLegalTarget, match.PreviewPlan(plan).Reject!.Code);
        Assert.False(match.SubmitPlan(plan).Accepted);
        Assert.Equal(20, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Step_and_trace_never_cross_disconnected_adjacent_cells()
    {
        var positions = new[]
        {
            new BattlefieldPosition("A", KernelSide.Player0, 1, 10, ["B"]),
            new BattlefieldPosition("B", KernelSide.Player0, 2, 11, ["A"]),
            new BattlefieldPosition("C", KernelSide.Player1, 1, 12, ["D"]),
            new BattlefieldPosition("D", KernelSide.Player1, 2, 13, ["C"]),
        };
        var layout = new BattlefieldLayout("disconnected-midline", positions,
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["B", "A"],
                [KernelSide.Player1] = ["C", "D"],
            });

        // Cell 11 与 12 编号连续，但未声明邻接：不得跨越。
        Assert.Null(layout.Step("B", 1, 1));
        Assert.Empty(layout.Ray("B", 1));
        Assert.Empty(layout.TraceLine("B", "C", 10));
    }

    [Fact]
    public void Branching_battlefield_topology_is_rejected()
    {
        var positions = new[]
        {
            new BattlefieldPosition("A", KernelSide.Player0, 1, 1, ["B", "C"]),
            new BattlefieldPosition("B", KernelSide.Player0, 2, 2, ["A"]),
            new BattlefieldPosition("C", KernelSide.Player1, 1, 3, ["A"]),
        };
        Assert.Throws<ArgumentException>(() => new BattlefieldLayout("branch", positions,
            new Dictionary<KernelSide, IReadOnlyList<string>>
            {
                [KernelSide.Player0] = ["B", "A"],
                [KernelSide.Player1] = ["C"],
            }));
    }

    [Fact]
    public void Center_anchor_mode_is_explicit_and_not_derived_from_width_or_affected()
    {
        Assert.False(new TargetingPattern(2, 3, AffectedSide.Both, RequiresOccupant: false).IsCenterAnchored);
        Assert.False(new TargetingPattern(2, 1, AffectedSide.Ally).IsCenterAnchored);
        Assert.True(new TargetingPattern(2, 1, AffectedSide.Enemy,
            Anchor: PatternAnchorMode.Center).IsCenterAnchored);
    }

    [Fact]
    public void Explicit_legacy_compatibility_state_is_not_inferred_from_rule_attributes()
    {
        Assert.False(new TargetingPattern(2, 1, AffectedSide.Enemy).IsLegacyUnitTargeted);
        Assert.False(new TargetingPattern(2, 3, AffectedSide.Both, RequiresOccupant: false).IsLegacyUnitTargeted);
        Assert.True(TargetingPattern.FromLegacy(TargetSide.Enemy, 2, false, true).IsLegacyUnitTargeted);
        Assert.True(new TargetingPattern(2, 1, AffectedSide.Enemy, LegacyUnitSelection: true).IsLegacyUnitTargeted);
    }

    [Fact]
    public void Reach_limits_only_the_anchor_and_pattern_out_of_bounds_is_separate()
    {
        // 锚点恰好在最大射程（cell 5，距 cell 3 为 2），宽度 3 覆盖 cell 4/5/6，不受射程截断。
        var pattern = new TargetingPattern(2, 3, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false,
            Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
            UnitSeed.Battle(4, KernelSide.Player1, 6, 50, maxHp: 20),
        ]);

        var outOfReach = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-3"));
        Assert.Equal(ActionRejectCode.PatternOutOfReach, match.PreviewPlan(outOfReach).Reject!.Code);

        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-2"));
        Assert.True(match.PreviewPlan(plan).Accepted, match.PreviewPlan(plan).Reject?.Code.ToString());
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(4))!.Hp);

        // 边界锚点（cell 6）宽度 3 需要 cell 7，拓扑不存在 → PatternOutOfBounds（与超射程区分）。
        var edgePattern = new TargetingPattern(3, 3, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false,
            Anchor: PatternAnchorMode.Center);
        var (edgeMatch, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(edgePattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
        ]);
        var edge = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-3"));
        Assert.Equal(ActionRejectCode.PatternOutOfBounds, edgeMatch.PreviewPlan(edge).Reject!.Code);
    }

    [Fact]
    public void Free_anchor_mode_does_not_expand_center_pattern()
    {
        var pattern = new TargetingPattern(2, 3, AffectedSide.Both, AllowSelf: true, RequiresOccupant: false,
            Anchor: PatternAnchorMode.Free);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20,
                currentWeapon: PatternWeapon(pattern, mode: TargetMode.Single)),
            UnitSeed.Battle(2, KernelSide.Player0, 2, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 4, 50, maxHp: 20),
        ]);

        // Free 模式只接受显式目标单位，不会以中心格自动展开宽度 3。
        var anchorOnly = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P0-3"));
        Assert.Equal(ActionRejectCode.TargetRequired, match.PreviewPlan(anchorOnly).Reject!.Code);
        var explicitTarget = Plan(new PlanStep(BaselineActions.CombatAttack, TargetUnitId: Id(3)));
        Assert.True(match.SubmitPlan(explicitTarget).Accepted);
        Assert.Equal(20, match.State.Battle.Find(Id(1))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(2))!.Hp);
        Assert.Equal(17, match.State.Battle.Find(Id(3))!.Hp);
    }

    [Fact]
    public void Single_center_pattern_requires_an_explicit_target_unit()
    {
        var pattern = new TargetingPattern(3, 3, AffectedSide.Enemy,
            Blocker: BlockerRule.None, Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20,
                currentWeapon: PatternWeapon(pattern, mode: TargetMode.Single)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        var anchorOnly = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P1-2"));
        Assert.Equal(ActionRejectCode.TargetRequired, match.PreviewPlan(anchorOnly).Reject!.Code);
        Assert.False(match.SubmitPlan(anchorOnly).Accepted);

        var explicitTarget = Plan(new PlanStep(BaselineActions.CombatAttack,
            TargetPositionId: "P1-2", TargetUnitId: Id(3)));
        Assert.True(match.SubmitPlan(explicitTarget).Accepted);
        Assert.Equal(17, match.State.Battle.Find(Id(3))!.Hp);
        Assert.Equal(20, match.State.Battle.Find(Id(2))!.Hp);
    }

    [Fact]
    public void Same_cell_center_anchor_exempts_first_unit_ray()
    {
        var pattern = new TargetingPattern(1, 3, AffectedSide.Enemy,
            Blocker: BlockerRule.FirstUnit, Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
        ]);

        // direction=0：中心与施法者同格，作为特殊范围攻击豁免射线阻挡，覆盖自身格与相邻格。
        var plan = Plan(new PlanStep(BaselineActions.CombatAttack, TargetPositionId: "P0-3"));
        Assert.True(match.PreviewPlan(plan).Accepted, match.PreviewPlan(plan).Reject?.Code.ToString());
        Assert.True(match.SubmitPlan(plan).Accepted);
        Assert.Equal(17, match.State.Battle.Find(Id(2))!.Hp);
    }

    [Fact]
    public void Custom_distance_matrix_must_satisfy_distance_axioms_and_adjacency_consistency()
    {
        var positions = new[]
        {
            new BattlefieldPosition("A", KernelSide.Player0, 1, 1, ["B"]),
            new BattlefieldPosition("B", KernelSide.Player1, 1, 2, ["A"]),
        };
        var homes = new Dictionary<KernelSide, IReadOnlyList<string>>
        {
            [KernelSide.Player0] = ["A"],
            [KernelSide.Player1] = ["B"],
        };
        var valid = new BattlefieldLayout("custom-distance", positions, homes,
            (from, to) => from.Id == to.Id ? 0 : 1);
        Assert.Equal(1, valid.Distance("A", "B"));

        Assert.Throws<ArgumentException>(() => new BattlefieldLayout("adjacent-zero", positions, homes,
            (_, _) => 0));
        Assert.Throws<ArgumentException>(() => new BattlefieldLayout("nonzero-self", positions, homes,
            (from, to) => from.Id == to.Id ? 1 : 2));
        Assert.Throws<ArgumentException>(() => new BattlefieldLayout("asymmetric", positions, homes,
            (from, to) => from.Id == "B" && to.Id == "A" ? 2 : 1));

        var three = new[]
        {
            new BattlefieldPosition("A", KernelSide.Player0, 1, 1, ["B"]),
            new BattlefieldPosition("B", KernelSide.Player0, 2, 2, ["A", "C"]),
            new BattlefieldPosition("C", KernelSide.Player1, 1, 3, ["B"]),
        };
        var threeHomes = new Dictionary<KernelSide, IReadOnlyList<string>>
        {
            [KernelSide.Player0] = ["B", "A"],
            [KernelSide.Player1] = ["C"],
        };
        // A→B=1, B→C=1, A→C=3 违反三角不等式。
        Assert.Throws<ArgumentException>(() => new BattlefieldLayout("triangle", three, threeHomes,
            (from, to) => from.Id == "A" && to.Id == "C" || from.Id == "C" && to.Id == "A" ? 3 : 1));
        Assert.NotNull(valid);
    }

    [Fact]
    public void Targeting_ray_explanation_reports_first_unit_blocker_and_blocked_units()
    {
        var pattern = new TargetingPattern(3, 3, AffectedSide.Enemy,
            Blocker: BlockerRule.FirstUnit, Anchor: PatternAnchorMode.Center);
        var (match, _) = StartPending(
        [
            UnitSeed.Battle(1, KernelSide.Player0, 3, 1, maxHp: 20, currentWeapon: PatternWeapon(pattern)),
            UnitSeed.Battle(2, KernelSide.Player1, 4, 50, maxHp: 20),
            UnitSeed.Battle(3, KernelSide.Player1, 5, 50, maxHp: 20),
        ]);

        var explanation = match.ExplainTargeting(Id(1), pattern, "P1-2", [2]);
        Assert.NotNull(explanation);
        Assert.Equal(1, explanation.Direction);
        Assert.Equal([4, 5, 6], explanation.RayCells);
        Assert.Equal([4, 5, 6], explanation.PatternCells);
        Assert.Equal(2, explanation.BlockerUnitId);
        Assert.Equal([3], explanation.BlockedUnitIds);
        Assert.Equal([2], explanation.LegalUnitIds);
        Assert.Equal("FirstUnit", explanation.BlockerRule);
    }
}
