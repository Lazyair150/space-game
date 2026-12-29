namespace AtbDuel.Characters;

/// <summary>
/// 角色资源域负责持有私有内嵌世界端口、模块个体、装配
/// 记录与版本、生产运行时、派生订单读数，以及单个单位的内部历史。
/// 它不处理 ATB 回合、战场格、生命值、行动锁或回合时序。
/// 所有变更均具有确定性，并在状态、版本和事件发生变化前完成校验。
/// </summary>
public sealed class CharacterDomain : IDisposable
{
    private readonly CharacterDomainSetup _setup;
    private ICharacterDomainBackend _backend;
    private IOrderLifecyclePolicy _lifecycle;
    private readonly List<ModuleInstance> _modules = [];
    private readonly List<AssemblyChangeRecord> _changes = [];
    private readonly List<DomainEvent> _events = [];
    private readonly IReadOnlyList<ModuleInstance> _moduleView;
    private readonly IReadOnlyList<AssemblyChangeRecord> _changeView;
    private readonly IReadOnlyList<DomainEvent> _eventView;
    private Dictionary<ModuleInstanceId, OrderMonitorReadout> _readouts = [];
    private int _nextModuleValue = 1;
    private int _changeSequence;
    private int _eventSequence;
    private int _assemblyVersion = 1;
    private int _lastWorldTick;
    private bool _frozen;
    private string? _frozenReason;
    private bool _configurationLocked;
    private bool _disposed;

    private CharacterDomain(
        CharacterDomainSetup setup,
        ICharacterDomainBackend backend,
        IOrderLifecyclePolicy lifecycle)
    {
        _setup = setup;
        _backend = backend;
        _lifecycle = lifecycle;
        _moduleView = _modules.AsReadOnly();
        _changeView = _changes.AsReadOnly();
        _eventView = _events.AsReadOnly();
    }

    public CharacterDomainId Id => _setup.Id;

    public RoleCoreDefinition Role => _setup.Role;

    public ShapeCatalog Shapes => _setup.Shapes;

    public int AssemblyVersion => _assemblyVersion;

    public int LastWorldTick => _lastWorldTick;

    public bool IsFrozen => _frozen;

    public string? FrozenReason => _frozenReason;

    /// <summary>
    /// Authority 接受开战后，配置即被冻结。这与生命周期
    /// <see cref="IsFrozen"/> 是两个独立状态：生产与订单行动仍会在配置锁定后
    /// 继续运行，直到单位死亡或故障使整个资源域冻结。
    /// </summary>
    public bool IsConfigurationLocked => _configurationLocked;

    public bool IsWorldFaulted => _backend.CaptureResource().Faulted;

