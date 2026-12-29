namespace AtbDuel.Kernel;

/// <summary>
/// 受影响阵营：描述模板格位上的哪些单位会承受该行动的效果。
/// Enemy/Ally 对应旧 TargetSide；Both 表达友伤（例如陨石撞击）或双向作用。
/// </summary>
internal enum AffectedSide
{
    Enemy = 0,
    Ally = 1,
    Both = 2,
}

/// <summary>
/// 射线阻拦规则，与 <see cref="AffectedSide"/> 正交：
/// None 可越过前排任意占位单位；FirstUnit 从施法者沿作用方向遇到首个活着的占位单位即截断，
/// 无论该单位属于哪一阵营、是否冻结。尸体（Dead）不挡刀，施法者自身格不阻挡自己的射线。
/// </summary>
internal enum BlockerRule
{
    None = 0,
    FirstUnit = 1,
}

/// <summary>
/// 锚点模式：Free 保持旧式「射程内全向」自由选角；Center 显式要求以中心格为锚，
/// 方向由所选中心格相对施法者位置的拓扑关系隐式派生。
/// </summary>
internal enum PatternAnchorMode
{
    Free = 0,
    Center = 1,
}

/// <summary>
/// 通用目标选取原型（原理父类）：所有以格位拓扑为基础的目标选取概念——武器攻击、
/// 技能行动与未来相似功能——都编译为该原型的实例，由 <see cref="TargetingResolver"/>
/// 统一执行。Reach 是锚点可放置的射程，Width 是以中心格为锚的攻击形式范围，
/// 二者是彼此独立的概念；自身格 0 允许被模式覆盖。
/// </summary>
internal sealed record TargetingPattern(
    int Reach,
    int Width = 1,
    AffectedSide Affected = AffectedSide.Enemy,
    bool AllowSelf = false,
    BlockerRule Blocker = BlockerRule.None,
    bool RequiresOccupant = true,
    PatternAnchorMode Anchor = PatternAnchorMode.Free,
    bool LegacyUnitSelection = false)
{
    public static TargetingPattern FromLegacy(
        TargetSide side, int range, bool allowSelf, bool canSelectTargetsBehindUnits)
        => new(
            range,
            1,
            side == TargetSide.Enemy ? AffectedSide.Enemy : AffectedSide.Ally,
            allowSelf,
            canSelectTargetsBehindUnits ? BlockerRule.None : BlockerRule.FirstUnit,
            true,
            PatternAnchorMode.Free,
            LegacyUnitSelection: true);

    /// <summary>是否以中心格为锚：仅由内容显式声明，不从 Width/Affected/RequiresOccupant 隐式推导。</summary>
    public bool IsCenterAnchored => Anchor == PatternAnchorMode.Center;

    /// <summary>
    /// 旧式单位目标兼容状态：由内容编译期一次性固化，内核执行期只读该显式标记，
    /// 不再通过 Width/Affected/RequiresOccupant 等规则属性组合推断执行路径。
    /// </summary>
    public bool IsLegacyUnitTargeted => LegacyUnitSelection;

    /// <summary>
    /// 以中心格为锚的相对偏移；宽度 1 → [0]，宽度 2 → [-1,0]，宽度 3 → [-1,0,1]。
    /// 偶数宽度向左偏一格，保证自身格 0 一侧的语义稳定且完全确定。
    /// </summary>
    public IReadOnlyList<int> Offsets => Enumerable.Range(-Width / 2, Math.Max(1, Width)).ToArray();
}

/// <summary>
/// 唯一的目标选取执行管道：合法性门、模式格位解析、占位单位解析与分段结算。
/// 提交门、预览与执行共用同一 <see cref="ActionPipeline.Simulate"/>，因此不会分裂。
/// </summary>
internal static class TargetingResolver
{
    public static BattlefieldPosition? ResolveAnchor(ActionContext ctx, UnitState actor, PlanStep step)
    {
        if (!string.IsNullOrWhiteSpace(step.TargetPositionId))
            return ctx.Battle.Battlefield.FindPosition(step.TargetPositionId);
        if (step.TargetUnitId is UnitId id)
            return ctx.Find(id) is { } unit ? ctx.Battle.Battlefield.FindPosition(unit.PositionId) : null;
        return null;
    }

