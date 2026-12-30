using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// 由权威目标选取原型导出的拥有者可见射线解释。前端仅据此渲染阻挡标记与射程提示，
/// 不重新实现目标选取规则；空集合表示当前无中心锚定射线可解释。
/// </summary>
public sealed record AuthorityTargetingExplanation(
    int ActorUnitId,
    int Direction,
    IReadOnlyList<int> RayCells,
    IReadOnlyList<int> PatternCells,
    int? BlockerUnitId,
    IReadOnlyList<int> BlockedUnitIds,
    IReadOnlyList<int> LegalUnitIds,
    string BlockerRule,
    string Source);

public sealed partial class AuthoritySession
{
    /// <summary>
    /// 为拥有者提供当前待行动者的目标射线与阻挡解释。只使用与行动候选相同的
    /// 权威状态、内核拓扑和目标选取原型，绝不向公开观众或另一席位泄露。
    /// </summary>
    public AuthorityTargetingExplanation? GetTargetingExplanation(
        PlayerSide seat,
        IReadOnlyList<AuthorityActionCandidate>? candidates = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_status != AuthoritySessionStatus.Active
            || _match.State.Battle.PendingUnitId is not UnitId pending
            || _sides[pending] != (KernelSide)(int)seat)
        {
            return null;
        }

        var combat = (candidates ?? GetActionCandidates(seat))
            .Where(candidate => candidate.ActionId is "combat.attack" or "combat.use_skill")
            .ToArray();
        var legalUnitIds = combat
            .Where(candidate => candidate.TargetUnitId is not null)
            .Select(candidate => candidate.TargetUnitId!.Value)
            .Distinct()
            .ToArray();
        var anchorCandidate = combat.FirstOrDefault(candidate =>
            candidate.TargetPositionId is not null && candidate.PatternCells is { Count: > 0 });
        var actor = _match.State.Battle.Units.FirstOrDefault(unit => unit.Id == pending);
        if (actor is null) return null;

        var pattern = BuildExplanationPattern(anchorCandidate, actor);
        if (pattern is null) return null;
        var explanation = _match.ExplainTargeting(pending, pattern, anchorCandidate?.TargetPositionId, legalUnitIds);
        if (explanation is null) return null;

        return new AuthorityTargetingExplanation(
            explanation.ActorUnitId,
            explanation.Direction,
            explanation.RayCells,
            explanation.PatternCells,
            explanation.BlockerUnitId,
            explanation.BlockedUnitIds,
            explanation.LegalUnitIds,
            explanation.BlockerRule,
            anchorCandidate?.Skill is { } skill ? $"技能·{skill.Name}" : "当前武器");
    }

    private static TargetingPattern? BuildExplanationPattern(
        AuthorityActionCandidate? candidate,
        UnitState actor)
    {
        if (candidate?.Skill is { } skill)
        {
            return new TargetingPattern(
                skill.Range,
                Math.Max(1, skill.PatternWidth),
                skill.Affected switch
                {
                    ProjectedPatternAffectedSide.Ally => AffectedSide.Ally,
                    ProjectedPatternAffectedSide.Both => AffectedSide.Both,
                    _ => AffectedSide.Enemy,
                },
                skill.AllowSelf,
                skill.Blocker == ProjectedBlockerRule.FirstUnit ? BlockerRule.FirstUnit : BlockerRule.None,
                skill.RequiresOccupant,
                skill.CenterAnchored ? PatternAnchorMode.Center : PatternAnchorMode.Free,
                LegacyUnitSelection: false);
        }

        return actor.Current?.Profile.Targeting;
    }
}