    /// <summary>
    /// 执行从当前资源域（X）向 <paramref name="target"/>（Y）转移资源的宏事件。
    /// 业务契约（ADR-0029）：这是一个由多个子步骤组成、允许部分提交的宏事件，而非原子交换。
    /// - NotEligible：转移条件不成立，双方状态不变；prep.swap 仍然合法，只是没有附带资源转移。
    /// - Completed：全部子步骤完成，发布两侧 ResourceTransferredDomainEvent 并刷新订单读数。
    /// - Faulted：已完成的子步骤保留，未完成部分不再执行；不发布完成事件，
    ///   双方资源域以 "resource-transfer-faulted" 冻结进入不可恢复终态，阻止继续使用不确定状态。
    /// </summary>
    public ResourceTransferAttempt TransferResourcesTo(CharacterDomain target, int? causeEventId = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (ReferenceEquals(this, target)
            || _frozen || target._frozen
            || IsWorldFaulted || target.IsWorldFaulted
            || _backend is not ICharacterDomainResourceTransferBackend transfer)
        {
            return ResourceTransferAttempt.NotEligible;
        }

        var beforeSourceResource = _backend.CaptureResource();
        var beforeTargetResource = target._backend.CaptureResource();
        HashSet<string>? beforeSourceJars = null;
        HashSet<string>? beforeTargetJars = null;
        if (_backend is ICharacterDomainDetailSource sourceDetails
            && target._backend is ICharacterDomainDetailSource targetDetails)
        {
            beforeSourceJars = sourceDetails.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            beforeTargetJars = targetDetails.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
        }

        ResourceTransferAttempt outcome;
        try
        {
            outcome = transfer.ExecuteResourceTransfer(target._backend);
        }
        catch (Exception)
        {
            // The backend macro is explicitly allowed to partially commit. An exception is
            // therefore indistinguishable from a faulted partial transfer at this boundary:
            // freeze both domains and publish the same structured recovery record rather
            // than allowing either side to continue from an uncertain resource state.
            outcome = ResourceTransferAttempt.Faulted;
        }
        if (outcome == ResourceTransferAttempt.Completed && beforeSourceJars is not null
            && beforeTargetJars is not null
            && _backend is ICharacterDomainDetailSource sourceSnapshot
            && target._backend is ICharacterDomainDetailSource targetSnapshot)
        {
            var afterSourceJars = sourceSnapshot.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            var afterTargetJars = targetSnapshot.CaptureResourceDetails()
                .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id).ToHashSet(StringComparer.Ordinal);
            var leftSource = beforeSourceJars.Count(jarId => !afterSourceJars.Contains(jarId));
            var arrivedAtTarget = afterTargetJars.Count(jarId => !beforeTargetJars.Contains(jarId));
            // 转移边界两侧统计的是同一批实际跨域 JAR；若自定义
            // 明细来源给出的数量不一致，则省略汇总值，不发布猜测结果。
            int? movedJars = leftSource == arrivedAtTarget ? leftSource : null;
            AddEvent(
                new ResourceTransferredDomainEvent(
                    NextEventSequence(),
                    target.Id,
                    ResourceTransferDirection.Outgoing,
                    movedJars),
                causeEventId);
            target.AddEvent(
                new ResourceTransferredDomainEvent(
                    target.NextEventSequence(),
                    Id,
                    ResourceTransferDirection.Incoming,
                    movedJars),
                causeEventId);
        }

        if (outcome == ResourceTransferAttempt.Completed)
        {
            // 资源转移会改变两个内嵌世界的 BackendVersion。派生订单读数
            // 必须立即刷新，确保同一草稿/计划中的后续订单步骤读取
            // 转移后的状态，而不是因读数令牌过期而失败。
            RefreshMonitors(MonitorRefreshReason.ResourceTransferred, causeEventId);
            target.RefreshMonitors(MonitorRefreshReason.ResourceTransferred, causeEventId);
        }

        if (outcome == ResourceTransferAttempt.Faulted)
        {
            var afterSourceResource = _backend.CaptureResource();
            var afterTargetResource = target._backend.CaptureResource();
            var transferredJars = Array.Empty<string>();
            int? untransferredSourceJarCount = null;
            if (beforeSourceJars is not null && beforeTargetJars is not null
                && _backend is ICharacterDomainDetailSource faultSourceSnapshot
                && target._backend is ICharacterDomainDetailSource faultTargetSnapshot)
            {
                var afterTargetJars = faultTargetSnapshot.CaptureResourceDetails()
                    .Zones.SelectMany(zone => zone.Jars).Select(jar => jar.Id)
                    .ToHashSet(StringComparer.Ordinal);
                transferredJars = beforeSourceJars
                    .Where(jarId => afterTargetJars.Contains(jarId))
                    .OrderBy(id => id, StringComparer.Ordinal)
                    .ToArray();
                untransferredSourceJarCount = Math.Max(0, beforeSourceJars.Count - transferredJars.Length);
            }

            var sourceFault = new ResourceTransferFaultedDomainEvent(
                NextEventSequence(),
                target.Id,
                "resource-transfer-faulted",
                beforeSourceResource.BackendVersion,
                afterSourceResource.BackendVersion,
                beforeTargetResource.BackendVersion,
                afterTargetResource.BackendVersion,
                beforeSourceResource.JarCount,
                afterSourceResource.JarCount,
                beforeTargetResource.JarCount,
                afterTargetResource.JarCount,
                transferredJars,
                untransferredSourceJarCount);
            AddEvent(sourceFault, causeEventId);
            target.AddEvent(sourceFault with { Sequence = target.NextEventSequence(), Counterpart = Id }, causeEventId);
            if (!_frozen) Freeze("resource-transfer-faulted", causeEventId);
            if (!target._frozen) target.Freeze("resource-transfer-faulted", causeEventId);
        }