    /// <summary>
    /// 解析模式覆盖的格位。Reach 只限制中心锚点的放置位置；Width 决定以中心格为锚的
    /// 攻击形式范围，覆盖格只需存在于战场拓扑中，不再被 Reach 截断。
    /// Anchor=Free 不自动展开中心格攻击形式，保留射程内全向自由选取语义。
    /// </summary>
    public static IReadOnlyList<BattlefieldPosition> ResolveCells(
        ActionContext ctx, UnitState actor, TargetingPattern pattern, PlanStep step)
    {
        var battlefield = ctx.Battle.Battlefield;
        var origin = battlefield.FindPosition(actor.PositionId);
        if (origin is null) return [];

        var anchor = ResolveAnchor(ctx, actor, step);
        if (!pattern.IsCenterAnchored)
        {
            return battlefield.Positions
                .Where(pos => battlefield.Distance(origin, pos) <= pattern.Reach)
                .OrderBy(pos => pos.Cell)
                .ToArray();
        }
        if (anchor is null) return [];

        var cells = new List<BattlefieldPosition>(pattern.Offsets.Count);
        foreach (var offset in pattern.Offsets)
        {
            // 沿已声明邻接的线序方向步进，而不是对 Cell 做裸算术：
            // 自定义拓扑的 Cell 编号可以不连续，覆盖窗口仍按真实相邻格展开。
            var cell = offset == 0
                ? anchor
                : battlefield.Step(anchor.Id, Math.Sign(offset), Math.Abs(offset));
            if (cell is not null)
                cells.Add(cell);
        }
        return cells.OrderBy(pos => pos.Cell).ToArray();
    }

    public static bool IsAffected(TargetingPattern pattern, UnitState actor, UnitState unit)
    {
        if (unit.Id == actor.Id && !pattern.AllowSelf) return false;
        return pattern.Affected switch
        {
            AffectedSide.Enemy => unit.Side != actor.Side,
            AffectedSide.Ally => unit.Side == actor.Side,
            AffectedSide.Both => true,
            _ => false,
        };
    }

    public static IReadOnlyList<UnitState> ResolveOccupants(
        ActionContext ctx, UnitState actor, TargetingPattern pattern, PlanStep step)
    {
        var anchor = ResolveAnchor(ctx, actor, step);
        var origin = ctx.Battle.Battlefield.FindPosition(actor.PositionId);
        var direction = anchor is not null && origin is not null
            ? Math.Sign(anchor.Cell - origin.Cell)
            : 0;
        return ResolveOccupants(ctx, actor, pattern, ResolveCells(ctx, actor, pattern, step), direction);
    }

