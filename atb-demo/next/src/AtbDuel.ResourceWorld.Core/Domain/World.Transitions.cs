namespace AtbDuel.ResourceWorld.Core.Domain;

internal sealed partial class World
{
    /// <summary>
    /// 订阅成功提交后的只读观察。回调在提交发布后同步执行，收到的是该次提交之后的资源快照；
    /// 回调期间禁止向此 World 发起写命令。订阅者异常不会改变已经提交的结果。
    /// </summary>
    public IDisposable ObserveCommits(Action<WorldCommitRecord> observer) => _observers.ObserveCommits(observer);

    internal void EnterObserver() => _observers.EnterObserver();

    internal void ExitObserver() => _observers.ExitObserver();

    /// <summary>
    /// 注册提交后观察者。原型阶段只供 Core 内部与测试使用，不公开为宿主 API。
    /// 注册/注销使用写时复制，正在通知的一批观察者不会被中途改变。
    /// </summary>
    internal void RegisterCommitObserver(IWorldCommitObserver observer) => _observers.Register(observer);

    internal IReadOnlyList<ICommitParticipant> CommitParticipants => _participants.Participants;

    /// <summary>
    /// 注册提交参与者。参与者必须在世界产生第一次提交之前注册；同一事实种类只能有一个应用者。
    /// </summary>
    internal void RegisterCommitParticipant(ICommitParticipant participant) =>
        _participants.Register(participant, _commitLedger.HasAnyCommit);


    internal bool UnregisterCommitObserver(IWorldCommitObserver observer) => _observers.Unregister(observer);

    // ExecutionEventStream 使用同一重入边界，防止事件回调中再次写入 World。


    /// <summary>观察者异常记录；只用于诊断，不参与提交结果。</summary>
    internal IReadOnlyList<string> CommitObserverErrors => _observers.ObserverErrors;

    /// <summary>快照捕获失败记录，与观察者回调异常分开。</summary>
    internal IReadOnlyList<string> CommitSnapshotErrors => _observers.SnapshotErrors;

    internal CommitObservationDiagnostics CreateCommitObservationDiagnostics() =>
        _observers.CreateDiagnostics();

    /// <summary>
    /// 捕获提交后的资源世界快照。调用方必须确保版本已经发布，且当前不在观察回调中。
    /// 该方法只读取状态，不修改任何 Zone/Workbench。
    /// </summary>
    internal WorldResourceSnapshot CaptureResourceSnapshot() =>
        _resourceSnapshotCache.Capture(
            new[] { Resource, Main, Secondary, Order },
            Version,
            ZoneVersion);

    private void NotifyCommitted(
        TransitionKind kind,
        int? executionId,
        WorldTransitionScope scope,
        CommitIdentity identity,
        IReadOnlyList<ICommitFact> facts,
        IReadOnlyList<QueueVersionInfo> changedQueues,
        IReadOnlyList<ChannelVersionInfo> changedChannels)
    {
        var changed = new List<ZoneCommitInfo>();
        foreach (var zone in new[] { Resource, Main, Secondary, Order })
        {
            if (scope.ChangedZones.Contains(zone))
            {
                changed.Add(new ZoneCommitInfo(
                    _topology.ZoneIndexOf(zone), zone.Name, ZoneVersion(zone), zone.WorkbenchId, zone.Generation));
            }
        }

        var commit = new CommitInfo(
            kind,
            executionId,
            Version,
            Array.AsReadOnly(changed.ToArray()),
            Identity: identity,
            Facts: facts,
            ChangedQueues: changedQueues,
            ChangedChannels: changedChannels,
            Context: new CommitContext(
                identity.IncarnationId,
                identity.CommitId,
                kind,
                executionId,
                CommitPhase.Notify,
                ChangedChannels: changedChannels));

        _observers.NotifyCommitted(commit, CaptureResourceSnapshot);
    }

    private void GuardNotObserving(string operation)
    {
        if (_observers.IsNotifying)
        {
            throw new InvalidOperationException($"观察回调中不能{operation}。");
        }
    }

