namespace AtbDuel.Kernel;

internal sealed partial class KernelMatch
{
    /// <summary>
    /// 根据权威回放日志重建对局，并校验版本、规则集、
    /// 配置摘要、每条命令的结果，以及最终 Revision/结果摘要。
    /// </summary>
    public static ReplayResult Replay(ReplayLog log, KernelRuleset ruleset)
    {
        if (log is null || log.Units is null || log.Skills is null || log.Commands is null ||
            log.RulesetId is null || log.ConfigurationDigest is null || log.FinalDigest is null)
        {
            return ReplayResult.Fail(ReplayFailureCode.MalformedLog);
        }

        if (log.FormatVersion != ReplayLog.CurrentFormatVersion)
        {
            return ReplayResult.Fail(ReplayFailureCode.UnsupportedFormat);
        }

        if (!string.Equals(log.RulesetId, ruleset.Id, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.RulesetMismatch);
        }

        if (log.Battlefield is null
            || !string.Equals(log.Battlefield.Signature, ruleset.EffectiveBattlefield.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (log.PhaseGraph is null
            || !string.Equals(log.PhaseGraph.Signature, ruleset.EffectivePhaseGraph.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (log.Visibility is null
            || !string.Equals(log.Visibility.Signature, ruleset.EffectiveVisibility.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (log.Rules is null
            || !string.Equals(log.Rules.Signature, ruleset.EffectiveRuleSet.Signature, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        var units = log.Units.ToArray();
        Dictionary<string, SkillProfile> skills;
        string actualConfigDigest;
        try
        {
            skills = KernelProfileFreeze.CopySkills(log.Skills);
            actualConfigDigest = KernelCanonical.ComputeConfigurationDigest(
                log.FormatVersion,
                log.RulesetId,
                log.Seed,
                units,
                skills,
                log.Battlefield,
                log.PhaseGraph,
                log.Visibility,
                log.Rules);
        }
        catch (ArgumentException)
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        if (!string.Equals(actualConfigDigest, log.ConfigurationDigest, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        KernelMatch rebuilt;
        try
        {
            rebuilt = Create(
                log.Seed,
                units,
                ruleset.Policies,
                ruleset.Actions,
                skills,
                log.RulesetId,
                ruleset.EffectiveCapabilities,
                ruleset.EffectiveModules,
                ruleset.OrderActions,
                ruleset.TickEndObserver,
                log.Battlefield,
                log.PhaseGraph,
                log.Visibility,
                ruleset.EffectiveRuleSet);
        }
        catch (ArgumentException)
        {
            return ReplayResult.Fail(ReplayFailureCode.ConfigurationMismatch);
        }

        for (var i = 0; i < log.Commands.Count; i++)
        {
            var command = log.Commands[i];
            if (command is null)
            {
                return ReplayResult.Fail(ReplayFailureCode.MalformedCommand, i);
            }

            var code = ApplyReplayCommand(rebuilt, command);
            if (code is ReplayFailureCode failureCode)
            {
                return ReplayResult.Fail(failureCode, i);
            }
        }

        var verified = rebuilt.ExportReplay();
        if (verified.FinalRevision != log.FinalRevision)
        {
            return ReplayResult.Fail(ReplayFailureCode.FinalRevisionMismatch);
        }

        if (!string.Equals(verified.FinalDigest, log.FinalDigest, StringComparison.Ordinal))
        {
            return ReplayResult.Fail(ReplayFailureCode.FinalDigestMismatch);
        }

        return ReplayResult.Success(rebuilt);
    }

    /// <summary>
    /// 权威导出内容包括初始配置、已接受命令和摘要。
    /// 该数据包含隐藏事实；按观察者过滤必须由上层 Authority 投影层执行。
    /// </summary>
    public ReplayLog ExportReplay()
    {
        var units = _initialUnits.ToArray();
        var skills = KernelProfileFreeze.CopySkills(_skills);
        var commands = _commands.Select(CloneCommand).ToArray();
        var phaseGraph = _state.Battle.PhaseGraph;
        var visibility = _state.Battle.Visibility;
        var configurationDigest = KernelCanonical.ComputeConfigurationDigest(
            ReplayLog.CurrentFormatVersion,
            _rulesetId,
            _initialSeed,
            units,
            skills,
            _battlefield,
            phaseGraph,
            visibility,
            _ruleSet);
        var finalDigest = KernelCanonical.ComputeFinalDigest(
            configurationDigest,
            _rulesetId,
            commands,
            _state,
            _events);
        return new ReplayLog
        {
            FormatVersion = ReplayLog.CurrentFormatVersion,
            RulesetId = _rulesetId,
            Seed = _initialSeed,
            Units = units,
            Skills = skills,
            Commands = commands,
            ConfigurationDigest = configurationDigest,
            FinalRevision = _state.Meta.Revision,
            FinalDigest = finalDigest,
            Battlefield = _battlefield,
            PhaseGraph = phaseGraph,
            Visibility = visibility,
            Rules = _ruleSet,
        };
    }
    private static ReplayFailureCode? ApplyReplayCommand(KernelMatch match, KernelCommandRecord command)
    {
        switch (command.CommandId)
        {
            case KernelCommandIds.BeginBattle:
                if (command.Plan is not null || command.UnitId is not null || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.BeginBattle() ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.RegisterOrderAbility:
                if (command.Plan is not null || command.UnitId is not UnitId orderUnit
                    || command.OrderId is not int orderId || command.NewTarget is not null
                    || command.AssemblyTrigger is not null || command.Frozen is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.RegisterOrderAbility(orderUnit, orderId) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.SetFrozen:
                if (command.Plan is not null || command.UnitId is not UnitId frozenUnit
                    || command.Frozen is not bool frozen || command.NewTarget is not null
                    || command.AssemblyTrigger is not null || command.OrderId is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.SetFrozen(frozenUnit, frozen) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.AdvanceTick:
                if (command.Plan is not null || command.UnitId is not null || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.AdvanceTick() ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.SubmitPlan:
                if (command.Plan is null || command.UnitId is not null || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                if (command.RootOperationId is OperationId operationId
                    && string.IsNullOrWhiteSpace(operationId.Value))
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.SubmitPlan(
                    new KernelPlan(command.Plan.Steps),
                    command.RootOperationId,
                    generateRootOperationId: command.RootOperationId is not null).Accepted
                    ? null
                    : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.Kill:
                if (command.Plan is not null || command.UnitId is not UnitId killTarget || command.NewTarget is not null || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.Kill(killTarget) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.RescheduleTarget:
                if (command.Plan is not null || command.UnitId is not UnitId unitId || command.NewTarget is not int newTarget || command.AssemblyTrigger is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                return match.TryRescheduleTarget(unitId, newTarget) ? null : ReplayFailureCode.CommandRejected;

            case KernelCommandIds.CommitAssemblyChange:
                if (command.Plan is not null || command.UnitId is not UnitId assemblyUnit || command.NewTarget is not null)
                {
                    return ReplayFailureCode.MalformedCommand;
                }

                var trigger = command.AssemblyTrigger ?? AssemblyChangeTrigger.ExternalCommand;
                return match.CommitAssemblyChange(assemblyUnit, trigger) ? null : ReplayFailureCode.CommandRejected;

            default:
                return ReplayFailureCode.UnsupportedCommand;
        }
    }
    private static KernelCommandRecord CloneCommand(KernelCommandRecord command) => command with
    {
        Plan = command.Plan is null ? null : new KernelPlan(command.Plan.Steps),
    };
}
