namespace AtbDuel.Kernel;

/// <summary>
/// 由唯一权威目标选取原型导出的只读射线与阻挡解释。它只用于向拥有者解释
/// 已经由 TargetingResolver 裁决出的合法目标集合，不参与任何规则判定；
/// 前端不得据此重新计算阻挡或合法性。
/// </summary>
internal sealed record TargetingRayExplanation(
    int ActorUnitId,
    int Direction,
    IReadOnlyList<int> RayCells,
    IReadOnlyList<int> PatternCells,
    int? BlockerUnitId,
    IReadOnlyList<int> BlockedUnitIds,
    IReadOnlyList<int> LegalUnitIds,
    string BlockerRule)
{
    public static TargetingRayExplanation Empty(int actorUnitId, IReadOnlyList<int> legalUnitIds)
        => new(actorUnitId, 0, [], [], null, [], legalUnitIds, "None");
}

internal sealed partial class KernelMatch
{
    /// <summary>
    /// 解释当前待行动者的目标模式射线：返回拓扑射线格序、首个阻挡单位、
    /// 被该阻挡截断的单位，以及权威候选给出的合法目标集合。
    /// 当没有显式锚点或模式不启用 FirstUnit 阻挡时，射线与阻挡列表为空。
    /// </summary>
    internal TargetingRayExplanation? ExplainTargeting(
        UnitId actorId,
        TargetingPattern pattern,
        string? anchorPositionId,
        IReadOnlyCollection<int> legalUnitIds)
    {
        var actor = _state.Battle.Units.FirstOrDefault(unit => unit.Id == actorId);
        if (actor is null) return null;
        var battlefield = _state.Battle.Battlefield;
        var origin = battlefield.FindPosition(actor.PositionId);
        if (origin is null) return null;

        var ctx = new ActionContext(
            new TimingContext(_state, _rng, _policies),
            _actions,
            _capabilities,
            _modules,
            null,
            isPreview: true);
        var step = new PlanStep("combat.attack", TargetPositionId: anchorPositionId);
        var cells = TargetingResolver.ResolveCells(ctx, actor, pattern, step);
        var anchor = anchorPositionId is null ? null : battlefield.FindPosition(anchorPositionId);
        var direction = anchor is null ? 0 : Math.Sign(anchor.Cell - origin.Cell);
        if (pattern.Blocker != BlockerRule.FirstUnit || direction == 0 || cells.Count == 0)
        {
            return new TargetingRayExplanation(
                actorId.Value,
                direction,
                [],
                cells.Select(cell => cell.Cell).ToArray(),
                null,
                [],
                legalUnitIds.ToArray(),
                pattern.Blocker == BlockerRule.FirstUnit ? "FirstUnit" : "None");
        }

        var limit = direction > 0 ? cells.Max(cell => cell.Cell) : cells.Min(cell => cell.Cell);
        var ray = new List<int>();
        int? blockerUnitId = null;
        foreach (var pos in battlefield.Ray(actor.PositionId, direction))
        {
            if (direction > 0 ? pos.Cell > limit : pos.Cell < limit) break;
            ray.Add(pos.Cell);
            if (blockerUnitId is not null) continue;
            if (ctx.FindPosition(pos.Id)?.OccupantUnitId is not UnitId occupantId) continue;
            if (occupantId == actor.Id || IsDead(occupantId)) continue;
            blockerUnitId = occupantId.Value;
        }

        var blocked = new List<int>();
        if (blockerUnitId is not null)
        {
            var blockerCell = _state.Battle.Units.FirstOrDefault(unit => unit.Id.Value == blockerUnitId)?.Cell;
            var blockerIndex = blockerCell is null ? -1 : ray.FindIndex(cell => cell == blockerCell);
            for (var i = blockerIndex + 1; i < ray.Count; i++)
            {
                var position = battlefield.Positions.FirstOrDefault(pos => pos.Cell == ray[i]);
                if (position is null
                    || ctx.FindPosition(position.Id)?.OccupantUnitId is not UnitId occupantId
                    || occupantId == actor.Id
                    || IsDead(occupantId)
                    || legalUnitIds.Contains(occupantId.Value))
                {
                    continue;
                }

                blocked.Add(occupantId.Value);
            }
        }

        return new TargetingRayExplanation(
            actorId.Value,
            direction,
            ray,
            cells.Select(cell => cell.Cell).ToArray(),
            blockerUnitId,
            blocked,
            legalUnitIds.ToArray(),
            "FirstUnit");
    }
}
