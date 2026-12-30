namespace AtbDuel.Characters;

public sealed partial class CharacterDomain
{
    /// <summary>
    /// 在内嵌资源域世界中完整执行一个订单宏。该操作不消耗外部 Tick、
    /// 行动或锁成本；行动本身如何消耗由 ATB 层决定（R3）。
    /// 合法性会根据后端预览重新检查（Q6 保守默认规则）。
    /// </summary>
    public OrderMacroResult ExecuteOrderMacro(ModuleInstanceId moduleId, int maxSchedulerTicks, int? causeEventId = null)
    {
        if (maxSchedulerTicks < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSchedulerTicks), "Scheduler tick bound must be at least 1.");
        }

        if (_frozen) return new OrderMacroResult(false, DomainRejectCode.DomainFrozen, _frozenReason, null);
        if (FindModule(moduleId) is not OrderModuleInstance order)
        {
            return new OrderMacroResult(false, DomainRejectCode.NotAnOrderModule, null, null);
        }

        if (!order.Installed)
        {
            return new OrderMacroResult(false, DomainRejectCode.ModuleNotInstalled, null, null);
        }

        if (!order.Enabled)
        {
            return new OrderMacroResult(false, DomainRejectCode.ModuleUnavailable, null, null);
        }

        if (!_lifecycle.CanExecute(order))
        {
            return new OrderMacroResult(false, DomainRejectCode.OrderLifecycleRejected, null, null);
        }

        var preview = _backend.PreviewOrder(order.Definition);
        if (!preview.Feasible)
        {
            return new OrderMacroResult(false, DomainRejectCode.OrderInfeasible, preview.ErrorCode, null);
        }

        var execution = _backend.ExecuteOrder(order.Definition, maxSchedulerTicks);
        if (execution.Outcome == OrderMacroOutcome.Faulted || IsWorldFaulted)
        {
            Freeze("commit-faulted");
        }
        if (execution.Outcome == OrderMacroOutcome.NotStarted)
        {
            return new OrderMacroResult(false, DomainRejectCode.BackendRejected, execution.ErrorCode, execution);
        }

        foreach (var stage in execution.Stages)
        {
            AddEvent(
                new OrderStageTransitionedEvent(
                    NextEventSequence(),
                    order.Id,
                    stage.SchedulerTick,
                    stage.State,
                    stage.StageIndex,
                    stage.StageName,
                    stage.StageOk,
                    stage.DeliveredJars,
                    stage.TotalJars),
                causeEventId);
        }

        _lifecycle.RecordOutcome(order, execution.Outcome);
        AddEvent(
            new OrderMacroCompletedEvent(
                NextEventSequence(),
                order.Id,
                execution.Outcome,
                execution.DeliveredJars,
                execution.TotalJars),
            causeEventId);
        RefreshMonitors(MonitorRefreshReason.OrderExecuted, causeEventId);
        return new OrderMacroResult(true, null, execution.ErrorCode, execution);
    }

    /// <summary>
    /// 根据最近一次监视读数令牌校验订单行动，并由后端重新检查
    /// 可行性（Q6 保守默认规则：读数属于派生缓存）。
    /// 此方法为纯校验，不修改状态，也不暴露隐藏的资源或订单明细。
    /// </summary>
    public OrderActionPreviewResult PreviewOrderAction(ModuleInstanceId orderId, string? readoutToken)
    {
        if (_frozen)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.Unavailable, 0, 0);
        }

        if (FindModule(orderId) is not OrderModuleInstance order)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.NotFound, 0, 0);
        }

        if (!order.Installed || !order.Enabled || !_lifecycle.CanExecute(order))
        {
            return new OrderActionPreviewResult(OrderActionReadiness.Unavailable, 0, 0);
        }

        if (string.IsNullOrWhiteSpace(readoutToken))
        {
            return new OrderActionPreviewResult(OrderActionReadiness.ReadoutRequired, 0, 0);
        }

        if (!ReadoutStamp.TryParse(readoutToken, out var stamp) ||
            !_readouts.TryGetValue(orderId, out var readout) ||
            readout.Stamp != stamp)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.ReadoutStale, 0, 0);
        }

        // 在行动执行时再次进行权威校验；若后端状态自上次读数后发生变化，
        // 则缓存令牌应视为过期，不得静默信任。
        var authoritative = _backend.PreviewOrder(order.Definition);
        if (authoritative.BackendVersion != readout.Stamp.BackendVersion ||
            authoritative.Feasible != readout.Feasible ||
            authoritative.TotalJars != readout.TotalJars ||
            authoritative.PlannerCost != readout.PlannerCost)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.ReadoutStale, 0, 0);
        }

        if (!readout.Feasible)
        {
            return new OrderActionPreviewResult(OrderActionReadiness.Infeasible, 0, 0);
        }

        return new OrderActionPreviewResult(
            OrderActionReadiness.Feasible,
            authoritative.TotalJars,
            authoritative.PlannerCost);
    }

    /// <summary>
    /// 只有读数令牌仍然有效且权威
    /// 预览确认可行时，才执行订单行动；失败、阻断和取消均映射为终态结果，
    /// 不回滚此前已经提交到内嵌世界的变更。
    /// </summary>
    public OrderActionAttemptResult ExecuteOrderAction(
        ModuleInstanceId orderId,
        string? readoutToken,
        int maxSchedulerTicks,
        int? causeEventId = null)
    {
        if (maxSchedulerTicks < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSchedulerTicks), "Scheduler tick bound must be at least 1.");
        }

        var preview = PreviewOrderAction(orderId, readoutToken);
        if (preview.Readiness != OrderActionReadiness.Feasible)
        {
            return new OrderActionAttemptResult(preview.Readiness, null);
        }

        var macro = ExecuteOrderMacro(orderId, maxSchedulerTicks, causeEventId);
        if (macro.Execution is { } execution)
        {
            return new OrderActionAttemptResult(OrderActionReadiness.Feasible, execution);
        }

        var readiness = macro.Reject switch
        {
            DomainRejectCode.OrderInfeasible => OrderActionReadiness.Infeasible,
            DomainRejectCode.NotAnOrderModule => OrderActionReadiness.NotFound,
            _ => OrderActionReadiness.Unavailable,
        };
        return new OrderActionAttemptResult(readiness, null);
    }
    private void RefreshMonitors(MonitorRefreshReason reason, int? causeEventId = null)
    {
        var next = new Dictionary<ModuleInstanceId, OrderMonitorReadout>();
        foreach (var module in _modules)
        {
            if (module is not OrderModuleInstance order || !order.Installed || !order.Enabled)
            {
                continue;
            }

            var preview = _backend.PreviewOrder(order.Definition);
            var stamp = new ReadoutStamp(_lastWorldTick, _assemblyVersion, preview.BackendVersion);

            // 根据当前快照与引擎已转发的未来增量，推导“执行一次后”的预期资源状态。
            // 这只是预测：不会向引擎写入数据
            //（CaptureResource 只读），不会访问 MatchState，
            // 且只保存在拥有者私有读数中，并与其失效键使用相同版本标记。
            var current = _backend.CaptureResource();
            var expected = new ExpectedResourceView(
                current.BackendVersion,
                current.JarCount,
                current.JarCapacity,
                current.LiquidStocks,
                preview.LiquidConsumed,
                preview.LiquidRecovered,
                preview.LiquidTransferred,
                preview.SessionRevision);

            next[order.Id] = new OrderMonitorReadout(
                order.Id,
                stamp,
                preview.Feasible,
                preview.ErrorCode,
                preview.PlannerCost,
                preview.TotalJars,
                expected);
            AddEvent(
                new OrderMonitorRefreshedEvent(
                    NextEventSequence(),
                    order.Id,
                    stamp,
                    preview.Feasible,
                    preview.ErrorCode,
                    reason),
                causeEventId);
        }

        _readouts = next;
    }
}