    public static IReadOnlyList<UnitState> ResolveOccupants(
        ActionContext ctx,
        UnitState actor,
        TargetingPattern pattern,
        IReadOnlyList<BattlefieldPosition> cells,
        int direction)
    {
        var result = new List<UnitState>();
        foreach (var cell in cells)
        {
            if (ctx.FindPosition(cell.Id)?.OccupantUnitId is not UnitId occupantId) continue;
            if (ctx.IsDead(occupantId) || ctx.IsFrozen(occupantId)) continue;
            var unit = ctx.Find(occupantId);
            if (unit is not null && IsAffected(pattern, actor, unit))
                result.Add(unit);
        }

        var ordered = result.OrderBy(unit => unit.Id).ToList();
        if (ordered.Count == 0 || pattern.Blocker != BlockerRule.FirstUnit || direction == 0)
            return ordered;

        // FirstUnit 射线契约（TGT-04）：
        // 1. 从施法者沿拓扑邻接放射到模式最远覆盖格（包含中间格，不要求阻挡者位于 Width 窗口内），
        //    遇到首个活着的占位单位即截断；该单位成为唯一目标，其后目标不可达。
        // 2. AffectedSide 只决定谁能承受效果，不决定谁能挡住射线：友军与冻结单位同样阻挡，
        //    尸体不挡刀；冻结单位不可作为目标承受效果，首个阻挡者若不可受影响，攻击完全停止。
        // 3. 中心锚点与施法者同格（direction=0）时豁免射线阻挡，作为特殊的自身/邻格范围攻击处理。
        var battlefield = ctx.Battle.Battlefield;
        var limit = direction > 0 ? cells.Max(cell => cell.Cell) : cells.Min(cell => cell.Cell);
        foreach (var pos in battlefield.Ray(actor.PositionId, direction))
        {
            if (direction > 0 ? pos.Cell > limit : pos.Cell < limit) break;
            if (ctx.FindPosition(pos.Id)?.OccupantUnitId is not UnitId occupantId) continue;
            if (occupantId == actor.Id || ctx.IsDead(occupantId)) continue;
            var blocker = ctx.Find(occupantId);
            if (blocker is null) continue;
            return !ctx.IsFrozen(blocker.Id) && IsAffected(pattern, actor, blocker) ? [blocker] : [];
        }
        return [];
    }

    /// <summary>
    /// 唯一的目标集合入口：显式兼容状态 LegacyUnitSelection 走旧式遮挡筛选与单位排序契约；
    /// 新形态走中心格模式解析（中心格只确定攻击形式范围，Single 必须显式指定目标单位）。
    /// </summary>
    public static IReadOnlyList<UnitState> ResolveLegalOccupants(
        ActionContext ctx, UnitState actor, TargetingPattern pattern, TargetMode mode, PlanStep step)
    {
        var legacy = pattern.IsLegacyUnitTargeted && step.TargetPositionId is null;
        if (legacy)
        {
            var side = pattern.Affected == AffectedSide.Enemy ? TargetSide.Enemy : TargetSide.Ally;
            var allowBehind = pattern.Blocker == BlockerRule.None;
            return mode == TargetMode.Single
                ? (step.TargetUnitId is UnitId id
                    && ctx.Find(id) is { } unit
                    && ActionTargeting.IsLegalTarget(ctx, actor, unit, side, pattern.Reach, pattern.AllowSelf, allowBehind)
                    ? [unit]
                    : [])
                : ActionTargeting.LegalTargets(
                    ctx, actor, side, pattern.Reach, pattern.AllowSelf, allowBehind);
        }
        return ResolveOccupants(ctx, actor, pattern, step);
    }

