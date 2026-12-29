using AtbDuel.Characters;
using AtbDuel.Contracts;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// 由权威规则管线准入、且拥有者可见的一个具体下一步行动。target 为 null
/// 表示该行动不需要指定目标（例如群体攻击或随机武器攻击）；界面
/// 不得为其虚构单体目标。直接技能与订单技能候选都会投影技能元数据。
/// </summary>
public sealed record AuthorityActionCandidate
{
    public required string ActionId { get; init; }
    public int? TargetUnitId { get; init; }
    /// <summary>由 prep.swap 或中心锚定攻击形式选择的稳定战场位置；占用位置与空位置共用同一操作。</summary>
    public string? TargetPositionId { get; init; }
    /// <summary>该中心格模式实际覆盖的格位坐标；供前端高亮与选角智能判断使用。</summary>
    public IReadOnlyList<int>? PatternCells { get; init; }
    public ProjectedOrderSkill? Skill { get; init; }
    /// <summary>由 <c>combat.use_skill</c> 计划选中的订单模块个体；其他行动为 null。</summary>
    public int? OptionId { get; init; }
    /// <summary>资源型技能行动所需的拥有者资源域监视读数令牌。</summary>
    public string? OptionVersion { get; init; }
    public string? SkillInstanceId { get; init; }
    public string? SkillOrderInstanceId { get; init; }
}