        return outcome;
    }

    public string BackendId => _backend.BackendId;

    public IReadOnlyList<ModuleInstance> Modules => _moduleView;

    public IReadOnlyList<AssemblyChangeRecord> AssemblyChanges => _changeView;

    public IReadOnlyList<DomainEvent> Events => _eventView;

    public IReadOnlyList<OrderMonitorReadout> Readouts =>
        _readouts.Values.OrderBy(r => r.ModuleId.Value).ToArray();

    public OrderMonitorReadout? FindReadout(ModuleInstanceId moduleId) =>
        _readouts.TryGetValue(moduleId, out var readout) ? readout : null;

    /// <summary>
    /// 返回当前资源域中可执行订单模块的定义；如果资源域已冻结、
    /// 模块不存在、未安装/未启用，或
    /// 生命周期策略拒绝执行，则返回 null。此方法为纯查询：调用方可据此解析内容绑定，
    /// 无需访问其他资源域或全局技能表。
    /// </summary>
    public OrderModuleDefinition? FindExecutableOrderDefinition(ModuleInstanceId moduleId)
    {
        if (_frozen ||
            FindModule(moduleId) is not OrderModuleInstance order ||
            !order.Installed ||
            !order.Enabled ||
            !_lifecycle.CanExecute(order))
        {
            return null;
        }

        return order.Definition;
    }

    public static CharacterDomain Create(
        CharacterDomainSetup setup,
        ICharacterDomainBackendFactory factory,
        IOrderLifecyclePolicy? lifecycle = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ArgumentNullException.ThrowIfNull(factory);
        // Freeze the complete configuration graph before validation and before handing
        // it to an injected backend factory. Factories/backends may retain the spec for
        // later fork reconstruction, so they must never receive caller-owned collections.
        var frozenSetup = FreezeSetup(setup);
        ValidateSetup(frozenSetup);
        var backend = factory.Create(new CharacterDomainBackendSpec(frozenSetup.Shapes, frozenSetup))
                      ?? throw new InvalidOperationException("Backend factory returned null.");
        return new CharacterDomain(frozenSetup, backend, lifecycle ?? StatelessOrderLifecyclePolicy.Instance);
    }

    /// <summary>
    /// 创建隔离的事务分叉。分叉拥有独立的后端与策略状态；
    /// 所有影响运行时的字段和模块个体都会被复制，确保已提交分支与废弃分支
    /// 互不可见。
    /// </summary>
    public CharacterDomain CreateFork() => CreateForkCore(preview: false);

    /// <summary>创建临时预览分叉，不消耗后端缓存的事务备用实例。</summary>
    public CharacterDomain CreatePreviewFork() => CreateForkCore(preview: true);

    private CharacterDomain CreateForkCore(bool preview)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_backend is not IForkableCharacterDomainBackend forkableBackend)
        {
            throw new InvalidOperationException(
                $"Backend '{_backend.BackendId}' does not support transactional forks.");
        }

        if (_lifecycle is not IForkableOrderLifecyclePolicy forkableLifecycle)
        {
            throw new InvalidOperationException(
                $"Order lifecycle policy '{_lifecycle.GetType().Name}' does not support transactional forks.");
        }

        var lifecycle = forkableLifecycle.CreateFork();
        var backend = preview && forkableBackend is IPreviewForkableCharacterDomainBackend previewForkable
            ? previewForkable.CreatePreviewFork()
            : forkableBackend.CreateFork();
        try
        {
            var fork = new CharacterDomain(_setup, backend, lifecycle)
            {
                _nextModuleValue = _nextModuleValue,
                _changeSequence = _changeSequence,
                _eventSequence = _eventSequence,
                _assemblyVersion = _assemblyVersion,
                _lastWorldTick = _lastWorldTick,
                _frozen = _frozen,
                _frozenReason = _frozenReason,
                _configurationLocked = _configurationLocked,
                _readouts = new Dictionary<ModuleInstanceId, OrderMonitorReadout>(_readouts),
            };
            foreach (var module in _modules)
            {
                fork._modules.Add(CloneModule(module));
            }

            fork._changes.AddRange(_changes);
            fork._events.AddRange(_events);
            return fork;
        }
        catch
        {
            backend.Dispose();
            throw;
        }
    }

    /// <summary>
    /// 将分叉状态原子地安装到当前根资源域。既有模块个体保留其
    /// 对象身份（调用方可能仍持有其引用）；其可变运行时字段和
    /// 后端会替换为分叉状态。分叉本身随后变为惰性外壳，只能通过
    /// <see cref="Dispose"/> 释放；其后端此时已由当前根资源域接管。
    /// </summary>
    public void AdoptFork(CharacterDomain fork)
    {
        ArgumentNullException.ThrowIfNull(fork);
        ObjectDisposedException.ThrowIf(_disposed, this);
        ObjectDisposedException.ThrowIf(fork._disposed, fork);
        if (!ReferenceEquals(_setup, fork._setup))
        {
            throw new InvalidOperationException("A fork can only be adopted by its originating domain.");
        }

        var liveById = _modules.ToDictionary(m => m.Id);
        foreach (var donor in fork._modules)
        {
            if (liveById.TryGetValue(donor.Id, out var live) && live.GetType() != donor.GetType())
            {
                throw new InvalidOperationException($"Fork module {donor.Id.Value} changed kind.");
            }
        }

        var adopted = new List<ModuleInstance>(fork._modules.Count);
        foreach (var donor in fork._modules)
        {
            if (!liveById.TryGetValue(donor.Id, out var live))
            {
                adopted.Add(donor);
                continue;
            }

            CopyModuleState(live, donor);
            adopted.Add(live);
        }

        _modules.Clear();
        _modules.AddRange(adopted);
        _changes.Clear();
        _changes.AddRange(fork._changes);
        _events.Clear();
        _events.AddRange(fork._events);
        _readouts = new Dictionary<ModuleInstanceId, OrderMonitorReadout>(fork._readouts);
        _nextModuleValue = fork._nextModuleValue;
        _changeSequence = fork._changeSequence;
        _eventSequence = fork._eventSequence;
        _assemblyVersion = fork._assemblyVersion;
        _lastWorldTick = fork._lastWorldTick;
        _frozen = fork._frozen;
        _frozenReason = fork._frozenReason;
        _configurationLocked = fork._configurationLocked;

        var discarded = _backend;
        _backend = fork._backend;
        _lifecycle = fork._lifecycle;
        fork._disposed = true;
        var retained = discarded is IForkableCharacterDomainBackend forkable
            && forkable.RetainAfterFork(_backend);
        if (retained)
        {
            return;
        }

        try
        {
            discarded.Dispose();
        }
        catch
        {
            // 提交已经通过托管状态的原子交换完成；被丢弃后端的清理错误
            // 不得反过来将已成功提交的事务报告为失败。
        }
    }

    private static ModuleInstance CloneModule(ModuleInstance module) => module switch
    {
        ProducerModuleInstance producer => new ProducerModuleInstance(producer.Id, producer.Definition)
        {
            Installed = producer.Installed,
            Enabled = producer.Enabled,
            ElapsedTicks = producer.ElapsedTicks,
            Buffered = producer.Buffered,
            RuntimeBlockReason = producer.RuntimeBlockReason,
        },
        WorkbenchModuleInstance workbench => new WorkbenchModuleInstance(workbench.Id, workbench.Definition)
        {
            Installed = workbench.Installed,
            Enabled = workbench.Enabled,
            Handle = workbench.Handle,
            RuntimeBlockReason = workbench.RuntimeBlockReason,
        },
        OrderModuleInstance order => new OrderModuleInstance(order.Id, order.Definition)
        {
            Installed = order.Installed,
            Enabled = order.Enabled,
        },
        _ => throw new InvalidOperationException($"Unknown module instance type '{module.GetType().Name}'."),
    };

    private static void CopyModuleState(ModuleInstance target, ModuleInstance source)
    {
        target.Installed = source.Installed;
        target.Enabled = source.Enabled;
        if (target is ProducerModuleInstance targetProducer && source is ProducerModuleInstance sourceProducer)
        {
            targetProducer.ElapsedTicks = sourceProducer.ElapsedTicks;
            targetProducer.Buffered = sourceProducer.Buffered;
            targetProducer.RuntimeBlockReason = sourceProducer.RuntimeBlockReason;
        }
        else if (target is WorkbenchModuleInstance targetWorkbench && source is WorkbenchModuleInstance sourceWorkbench)
        {
            targetWorkbench.Handle = sourceWorkbench.Handle;
            targetWorkbench.RuntimeBlockReason = sourceWorkbench.RuntimeBlockReason;
        }
    }

    public ProducerModuleInstance CreateProducer(ProducerModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition = FreezeDefinition(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new ProducerModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public WorkbenchModuleInstance CreateWorkbench(WorkbenchModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition = FreezeDefinition(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new WorkbenchModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public OrderModuleInstance CreateOrder(OrderModuleDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        definition = FreezeDefinition(definition);
        RejectConfigurationCreationIfLocked();
        EnsureValid(ContentValidation.Validate(definition, _setup.Shapes));
        var instance = new OrderModuleInstance(NextModuleId(), definition);
        _modules.Add(instance);
        return instance;
    }

    public ResourceView CaptureResource() => _backend.CaptureResource();

    /// <summary>
    /// 当后端支持时，返回拥有者可见的完整中立快照。
    /// 该方法不会改变通用测试后端所使用的既有聚合 <see cref="CaptureResource"/> 契约。
    /// </summary>
    public ResourceWorldDetailsView? CaptureResourceDetails()
        => (_backend as ICharacterDomainDetailSource)?.CaptureResourceDetails();

    /// <summary>装配变更（配置事实）：安装已创建的模块个体。</summary>
    public AssemblyChangeResult Install(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleAlreadyInstalled, _assemblyVersion);

        BackendModuleHandle? handle = null;
        string? workbenchRuntimeBlockReason = null;
        if (module is WorkbenchModuleInstance workbench)
        {
            var installed = _backend.InstallWorkbench(workbench.Definition);
            if (!installed.Accepted)
            {
                // 后端返回 InvalidArgument，表示当前运行时能力无法激活此配置，
                // 例如形状/液性集合为空
                // 或容量为零。应保留逻辑安装关系并显示运行时
                // 诊断，不应让单个不可用模块导致整场对局编译失败。
                if (string.Equals(installed.ErrorCode, "InvalidArgument", StringComparison.Ordinal))
                {
                    workbenchRuntimeBlockReason = installed.ErrorCode;
                }
                else
                {
                    return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion, installed.ErrorCode);
                }
            }
            else if (installed.Handle is BackendModuleHandle installedHandle)
            {
                handle = installedHandle;
            }
            else
            {
                return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion, "MissingBackendHandle");
            }

            workbench.Handle = handle;
            workbench.RuntimeBlockReason = workbenchRuntimeBlockReason;
        }

        if (module is ProducerModuleInstance producer)
        {
            producer.ElapsedTicks = 0;
            producer.Buffered = 0;
        }

        if (module is WorkbenchModuleInstance wb)
        {
            wb.Handle = handle;
        }

        module.Installed = true;
        module.Enabled = true;
        var committed = CommitChange(AssemblyChangeKind.Install, module);
        if (module is WorkbenchModuleInstance { RuntimeBlockReason: { } reason })
        {
            AddEvent(new WorkbenchRuntimeBlockedEvent(NextEventSequence(), module.Id, reason), null);
        }

        return committed;
    }

    /// <summary>装配变更：卸载模块个体，并释放其运行时/后端附属关系。</summary>
    public AssemblyChangeResult Uninstall(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);

        if (module is WorkbenchModuleInstance workbench)
        {
            if (workbench.Handle is BackendModuleHandle handle && !_backend.RemoveWorkbench(handle))
            {
                return AssemblyChangeResult.Rejected(DomainRejectCode.BackendRejected, _assemblyVersion);
            }

            workbench.Handle = null;
            workbench.RuntimeBlockReason = null;
        }

        if (module is ProducerModuleInstance producer)
        {
            producer.ElapsedTicks = 0;
            producer.Buffered = 0;
        }

        module.Installed = false;
        module.Enabled = false;
        return CommitChange(AssemblyChangeKind.Uninstall, module);
    }

    /// <summary>装配变更：启用已安装的模块个体。</summary>
    public AssemblyChangeResult Enable(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);
        if (module.Enabled) return AssemblyChangeResult.Rejected(DomainRejectCode.AssemblyStateUnchanged, _assemblyVersion);

        module.Enabled = true;
        return CommitChange(AssemblyChangeKind.Enable, module);
    }

    /// <summary>装配变更：停用已安装的模块个体（保留运行时实例，但停止其行为）。</summary>
    public AssemblyChangeResult Disable(ModuleInstanceId moduleId)
    {
        if (_frozen) return FrozenReject();
        if (_configurationLocked) return ConfigurationLockedReject();
        if (FindModule(moduleId) is not { } module) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotFound, _assemblyVersion);
        if (!module.Installed) return AssemblyChangeResult.Rejected(DomainRejectCode.ModuleNotInstalled, _assemblyVersion);
        if (!module.Enabled) return AssemblyChangeResult.Rejected(DomainRejectCode.AssemblyStateUnchanged, _assemblyVersion);

        module.Enabled = false;
        return CommitChange(AssemblyChangeKind.Disable, module);
    }

    /// <summary>
    /// 根据全局唯一的 ATB 世界 Tick，在 Tick 结束时执行生产并刷新常规监视读数。
    /// 资源域不会自行推进 Tick；Authority 每个世界 Tick 按稳定顺序调用一次。
    /// </summary>
    public void OnWorldTickEnd(int worldTick, int? causeEventId = null)
    {
        if (_frozen)
        {
            return;
        }

        if (worldTick <= _lastWorldTick)
        {
            throw new ArgumentOutOfRangeException(nameof(worldTick), "World tick must advance monotonically.");
        }

        _lastWorldTick = worldTick;

        foreach (var module in _modules)
        {
            if (module is not ProducerModuleInstance producer || !producer.Installed || !producer.Enabled)
            {
                continue;
            }

            AdvanceProducer(producer, causeEventId);
        }

        RefreshMonitors(MonitorRefreshReason.WorldTickEnd, causeEventId);
    }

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

    /// <summary>
    /// 战斗开始后，以幂等方式锁定配置。与 <see cref="Freeze"/> 不同，
    /// 此操作仍允许世界 Tick 生产、订单执行和读数刷新继续运行。
    /// </summary>
    public void LockConfiguration()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _configurationLocked = true;
    }

    /// <summary>
    /// 单位死亡或离场时冻结资源域：停止生产、监视读数刷新、量表/行动
    /// 和装配变更，但不重写内嵌世界（ADR-0002/Q8 默认规则）。
    /// </summary>
    public bool Freeze(string reason, int? causeEventId = null)
    {
        if (_frozen)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ArgumentException("Freeze reason is required.", nameof(reason));
        }

        _frozen = true;
        _frozenReason = reason;
        AddEvent(new DomainFrozenEvent(NextEventSequence(), reason), causeEventId);
        return true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _backend.Dispose();
    }

    private void AdvanceProducer(ProducerModuleInstance producer, int? causeEventId = null)
    {
        var definition = producer.Definition;
        var permanentBlock = definition.AmountPerCycle <= 0
            ? "ProductionAmountZero"
            : definition.BufferCapacity <= 0
                ? "BufferCapacityZero"
                : null;
        if (permanentBlock is not null)
        {
            ReportProducerBlocked(producer, permanentBlock, causeEventId);
            return;
        }

        producer.ElapsedTicks++;
        if (producer.ElapsedTicks >= definition.IntervalTicks)
        {
            producer.ElapsedTicks = 0;
            var room = definition.BufferCapacity - producer.Buffered;
            var added = room <= 0 ? 0 : Math.Min(definition.AmountPerCycle, room);
            if (added > 0)
            {
                producer.Buffered += added;
                AddEvent(new ProducerProducedEvent(NextEventSequence(), producer.Id, added, producer.Buffered), causeEventId);
            }
        }

        var delivered = 0;
        var blocked = false;
        while (producer.Buffered > 0)
        {
            var accepted = definition.OutputKind switch
            {
                ProducerOutputKind.Liquid => _backend.AddLiquid(definition.Liquid, 1),
                ProducerOutputKind.Jar => _backend.AddJar(definition.Shape!.Value, definition.Liquid),
                ProducerOutputKind.EmptyJar => _backend.AddJar(definition.Shape!.Value, LiquidKind.Empty),
                _ => false,
            };
            if (!accepted)
            {
                blocked = true;
                break;
            }

            producer.Buffered--;
            delivered++;
        }

        if (delivered > 0)
        {
            AddEvent(
                new ResourceDeliveredEvent(
                    NextEventSequence(),
                    producer.Id,
                    definition.OutputKind,
                    definition.OutputKind is ProducerOutputKind.Jar or ProducerOutputKind.EmptyJar ? definition.Shape : null,
                    definition.Liquid,
                    delivered),
                causeEventId);
        }

        if (blocked)
        {
            ReportProducerBlocked(producer, "ResourceDomainRejectedOutput", causeEventId, suppressRepeated: false);
        }
        else if (delivered > 0)
        {
            producer.RuntimeBlockReason = null;
        }
    }

    private void ReportProducerBlocked(
        ProducerModuleInstance producer,
        string reason,
        int? causeEventId,
        bool suppressRepeated = true)
    {
        if (suppressRepeated && string.Equals(producer.RuntimeBlockReason, reason, StringComparison.Ordinal))
        {
            return;
        }

        producer.RuntimeBlockReason = reason;
        AddEvent(
            new ProducerDeliveryBlockedEvent(NextEventSequence(), producer.Id, producer.Buffered, reason),
            causeEventId);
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

    private AssemblyChangeResult CommitChange(AssemblyChangeKind kind, ModuleInstance module)
    {
        _assemblyVersion++;
        var record = new AssemblyChangeRecord(++_changeSequence, _assemblyVersion, kind, module.Id, module.Kind);
        _changes.Add(record);
        AddEvent(new AssemblyChangedDomainEvent(NextEventSequence(), record), null);
        RefreshMonitors(MonitorRefreshReason.AssemblyChanged);
        return new AssemblyChangeResult(true, null, _assemblyVersion, record);
    }

    private AssemblyChangeResult FrozenReject() =>
        AssemblyChangeResult.Rejected(DomainRejectCode.DomainFrozen, _assemblyVersion, _frozenReason);

    private AssemblyChangeResult ConfigurationLockedReject() =>
        AssemblyChangeResult.Rejected(DomainRejectCode.ConfigurationLocked, _assemblyVersion);

    private void RejectConfigurationCreationIfLocked()
    {
        if (_configurationLocked)
        {
            throw new InvalidOperationException("Configuration is locked after battle start.");
        }
    }

    private ModuleInstance? FindModule(ModuleInstanceId moduleId) =>
        _modules.FirstOrDefault(m => m.Id == moduleId);

    private ModuleInstanceId NextModuleId() => new(_nextModuleValue++);

    /// <summary>记录一个领域事件；如果提供了内核事件 ID，则同时关联其起因事件。</summary>
    private void AddEvent(DomainEvent domainEvent, int? causeEventId)
        => _events.Add(causeEventId is int cause ? domainEvent with { CauseEventId = cause } : domainEvent);

    private int NextEventSequence() => ++_eventSequence;

    private static CharacterDomainSetup FreezeSetup(CharacterDomainSetup setup)
    {
        var role = setup.Role;
        var world = role.World is null
            ? null
            : role.World with
            {
                Workbench = role.World.Workbench with
                {
                    MainShapes = FreezeList(role.World.Workbench.MainShapes),
                    ExtraShapes = FreezeList(role.World.Workbench.ExtraShapes),
                    AcceptedLiquids = FreezeList(role.World.Workbench.AcceptedLiquids),
                },
            };
        var defaults = role.Defaults is null
            ? null
            : role.Defaults with
            {
                ProducerIds = FreezeList(role.Defaults.ProducerIds),
                ArmorIds = role.Defaults.ArmorIds is null ? null : FreezeList(role.Defaults.ArmorIds),
            };
        var frozenRole = role with
        {
            WeaponCategories = FreezeList(role.WeaponCategories),
            ChannelResistanceBasisPoints = role.ChannelResistanceBasisPoints is null
                ? null
                : FreezeList(role.ChannelResistanceBasisPoints),
            World = world,
            Defaults = defaults,
        };

        return setup with
        {
            Role = frozenRole,
            ResourceAcceptedLiquids = FreezeList(setup.ResourceAcceptedLiquids),
            InitialJars = setup.InitialJars is null ? null : FreezeList(setup.InitialJars),
        };
    }

    private static IReadOnlyList<T> FreezeList<T>(IReadOnlyList<T>? values)
        => values is null ? null! : Array.AsReadOnly(values.ToArray());

    private static ProducerModuleDefinition FreezeDefinition(ProducerModuleDefinition definition)
        => definition with { };

    private static WorkbenchModuleDefinition FreezeDefinition(WorkbenchModuleDefinition definition)
        => definition with
        {
            MainShapes = FreezeList(definition.MainShapes),
            ExtraShapes = FreezeList(definition.ExtraShapes),
            AcceptedLiquids = FreezeList(definition.AcceptedLiquids),
        };

    private static OrderModuleDefinition FreezeDefinition(OrderModuleDefinition definition)
        => definition with
        {
            Requirements = FreezeList(definition.Requirements),
        };

    private static void ValidateSetup(CharacterDomainSetup setup)
    {
        if (setup.Shapes is null) throw new ArgumentException("Shape catalog is required.");
        if (setup.Role is null) throw new ArgumentException("Role core is required.");
        if (setup.Role.World is null) throw new ArgumentException("A character domain requires a role with a resource world construct.");
        EnsureValid(ContentValidation.Validate(setup.Role, setup.Shapes));
        if (setup.ResourceJarCapacity <= 0 || setup.ResourceLiquidCapacity <= 0)
        {
            throw new ArgumentException("Resource zone capacities must be positive.");
        }

        if (setup.ResourceAcceptedLiquids is null || setup.ResourceAcceptedLiquids.Count == 0)
        {
            throw new ArgumentException("Resource accepted liquids must be non-empty.");
        }

        var seen = new HashSet<LiquidKind>();
        foreach (var liquid in setup.ResourceAcceptedLiquids)
        {
            if (!LiquidSemantics.IsRoleLiquid(liquid) || !seen.Add(liquid))
            {
                throw new ArgumentException("Resource accepted liquids must be unique Yin/Yang values.");
            }
        }

        if (setup.InitialResourceLiquidCount < 0 || setup.InitialResourceLiquidCount > setup.ResourceLiquidCapacity)
        {
            throw new ArgumentException("Initial resource liquid count is out of range.");
        }

        if (!LiquidSemantics.IsValidJarLiquid(setup.InitialResourceLiquid))
        {
            throw new ArgumentException("Initial resource liquid kind is invalid.");
        }

        if (setup.InitialResourceLiquidCount > 0 &&
            (!LiquidSemantics.IsRoleLiquid(setup.InitialResourceLiquid) || !seen.Contains(setup.InitialResourceLiquid)))
        {
            throw new ArgumentException("Initial resource liquid must be an accepted Yin/Yang liquid.");
        }

        var initialJars = setup.InitialJars ?? [];
        if (initialJars.Count > setup.ResourceJarCapacity)
            throw new ArgumentException("Initial JAR inventory exceeds resource-zone jar capacity.");
        foreach (var jar in initialJars)
        {
            if (jar is null || !setup.Shapes.Contains(jar.Shape) || !LiquidSemantics.IsValidJarLiquid(jar.Liquid))
                throw new ArgumentException("Initial JAR inventory contains an unknown shape or invalid liquid state.");
            if (jar.Liquid != LiquidKind.Empty && !seen.Contains(jar.Liquid))
                throw new ArgumentException("Initial JAR liquid must be accepted by the character resource zone.");
        }
    }

    private static void EnsureValid(IReadOnlyList<ContentError> errors)
    {
        if (errors.Count == 0)
        {
            return;
        }

        throw new ArgumentException(string.Join("; ", errors.Select(e => e.Code + " @" + e.Path + ": " + e.Message)));
    }
}