    /// <summary>
    /// 执行一次世界级基本转移：先验证，再修改，最后按固定区序统一发布。
    /// 拒绝的转移不得留下任何已登记变更；调用方应把可失败条件放在修改之前。
    /// </summary>
    internal WorldCommandResult RunTransition(
        TransitionKind kind,
        int? executionId,
        Func<WorldTransitionScope, WorldCommandResult> body,
        string? logicalActionId = null)
    {
        ArgumentNullException.ThrowIfNull(body);

        if (_observers.IsNotifying)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.ReentrantMutation,
                "观察回调中不能重入世界写命令。"));
        }

        if (_commandDepth > 0)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.ReentrantMutation,
                "世界写命令不能重入。"));
        }

        if (_commitFaulted)
        {
            return Record(WorldCommandResult.Reject(
                WorldCommandRejection.InvalidState,
                "世界已进入提交故障状态，拒绝新的普通提交。"));
        }

        _commandDepth++;
        try
        {
            var scope = new WorldTransitionScope(
                kind,
                executionId,
                _commitLedger.NextCandidateId,
                new IntentLedger(IncarnationId, kind, logicalActionId ?? DefaultLogicalActionId(kind)));
            var identity = new CommitIdentity(
                IncarnationId,
                new CommitId(scope.CandidateCommitId),
                logicalActionId ?? DefaultLogicalActionId(kind));
            _activeScope = scope;
            WorldCommandResult result;
            try
            {
                result = body(scope);
            }
            catch (Exception exception) when (scope.HasAnyChange)
            {
                // 修改阶段发生程序异常：已经开始的提交不能当作普通拒绝回滚，
                // 也不应被记录为成功提交。世界进入故障状态，等待恢复方案。
                _commitLedger.ConsumeId();
                return Record(RecordFault(
                    scope, kind, executionId, identity, exception, CommitPhase.ResourceMutation));
            }

            if (!result.Accepted)
            {
                if (scope.HasAnyChange)
                {
                    var exception = new InvalidOperationException(
                        $"被拒绝的 {kind} 转移仍修改了状态，违反零副作用契约。");
                    _commitLedger.ConsumeId();
                    return Record(RecordFault(
                        scope, kind, executionId, identity, exception, CommitPhase.ResourceMutation));
                }

                return Record(result);
            }

            // BusinessIntent.ExpectedFactKinds 是成功提交的事实契约，不只是描述性元数据。
            // 缺失事实意味着业务状态已 Apply、但提交无法证明其声明的领域结果；必须进入
            // CommitFaulted，而不能把缺少事实的状态发布成成功提交。
            //
            // 契约由转移体自己登记（scope.Ledger.Register），不由 World 按 TransitionKind 强制：
            // 合成转移体可以只验证参与者/版本语义而不声明业务意图。
            var missingExpectedFacts = WorldTransitionFactContract.FindMissingExpectedFacts(
                scope.Ledger.Intents, scope.Facts);
            if (missingExpectedFacts.Count > 0)
            {
                var detail = string.Join(
                    ", ",
                    missingExpectedFacts.Select(item => $"{item.Kind}（期望 {item.Expected}，实际 {item.Actual}）"));
                _commitLedger.ConsumeId();
                return Record(RecordFault(
                    scope,
                    kind,
                    executionId,
                    identity,
                    new InvalidOperationException($"转移 {kind} 未产生业务意图声明的事实：{detail}。"),
                    CommitPhase.Validate));
            }

            // 先提供候选身份供只读 Validate 使用；普通拒绝不消耗正式 CommitId。
            // Validate 若抛异常，或在已修改状态后拒绝，则形成故障提交并消耗该编号。
            var participants = _participants.SelectForFacts(scope.Facts);
            // 参与者上下文携带预发布区/队列版本：CommitInfo 携带发布后版本，两者语义不同。
            IReadOnlyList<ZoneCommitInfo> participantChangedZones = Array.AsReadOnly(scope.ChangedZones
                .Select(zone => new ZoneCommitInfo(_topology.ZoneIndexOf(zone), zone.Name, ZoneVersion(zone), zone.WorkbenchId, zone.Generation))
                .OrderBy(info => info.ZoneIndex)
                .ToArray());
            IReadOnlyList<QueueVersionInfo> participantChangedQueues = Array.AsReadOnly(scope.QueueChanges
                .Select(queue => new QueueVersionInfo(_topology.QueueName(queue), queue.Version, _topology.QueueWorkbenchId(queue)))
                .ToArray());
            IReadOnlyList<ChannelVersionInfo> participantChangedChannels = Array.AsReadOnly(scope.ChannelChanges
                .Select(channel => new ChannelVersionInfo(channel.Boundary.ToString(), channel.Version))
                .ToArray());
            var participantContext = new CommitContext(
                identity.IncarnationId,
                identity.CommitId,
                kind,
                scope.HasAssignedExecutionId ? scope.ExecutionId : executionId,
                CommitPhase.Validate,
                participantChangedZones,
                participantChangedQueues,
                participantChangedChannels);

            var participantValidation = WorldCommitParticipantPipeline.Validate(
                participants,
                participantContext,
                scope.Facts,
                scope.HasAnyChange);
            if (participantValidation.Failure is { } validationFailure)
            {
                _commitLedger.ConsumeId();
                return Record(RecordFault(
                    scope, kind, executionId, identity, validationFailure, CommitPhase.Validate));
            }

            if (participantValidation.Rejection is { } participantRejection)
            {
                return Record(participantRejection);
            }

            try
            {
                if (scope.HasAssignedExecutionId)
                {
                    // 编号只在转移成功提交时推进；提交期冲突属于故障，不是普通拒绝。
                    CommitExecutionId(scope.ExecutionId!.Value);
                }
            }
            catch (Exception exception)
            {
                _commitLedger.ConsumeId();
                return Record(RecordFault(
                    scope, kind, executionId, identity, exception, CommitPhase.Identity));
            }

            var participantApply = WorldCommitParticipantPipeline.Apply(
                participants,
                participantContext with { Phase = CommitPhase.Apply },
                scope.Facts);
            if (participantApply.Failure is { } applyFailure)
            {
                _commitLedger.ConsumeId();
                return Record(RecordFault(
                    scope, kind, executionId, identity, applyFailure, CommitPhase.Apply,
                    participantApply.AppliedParticipants));
            }

            // Validate 全部通过后才正式消耗提交编号；此前的普通拒绝不推进序列。
            _commitLedger.ConsumeId();
            scope.Commit();

            // 提交后阶段（发布 / 落账 / 通知）一旦抛异常，状态已修改但账本可能未落，
            // 世界必须进入故障态，而不是让状态与账本静默分叉后继续接受普通写命令。
            // 这一段与 body 的异常处理对称：两个阶段的异常都进入故障态。
            try
            {
                Publish(scope);

                var changed = scope.ChangedZones
                    .Select(zone => new ZoneCommitInfo(_topology.ZoneIndexOf(zone), zone.Name, ZoneVersion(zone), zone.WorkbenchId, zone.Generation))
                    .OrderBy(info => info.ZoneIndex)
                    .ToList();

                // Lock 这类“提交时才分配编号”的转移，信封与观察者都应看到已提交的执行编号，
                // 而不是调用方传入的 null。
                var effectiveExecutionId = scope.HasAssignedExecutionId ? scope.ExecutionId : executionId;
                IReadOnlyList<QueueVersionInfo> changedQueues = Array.AsReadOnly(scope.QueueChanges
                    .Select(queue => new QueueVersionInfo(_topology.QueueName(queue), queue.Version, _topology.QueueWorkbenchId(queue)))
                    .ToArray());
                IReadOnlyList<ChannelVersionInfo> changedChannels = Array.AsReadOnly(scope.ChannelChanges
                    .Select(channel => new ChannelVersionInfo(channel.Boundary.ToString(), channel.Version))
                    .ToArray());
                var envelope = CommitEnvelope.Create(
                    identity, kind, effectiveExecutionId, scope.Facts, changed, changedQueues, changedChannels);
                _commitLedger.Append(envelope);

                NotifyCommitted(
                    kind, effectiveExecutionId, scope, identity, envelope.Facts, changedQueues, changedChannels);
            }
            catch (Exception exception)
            {
                return Record(RecordFault(
                    scope, kind, executionId, identity, exception, CommitPhase.Publish));
            }

            return Record(result);
        }
        finally
        {
            _activeScope = null;
            _commandDepth--;
        }
    }

    private static string DefaultLogicalActionId(TransitionKind kind) =>
        kind.ToString().ToLowerInvariant();

    private WorldCommandResult RecordFault(
        WorldTransitionScope scope,
        TransitionKind kind,
        int? executionId,
        CommitIdentity? identity,
        Exception exception,
        CommitPhase phase,
        IReadOnlyList<string>? appliedParticipants = null)
    {
        _commitFaulted = true;
        // ExecutionLock allocates its ID inside the transition scope; the caller's
        // executionId is intentionally null until that allocation has committed.
        var faultExecutionId = scope.HasAssignedExecutionId ? scope.ExecutionId : executionId;
        var faultCount = _commitLedger.AddFault(new CommitFaultRecord(
            IncarnationId,
            identity?.CommitId,
            kind,
            faultExecutionId,
            phase,
            new FaultSite(kind, phase, $"{kind}.{phase}"),
            exception.Message,
            scope.ChangedZones.Select(zone => zone.Name).ToList(),
            scope.Facts.Select(fact => fact.Kind).ToList(),
            appliedParticipants,
            scope.Ledger.Intents.Count,
            scope.Ledger.PlannedPrimitives,
            scope.Ledger.AppliedPrimitives,
            scope.Ledger.FactDrafts.Count));
        scope.Ledger.TryFault(faultCount);

        return WorldCommandResult.Reject(
            WorldCommandRejection.CommitFaulted,
            $"提交在 {kind}.{phase} 阶段进入故障状态：{exception.Message}");
    }

    private void Publish(WorldTransitionScope scope)
    {
        // 固定区序让多个区的观察者看到同样的发布顺序，不依赖 HashSet 枚举顺序。
        foreach (var zone in new[] { Resource, Main, Secondary, Order })
        {
            if (scope.ChangedZones.Contains(zone))
            {
                zone.NotifyChanged();
            }
        }
    }

    private WorldCommandResult Record(WorldCommandResult result)
    {
        LastCommand = result;
        return result;
    }

    private List<string> ValidateForSeal() =>
        WorldSealValidator.Validate([Resource, Main, Secondary, Order]);

    private bool AnyZoneContains(Jar jar) =>
        Resource.Jars.Contains(jar) || Main.Jars.Contains(jar) ||
        Secondary.Jars.Contains(jar) || Order.Jars.Contains(jar);

    /// <summary>
    /// 已卸载工作台是否仍持有这只 jar。
    /// <see cref="Zone.CheckDetach"/> 的策略 B 允许卸载时保留实例自带的 jar；
    /// 这些 jar 不在任何 <see cref="Zone.Jars"/> 里，若不纳入唯一性检查，
    /// 同一只 jar 可以同时属于一个已卸载工作台与一个区。
    /// </summary>
    private bool AnyDetachedWorkbenchContains(Jar jar)
    {
        foreach (var workbench in _topology.KnownWorkbenches)
        {
            if (workbench.Jars.Contains(jar)) return true;
        }

        return false;
    }

    /// <summary>
    /// 世界里是否已存在携带同一 <see cref="Jar.Id"/> 的另一只罐子。
    /// 引用重复由 <see cref="AnyZoneContains"/> 单独拒绝，因此这里排除自身引用。
    /// </summary>
    private bool AnyZoneHoldsJarId(Jar jar) =>
        ZoneHoldsJarId(Resource, jar) || ZoneHoldsJarId(Main, jar) ||
        ZoneHoldsJarId(Secondary, jar) || ZoneHoldsJarId(Order, jar);

    /// <summary>已卸载工作台里是否已有携带同一 <see cref="Jar.Id"/> 的另一只罐子。</summary>
    private bool AnyDetachedWorkbenchHoldsJarId(Jar jar)
    {
        foreach (var workbench in _topology.KnownWorkbenches)
        {
            foreach (var existing in workbench.Jars)
            {
                if (!ReferenceEquals(existing, jar) && existing.Id == jar.Id) return true;
            }
        }

        return false;
    }

    private static bool ZoneHoldsJarId(Zone zone, Jar jar)
    {
        foreach (var existing in zone.Jars)
        {
            if (!ReferenceEquals(existing, jar) && existing.Id == jar.Id)
            {
                return true;
            }
        }

        return false;
    }

    private bool Owns(Zone zone) =>
        ReferenceEquals(zone, Resource) || ReferenceEquals(zone, Main) ||
        ReferenceEquals(zone, Secondary) || ReferenceEquals(zone, Order);

}