    public static ActionRejectCode? CheckLegality(
        ActionContext ctx, UnitState actor, TargetingPattern pattern, TargetMode mode, PlanStep step)
    {
        var legacySide = pattern.Affected == AffectedSide.Enemy ? TargetSide.Enemy : TargetSide.Ally;
        var legacyBlocker = pattern.Blocker == BlockerRule.None;
        var legacyShape = pattern.IsLegacyUnitTargeted && step.TargetPositionId is null;

        // 旧式无目标 Group/Random 与精确单体合法性与拒绝码完全兼容。
        if (legacyShape)
        {
            if (mode == TargetMode.Single)
                return step.TargetUnitId is UnitId legacyTarget
                    ? ActionTargeting.ValidateSingleTarget(
                        ctx, actor, legacyTarget, legacySide, pattern.Reach, pattern.AllowSelf, legacyBlocker)
                    : ActionRejectCode.TargetRequired;
            if (step.TargetUnitId is not null)
                return ActionRejectCode.TargetNotAllowed;
            return ActionTargeting.LegalTargets(
                ctx, actor, legacySide, pattern.Reach, pattern.AllowSelf, legacyBlocker).Count == 0
                ? ActionRejectCode.NoLegalTarget
                : null;
        }

        var anchor = ResolveAnchor(ctx, actor, step);
        if (anchor is null) return ActionRejectCode.TargetRequired;
        var origin = ctx.Battle.Battlefield.FindPosition(actor.PositionId);
        if (origin is null) return ActionRejectCode.TargetNotFound;
        // Reach 只裁决中心锚点，攻击形式覆盖格由拓扑边界裁决（TGT-01）。
        if (ctx.Battle.Battlefield.Distance(origin, anchor) > pattern.Reach)
            return ActionRejectCode.PatternOutOfReach;

        if (!pattern.IsCenterAnchored)
        {
            // Free 模式不展开中心格攻击形式：只接受显式目标单位，射程已由锚点距离裁决。
            if (step.TargetUnitId is not UnitId freeTarget)
                return ActionRejectCode.TargetRequired;
            var freeUnit = ctx.Find(freeTarget);
            if (freeUnit is null) return ActionRejectCode.TargetNotFound;
            return IsAffected(pattern, actor, freeUnit) ? null : ActionRejectCode.TargetNotAllowed;
        }

        var cells = ResolveCells(ctx, actor, pattern, step);
        if (cells.Count < pattern.Offsets.Count)
            return ActionRejectCode.PatternOutOfBounds;

        var occupants = ResolveOccupants(ctx, actor, pattern, cells, Math.Sign(anchor.Cell - origin.Cell));
        // Single 的中心格只决定攻击形式范围，不会默默代替目标选择（TGT-03）。
        if (mode == TargetMode.Single && step.TargetUnitId is null)
            return ActionRejectCode.TargetRequired;
        if (step.TargetUnitId is UnitId chosen && !occupants.Any(unit => unit.Id == chosen))
            return ActionRejectCode.TargetNotAllowed;
        if (pattern.RequiresOccupant && occupants.Count == 0)
            return ActionRejectCode.NoLegalTarget;
        return null;
    }

    /// <summary>
    /// 统一分段结算：Single 取首个受影响单位，Group 每段重算全部受影响单位，
    /// Random 每段重算并逐槽抽样。死亡后重算让后排目标自然暴露。
    /// </summary>
    public static void Execute(
        ActionContext ctx,
        UnitState actor,
        TargetingPattern pattern,
        TargetMode mode,
        int hitCount,
        int maxTargets,
        PlanStep step,
        Func<int, int> segmentMultiplier,
        Action<UnitState, int> apply,
        string randomLabel,
        int randomValue)
    {
        switch (mode)
        {
            case TargetMode.Single:
                var occupants = ResolveLegalOccupants(ctx, actor, pattern, mode, step);
                if (occupants.Count == 0) return;
                var target = step.TargetUnitId is UnitId chosen
                    ? occupants.FirstOrDefault(unit => unit.Id == chosen)
                    : pattern.IsCenterAnchored ? null : occupants.FirstOrDefault();
                if (target is null) return;
                for (var hit = 0; hit < hitCount; hit++)
                {
                    if (ctx.IsDead(target.Id)) break;
                    apply(target, segmentMultiplier(hit));
                }
                break;

            case TargetMode.Group:
                for (var hit = 0; hit < hitCount; hit++)
                {
                    var targets = ResolveLegalOccupants(ctx, actor, pattern, mode, step);
                    if (targets.Count == 0) break;
                    foreach (var each in targets)
                        apply(each, segmentMultiplier(hit));
                }
                break;

            case TargetMode.Random:
                for (var hit = 0; hit < hitCount; hit++)
                {
                    for (var pick = 0; pick < Math.Max(1, maxTargets); pick++)
                    {
                        var candidates = ResolveLegalOccupants(ctx, actor, pattern, mode, step);
                        if (candidates.Count == 0) break;
                        if (ctx.IsPreview)
                        {
                            ctx.RecordPreview(new PreviewEffect(
                                PreviewEffectKind.RandomChoice, actor.Id, null, randomValue, candidates.Count));
                            continue;
                        }
                        var index = ctx.Rng.NextInt(candidates.Count);
                        var selected = candidates[index];
                        ctx.Emit(new RandomResolved(randomLabel, candidates.Count, index, selected.Id));
                        apply(selected, segmentMultiplier(hit));
                    }
                }
                break;
        }
    }
}