public sealed partial class AuthoritySession
{
    /// <summary>
    /// 列出与实际执行计划相同的 ActionPipeline 所接受的下一步行动。行动来源
    /// 来自已推送的注册表/事实推导（绝不通过全局类别表查询），并在
    /// 重放已接受的拥有者私有草稿前缀后，逐一交给唯一的
    /// 权威模拟器校验。Host 与页面不会重复实现规则，查询也不会
    /// 推进 Revision 或产生事件。
    /// 首先尝试无目标行动；随后枚举单位目标行动和位置目标行动，
    /// 并通过同一内核管线准入。
    /// 不向待操作单位所属席位以外的席位暴露行动候选。
    /// </summary>
    public IReadOnlyList<AuthorityActionCandidate> GetActionCandidates(PlayerSide seat)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!Enum.IsDefined(seat))
        {
            throw new ArgumentOutOfRangeException(nameof(seat));
        }

        if (_status != AuthoritySessionStatus.Active
            || _match.State.Battle.PendingUnitId is not UnitId pending
            || _sides[pending] != (KernelSide)(int)seat
            || (_draft is not null && _draft.Owner != seat))
        {
            return [];
        }

        var simulation = _match.BeginSimulation();
        if (simulation is null)
        {
            return [];
        }

        // 包含 prep.swap 的草稿前缀会通过
        // IPrepSwapPreviewPort 创建私有预览资源域分叉。订单候选必须读取相同分叉，
        // 而不是已确认的根资源域；这些分叉不得超出本次查询的生命周期。
        _orderBridge.BeginPreviewSimulation();
        try
        {
            if (_draft is not null)
            {
                foreach (var step in _draft.Steps)
                {
                    simulation = simulation.Advance(new PlanStep(
                        step.ActionId,
                        step.TargetUnitId is int target ? new UnitId(target) : null,
                        step.OptionId,
                        step.OptionVersion,
                        step.SkillInstanceId,
                        step.SkillOrderInstanceId,
                        step.TargetPositionId));
                    if (simulation.Frames.Count == 0 || simulation.Frames[^1].Reject is not null)
                    {
                        // 已接受的草稿按构造应当可执行；若该不变量
                        // 被破坏，应拒绝继续并关闭候选输出，不能为虚构状态暴露行动候选。
                        return [];
                    }
                }
            }

            var domains = _orderBridge.ActiveDomains;
            var state = simulation.Snapshot;
            var targetIds = state.Units
                .Where(unit => !unit.Dead)
                .Select(unit => unit.Id.Value)
                .OrderBy(id => id)
                .ToArray();
            var result = new List<AuthorityActionCandidate>();
            foreach (var source in simulation.Sources)
            {
                var actionId = source.ActionId;
                int? optionId = null;
                string? optionVersion = null;
                ProjectedOrderSkill? skill = null;
                if (actionId == BaselineActions.CombatUseSkill
                    && source.Skill?.SkillInstanceId is { } skillInstanceId
                    && _skillInstances.TryGetValue(new SkillInstanceId(skillInstanceId), out var skillInstance))
                {
                    var actorState = state.Units.FirstOrDefault(unit => unit.Id == simulation.ActorId);
                    var ownerAvailable = _roleInstances.TryGetValue(simulation.ActorId, out var roleInstance)
                        && actorState?.CurrentWeaponInstanceOrdinal is int currentWeaponOrdinal
                        && roleInstance.ResolveAvailableSkills(_skillInventory, currentWeaponOrdinal)
                            .Any(available => available.Id.Value == skillInstanceId);
                    if (!ownerAvailable || !domains.TryGetValue(simulation.ActorId, out var skillDomain))
                        continue;

                    foreach (var orderInstance in skillInstance.Orders
                                 .Where(order => order.Enabled)
                                 .OrderBy(order => order.Id, StringComparer.Ordinal))
                    {
                        var orderKey = AuthoritySkillCatalog.OrderModuleKey(skillInstance.Id, orderInstance.Id);
                        var orderModule = skillDomain.Modules
                            .OfType<OrderModuleInstance>()
                            .FirstOrDefault(module => string.Equals(module.Definition.DefinitionId, orderKey, StringComparison.Ordinal));
                        if (orderModule is null)
                            continue;

                        var orderModuleId = orderModule.Id.Value;
                        if (!TryResolveSkillOrderCandidate(skillDomain, orderModuleId, skillInstance, orderInstance,
                                out var token, out var projectedSkill))
                            continue;

                        var resolvedSkill = AuthoritySkillCatalog.ResolveOrderSkill(
                            _setup.Skills, _skillInstances, skillDomain, orderModuleId,
                            skillInstanceId, orderInstance.Id);
                        if (resolvedSkill is not null && IsPatternTargeted(resolvedSkill.Targeting))
                        {
                            foreach (var (positionId, cells, targetUnitIds) in PatternAnchors(
                                         resolvedSkill.Targeting, simulation.ActorId))
                            {
                                // Single 中心格模式必须显式指定目标单位；中心格只确定攻击形式范围。
                                if (resolvedSkill.TargetMode == TargetMode.Single)
                                {
                                    foreach (var targetUnitId in targetUnitIds)
                                    {
                                        if (TryAdvance(simulation, actionId, target: targetUnitId, orderModuleId, token,
                                                skillInstanceId, orderInstance.Id, targetPositionId: positionId) is null)
                                            continue;
                                        result.Add(new AuthorityActionCandidate
                                        {
                                            ActionId = actionId,
                                            TargetUnitId = targetUnitId,
                                            TargetPositionId = positionId,
                                            PatternCells = cells,
                                            Skill = projectedSkill,
                                            OptionId = orderModuleId,
                                            OptionVersion = token,
                                            SkillInstanceId = skillInstanceId,
                                            SkillOrderInstanceId = orderInstance.Id,
                                        });
                                    }
                                    continue;
                                }

                                if (TryAdvance(simulation, actionId, target: null, orderModuleId, token,
                                        skillInstanceId, orderInstance.Id, targetPositionId: positionId) is null)
                                    continue;
                                result.Add(new AuthorityActionCandidate
                                {
                                    ActionId = actionId,
                                    // Group/Random 模式行动的身份是中心格锚点；方向与目标由模式解析派生，
                                    // 不能把锚点格的占位单位当作被选目标（否则射线穿过空格/友军会被误拒）。
                                    TargetUnitId = null,
                                    TargetPositionId = positionId,
                                    PatternCells = cells,
                                    Skill = projectedSkill,
                                    OptionId = orderModuleId,
                                    OptionVersion = token,
                                    SkillInstanceId = skillInstanceId,
                                    SkillOrderInstanceId = orderInstance.Id,
                                });
                            }
                            continue;
                        }

                        if (TryAdvance(simulation, actionId, target: null, orderModuleId, token,
                                skillInstanceId, orderInstance.Id) is not null)
                        {
                            result.Add(new AuthorityActionCandidate
                            {
                                ActionId = actionId,
                                Skill = projectedSkill,
                                OptionId = orderModuleId,
                                OptionVersion = token,
                                SkillInstanceId = skillInstanceId,
                                SkillOrderInstanceId = orderInstance.Id,
                            });
                            continue;
                        }

                        foreach (var targetId in targetIds)
                        {
                            if (TryAdvance(simulation, actionId, targetId, orderModuleId, token,
                                    skillInstanceId, orderInstance.Id) is null)
                                continue;

                            result.Add(new AuthorityActionCandidate
                            {
                                ActionId = actionId,
                                TargetUnitId = targetId,
                                Skill = projectedSkill,
                                OptionId = orderModuleId,
                                OptionVersion = token,
                                SkillInstanceId = skillInstanceId,
                                SkillOrderInstanceId = orderInstance.Id,
                            });
                        }
                    }

                    continue;
                }

                if (actionId == BaselineActions.PrepSwap)
                {
                    var actor = state.Units.FirstOrDefault(unit => unit.Id == simulation.ActorId);
                    var sourcePosition = actor is null ? null : state.Positions.FirstOrDefault(position => position.Id == actor.PositionId);
                    if (sourcePosition is null) continue;
                    foreach (var position in state.Positions
                                 .Where(position => sourcePosition.AdjacentPositionIds.Contains(position.Id, StringComparer.Ordinal))
                                 .OrderBy(position => position.Slot))
                    {
                        if (TryAdvance(simulation, actionId, target: null, optionId, optionVersion,
                                targetPositionId: position.Id) is null)
                            continue;
                        result.Add(new AuthorityActionCandidate
                        {
                            ActionId = actionId,
                            TargetUnitId = position.OccupantUnitId?.Value,
                            TargetPositionId = position.Id,
                        });
                    }
                    continue;
                }

                if (actionId == BaselineActions.CombatAttack)
                {
                    var attackProfile = _match.State.Battle.Units
                        .FirstOrDefault(unit => unit.Id == simulation.ActorId)?.Current?.Profile;
                    if (attackProfile is not null && IsPatternTargeted(attackProfile.Targeting))
                    {
                        foreach (var (positionId, cells, targetUnitIds) in PatternAnchors(
                                     attackProfile.Targeting, simulation.ActorId))
                        {
                            if (attackProfile.AttackMode == TargetMode.Single)
                            {
                                foreach (var targetUnitId in targetUnitIds)
                                {
                                    if (TryAdvance(simulation, actionId, target: targetUnitId, optionId, optionVersion,
                                            targetPositionId: positionId) is null)
                                        continue;
                                    result.Add(new AuthorityActionCandidate
                                    {
                                        ActionId = actionId,
                                        TargetUnitId = targetUnitId,
                                        TargetPositionId = positionId,
                                        PatternCells = cells,
                                    });
                                }
                                continue;
                            }

                            if (TryAdvance(simulation, actionId, target: null, optionId, optionVersion,
                                    targetPositionId: positionId) is null)
                                continue;
                            result.Add(new AuthorityActionCandidate
                            {
                                ActionId = actionId,
                                // 同上：Group/Random 武器中心格模式不携带锚点占位单位作为目标约束。
                                TargetUnitId = null,
                                TargetPositionId = positionId,
                                PatternCells = cells,
                            });
                        }
                        continue;
                    }
                }

                if (TryAdvance(simulation, actionId, target: null, optionId, optionVersion) is not null)
                {
                    result.Add(new AuthorityActionCandidate
                    {
                        ActionId = actionId,
                        Skill = skill,
                        OptionId = optionId,
                        OptionVersion = optionVersion,
                    });
                    continue;
                }

                foreach (var targetId in targetIds)
                {
                    if (TryAdvance(simulation, actionId, targetId, optionId, optionVersion) is null)
                    {
                        continue;
                    }

                    result.Add(new AuthorityActionCandidate
                    {
                        ActionId = actionId,
                        TargetUnitId = targetId,
                        Skill = skill,
                        OptionId = optionId,
                        OptionVersion = optionVersion,
                    });
                }
            }

            return result;
        }
        finally
        {
            _orderBridge.EndPreviewSimulation();
        }
    }

    private bool TryResolveSkillOrderCandidate(
        CharacterDomain domain,
        int orderModuleId,
        SkillInstance instance,
        SkillOrderInstance orderInstance,
        out string token,
        out ProjectedOrderSkill? skill)
    {
        token = string.Empty;
        skill = null;
        var moduleId = new ModuleInstanceId(orderModuleId);
        var module = domain.Modules
            .OfType<OrderModuleInstance>()
            .FirstOrDefault(item => item.Id == moduleId);
        if (module is null
            || !string.Equals(module.Definition.DefinitionId,
                AuthoritySkillCatalog.OrderModuleKey(instance.Id, orderInstance.Id), StringComparison.Ordinal))
            return false;

        var readout = domain.FindReadout(moduleId);
        if (readout is null || string.IsNullOrWhiteSpace(readout.Stamp.Token))
            return false;

        var preview = domain.PreviewOrderAction(moduleId, readout.Stamp.Token);
        if (preview.Readiness != AtbDuel.Characters.OrderActionReadiness.Feasible)
            return false;

        var resolved = AuthoritySkillCatalog.ResolveOrderSkill(
            _setup.Skills,
            _skillInstances,
            domain,
            orderModuleId,
            instance.Id.Value,
            orderInstance.Id);
        if (resolved is null)
            return false;

        skill = AuthoritySkillCatalog.ToProjectedOrderSkill(resolved);
        token = readout.Stamp.Token;
        return true;
    }

    private static bool IsPatternTargeted(TargetingPattern pattern) => pattern.IsCenterAnchored;

    /// <summary>
    /// 列出居中锚点模式可放置的全部格位、覆盖格坐标与覆盖内占位单位。
    /// Reach 只裁决锚点；覆盖格由战场拓扑边界裁决，不再被 Reach 截断（TGT-01）。
    /// </summary>
    private IReadOnlyList<(string PositionId, IReadOnlyList<int> Cells, IReadOnlyList<int> TargetUnitIds)> PatternAnchors(
        TargetingPattern pattern, UnitId actorId)
    {
        var battle = _match.State.Battle;
        var battlefield = battle.Battlefield;
        var origin = battlefield.FindPosition(battle.Units.First(unit => unit.Id == actorId).PositionId);
        if (origin is null) return [];
        var anchors = new List<(string PositionId, IReadOnlyList<int> Cells, IReadOnlyList<int> TargetUnitIds)>();
        foreach (var anchor in battlefield.Positions.OrderBy(position => position.Cell))
        {
            if (battlefield.Distance(origin, anchor) > pattern.Reach) continue;
            var cells = new List<int>(pattern.Offsets.Count);
            var complete = true;
            foreach (var offset in pattern.Offsets)
            {
                var cell = offset == 0
                    ? anchor
                    : battlefield.Step(anchor.Id, Math.Sign(offset), Math.Abs(offset));
                if (cell is null)
                {
                    complete = false;
                    break;
                }
                cells.Add(cell.Cell);
            }
            if (!complete) continue;
            IReadOnlyList<int> targets = battle.Positions
                .Where(position => cells.Contains(position.Cell) && position.OccupantUnitId is not null)
                .Select(position => position.OccupantUnitId!.Value)
                .OrderBy(id => id)
                .Select(id => id.Value)
                .ToArray();
            anchors.Add((anchor.Id, cells, targets));
        }
        return anchors;
    }

    private static SimulationFrame? TryAdvance(
        SimulationSession simulation,
        string actionId,
        int? target,
        int? optionId = null,
        string? optionVersion = null,
        string? skillInstanceId = null,
        string? skillOrderInstanceId = null,
        string? targetPositionId = null)
    {
        var next = simulation.Advance(new PlanStep(
            actionId,
            target is int unitId ? new UnitId(unitId) : null,
            optionId,
            optionVersion,
            skillInstanceId,
            skillOrderInstanceId,
            targetPositionId));
        if (next.Steps.Count == simulation.Steps.Count || next.Frames.Count == 0)
            return null;
        var frame = next.Frames[^1];
        return frame.Reject is null ? frame : null;
    }

}
